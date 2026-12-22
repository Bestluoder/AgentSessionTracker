using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace AgentSessionTracker.Core
{
    [DataContract]
    public sealed class AgentTraceEventReceipt
    {
        [DataMember(Order = 1)]
        public string EventId { get; set; }

        [DataMember(Order = 2)]
        public string Fingerprint { get; set; }

        [DataMember(Order = 3, EmitDefaultValue = false)]
        public string ProjectIdentity { get; set; }

        [DataMember(Order = 4, EmitDefaultValue = false)]
        public string RunId { get; set; }
    }

    public sealed class AgentTracePreviewItem
    {
        internal AgentTracePreviewItem(
            string eventId,
            string eventType,
            string projectName,
            string taskTitle,
            string runId,
            string parentRunId,
            string agentName,
            AgentRole agentRole,
            DateTime timestampUtc,
            string action)
        {
            EventId = eventId;
            EventType = eventType;
            ProjectName = projectName;
            TaskTitle = taskTitle;
            RunId = runId;
            ParentRunId = parentRunId;
            AgentName = agentName;
            AgentRole = agentRole;
            TimestampUtc = timestampUtc;
            Action = action;
        }

        public string EventId { get; }

        public string EventType { get; }

        public string ProjectName { get; }

        public string TaskTitle { get; }

        public string RunId { get; }

        public string ParentRunId { get; }

        public string AgentName { get; }

        public AgentRole AgentRole { get; }

        public DateTime TimestampUtc { get; }

        public string Action { get; }
    }

    public sealed class AgentTraceImportPlan
    {
        public AgentTraceImportPlan(
            IReadOnlyList<AgentTracePreviewItem> events,
            AgentSessionData candidateData,
            int appliedEventCount,
            int ignoredEventCount)
        {
            if (events == null)
            {
                throw new ArgumentNullException(nameof(events));
            }

            Events = new ReadOnlyCollection<AgentTracePreviewItem>(events.ToList());
            CandidateData = candidateData ?? throw new ArgumentNullException(nameof(candidateData));
            AppliedEventCount = appliedEventCount;
            IgnoredEventCount = ignoredEventCount;
        }

        public IReadOnlyList<AgentTracePreviewItem> Events { get; }

        public AgentSessionData CandidateData { get; }

        public int AppliedEventCount { get; }

        public int IgnoredEventCount { get; }
    }

    public interface IAgentTraceImportService
    {
        AgentTraceImportPlan Prepare(string tracePath, AgentSessionData currentData);
    }

    public sealed class AgentTraceImportException : Exception
    {
        public AgentTraceImportException(string message)
            : base(message)
        {
        }

        public AgentTraceImportException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }

    public sealed class AgentTraceImportService : IAgentTraceImportService
    {
        private static readonly StringComparer IdentityComparer = StringComparer.OrdinalIgnoreCase;
        private static readonly StringComparer IdComparer = StringComparer.Ordinal;

        public AgentTraceImportPlan Prepare(string tracePath, AgentSessionData currentData)
        {
            if (string.IsNullOrWhiteSpace(tracePath))
            {
                throw new ArgumentException("An Agent Trace JSONL path is required.", nameof(tracePath));
            }

            if (currentData == null)
            {
                throw new ArgumentNullException(nameof(currentData));
            }

            List<ParsedAgentTraceEvent> events = ReadEvents(tracePath);
            AgentSessionData candidate = CloneData(currentData);
            AgentSessionDataValidator.ValidateForImport(candidate);

            var receipts = new Dictionary<string, AgentTraceEventReceipt>(IdComparer);
            foreach (AgentTraceEventReceipt receipt in candidate.ProcessedTraceEvents)
            {
                if (receipt == null || string.IsNullOrWhiteSpace(receipt.EventId))
                {
                    throw new AgentTraceImportException("Existing Agent Trace event receipts are invalid.");
                }

                if (receipts.ContainsKey(receipt.EventId))
                {
                    throw new AgentTraceImportException("Existing Agent Trace receipts contain a duplicate EventId.");
                }

                receipts.Add(receipt.EventId, receipt);
            }

            var firstByEventId = new Dictionary<string, ParsedAgentTraceEvent>(IdComparer);
            var preview = new List<AgentTracePreviewItem>();
            var eventsToApply = new List<ParsedAgentTraceEvent>();
            int ignoredCount = 0;
            foreach (ParsedAgentTraceEvent traceEvent in events)
            {
                ParsedAgentTraceEvent priorInFile;
                if (firstByEventId.TryGetValue(traceEvent.EventId, out priorInFile))
                {
                    EnsureSameEvent(traceEvent, priorInFile.Fingerprint);
                    preview.Add(Preview(traceEvent, "Ignore (duplicate in file)"));
                    ignoredCount++;
                    continue;
                }

                firstByEventId.Add(traceEvent.EventId, traceEvent);
                AgentTraceEventReceipt receipt;
                if (receipts.TryGetValue(traceEvent.EventId, out receipt))
                {
                    EnsureSameEvent(traceEvent, receipt.Fingerprint);
                    preview.Add(Preview(traceEvent, "Ignore (already processed)"));
                    ignoredCount++;
                    continue;
                }

                preview.Add(Preview(traceEvent, "Apply"));
                eventsToApply.Add(traceEvent);
            }

            ValidateRunAssociationsAndParents(candidate, events);
            var affectedTasks = new HashSet<Guid>();
            foreach (ParsedAgentTraceEvent traceEvent in eventsToApply)
            {
                ApplyEvent(candidate, traceEvent, affectedTasks);
                candidate.ProcessedTraceEvents.Add(new AgentTraceEventReceipt
                {
                    EventId = traceEvent.EventId,
                    Fingerprint = traceEvent.Fingerprint,
                    ProjectIdentity = traceEvent.ProjectIdentity,
                    RunId = traceEvent.RunId
                });
            }

            foreach (Guid taskId in affectedTasks)
            {
                RefreshTaskStatus(candidate, taskId);
            }

            AgentSessionDataValidator.ValidateForImport(candidate);
            return new AgentTraceImportPlan(preview, candidate, eventsToApply.Count, ignoredCount);
        }

        private static List<ParsedAgentTraceEvent> ReadEvents(string tracePath)
        {
            var events = new List<ParsedAgentTraceEvent>();
            try
            {
                using (var stream = new FileStream(tracePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    PositionAtUtf8Content(stream);
                    using (var reader = new StreamReader(
                        stream,
                        new UTF8Encoding(false, true),
                        false))
                    {
                        string line;
                        int lineNumber = 0;
                        while ((line = reader.ReadLine()) != null)
                        {
                            lineNumber++;
                            if (string.IsNullOrWhiteSpace(line))
                            {
                                throw LineError(lineNumber, "Each JSONL line must contain one event.");
                            }

                            events.Add(ParseEvent(line, lineNumber));
                        }
                    }
                }
            }
            catch (AgentTraceImportException)
            {
                throw;
            }
            catch (Exception exception) when (
                exception is IOException ||
                exception is UnauthorizedAccessException ||
                exception is DecoderFallbackException)
            {
                throw new AgentTraceImportException(
                    "The Agent Trace JSONL file could not be read. " + exception.Message,
                    exception);
            }

            if (events.Count == 0)
            {
                throw new AgentTraceImportException("The Agent Trace JSONL file contains no events.");
            }

            return events;
        }

        private static void PositionAtUtf8Content(FileStream stream)
        {
            var prefix = new byte[4];
            int count = stream.Read(prefix, 0, prefix.Length);
            stream.Position = 0;

            if (count >= 3 && prefix[0] == 0xef && prefix[1] == 0xbb && prefix[2] == 0xbf)
            {
                stream.Position = 3;
                return;
            }

            bool hasUtf16Bom = count >= 2 &&
                ((prefix[0] == 0xff && prefix[1] == 0xfe) ||
                 (prefix[0] == 0xfe && prefix[1] == 0xff));
            bool hasUtf32BigEndianBom = count >= 4 &&
                prefix[0] == 0x00 && prefix[1] == 0x00 && prefix[2] == 0xfe && prefix[3] == 0xff;
            if (hasUtf16Bom || hasUtf32BigEndianBom)
            {
                throw new AgentTraceImportException("The Agent Trace JSONL file must use UTF-8 encoding.");
            }
        }

        private static ParsedAgentTraceEvent ParseEvent(string line, int lineNumber)
        {
            AgentTraceEventDocument document;
            try
            {
                var serializer = new DataContractJsonSerializer(typeof(AgentTraceEventDocument));
                byte[] bytes = Encoding.UTF8.GetBytes(line);
                using (var stream = new MemoryStream(bytes, false))
                {
                    document = serializer.ReadObject(stream) as AgentTraceEventDocument;
                    if (document == null || stream.Position != stream.Length)
                    {
                        throw new SerializationException("The line does not contain one complete JSON event.");
                    }
                }
            }
            catch (Exception exception) when (
                exception is SerializationException ||
                exception is ArgumentException)
            {
                throw LineError(lineNumber, "The JSON event is invalid or is missing a required field.", exception);
            }

            if (document.SchemaVersion != 1)
            {
                throw LineError(lineNumber, "SchemaVersion must be 1.");
            }

            ParsedAgentTraceEventType eventType;
            switch (document.EventType)
            {
                case "Started":
                    eventType = ParsedAgentTraceEventType.Started;
                    break;
                case "Completed":
                    eventType = ParsedAgentTraceEventType.Completed;
                    break;
                case "Failed":
                    eventType = ParsedAgentTraceEventType.Failed;
                    break;
                default:
                    throw LineError(lineNumber, "EventType must be Started, Completed, or Failed.");
            }

            AgentRole agentRole;
            switch (document.AgentRole)
            {
                case "Main":
                    agentRole = AgentRole.Main;
                    break;
                case "Explorer":
                    agentRole = AgentRole.Explorer;
                    break;
                case "TestPlanner":
                    agentRole = AgentRole.TestPlanner;
                    break;
                case "Reviewer":
                    agentRole = AgentRole.Reviewer;
                    break;
                case "Other":
                    agentRole = AgentRole.Other;
                    break;
                default:
                    throw LineError(lineNumber, "AgentRole is not recognized.");
            }

            DateTimeOffset timestamp;
            string timestampText = Required(document.TimestampUtc, "TimestampUtc", lineNumber);
            if (!DateTimeOffset.TryParse(
                    timestampText,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind,
                    out timestamp) ||
                timestamp.Offset != TimeSpan.Zero ||
                !HasExplicitUtcOffset(timestampText))
            {
                throw LineError(lineNumber, "TimestampUtc must be a valid ISO 8601 UTC timestamp.");
            }

            string parentRunId = OptionalIdentifier(document.ParentRunId, "ParentRunId", lineNumber);
            string conversationId = OptionalIdentifier(document.ConversationId, "ConversationId", lineNumber);
            var parsed = new ParsedAgentTraceEvent
            {
                LineNumber = lineNumber,
                EventId = Required(document.EventId, "EventId", lineNumber),
                EventType = eventType,
                TimestampUtc = timestamp.ToUniversalTime(),
                ProjectIdentity = Required(document.ProjectIdentity, "ProjectIdentity", lineNumber),
                ProjectName = Required(document.ProjectName, "ProjectName", lineNumber),
                TaskId = Required(document.TaskId, "TaskId", lineNumber),
                TaskTitle = Required(document.TaskTitle, "TaskTitle", lineNumber),
                RunId = Required(document.RunId, "RunId", lineNumber),
                ParentRunId = parentRunId,
                ConversationId = conversationId,
                AgentName = Required(document.AgentName, "AgentName", lineNumber),
                AgentRole = agentRole,
                Model = document.Model ?? string.Empty,
                Branch = document.Branch,
                CommitHash = document.CommitHash,
                Summary = document.Summary,
                Error = document.Error
            };
            parsed.Fingerprint = Fingerprint(document, parsed);
            return parsed;
        }

        private static bool HasExplicitUtcOffset(string value)
        {
            string trimmed = value.Trim();
            return trimmed.EndsWith("Z", StringComparison.OrdinalIgnoreCase) ||
                trimmed.EndsWith("+00:00", StringComparison.Ordinal) ||
                trimmed.EndsWith("-00:00", StringComparison.Ordinal);
        }

        private static AgentTracePreviewItem Preview(ParsedAgentTraceEvent traceEvent, string action)
        {
            return new AgentTracePreviewItem(
                traceEvent.EventId,
                traceEvent.EventType.ToString(),
                traceEvent.ProjectName,
                traceEvent.TaskTitle,
                traceEvent.RunId,
                traceEvent.ParentRunId,
                traceEvent.AgentName,
                traceEvent.AgentRole,
                traceEvent.TimestampUtc.UtcDateTime,
                action);
        }

        private static string Required(string value, string fieldName, int lineNumber)
        {
            string result = (value ?? string.Empty).Trim();
            if (result.Length == 0)
            {
                throw LineError(lineNumber, fieldName + " is required and cannot be blank.");
            }

            return result;
        }

        private static string OptionalIdentifier(string value, string fieldName, int lineNumber)
        {
            if (value == null)
            {
                return null;
            }

            string result = value.Trim();
            if (result.Length == 0)
            {
                throw LineError(lineNumber, fieldName + " must be null or a non-blank identifier.");
            }

            return result;
        }

        private static void EnsureSameEvent(ParsedAgentTraceEvent traceEvent, string fingerprint)
        {
            if (!string.Equals(traceEvent.Fingerprint, fingerprint, StringComparison.Ordinal))
            {
                throw LineError(
                    traceEvent.LineNumber,
                    "EventId '" + traceEvent.EventId + "' conflicts with different event content.");
            }
        }

        private static void ValidateRunAssociationsAndParents(
            AgentSessionData candidate,
            IEnumerable<ParsedAgentTraceEvent> events)
        {
            var knownRuns = new Dictionary<string, List<string>>(IdComparer);
            foreach (AgentSessionRecord session in candidate.Sessions.Where(item =>
                item != null &&
                item.SourceType == SessionSourceType.AgentTrace &&
                !string.IsNullOrWhiteSpace(item.TraceRunId)))
            {
                AgentProject project = candidate.Projects.First(item => item.Id == session.ProjectId);
                AddKnownRun(knownRuns, session.TraceRunId, project.RepositoryIdentity);
            }

            foreach (ParsedAgentTraceEvent traceEvent in events)
            {
                AddKnownRun(knownRuns, traceEvent.RunId, traceEvent.ProjectIdentity);
            }

            var associations = new Dictionary<string, ParsedAgentTraceEvent>(StringComparer.Ordinal);
            foreach (ParsedAgentTraceEvent traceEvent in events)
            {
                string key = RunKey(traceEvent.ProjectIdentity, traceEvent.RunId);
                ParsedAgentTraceEvent previous;
                if (associations.TryGetValue(key, out previous))
                {
                    if (!IdComparer.Equals(previous.TaskId, traceEvent.TaskId) ||
                        !IdComparer.Equals(previous.ParentRunId, traceEvent.ParentRunId) ||
                        !IdComparer.Equals(previous.AgentName, traceEvent.AgentName) ||
                        previous.AgentRole != traceEvent.AgentRole ||
                        !CompatibleOptional(previous.ConversationId, traceEvent.ConversationId))
                    {
                        throw LineError(traceEvent.LineNumber, "Events for one RunId contain conflicting associations.");
                    }
                }
                else
                {
                    associations.Add(key, traceEvent);
                }

                AgentProject project = FindProject(candidate, traceEvent.ProjectIdentity);
                if (project != null)
                {
                    AgentSessionRecord session = FindSession(candidate, project.Id, traceEvent.RunId);
                    if (session != null)
                    {
                        AgentTask task = candidate.Tasks.First(item => item.Id == session.TaskId);
                        if (!IdComparer.Equals(task.TraceTaskId, traceEvent.TaskId) ||
                            !IdComparer.Equals(NormalizeOptional(session.ParentRunId), traceEvent.ParentRunId) ||
                            !IdComparer.Equals((session.AgentName ?? string.Empty).Trim(), traceEvent.AgentName) ||
                            session.AgentRole != traceEvent.AgentRole ||
                            !CompatibleOptional(NormalizeOptional(session.ConversationId), traceEvent.ConversationId))
                        {
                            throw LineError(traceEvent.LineNumber, "The RunId conflicts with its existing Task or Agent association.");
                        }
                    }
                }

                if (traceEvent.ParentRunId == null)
                {
                    if (traceEvent.AgentRole != AgentRole.Main)
                    {
                        throw LineError(traceEvent.LineNumber, "ParentRunId is required for a non-Main run.");
                    }

                    continue;
                }

                if (IdComparer.Equals(traceEvent.RunId, traceEvent.ParentRunId))
                {
                    throw LineError(traceEvent.LineNumber, "ParentRunId cannot reference the same RunId.");
                }

                List<string> parentProjects;
                if (!knownRuns.TryGetValue(traceEvent.ParentRunId, out parentProjects))
                {
                    throw LineError(traceEvent.LineNumber, "ParentRunId does not reference an existing run.");
                }

                if (!parentProjects.Any(identity => IdentityComparer.Equals(identity, traceEvent.ProjectIdentity)))
                {
                    throw LineError(traceEvent.LineNumber, "ParentRunId cannot reference a run from another Project.");
                }

                if (traceEvent.AgentRole == AgentRole.Main)
                {
                    throw LineError(traceEvent.LineNumber, "A Main run cannot have a ParentRunId.");
                }

                ParsedAgentTraceEvent parentEvent = events.FirstOrDefault(item =>
                    IdentityComparer.Equals(item.ProjectIdentity, traceEvent.ProjectIdentity) &&
                    IdComparer.Equals(item.RunId, traceEvent.ParentRunId));
                AgentRole parentRole;
                string parentTaskId;
                if (parentEvent != null)
                {
                    parentRole = parentEvent.AgentRole;
                    parentTaskId = parentEvent.TaskId;
                }
                else
                {
                    AgentProject parentProject = FindProject(candidate, traceEvent.ProjectIdentity);
                    AgentSessionRecord parentSession = parentProject == null
                        ? null
                        : FindSession(candidate, parentProject.Id, traceEvent.ParentRunId);
                    if (parentSession == null)
                    {
                        throw LineError(traceEvent.LineNumber, "ParentRunId does not reference an existing run.");
                    }

                    parentRole = parentSession.AgentRole;
                    parentTaskId = candidate.Tasks.First(item => item.Id == parentSession.TaskId).TraceTaskId;
                }

                if (parentRole != AgentRole.Main)
                {
                    throw LineError(traceEvent.LineNumber, "ParentRunId must reference a Main run.");
                }

                if (!IdComparer.Equals(parentTaskId, traceEvent.TaskId))
                {
                    throw LineError(traceEvent.LineNumber, "ParentRunId must reference a Main run in the same Task.");
                }
            }
        }

        private static bool CompatibleOptional(string first, string second)
        {
            return first == null || second == null || IdComparer.Equals(first, second);
        }

        private static void AddKnownRun(
            IDictionary<string, List<string>> knownRuns,
            string runId,
            string projectIdentity)
        {
            List<string> projectIdentities;
            if (!knownRuns.TryGetValue(runId, out projectIdentities))
            {
                projectIdentities = new List<string>();
                knownRuns.Add(runId, projectIdentities);
            }

            if (!projectIdentities.Any(identity => IdentityComparer.Equals(identity, projectIdentity)))
            {
                projectIdentities.Add(projectIdentity);
            }
        }

        private static void ApplyEvent(
            AgentSessionData candidate,
            ParsedAgentTraceEvent traceEvent,
            ISet<Guid> affectedTasks)
        {
            AgentProject project = FindProject(candidate, traceEvent.ProjectIdentity);
            if (project == null)
            {
                project = new AgentProject
                {
                    Id = Guid.NewGuid(),
                    Name = UniqueProjectName(traceEvent.ProjectName, candidate.Projects),
                    Description = "Imported from Agent Trace JSONL.",
                    Status = ProjectStatus.Active,
                    CreatedAt = traceEvent.TimestampUtc.UtcDateTime,
                    RepositoryIdentity = traceEvent.ProjectIdentity
                };
                candidate.Projects.Add(project);
            }

            AgentTask task = FindTask(candidate, project.Id, traceEvent.TaskId);
            if (task == null)
            {
                task = new AgentTask
                {
                    Id = Guid.NewGuid(),
                    ProjectId = project.Id,
                    Title = traceEvent.TaskTitle,
                    Description = "Imported from Agent Trace JSONL.",
                    Status = AgentTaskStatus.InProgress,
                    CreatedAt = traceEvent.TimestampUtc.UtcDateTime,
                    TraceTaskId = traceEvent.TaskId
                };
                candidate.Tasks.Add(task);
            }
            else
            {
                task.Title = traceEvent.TaskTitle;
            }

            AgentSessionRecord session = FindSession(candidate, project.Id, traceEvent.RunId);
            if (traceEvent.EventType == ParsedAgentTraceEventType.Started)
            {
                if (session != null && session.Result != AgentSessionResult.InProgress)
                {
                    throw LineError(traceEvent.LineNumber, "Illegal Agent Trace state transition from a terminal result to Started.");
                }

                if (session == null)
                {
                    session = new AgentSessionRecord
                    {
                        Id = Guid.NewGuid(),
                        ProjectId = project.Id,
                        TaskId = task.Id,
                        StartedAt = traceEvent.TimestampUtc.UtcDateTime,
                        Result = AgentSessionResult.InProgress,
                        SourceType = SessionSourceType.AgentTrace,
                        TraceRunId = traceEvent.RunId
                    };
                    candidate.Sessions.Add(session);
                }
                else if (traceEvent.TimestampUtc.UtcDateTime < session.StartedAt)
                {
                    session.StartedAt = traceEvent.TimestampUtc.UtcDateTime;
                }

                session.EndedAt = null;
                session.Result = AgentSessionResult.InProgress;
            }
            else
            {
                if (session == null)
                {
                    throw LineError(traceEvent.LineNumber, "Completed or Failed must follow a Started event for the same RunId.");
                }

                if (session.Result != AgentSessionResult.InProgress)
                {
                    throw LineError(traceEvent.LineNumber, "Illegal Agent Trace state transition from one terminal result to another event.");
                }

                if (traceEvent.TimestampUtc.UtcDateTime < session.StartedAt)
                {
                    throw LineError(traceEvent.LineNumber, "The terminal TimestampUtc cannot be earlier than Started.");
                }

                session.EndedAt = traceEvent.TimestampUtc.UtcDateTime;
                session.Result = traceEvent.EventType == ParsedAgentTraceEventType.Completed
                    ? AgentSessionResult.Succeeded
                    : AgentSessionResult.Failed;
            }

            session.TaskId = task.Id;
            session.TaskTitleSnapshot = traceEvent.TaskTitle;
            session.AgentName = traceEvent.AgentName;
            session.AgentRole = traceEvent.AgentRole;
            session.Model = traceEvent.Model;
            session.Branch = traceEvent.Branch;
            session.CommitHash = traceEvent.CommitHash;
            session.Summary = traceEvent.Summary;
            session.Error = traceEvent.Error;
            session.ParentRunId = traceEvent.ParentRunId;
            if (traceEvent.ConversationId != null || session.ConversationId == null)
            {
                session.ConversationId = traceEvent.ConversationId;
            }

            session.RepositoryIdentity = traceEvent.ProjectIdentity;
            session.SourceType = SessionSourceType.AgentTrace;
            session.TraceRunId = traceEvent.RunId;
            affectedTasks.Add(task.Id);
        }

        private static void RefreshTaskStatus(AgentSessionData candidate, Guid taskId)
        {
            AgentTask task = candidate.Tasks.First(item => item.Id == taskId);
            List<AgentSessionRecord> sessions = candidate.Sessions.Where(item =>
                item != null &&
                item.TaskId == taskId &&
                item.SourceType == SessionSourceType.AgentTrace).ToList();
            if (sessions.Any(item => item.Result == AgentSessionResult.InProgress))
            {
                task.Status = AgentTaskStatus.InProgress;
                task.CompletedAt = null;
                return;
            }

            List<AgentSessionRecord> completedMainRuns = sessions.Where(item =>
                item.AgentRole == AgentRole.Main &&
                item.Result == AgentSessionResult.Succeeded &&
                item.EndedAt.HasValue).ToList();
            if (completedMainRuns.Count != 0)
            {
                task.Status = AgentTaskStatus.Completed;
                task.CompletedAt = completedMainRuns.Max(item => item.EndedAt.Value);
            }
            else
            {
                task.Status = AgentTaskStatus.InProgress;
                task.CompletedAt = null;
            }
        }

        private static AgentProject FindProject(AgentSessionData data, string identity)
        {
            List<AgentProject> matches = data.Projects.Where(item =>
                item != null && IdentityComparer.Equals(item.RepositoryIdentity, identity)).ToList();
            if (matches.Count > 1)
            {
                throw new AgentTraceImportException("ProjectIdentity matches more than one existing Project.");
            }

            return matches.SingleOrDefault();
        }

        private static AgentTask FindTask(AgentSessionData data, Guid projectId, string traceTaskId)
        {
            List<AgentTask> matches = data.Tasks.Where(item =>
                item != null &&
                item.ProjectId == projectId &&
                IdComparer.Equals(item.TraceTaskId, traceTaskId)).ToList();
            if (matches.Count > 1)
            {
                throw new AgentTraceImportException("TaskId matches more than one Task in the Project.");
            }

            return matches.SingleOrDefault();
        }

        private static AgentSessionRecord FindSession(AgentSessionData data, Guid projectId, string runId)
        {
            List<AgentSessionRecord> matches = data.Sessions.Where(item =>
                item != null &&
                item.ProjectId == projectId &&
                item.SourceType == SessionSourceType.AgentTrace &&
                IdComparer.Equals(item.TraceRunId, runId)).ToList();
            if (matches.Count > 1)
            {
                throw new AgentTraceImportException("RunId matches more than one Session in the Project.");
            }

            return matches.SingleOrDefault();
        }

        private static AgentSessionData CloneData(AgentSessionData source)
        {
            return new AgentSessionData
            {
                Projects = (source.Projects ?? new List<AgentProject>()).Select(CloneProject).ToList(),
                Tasks = (source.Tasks ?? new List<AgentTask>()).Select(CloneTask).ToList(),
                Sessions = (source.Sessions ?? new List<AgentSessionRecord>()).Select(CloneSession).ToList(),
                ProcessedTraceEvents = (source.ProcessedTraceEvents ?? new List<AgentTraceEventReceipt>())
                    .Select(CloneReceipt)
                    .ToList()
            };
        }

        private static AgentProject CloneProject(AgentProject item)
        {
            if (item == null)
            {
                return null;
            }

            return new AgentProject
            {
                Id = item.Id,
                Name = item.Name,
                Description = item.Description,
                Status = item.Status,
                CreatedAt = item.CreatedAt,
                RepositoryIdentity = item.RepositoryIdentity
            };
        }

        private static AgentTask CloneTask(AgentTask item)
        {
            if (item == null)
            {
                return null;
            }

            return new AgentTask
            {
                Id = item.Id,
                ProjectId = item.ProjectId,
                Title = item.Title,
                Description = item.Description,
                Status = item.Status,
                CreatedAt = item.CreatedAt,
                CompletedAt = item.CompletedAt,
                TraceTaskId = item.TraceTaskId
            };
        }

        private static AgentSessionRecord CloneSession(AgentSessionRecord item)
        {
            if (item == null)
            {
                return null;
            }

            return new AgentSessionRecord
            {
                Id = item.Id,
                ProjectId = item.ProjectId,
                TaskId = item.TaskId,
                AgentName = item.AgentName,
                Model = item.Model,
                Branch = item.Branch,
                CommitHash = item.CommitHash,
                StartedAt = item.StartedAt,
                EndedAt = item.EndedAt,
                Result = item.Result,
                Summary = item.Summary,
                TaskTitleSnapshot = item.TaskTitleSnapshot,
                RepositoryIdentity = item.RepositoryIdentity,
                GitAuthor = item.GitAuthor,
                SourceType = item.SourceType,
                AgentRole = item.AgentRole,
                TraceRunId = item.TraceRunId,
                ParentRunId = item.ParentRunId,
                ConversationId = item.ConversationId,
                Error = item.Error
            };
        }

        private static AgentTraceEventReceipt CloneReceipt(AgentTraceEventReceipt item)
        {
            if (item == null)
            {
                return null;
            }

            return new AgentTraceEventReceipt
            {
                EventId = item.EventId,
                Fingerprint = item.Fingerprint,
                ProjectIdentity = item.ProjectIdentity,
                RunId = item.RunId
            };
        }

        private static string UniqueProjectName(string requestedName, IEnumerable<AgentProject> projects)
        {
            var names = new HashSet<string>(
                projects.Where(item => item != null).Select(item => (item.Name ?? string.Empty).Trim()),
                StringComparer.OrdinalIgnoreCase);
            if (!names.Contains(requestedName))
            {
                return requestedName;
            }

            string baseName = requestedName + " (Agent Trace)";
            string candidate = baseName;
            int suffix = 2;
            while (names.Contains(candidate))
            {
                candidate = baseName + " " + suffix.ToString(CultureInfo.InvariantCulture);
                suffix++;
            }

            return candidate;
        }

        private static string NormalizeOptional(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        private static string RunKey(string projectIdentity, string runId)
        {
            return projectIdentity.ToUpperInvariant() + "\u001f" + runId;
        }

        private static string Fingerprint(
            AgentTraceEventDocument document,
            ParsedAgentTraceEvent parsed)
        {
            var builder = new StringBuilder();
            Append(builder, parsed.EventId);
            Append(builder, parsed.EventType.ToString());
            Append(builder, parsed.TimestampUtc.ToString("o", CultureInfo.InvariantCulture));
            Append(builder, parsed.ProjectIdentity.ToUpperInvariant());
            Append(builder, parsed.ProjectName);
            Append(builder, parsed.TaskId);
            Append(builder, parsed.TaskTitle);
            Append(builder, parsed.RunId);
            Append(builder, parsed.ParentRunId);
            Append(builder, parsed.ConversationId);
            Append(builder, parsed.AgentName);
            Append(builder, parsed.AgentRole.ToString());
            Append(builder, document.Model);
            Append(builder, document.Branch);
            Append(builder, document.CommitHash);
            Append(builder, document.Summary);
            Append(builder, document.Error);
            using (SHA256 algorithm = SHA256.Create())
            {
                return Convert.ToBase64String(algorithm.ComputeHash(Encoding.UTF8.GetBytes(builder.ToString())));
            }
        }

        private static void Append(StringBuilder builder, string value)
        {
            if (value == null)
            {
                builder.Append("-1:");
                return;
            }

            builder.Append(value.Length.ToString(CultureInfo.InvariantCulture));
            builder.Append(':');
            builder.Append(value);
        }

        private static AgentTraceImportException LineError(int lineNumber, string message)
        {
            return new AgentTraceImportException(
                "Agent Trace line " + lineNumber.ToString(CultureInfo.InvariantCulture) + ": " + message);
        }

        private static AgentTraceImportException LineError(
            int lineNumber,
            string message,
            Exception innerException)
        {
            return new AgentTraceImportException(
                "Agent Trace line " + lineNumber.ToString(CultureInfo.InvariantCulture) + ": " + message,
                innerException);
        }

        private enum ParsedAgentTraceEventType
        {
            Started,
            Completed,
            Failed
        }

        private sealed class ParsedAgentTraceEvent
        {
            public int LineNumber { get; set; }
            public string EventId { get; set; }
            public ParsedAgentTraceEventType EventType { get; set; }
            public DateTimeOffset TimestampUtc { get; set; }
            public string ProjectIdentity { get; set; }
            public string ProjectName { get; set; }
            public string TaskId { get; set; }
            public string TaskTitle { get; set; }
            public string RunId { get; set; }
            public string ParentRunId { get; set; }
            public string ConversationId { get; set; }
            public string AgentName { get; set; }
            public AgentRole AgentRole { get; set; }
            public string Model { get; set; }
            public string Branch { get; set; }
            public string CommitHash { get; set; }
            public string Summary { get; set; }
            public string Error { get; set; }
            public string Fingerprint { get; set; }
        }

        [DataContract]
        private sealed class AgentTraceEventDocument
        {
            [DataMember(Name = "SchemaVersion", IsRequired = true, Order = 1)]
            public int SchemaVersion { get; set; }
            [DataMember(Name = "EventId", IsRequired = true, Order = 2)]
            public string EventId { get; set; }
            [DataMember(Name = "EventType", IsRequired = true, Order = 3)]
            public string EventType { get; set; }
            [DataMember(Name = "TimestampUtc", IsRequired = true, Order = 4)]
            public string TimestampUtc { get; set; }
            [DataMember(Name = "ProjectIdentity", IsRequired = true, Order = 5)]
            public string ProjectIdentity { get; set; }
            [DataMember(Name = "ProjectName", IsRequired = true, Order = 6)]
            public string ProjectName { get; set; }
            [DataMember(Name = "TaskId", IsRequired = true, Order = 7)]
            public string TaskId { get; set; }
            [DataMember(Name = "TaskTitle", IsRequired = true, Order = 8)]
            public string TaskTitle { get; set; }
            [DataMember(Name = "RunId", IsRequired = true, Order = 9)]
            public string RunId { get; set; }
            [DataMember(Name = "ParentRunId", IsRequired = true, Order = 10)]
            public string ParentRunId { get; set; }
            [DataMember(Name = "ConversationId", IsRequired = true, Order = 11)]
            public string ConversationId { get; set; }
            [DataMember(Name = "AgentName", IsRequired = true, Order = 12)]
            public string AgentName { get; set; }
            [DataMember(Name = "AgentRole", IsRequired = true, Order = 13)]
            public string AgentRole { get; set; }
            [DataMember(Name = "Model", IsRequired = true, Order = 14)]
            public string Model { get; set; }
            [DataMember(Name = "Branch", IsRequired = true, Order = 15)]
            public string Branch { get; set; }
            [DataMember(Name = "CommitHash", IsRequired = true, Order = 16)]
            public string CommitHash { get; set; }
            [DataMember(Name = "Summary", IsRequired = true, Order = 17)]
            public string Summary { get; set; }
            [DataMember(Name = "Error", IsRequired = true, Order = 18)]
            public string Error { get; set; }
        }
    }
}
