using System;
using System.IO;
using System.Linq;
using AgentSessionTracker.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AgentSessionTracker.Tests
{
    [TestClass]
    public sealed class AgentTraceImportServiceTests
    {
        [TestMethod]
        public void Prepare_StartedThenCompleted_UpsertsOneProjectTaskAndSession()
        {
            string path = Path.Combine(Path.GetTempPath(), "agent-trace-" + Guid.NewGuid().ToString("N") + ".jsonl");
            try
            {
                File.WriteAllText(
                    path,
                    Event("start-1", "Started", "2026-09-14T01:00:00Z", null, null, null) + Environment.NewLine +
                    Event("complete-1", "Completed", "2026-09-14T01:05:00Z", "abc123", "Finished", null));

                AgentTraceImportPlan plan = new AgentTraceImportService().Prepare(path, new AgentSessionData());

                Assert.AreEqual(1, plan.CandidateData.Projects.Count);
                Assert.AreEqual(1, plan.CandidateData.Tasks.Count);
                Assert.AreEqual(1, plan.CandidateData.Sessions.Count);
                AgentTask task = plan.CandidateData.Tasks.Single();
                AgentSessionRecord session = plan.CandidateData.Sessions.Single();
                Assert.AreEqual("task/external-1", task.TraceTaskId);
                Assert.AreEqual("run/external-1", session.TraceRunId);
                Assert.AreEqual(AgentSessionResult.Succeeded, session.Result);
                Assert.AreEqual(DateTime.Parse("2026-09-14T01:00:00Z").ToUniversalTime(), session.StartedAt.ToUniversalTime());
                Assert.AreEqual(DateTime.Parse("2026-09-14T01:05:00Z").ToUniversalTime(), session.EndedAt.Value.ToUniversalTime());
                Assert.AreEqual("abc123", session.CommitHash);
                Assert.AreEqual("Finished", session.Summary);
                Assert.AreEqual(SessionSourceType.AgentTrace, session.SourceType);
            }
            finally
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }

        private static string Event(
            string eventId,
            string eventType,
            string timestampUtc,
            string commitHash,
            string summary,
            string error)
        {
            return "{\"SchemaVersion\":1,\"EventId\":\"" + eventId +
                "\",\"EventType\":\"" + eventType +
                "\",\"TimestampUtc\":\"" + timestampUtc +
                "\",\"ProjectIdentity\":\"repo/example\",\"ProjectName\":\"Example\",\"TaskId\":\"task/external-1\",\"TaskTitle\":\"Trace task\",\"RunId\":\"run/external-1\",\"ParentRunId\":null,\"ConversationId\":null,\"AgentName\":\"Codex\",\"AgentRole\":\"Main\",\"Model\":\"gpt-test\",\"Branch\":\"codex/trace\",\"CommitHash\":" + Json(commitHash) +
                ",\"Summary\":" + Json(summary) + ",\"Error\":" + Json(error) + "}";
        }

        private static string Json(string value)
        {
            return value == null ? "null" : "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }
    }
}
