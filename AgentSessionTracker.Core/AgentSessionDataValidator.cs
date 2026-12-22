using System;
using System.Collections.Generic;
using System.Linq;

namespace AgentSessionTracker.Core
{
    public static class AgentSessionDataValidator
    {
        public static void ValidateForImport(AgentSessionData data)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            data.EnsureCollections();
            var projectIds = new HashSet<Guid>();
            var projectNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (AgentProject project in data.Projects)
            {
                if (project == null)
                {
                    throw Invalid("Project data contains an empty record.");
                }

                RequireId(project.Id, "Project ID");
                if (!projectIds.Add(project.Id))
                {
                    throw Invalid("Duplicate project ID was found.");
                }

                string name = Trim(project.Name);
                if (name.Length == 0)
                {
                    throw Invalid("Project name cannot be blank.");
                }

                if (!projectNames.Add(name))
                {
                    throw Invalid("Project name must be unique, ignoring case and surrounding spaces.");
                }

                if (!Enum.IsDefined(typeof(ProjectStatus), project.Status))
                {
                    throw Invalid("Project status is not valid.");
                }
            }

            var taskIds = new HashSet<Guid>();
            var tasksById = new Dictionary<Guid, AgentTask>();
            foreach (AgentTask task in data.Tasks)
            {
                if (task == null)
                {
                    throw Invalid("Task data contains an empty record.");
                }

                RequireId(task.Id, "Task ID");
                if (!taskIds.Add(task.Id))
                {
                    throw Invalid("Duplicate task ID was found.");
                }

                if (!projectIds.Contains(task.ProjectId))
                {
                    throw Invalid("Task project does not reference an existing project.");
                }

                if (Trim(task.Title).Length == 0)
                {
                    throw Invalid("Task title cannot be blank.");
                }

                if (!Enum.IsDefined(typeof(AgentTaskStatus), task.Status))
                {
                    throw Invalid("Task status is not valid.");
                }

                tasksById.Add(task.Id, task);
            }

            var sessionIds = new HashSet<Guid>();
            foreach (AgentSessionRecord session in data.Sessions)
            {
                if (session == null)
                {
                    throw Invalid("Session data contains an empty record.");
                }

                RequireId(session.Id, "Session ID");
                if (!sessionIds.Add(session.Id))
                {
                    throw Invalid("Duplicate session ID was found.");
                }

                if (!projectIds.Contains(session.ProjectId))
                {
                    throw Invalid("Session project does not reference an existing project.");
                }

                if (session.TaskId != Guid.Empty)
                {
                    AgentTask task;
                    if (!tasksById.TryGetValue(session.TaskId, out task))
                    {
                        throw Invalid("Session task does not reference an existing task.");
                    }

                    if (task.ProjectId != session.ProjectId)
                    {
                        throw Invalid("Session task must belong to the same project as the session.");
                    }
                }

                if (Trim(session.AgentName).Length == 0)
                {
                    throw Invalid("Agent name is required for every session.");
                }

                if (session.SourceType != SessionSourceType.AgentTrace && Trim(session.Model).Length == 0)
                {
                    throw Invalid("Model is required for every session.");
                }

                if (session.StartedAt == default(DateTime))
                {
                    throw Invalid("Session start time is required.");
                }

                if (session.EndedAt.HasValue && session.EndedAt.Value < session.StartedAt)
                {
                    throw Invalid("Session end time cannot be earlier than its start time.");
                }

                if (!Enum.IsDefined(typeof(AgentSessionResult), session.Result))
                {
                    throw Invalid("Session result is not valid or is missing.");
                }

                if (!Enum.IsDefined(typeof(SessionSourceType), session.SourceType))
                {
                    throw Invalid("Session source type is not valid.");
                }

                if (!Enum.IsDefined(typeof(AgentRole), session.AgentRole))
                {
                    throw Invalid("Session agent role is not valid.");
                }

                if (session.SourceType == SessionSourceType.AgentTrace)
                {
                    if (Trim(session.TraceRunId).Length == 0)
                    {
                        throw Invalid("Agent Trace sessions require a RunId.");
                    }

                    if (session.TaskId == Guid.Empty || Trim(tasksById[session.TaskId].TraceTaskId).Length == 0)
                    {
                        throw Invalid("Agent Trace sessions require a Trace Task relationship.");
                    }
                }
            }

            ValidateTraceKeysAndParents(data, tasksById);
            ValidateTraceReceipts(data);
        }

        private static void ValidateTraceKeysAndParents(
            AgentSessionData data,
            IDictionary<Guid, AgentTask> tasksById)
        {
            var taskKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (AgentTask task in data.Tasks.Where(item =>
                item != null && !string.IsNullOrWhiteSpace(item.TraceTaskId)))
            {
                string key = task.ProjectId.ToString("N") + "\u001f" + task.TraceTaskId;
                if (!taskKeys.Add(key))
                {
                    throw Invalid("Agent Trace TaskId must be unique within its Project.");
                }
            }

            var sessionsByKey = new Dictionary<string, AgentSessionRecord>(StringComparer.Ordinal);
            foreach (AgentSessionRecord session in data.Sessions.Where(item =>
                item != null &&
                item.SourceType == SessionSourceType.AgentTrace))
            {
                string key = session.ProjectId.ToString("N") + "\u001f" + session.TraceRunId;
                if (sessionsByKey.ContainsKey(key))
                {
                    throw Invalid("Agent Trace RunId must be unique within its Project.");
                }

                sessionsByKey.Add(key, session);
            }

            foreach (AgentSessionRecord session in sessionsByKey.Values)
            {
                if (string.IsNullOrWhiteSpace(session.ParentRunId))
                {
                    if (session.AgentRole != AgentRole.Main)
                    {
                        throw Invalid("An Agent Trace non-Main Session requires a ParentRunId.");
                    }

                    continue;
                }

                string parentKey = session.ProjectId.ToString("N") + "\u001f" + session.ParentRunId.Trim();
                AgentSessionRecord parent;
                if (!sessionsByKey.TryGetValue(parentKey, out parent))
                {
                    bool existsInAnotherProject = sessionsByKey.Values.Any(item =>
                        string.Equals(item.TraceRunId, session.ParentRunId.Trim(), StringComparison.Ordinal));
                    throw Invalid(existsInAnotherProject
                        ? "Agent Trace ParentRunId cannot reference another Project."
                        : "Agent Trace ParentRunId does not reference an existing Session.");
                }

                if (ReferenceEquals(parent, session))
                {
                    throw Invalid("Agent Trace ParentRunId cannot reference the same Session.");
                }

                if (session.AgentRole == AgentRole.Main)
                {
                    throw Invalid("An Agent Trace Main Session cannot have a ParentRunId.");
                }

                if (parent.AgentRole != AgentRole.Main)
                {
                    throw Invalid("An Agent Trace ParentRunId must reference a Main Session.");
                }

                if (parent.TaskId != session.TaskId)
                {
                    throw Invalid("An Agent Trace ParentRunId must reference a Main Session in the same Task.");
                }

                var visited = new HashSet<Guid>();
                AgentSessionRecord current = session;
                while (!string.IsNullOrWhiteSpace(current.ParentRunId))
                {
                    if (!visited.Add(current.Id))
                    {
                        throw Invalid("Agent Trace ParentRunId relationships cannot contain a cycle.");
                    }

                    string currentParentKey = current.ProjectId.ToString("N") + "\u001f" + current.ParentRunId.Trim();
                    if (!sessionsByKey.TryGetValue(currentParentKey, out current))
                    {
                        break;
                    }
                }
            }
        }

        private static void ValidateTraceReceipts(AgentSessionData data)
        {
            var eventIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (AgentTraceEventReceipt receipt in data.ProcessedTraceEvents)
            {
                if (receipt == null ||
                    Trim(receipt.EventId).Length == 0 ||
                    Trim(receipt.Fingerprint).Length == 0)
                {
                    throw Invalid("Agent Trace event receipts must contain EventId and fingerprint.");
                }

                if (!eventIds.Add(receipt.EventId))
                {
                    throw Invalid("Agent Trace EventId receipts must be unique.");
                }
            }
        }

        private static void RequireId(Guid id, string label)
        {
            if (id == Guid.Empty)
            {
                throw Invalid(label + " cannot be empty.");
            }
        }

        private static ArgumentException Invalid(string message)
        {
            return new ArgumentException(message, "data");
        }

        private static string Trim(string value)
        {
            return (value ?? string.Empty).Trim();
        }
    }
}
