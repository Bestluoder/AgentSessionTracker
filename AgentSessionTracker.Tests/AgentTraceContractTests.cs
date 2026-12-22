using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AgentSessionTracker.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AgentSessionTracker.Tests
{
    [TestClass]
    public sealed class AgentTraceContractTests
    {
        private string _directory;

        [TestInitialize]
        public void SetUp()
        {
            _directory = Path.Combine(
                Path.GetTempPath(),
                "AgentSessionTracker.Tests",
                "trace-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
        }

        [TestCleanup]
        public void TearDown()
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, true);
            }
        }

        [TestMethod]
        public void Prepare_StartedOnly_CreatesInProgressWithNoEnd()
        {
            AgentTraceImportPlan plan = Prepare(Event("start-1", "Started", "2026-09-14T01:00:00Z"));

            AgentSessionRecord session = plan.CandidateData.Sessions.Single();
            Assert.AreEqual(AgentSessionResult.InProgress, session.Result);
            Assert.IsNull(session.EndedAt);
            Assert.AreEqual(AgentTaskStatus.InProgress, plan.CandidateData.Tasks.Single().Status);
            Assert.AreEqual(1, plan.CandidateData.ProcessedTraceEvents.Count);
        }

        [TestMethod]
        public void Prepare_StartedThenFailed_RecordsFailureDetails()
        {
            AgentTraceImportPlan plan = Prepare(
                Event("start-1", "Started", "2026-09-14T01:00:00Z"),
                Event("fail-1", "Failed", "2026-09-14T01:02:00Z", summary: "Could not finish", error: "boom"));

            AgentSessionRecord session = plan.CandidateData.Sessions.Single();
            Assert.AreEqual(AgentSessionResult.Failed, session.Result);
            Assert.AreEqual("Could not finish", session.Summary);
            Assert.AreEqual("boom", session.Error);
            Assert.AreEqual(DateTime.Parse("2026-09-14T01:02:00Z").ToUniversalTime(), session.EndedAt.Value.ToUniversalTime());
        }

        [TestMethod]
        public void Prepare_ChildrenBeforeMain_PreservesTwoParentRelationships()
        {
            AgentTraceImportPlan plan = Prepare(
                Event("child-1", "Started", "2026-09-14T01:01:00Z", runId: "run/explorer", parentRunId: "run/main", agentName: "Scout", agentRole: "Explorer"),
                Event("child-2", "Started", "2026-09-14T01:02:00Z", runId: "run/reviewer", parentRunId: "run/main", agentName: "Review", agentRole: "Reviewer"),
                Event("main-1", "Started", "2026-09-14T01:00:00Z", runId: "run/main"));

            Assert.AreEqual(3, plan.CandidateData.Sessions.Count);
            Assert.AreEqual("run/main", plan.CandidateData.Sessions.Single(item => item.TraceRunId == "run/explorer").ParentRunId);
            Assert.AreEqual("run/main", plan.CandidateData.Sessions.Single(item => item.TraceRunId == "run/reviewer").ParentRunId);
        }

        [TestMethod]
        public void Prepare_MainAndSubagents_MapConversationTreeAndCompatibilityFields()
        {
            const string conversationId = "conversation/agent-trace";
            AgentTraceImportPlan plan = Prepare(
                Event("main", "Started", "2026-09-14T01:00:00Z", runId: "run/main", conversationId: conversationId, branch: "codex/agent-trace-v1", commitHash: "main-hash"),
                Event("explorer", "Started", "2026-09-14T01:01:00Z", runId: "run/explorer", parentRunId: "run/main", conversationId: conversationId, agentName: "Explorer", agentRole: "Explorer", branch: "codex/explorer", commitHash: "explorer-hash"),
                Event("planner", "Started", "2026-09-14T01:02:00Z", runId: "run/planner", parentRunId: "run/main", conversationId: conversationId, agentName: "Planner", agentRole: "TestPlanner", branch: "codex/planner", commitHash: "planner-hash"),
                Event("reviewer", "Started", "2026-09-14T01:03:00Z", runId: "run/reviewer", parentRunId: "run/main", conversationId: conversationId, agentName: "Reviewer", agentRole: "Reviewer", branch: "codex/reviewer", commitHash: "reviewer-hash"));

            Assert.AreEqual(1, plan.CandidateData.Projects.Count);
            Assert.AreEqual(1, plan.CandidateData.Tasks.Count);
            Assert.AreEqual(4, plan.CandidateData.Sessions.Count);
            foreach (AgentSessionRecord session in plan.CandidateData.Sessions)
            {
                Assert.AreEqual(SessionSourceType.AgentTrace, session.SourceType);
                Assert.AreEqual(conversationId, session.ConversationId);
            }

            AgentSessionRecord main = plan.CandidateData.Sessions.Single(item => item.TraceRunId == "run/main");
            Assert.AreEqual(AgentRole.Main, main.AgentRole);
            Assert.IsNull(main.ParentRunId);
            Assert.AreEqual("codex/agent-trace-v1", main.Branch);
            Assert.AreEqual("main-hash", main.CommitHash);

            AgentSessionRecord planner = plan.CandidateData.Sessions.Single(item => item.TraceRunId == "run/planner");
            Assert.AreEqual(AgentRole.TestPlanner, planner.AgentRole);
            Assert.AreEqual("run/main", planner.ParentRunId);
            Assert.AreEqual("codex/planner", planner.Branch);
            Assert.AreEqual("planner-hash", planner.CommitHash);
        }

        [TestMethod]
        public void Prepare_DuplicateEvent_PreviewPreservesOrderActionsCountsAndIsReadOnly()
        {
            string duplicate = Event("event/1", "Started", "2026-09-14T01:00:00Z");

            AgentTraceImportPlan plan = Prepare(duplicate, duplicate);

            Assert.AreEqual(2, plan.Events.Count);
            Assert.AreEqual("event/1", plan.Events[0].EventId);
            Assert.AreEqual("Started", plan.Events[0].EventType);
            Assert.AreEqual("Apply", plan.Events[0].Action);
            Assert.AreEqual("Ignore (duplicate in file)", plan.Events[1].Action);
            Assert.AreEqual(1, plan.AppliedEventCount);
            Assert.AreEqual(1, plan.IgnoredEventCount);

            var mutableView = plan.Events as IList<AgentTracePreviewItem>;
            Assert.IsNotNull(mutableView);
            Assert.IsTrue(mutableView.IsReadOnly);
            Assert.IsInstanceOfType(Capture(() => mutableView.Clear()), typeof(NotSupportedException));
            Assert.AreEqual(2, plan.Events.Count);
        }

        [TestMethod]
        public void Prepare_LaterCompleted_UpdatesSameSessionWithoutMutatingCurrent()
        {
            var service = new AgentTraceImportService();
            AgentSessionData current = service.Prepare(
                Write(Event("start-1", "Started", "2026-09-14T01:00:00Z")),
                new AgentSessionData()).CandidateData;
            Guid projectId = current.Projects.Single().Id;
            Guid taskId = current.Tasks.Single().Id;
            Guid sessionId = current.Sessions.Single().Id;

            AgentTraceImportPlan completed = service.Prepare(
                Write(Event("complete-1", "Completed", "2026-09-14T01:05:00Z", summary: "done")),
                current);

            Assert.AreEqual(AgentSessionResult.InProgress, current.Sessions.Single().Result);
            Assert.IsNull(current.Sessions.Single().EndedAt);
            Assert.AreEqual(1, current.ProcessedTraceEvents.Count);
            Assert.AreEqual(projectId, completed.CandidateData.Projects.Single().Id);
            Assert.AreEqual(taskId, completed.CandidateData.Tasks.Single().Id);
            Assert.AreEqual(sessionId, completed.CandidateData.Sessions.Single().Id);
            Assert.AreEqual(AgentSessionResult.Succeeded, completed.CandidateData.Sessions.Single().Result);
        }

        [TestMethod]
        public void Prepare_ReimportIdenticalEvents_IsNoOp()
        {
            string path = Write(
                Event("start-1", "Started", "2026-09-14T01:00:00Z"),
                Event("start-1", "Started", "2026-09-14T01:00:00Z"));
            var service = new AgentTraceImportService();
            AgentTraceImportPlan first = service.Prepare(path, new AgentSessionData());

            AgentTraceImportPlan second = service.Prepare(path, first.CandidateData);

            Assert.AreEqual(1, first.CandidateData.ProcessedTraceEvents.Count);
            Assert.AreEqual(0, second.AppliedEventCount);
            Assert.AreEqual(2, second.IgnoredEventCount);
            Assert.AreEqual(1, second.CandidateData.Sessions.Count);
            Assert.AreEqual(1, second.CandidateData.ProcessedTraceEvents.Count);
        }

        [TestMethod]
        public void Prepare_ReimportWithProjectIdentityCasingChange_IsNoOp()
        {
            var service = new AgentTraceImportService();
            AgentTraceImportPlan first = service.Prepare(
                Write(Event(
                    "start-1",
                    "Started",
                    "2026-09-14T01:00:00Z",
                    projectIdentity: "Repo/Example")),
                new AgentSessionData());

            AgentTraceImportPlan second = service.Prepare(
                Write(Event(
                    "start-1",
                    "Started",
                    "2026-09-14T01:00:00Z",
                    projectIdentity: "repo/example")),
                first.CandidateData);

            Assert.AreEqual(0, second.AppliedEventCount);
            Assert.AreEqual(1, second.IgnoredEventCount);
            Assert.AreEqual(1, second.CandidateData.Projects.Count);
            Assert.AreEqual(1, second.CandidateData.Sessions.Count);
        }

        [TestMethod]
        public void Prepare_SameEventIdDifferentContent_RejectsWithoutMutation()
        {
            var service = new AgentTraceImportService();
            AgentSessionData current = service.Prepare(
                Write(Event("same-id", "Started", "2026-09-14T01:00:00Z")),
                new AgentSessionData()).CandidateData;

            Exception exception = Capture(() => service.Prepare(
                Write(Event("same-id", "Started", "2026-09-14T01:00:00Z", agentName: "Different")),
                current));

            Assert.IsInstanceOfType(exception, typeof(AgentTraceImportException));
            StringAssert.Contains(exception.Message, "EventId");
            Assert.AreEqual("Codex", current.Sessions.Single().AgentName);
            Assert.AreEqual(1, current.ProcessedTraceEvents.Count);
        }

        [TestMethod]
        public void Prepare_UnknownSchemaAndMalformedMiddleLine_RejectWholeBatch()
        {
            var service = new AgentTraceImportService();
            AgentSessionData current = new AgentSessionData();
            AssertFailure(service, Write(Event("bad-version", "Started", "2026-09-14T01:00:00Z", schemaVersion: 2)), current, "SchemaVersion");
            AssertFailure(
                service,
                Write(Event("first", "Started", "2026-09-14T01:00:00Z"), "{not-json", Event("third", "Started", "2026-09-14T01:02:00Z", runId: "run/third")),
                current,
                "line 2");
            Assert.AreEqual(0, current.Projects.Count);
            Assert.AreEqual(0, current.ProcessedTraceEvents.Count);
        }

        [TestMethod]
        public void Prepare_InvalidTimestampMissingFieldUnknownTypeRoleAndBlankId_AreRejected()
        {
            var service = new AgentTraceImportService();
            AssertFailure(service, Write(Event("bad-time", "Started", "tomorrow")), new AgentSessionData(), "TimestampUtc");
            AssertFailure(service, Write(Event("bad-type", "Paused", "2026-09-14T01:00:00Z")), new AgentSessionData(), "EventType");
            AssertFailure(service, Write(Event("bad-role", "Started", "2026-09-14T01:00:00Z", agentRole: "Wizard")), new AgentSessionData(), "AgentRole");
            AssertFailure(service, Write(Event("blank-task", "Started", "2026-09-14T01:00:00Z", taskId: "   ")), new AgentSessionData(), "TaskId");
            string missing = Event("missing", "Started", "2026-09-14T01:00:00Z")
                .Replace("\"TaskTitle\":\"Trace task\",", string.Empty);
            AssertFailure(service, Write(missing), new AgentSessionData(), "line 1");
        }

        [TestMethod]
        public void Prepare_EmptyOptionalFieldsIncludingModel_AreAccepted()
        {
            AgentTraceImportPlan plan = Prepare(Event(
                "start-1",
                "Started",
                "2026-09-14T01:00:00Z",
                model: null,
                branch: string.Empty,
                summary: string.Empty));

            Assert.AreEqual(string.Empty, plan.CandidateData.Sessions.Single().Model);
            AgentSessionDataValidator.ValidateForImport(plan.CandidateData);
        }

        [TestMethod]
        public void Prepare_IllegalTransitionsAndEndBeforeStart_AreRejected()
        {
            var service = new AgentTraceImportService();
            AgentSessionData succeeded = service.Prepare(
                Write(
                    Event("start", "Started", "2026-09-14T01:00:00Z"),
                    Event("complete", "Completed", "2026-09-14T01:01:00Z")),
                new AgentSessionData()).CandidateData;
            AssertFailure(service, Write(Event("fail", "Failed", "2026-09-14T01:02:00Z")), succeeded, "transition");
            AssertFailure(service, Write(Event("restart", "Started", "2026-09-14T01:03:00Z")), succeeded, "transition");
            AssertFailure(
                service,
                Write(
                    Event("start-2", "Started", "2026-09-14T01:05:00Z", runId: "run/second"),
                    Event("complete-2", "Completed", "2026-09-14T01:04:00Z", runId: "run/second")),
                new AgentSessionData(),
                "earlier");
        }

        [TestMethod]
        public void Prepare_CrossProjectOrMissingParentRun_RejectsRelationship()
        {
            var service = new AgentTraceImportService();
            AssertFailure(
                service,
                Write(
                    Event("parent", "Started", "2026-09-14T01:00:00Z", projectIdentity: "repo/one", projectName: "One", runId: "run/main"),
                    Event("child", "Started", "2026-09-14T01:01:00Z", projectIdentity: "repo/two", projectName: "Two", runId: "run/child", parentRunId: "run/main")),
                new AgentSessionData(),
                "Project");
            AssertFailure(
                service,
                Write(Event("orphan", "Started", "2026-09-14T01:00:00Z", parentRunId: "missing")),
                new AgentSessionData(),
                "ParentRunId");
        }

        [TestMethod]
        public void Prepare_ParentRun_MustBeMainAndBelongToSameTask()
        {
            var service = new AgentTraceImportService();
            AssertFailure(
                service,
                Write(
                    Event("reviewer", "Started", "2026-09-14T01:00:00Z", runId: "run/reviewer", agentName: "Review", agentRole: "Reviewer"),
                    Event("child", "Started", "2026-09-14T01:01:00Z", runId: "run/child", parentRunId: "run/reviewer", agentName: "Scout", agentRole: "Explorer")),
                new AgentSessionData(),
                "Main");
            AssertFailure(
                service,
                Write(
                    Event("main", "Started", "2026-09-14T01:00:00Z", runId: "run/main"),
                    Event("other-task", "Started", "2026-09-14T01:01:00Z", taskId: "task/other", taskTitle: "Other", runId: "run/child", parentRunId: "run/main", agentName: "Scout", agentRole: "Explorer")),
                new AgentSessionData(),
                "Task");
            AssertFailure(
                service,
                Write(
                    Event("main", "Started", "2026-09-14T01:00:00Z", runId: "run/main"),
                    Event("nested-main", "Started", "2026-09-14T01:01:00Z", runId: "run/main-2", parentRunId: "run/main", agentName: "Other main", agentRole: "Main")),
                new AgentSessionData(),
                "Main");
        }

        [TestMethod]
        public void Prepare_NonMainRunWithoutParent_IsRejected()
        {
            var service = new AgentTraceImportService();

            AssertFailure(
                service,
                Write(Event(
                    "orphan-explorer",
                    "Started",
                    "2026-09-14T01:00:00Z",
                    runId: "run/explorer",
                    agentName: "Explorer",
                    agentRole: "Explorer")),
                new AgentSessionData(),
                "ParentRunId");
        }

        [TestMethod]
        public void Prepare_Utf16EncodedFile_IsRejectedByUtf8Contract()
        {
            string path = Path.Combine(_directory, "utf16.jsonl");
            File.WriteAllText(
                path,
                Event("start-1", "Started", "2026-09-14T01:00:00Z"),
                Encoding.Unicode);

            AssertFailure(
                new AgentTraceImportService(),
                path,
                new AgentSessionData(),
                "UTF-8");
        }

        [TestMethod]
        public void Prepare_Utf8BomFile_IsAccepted()
        {
            string path = Path.Combine(_directory, "utf8-bom.jsonl");
            File.WriteAllText(
                path,
                Event("start-1", "Started", "2026-09-14T01:00:00Z"),
                Encoding.UTF8);

            AgentTraceImportPlan plan = new AgentTraceImportService().Prepare(
                path,
                new AgentSessionData());

            Assert.AreEqual(1, plan.AppliedEventCount);
            Assert.AreEqual(1, plan.CandidateData.Sessions.Count);
        }

        [TestMethod]
        public void Prepare_RealUtf8CrLfFile_HandlesUnicodeWhitespaceAndSpecialCharacters()
        {
            string taskTitle = "修正 JSONL \"匯入\" \\ path";
            string summary = "第一行\r\n第二行 😀\t完成";
            string path = Path.Combine(_directory, "真實 trace.jsonl");
            File.WriteAllText(
                path,
                Event("開始/一", "Started", "2026-09-14T01:00:00Z", taskTitle: taskTitle, agentName: " 主 Agent ") + "\r\n" +
                Event("完成/一", "Completed", "2026-09-14T01:05:00Z", taskTitle: taskTitle, agentName: "主 Agent", summary: summary) + "\r\n",
                new UTF8Encoding(false));

            AgentTraceImportPlan plan = new AgentTraceImportService().Prepare(path, new AgentSessionData());

            Assert.AreEqual(taskTitle, plan.CandidateData.Tasks.Single().Title);
            Assert.AreEqual("主 Agent", plan.CandidateData.Sessions.Single().AgentName);
            Assert.AreEqual(summary, plan.CandidateData.Sessions.Single().Summary);
        }

        [TestMethod]
        public void Prepare_MergeUpsert_PreservesManualGitAndOtherProjectRuns()
        {
            var service = new AgentTraceImportService();
            AgentSessionData current = service.Prepare(
                Write(Event("trace-start", "Started", "2026-09-14T01:00:00Z")),
                new AgentSessionData()).CandidateData;
            AgentProject manualProject = new AgentProject
            {
                Id = Guid.NewGuid(),
                Name = "Manual project",
                Status = ProjectStatus.Active,
                CreatedAt = DateTime.UtcNow
            };
            current.Projects.Add(manualProject);
            current.Sessions.Add(new AgentSessionRecord
            {
                Id = Guid.NewGuid(),
                ProjectId = manualProject.Id,
                AgentName = "Manual",
                Model = "model",
                StartedAt = DateTime.UtcNow,
                Result = AgentSessionResult.Succeeded,
                SourceType = SessionSourceType.Manual
            });
            current.Sessions.Add(new AgentSessionRecord
            {
                Id = Guid.NewGuid(),
                ProjectId = manualProject.Id,
                AgentName = "Unknown",
                Model = "Unknown",
                StartedAt = DateTime.UtcNow,
                Result = AgentSessionResult.Succeeded,
                SourceType = SessionSourceType.GitHistory,
                CommitHash = "abc"
            });
            Guid originalTraceId = current.Sessions.Single(item => item.SourceType == SessionSourceType.AgentTrace).Id;

            AgentTraceImportPlan plan = service.Prepare(
                Write(
                    Event("trace-complete", "Completed", "2026-09-14T01:05:00Z"),
                    Event("other-start", "Started", "2026-09-14T01:06:00Z", projectIdentity: "repo/other", projectName: "Other", runId: "run/external-1")),
                current);

            Assert.AreEqual(3, plan.CandidateData.Projects.Count);
            Assert.AreEqual(4, plan.CandidateData.Sessions.Count);
            Assert.AreEqual(1, plan.CandidateData.Sessions.Count(item => item.SourceType == SessionSourceType.Manual));
            Assert.AreEqual(1, plan.CandidateData.Sessions.Count(item => item.SourceType == SessionSourceType.GitHistory));
            Assert.AreEqual(2, plan.CandidateData.Sessions.Count(item => item.SourceType == SessionSourceType.AgentTrace));
            Assert.AreEqual(originalTraceId, plan.CandidateData.Sessions.Single(item =>
                item.SourceType == SessionSourceType.AgentTrace &&
                item.ProjectId == current.Projects.Single(project => project.RepositoryIdentity == "repo/example").Id).Id);
        }

        private AgentTraceImportPlan Prepare(params string[] lines)
        {
            return new AgentTraceImportService().Prepare(Write(lines), new AgentSessionData());
        }

        private string Write(params string[] lines)
        {
            string path = Path.Combine(_directory, Guid.NewGuid().ToString("N") + ".jsonl");
            File.WriteAllText(path, string.Join(Environment.NewLine, lines), new UTF8Encoding(false));
            return path;
        }

        private static void AssertFailure(AgentTraceImportService service, string path, AgentSessionData current, string messagePart)
        {
            Exception exception = Capture(() => service.Prepare(path, current));
            Assert.IsInstanceOfType(exception, typeof(AgentTraceImportException));
            StringAssert.Contains(exception.Message, messagePart);
        }

        private static Exception Capture(Action action)
        {
            try
            {
                action();
                Assert.Fail("Expected the operation to fail.");
            }
            catch (AssertFailedException)
            {
                throw;
            }
            catch (Exception exception)
            {
                return exception;
            }

            return null;
        }

        private static string Event(
            string eventId,
            string eventType,
            string timestampUtc,
            int schemaVersion = 1,
            string projectIdentity = "repo/example",
            string projectName = "Example",
            string taskId = "task/external-1",
            string taskTitle = "Trace task",
            string runId = "run/external-1",
            string parentRunId = null,
            string conversationId = null,
            string agentName = "Codex",
            string agentRole = "Main",
            string model = "gpt-test",
            string branch = "codex/trace",
            string commitHash = null,
            string summary = null,
            string error = null)
        {
            return "{\"SchemaVersion\":" + schemaVersion +
                ",\"EventId\":" + Json(eventId) +
                ",\"EventType\":" + Json(eventType) +
                ",\"TimestampUtc\":" + Json(timestampUtc) +
                ",\"ProjectIdentity\":" + Json(projectIdentity) +
                ",\"ProjectName\":" + Json(projectName) +
                ",\"TaskId\":" + Json(taskId) +
                ",\"TaskTitle\":" + Json(taskTitle) +
                ",\"RunId\":" + Json(runId) +
                ",\"ParentRunId\":" + Json(parentRunId) +
                ",\"ConversationId\":" + Json(conversationId) +
                ",\"AgentName\":" + Json(agentName) +
                ",\"AgentRole\":" + Json(agentRole) +
                ",\"Model\":" + Json(model) +
                ",\"Branch\":" + Json(branch) +
                ",\"CommitHash\":" + Json(commitHash) +
                ",\"Summary\":" + Json(summary) +
                ",\"Error\":" + Json(error) + "}";
        }

        private static string Json(string value)
        {
            if (value == null)
            {
                return "null";
            }

            return "\"" + value
                .Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\r", "\\r")
                .Replace("\n", "\\n")
                .Replace("\t", "\\t") + "\"";
        }
    }
}
