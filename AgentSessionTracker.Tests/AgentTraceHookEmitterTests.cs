using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using AgentSessionTracker.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AgentSessionTracker.Tests
{
    [TestClass]
    public sealed class AgentTraceHookEmitterTests
    {
        private string _outputRoot;

        private static string RepositoryRoot
        {
            get
            {
                return Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", ".."));
            }
        }

        private static string HookPath
        {
            get { return Path.Combine(RepositoryRoot, ".codex", "hooks", "Write-AgentTrace.ps1"); }
        }

        [TestInitialize]
        public void SetUp()
        {
            _outputRoot = Path.Combine(
                Path.GetTempPath(),
                "AgentSessionTracker.Tests",
                "hook-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_outputRoot);
        }

        [TestCleanup]
        public void TearDown()
        {
            if (Directory.Exists(_outputRoot))
            {
                Directory.Delete(_outputRoot, true);
            }
            else if (File.Exists(_outputRoot))
            {
                File.Delete(_outputRoot);
            }
        }

        [TestMethod]
        public void RepositoryHook_RegistersOnlySupportedTraceEvents()
        {
            string configurationText = File.ReadAllText(Path.Combine(RepositoryRoot, ".codex", "hooks.json"));
            HookConfiguration configuration = ParseJson<HookConfiguration>(configurationText);

            Assert.IsNotNull(configuration.Hooks);
            var groups = new[]
            {
                configuration.Hooks.UserPromptSubmit,
                configuration.Hooks.Stop,
                configuration.Hooks.Interrupt,
                configuration.Hooks.SubagentStart,
                configuration.Hooks.SubagentStop
            };
            Assert.IsTrue(groups.All(item => item != null && item.Count == 1));
            Assert.IsNull(configuration.Hooks.SessionEnd);
            List<HookHandler> handlers = groups.SelectMany(item => item).SelectMany(item => item.Hooks).ToList();
            Assert.AreEqual(5, handlers.Count);
            Assert.IsTrue(handlers.All(item => item.Type == "command"));
            Assert.IsTrue(handlers.All(item => !item.Async));
            Assert.IsTrue(handlers.All(item => item.CommandWindows.Contains("Write-AgentTrace.ps1")));

            HookResult result = RunConfiguredHook(
                handlers[0],
                Event("UserPromptSubmit", "session-config", "turn-config", "\"prompt\":\"Task: Config wrapper\""));
            AssertSuccess(result);
            Assert.AreEqual(1, Directory.GetFiles(_outputRoot, "*.jsonl", SearchOption.AllDirectories).Length);

            string script = File.ReadAllText(HookPath);
            Assert.IsFalse(script.Contains("Invoke-Expression"));
            Assert.IsFalse(script.Contains("transcript_path"));
            StringAssert.Contains(script, "& git @Arguments");
        }

        [TestMethod]
        public void RepositoryHook_UsesLifecycleTimeoutsAndSameApprovedEmitter()
        {
            const string approvedCommand =
                "powershell.exe -NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File .codex/hooks/Write-AgentTrace.ps1";
            const string approvedWindowsCommand =
                "powershell.exe -NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File \".codex\\hooks\\Write-AgentTrace.ps1\"";
            string configurationText = File.ReadAllText(Path.Combine(RepositoryRoot, ".codex", "hooks.json"));
            HookConfiguration configuration = ParseJson<HookConfiguration>(configurationText);
            var handlers = new Dictionary<string, HookHandler>
            {
                { "UserPromptSubmit", configuration.Hooks.UserPromptSubmit.Single().Hooks.Single() },
                { "Stop", configuration.Hooks.Stop.Single().Hooks.Single() },
                { "SubagentStart", configuration.Hooks.SubagentStart.Single().Hooks.Single() },
                { "SubagentStop", configuration.Hooks.SubagentStop.Single().Hooks.Single() },
                { "Interrupt", configuration.Hooks.Interrupt.Single().Hooks.Single() }
            };
            var expectedTimeouts = new Dictionary<string, int>
            {
                { "UserPromptSubmit", 30 },
                { "Stop", 30 },
                { "SubagentStart", 30 },
                { "SubagentStop", 30 },
                { "Interrupt", 3 }
            };

            foreach (KeyValuePair<string, HookHandler> item in handlers)
            {
                Assert.AreEqual(expectedTimeouts[item.Key], item.Value.Timeout, item.Key + " timeout");
                Assert.AreEqual("command", item.Value.Type, item.Key + " hook type");
                Assert.AreEqual(approvedCommand, item.Value.Command, item.Key + " command");
                Assert.AreEqual(approvedWindowsCommand, item.Value.CommandWindows, item.Key + " Windows command");
                Assert.IsFalse(item.Value.CommandWindows.Contains("-Command"), item.Key + " inline launcher");
                Assert.IsFalse(item.Value.CommandWindows.Contains("Get-Location"), item.Key + " directory search");
                Assert.IsFalse(item.Value.CommandWindows.Contains("Join-Path"), item.Key + " directory search");
                Assert.IsFalse(item.Value.CommandWindows.Contains("while("), item.Key + " directory search loop");
                Assert.IsFalse(item.Value.CommandWindows.Contains("$LASTEXITCODE"), item.Key + " native exit wrapper");
                Assert.IsFalse(item.Value.CommandWindows.Contains("$scriptSucceeded"), item.Key + " inline success wrapper");
            }
        }

        [TestMethod]
        public void WindowsLauncher_InvokesUserPromptAndStopFromRepositoryRoot()
        {
            string configurationText = File.ReadAllText(Path.Combine(RepositoryRoot, ".codex", "hooks.json"));
            HookConfiguration configuration = ParseJson<HookConfiguration>(configurationText);
            HookResult started = RunWindowsCommand(
                configuration.Hooks.UserPromptSubmit.Single().Hooks.Single().CommandWindows,
                RepositoryRoot,
                Event("UserPromptSubmit", "session-direct", "turn-direct", "\"prompt\":\"Task: Direct File hook\""));
            AssertSuccess(started);
            Assert.AreEqual(string.Empty, started.StandardError);

            HookResult stopped = RunWindowsCommand(
                configuration.Hooks.Stop.Single().Hooks.Single().CommandWindows,
                RepositoryRoot,
                Event("Stop", "session-direct", "turn-direct", "\"stop_hook_active\":false,\"last_assistant_message\":\"Direct File complete.\""));
            AssertSuccess(stopped);
            Assert.AreEqual(string.Empty, stopped.StandardError);

            string traceDirectory = Path.Combine(_outputRoot, "OpenAI", "AgentSessionTracker", "traces");
            string tracePath = Directory.GetFiles(traceDirectory, "*.jsonl", SearchOption.TopDirectoryOnly).Single();
            List<TraceEvent> events = File.ReadAllLines(tracePath, Encoding.UTF8).Select(Parse).ToList();
            Assert.AreEqual(2, events.Count);
            Assert.AreEqual("Started", events[0].EventType);
            Assert.AreEqual("Completed", events[1].EventType);
            Assert.AreEqual("session-direct/turn-direct/main", events[0].RunId);
            Assert.AreEqual(events[0].RunId, events[1].RunId);
        }

        [TestMethod]
        public void MainStartedAndCompleted_AreStablePrivateAndImporterCompatible()
        {
            const string secret = "DO-NOT-PERSIST-THIS-PROMPT";
            HookResult startedResult = RunHook(Event(
                "UserPromptSubmit",
                "session-001",
                "turn-007",
                "\"prompt\":\"  \\nTask: 新增 Codex Trace ✅\\n" + secret + "\""));
            AssertSuccess(startedResult);
            HookResult retryResult = RunHook(Event(
                "UserPromptSubmit",
                "session-001",
                "turn-007",
                "\"prompt\":\"Task: changed retry title\\n" + secret + "\"," +
                "\"tool_input\":\"tool-private-marker\",\"reasoning\":\"reasoning-private-marker\",\"usage\":\"usage-private-marker\""));
            AssertSuccess(retryResult);
            byte[] startedBytes = File.ReadAllBytes(TracePath());
            HookResult stoppedResult = RunHook(Event(
                "Stop",
                "session-001",
                "turn-007",
                "\"stop_hook_active\":false,\"last_assistant_message\":\"Implemented the trace emitter.\""));
            AssertSuccess(stoppedResult);

            List<TraceEvent> events = ReadEvents();
            Assert.AreEqual(2, events.Count, "A retried lifecycle event must not append a duplicate line.");
            TraceEvent started = events.Single(item => item.EventType == "Started");
            TraceEvent completed = events.Single(item => item.EventType == "Completed");
            Assert.AreEqual("session-001", started.ConversationId);
            Assert.AreEqual("session-001", started.TaskId);
            Assert.AreEqual("session-001/turn-007/main", started.RunId);
            Assert.AreEqual("main", started.AgentName);
            Assert.AreEqual("Main", started.AgentRole);
            Assert.AreEqual(1, started.SchemaVersion);
            Assert.AreEqual("gpt-test", started.Model);
            Assert.AreEqual(Path.GetFullPath(RepositoryRoot).TrimEnd(Path.DirectorySeparatorChar), started.ProjectIdentity);
            Assert.AreEqual("AgentSessionTracker", started.ProjectName);
            Assert.AreEqual(GitOutput("branch", "--show-current"), started.Branch);
            Assert.AreEqual(GitOutput("rev-parse", "HEAD"), started.CommitHash);
            DateTimeOffset timestamp;
            Assert.IsTrue(DateTimeOffset.TryParse(started.TimestampUtc, out timestamp));
            Assert.AreEqual(TimeSpan.Zero, timestamp.Offset);
            Assert.AreEqual("新增 Codex Trace ✅", started.TaskTitle);
            Assert.AreEqual(started.RunId, completed.RunId);
            Assert.AreEqual(started.TaskTitle, completed.TaskTitle);
            Assert.AreNotEqual(started.EventId, completed.EventId);
            Assert.AreEqual("Implemented the trace emitter.", completed.Summary);
            Assert.IsNull(completed.Error);
            string contents = File.ReadAllText(TracePath(), Encoding.UTF8);
            Assert.IsFalse(contents.Contains(secret));
            Assert.IsFalse(contents.Contains("transcript-private-marker"));
            Assert.IsFalse(contents.Contains("tool-private-marker"));
            Assert.IsFalse(contents.Contains("reasoning-private-marker"));
            Assert.IsFalse(contents.Contains("usage-private-marker"));
            byte[] completedBytes = File.ReadAllBytes(TracePath());
            CollectionAssert.AreEqual(startedBytes, completedBytes.Take(startedBytes.Length).ToArray());
            Assert.IsFalse(completedBytes.Length >= 3 && completedBytes[0] == 0xef && completedBytes[1] == 0xbb && completedBytes[2] == 0xbf);
            StringAssert.Matches(Path.GetFileName(TracePath()), new System.Text.RegularExpressions.Regex("^agent-trace-[0-9a-f]{24}\\.jsonl$"));

            AgentTraceImportPlan plan = new AgentTraceImportService().Prepare(TracePath(), new AgentSessionData());
            Assert.AreEqual(2, plan.AppliedEventCount);
            Assert.AreEqual(AgentSessionResult.Succeeded, plan.CandidateData.Sessions.Single().Result);
        }

        [TestMethod]
        public void Interrupt_WritesMainFailedWithOnlyUserInterruptionError()
        {
            AssertSuccess(RunHook(Event("UserPromptSubmit", "session-i", "turn-i", "\"prompt\":\"Task: Interrupt test\"")));
            AssertSuccess(RunHook(Event("Interrupt", "session-i", "turn-i", "\"permission_mode\":\"default\"")));

            TraceEvent failed = ReadEvents().Single(item => item.EventType == "Failed");
            Assert.AreEqual("session-i/turn-i/main", failed.RunId);
            Assert.AreEqual("Interrupted by user.", failed.Error);
            Assert.IsNull(failed.Summary);
        }

        [TestMethod]
        public void Subagents_MapRolesParentAndCompletion()
        {
            AssertSuccess(RunHook(Event("UserPromptSubmit", "session-s", "turn-s", "\"prompt\":\"Task: Role mapping\"")));
            var expected = new Dictionary<string, string>
            {
                { "project_explorer", "Explorer" },
                { "test_planner", "TestPlanner" },
                { "reviewer", "Reviewer" },
                { "worker", "Other" }
            };

            int index = 0;
            foreach (KeyValuePair<string, string> pair in expected)
            {
                string agentId = "agent-" + index++;
                AssertSuccess(RunHook(Event(
                    "SubagentStart",
                    "session-s",
                    "turn-s",
                    "\"agent_id\":" + Json(agentId) + ",\"agent_type\":" + Json(pair.Key) + ",\"permission_mode\":\"default\"")));
            }

            AssertSuccess(RunHook(Event(
                "SubagentStop",
                "session-s",
                "turn-s",
                "\"agent_id\":\"agent-0\",\"agent_type\":\"project_explorer\",\"agent_transcript_path\":\"transcript-private-marker\",\"stop_hook_active\":false,\"last_assistant_message\":\"Exploration complete.\"")));

            List<TraceEvent> events = ReadEvents();
            foreach (KeyValuePair<string, string> pair in expected)
            {
                TraceEvent started = events.Single(item => item.AgentName == pair.Key && item.EventType == "Started");
                Assert.AreEqual(pair.Value, started.AgentRole);
                Assert.AreEqual("session-s/turn-s/main", started.ParentRunId);
            }

            TraceEvent completed = events.Single(item => item.AgentName == "project_explorer" && item.EventType == "Completed");
            Assert.AreEqual("session-s/turn-s/agent-0", completed.RunId);
            Assert.AreEqual("session-s/turn-s/main", completed.ParentRunId);
            Assert.AreEqual("Exploration complete.", completed.Summary);
            Assert.IsFalse(File.ReadAllText(TracePath()).Contains("transcript-private-marker"));

            AgentTraceImportPlan plan = new AgentTraceImportService().Prepare(TracePath(), new AgentSessionData());
            Assert.AreEqual(5, plan.CandidateData.Sessions.Count);
            Assert.AreEqual(
                AgentSessionResult.Succeeded,
                plan.CandidateData.Sessions.Single(item => item.TraceRunId == "session-s/turn-s/agent-0").Result);
        }

        [TestMethod]
        public void DifferentHookTurns_ImportOneMainAndOneChildWithStableParent()
        {
            AssertSuccess(RunHook(Event(
                "UserPromptSubmit", "session-synthetic", "turn-main",
                "\"prompt\":\"Task: Synthetic lifecycle\"")));
            AssertSuccess(RunHook(Event(
                "SubagentStart", "session-synthetic", "turn-child-start",
                "\"agent_id\":\"agent-synthetic\",\"agent_type\":\"project_explorer\"")));
            AssertSuccess(RunHook(Event(
                "SubagentStop", "session-synthetic", "turn-child-stop",
                "\"agent_id\":\"agent-synthetic\",\"agent_type\":\"project_explorer\",\"last_assistant_message\":\"Synthetic work complete.\"")));
            AssertSuccess(RunHook(Event(
                "Stop", "session-synthetic", "turn-main-stop",
                "\"last_assistant_message\":\"Synthetic main complete.\"")));

            AgentTraceImportPlan plan = new AgentTraceImportService().Prepare(
                TracePath(), new AgentSessionData());
            Assert.AreEqual(4, plan.AppliedEventCount);
            Assert.AreEqual(0, plan.IgnoredEventCount);
            Assert.AreEqual(2, plan.CandidateData.Sessions.Count);
            AgentSessionRecord main = plan.CandidateData.Sessions.Single(item => item.AgentRole == AgentRole.Main);
            AgentSessionRecord child = plan.CandidateData.Sessions.Single(item => item.AgentRole == AgentRole.Explorer);
            Assert.AreEqual(main.ProjectId, child.ProjectId);
            Assert.AreEqual(main.TaskId, child.TaskId);
            Assert.AreEqual(main.TraceRunId, child.ParentRunId);
            Assert.AreEqual("session-synthetic/turn-child-start/agent-synthetic", child.TraceRunId);
            Assert.AreEqual(AgentSessionResult.Succeeded, child.Result);
            AgentSessionDataValidator.ValidateForImport(plan.CandidateData);
        }

        [TestMethod]
        public void SubagentWithoutRecordedLifecycle_DoesNotAppendOrphanOrRepeatedTerminal()
        {
            HookResult noMain = RunHook(Event(
                "SubagentStart", "session-guard", "turn-child",
                "\"agent_id\":\"agent-guard\",\"agent_type\":\"reviewer\""));
            StringAssert.Contains(noMain.StandardOutput, "systemMessage");
            Assert.AreEqual(0, Directory.GetFiles(_outputRoot, "*.jsonl", SearchOption.TopDirectoryOnly).Length);

            AssertSuccess(RunHook(Event(
                "UserPromptSubmit", "session-guard", "turn-main",
                "\"prompt\":\"Task: Synthetic guard\"")));
            HookResult noChildStart = RunHook(Event(
                "SubagentStop", "session-guard", "turn-stop-orphan",
                "\"agent_id\":\"agent-guard\",\"agent_type\":\"reviewer\""));
            StringAssert.Contains(noChildStart.StandardOutput, "systemMessage");
            Assert.AreEqual(1, ReadEvents().Count);

            AssertSuccess(RunHook(Event(
                "SubagentStart", "session-guard", "turn-child",
                "\"agent_id\":\"agent-guard\",\"agent_type\":\"reviewer\"")));
            string completedHook = Event(
                "SubagentStop", "session-guard", "turn-stop",
                "\"agent_id\":\"agent-guard\",\"agent_type\":\"reviewer\"");
            AssertSuccess(RunHook(completedHook));
            AssertSuccess(RunHook(completedHook));
            HookResult repeatedNewTurn = RunHook(Event(
                "SubagentStop", "session-guard", "turn-stop-again",
                "\"agent_id\":\"agent-guard\",\"agent_type\":\"reviewer\""));
            StringAssert.Contains(repeatedNewTurn.StandardOutput, "systemMessage");
            Assert.AreEqual(3, ReadEvents().Count);

            AgentTraceImportPlan plan = new AgentTraceImportService().Prepare(
                TracePath(), new AgentSessionData());
            Assert.AreEqual(3, plan.AppliedEventCount);
            Assert.AreEqual(2, plan.CandidateData.Sessions.Count);
        }

        [TestMethod]
        public void PendingChildReceipts_ReplayWithoutChangingParentOrRepeatingTerminal()
        {
            AssertSuccess(RunHook(Event(
                "UserPromptSubmit", "session-recovery", "turn-main-1",
                "\"prompt\":\"Task: Synthetic recovery\"")));
            string childStart = Event(
                "SubagentStart", "session-recovery", "turn-child-start",
                "\"agent_id\":\"agent-recovery\",\"agent_type\":\"reviewer\"");
            string childStop = Event(
                "SubagentStop", "session-recovery", "turn-child-stop",
                "\"agent_id\":\"agent-recovery\",\"agent_type\":\"reviewer\"");
            AssertSuccess(RunHook(childStart));
            AssertSuccess(RunHook(childStop));
            Assert.AreEqual(3, ReadEvents().Count);

            string stopReceipt = Directory.GetFiles(_outputRoot, "*.done", SearchOption.AllDirectories)
                .Single(path =>
                {
                    TraceEvent traceEvent = Parse(File.ReadAllText(path, Encoding.UTF8));
                    return traceEvent.AgentRole == "Reviewer" && traceEvent.EventType == "Completed";
                });
            File.Move(stopReceipt, Path.ChangeExtension(stopReceipt, ".pending"));
            AssertSuccess(RunHook(childStop));
            Assert.AreEqual(3, ReadEvents().Count);

            string startReceipt = Directory.GetFiles(_outputRoot, "*.done", SearchOption.AllDirectories)
                .Single(path =>
                {
                    TraceEvent traceEvent = Parse(File.ReadAllText(path, Encoding.UTF8));
                    return traceEvent.AgentRole == "Reviewer" && traceEvent.EventType == "Started";
                });
            File.Move(startReceipt, Path.ChangeExtension(startReceipt, ".pending"));
            AssertSuccess(RunHook(Event(
                "UserPromptSubmit", "session-recovery", "turn-main-2",
                "\"prompt\":\"Task: Synthetic next turn\"")));
            AssertSuccess(RunHook(childStart));
            Assert.AreEqual(4, ReadEvents().Count);

            HookResult repeatedStop = RunHook(Event(
                "SubagentStop", "session-recovery", "turn-child-stop-again",
                "\"agent_id\":\"agent-recovery\",\"agent_type\":\"reviewer\""));
            StringAssert.Contains(repeatedStop.StandardOutput, "systemMessage");
            Assert.AreEqual(4, ReadEvents().Count);

            AgentTraceImportPlan plan = new AgentTraceImportService().Prepare(
                TracePath(), new AgentSessionData());
            AgentSessionRecord child = plan.CandidateData.Sessions.Single(item => item.AgentRole == AgentRole.Reviewer);
            Assert.AreEqual("session-recovery/turn-main-1/main", child.ParentRunId);
            Assert.AreEqual(4, plan.AppliedEventCount);
        }

        [TestMethod]
        public void PendingTerminalBeforeAppend_CannotReplayAfterLaterTerminal()
        {
            AssertSuccess(RunHook(Event(
                "UserPromptSubmit", "session-preappend", "turn-main",
                "\"prompt\":\"Task: Synthetic pending append\"")));
            AssertSuccess(RunHook(Event(
                "SubagentStart", "session-preappend", "turn-child",
                "\"agent_id\":\"agent-preappend\",\"agent_type\":\"reviewer\"")));
            string firstStop = Event(
                "SubagentStop", "session-preappend", "turn-stop-first",
                "\"agent_id\":\"agent-preappend\",\"agent_type\":\"reviewer\"");
            AssertSuccess(RunHook(firstStop));

            string stopReceipt = Directory.GetFiles(_outputRoot, "*.done", SearchOption.AllDirectories)
                .Single(path =>
                {
                    TraceEvent traceEvent = Parse(File.ReadAllText(path, Encoding.UTF8));
                    return traceEvent.AgentRole == "Reviewer" && traceEvent.EventType == "Completed";
                });
            File.Move(stopReceipt, Path.ChangeExtension(stopReceipt, ".pending"));
            string[] lines = File.ReadAllLines(TracePath(), Encoding.UTF8);
            File.WriteAllLines(TracePath(), lines.Take(2), new UTF8Encoding(false));
            TraceEvent childStarted = Parse(lines[1]);
            string agentStatePath = Directory.GetFiles(_outputRoot, "agent-*.json", SearchOption.AllDirectories).Single();
            long startedTicks = DateTimeOffset.Parse(childStarted.TimestampUtc).UtcDateTime.Ticks;
            File.WriteAllText(agentStatePath,
                "{\"SessionId\":\"session-preappend\",\"AgentId\":\"agent-preappend\",\"AgentType\":\"reviewer\"," +
                "\"RunId\":" + Json(childStarted.RunId) + ",\"ParentRunId\":" + Json(childStarted.ParentRunId) +
                ",\"State\":\"Started\",\"TimestampTicks\":" + startedTicks.ToString(CultureInfo.InvariantCulture) + "}",
                new UTF8Encoding(false));

            AssertSuccess(RunHook(Event(
                "SubagentStop", "session-preappend", "turn-stop-later",
                "\"agent_id\":\"agent-preappend\",\"agent_type\":\"reviewer\"")));
            HookResult staleReplay = RunHook(firstStop);
            AgentTraceImportPlan plan = new AgentTraceImportService().Prepare(
                TracePath(), new AgentSessionData());

            StringAssert.Contains(staleReplay.StandardOutput, "systemMessage");
            Assert.AreEqual(3, plan.AppliedEventCount);
            Assert.AreEqual(AgentSessionResult.Succeeded,
                plan.CandidateData.Sessions.Single(item => item.AgentRole == AgentRole.Reviewer).Result);
        }

        [TestMethod]
        public void TitlesAndSummaries_UseFallbackAndEnforceLimits()
        {
            AssertSuccess(RunHook(Event("UserPromptSubmit", "1234567890abcdef", "turn-f", "\"prompt\":\"First line is not a title\\nTask: ignored\"")));
            AssertSuccess(RunHook(Event("UserPromptSubmit", "session-long", "turn-long", "\"prompt\":" + Json("Task: " + new string('界', 170)))));
            AssertSuccess(RunHook(Event(
                "Stop",
                "session-long",
                "turn-long",
                "\"stop_hook_active\":false,\"last_assistant_message\":" + Json(new string('摘', 510)))));
            string emoji = char.ConvertFromUtf32(0x1f600);
            string unicodeTitle = new string('a', 159) + emoji + "tail";
            string unicodeSummary = new string('b', 499) + emoji + "tail";
            AssertSuccess(RunHook(Event("UserPromptSubmit", "session-unicode", "turn-unicode", "\"prompt\":" + Json("Task: " + unicodeTitle))));
            AssertSuccess(RunHook(Event(
                "Stop",
                "session-unicode",
                "turn-unicode",
                "\"stop_hook_active\":false,\"last_assistant_message\":" + Json(unicodeSummary))));

            List<TraceEvent> events = ReadEvents();
            Assert.AreEqual("Codex conversation 12345678", events.Single(item => item.RunId.Contains("turn-f")).TaskTitle);
            Assert.AreEqual(160, events.Single(item => item.EventType == "Started" && item.RunId.Contains("turn-long")).TaskTitle.Length);
            Assert.AreEqual(500, events.Single(item => item.EventType == "Completed" && item.RunId.Contains("turn-long")).Summary.Length);
            TraceEvent unicodeStarted = events.Single(item => item.EventType == "Started" && item.RunId.Contains("turn-unicode"));
            TraceEvent unicodeCompleted = events.Single(item => item.EventType == "Completed" && item.RunId.Contains("turn-unicode"));
            Assert.AreEqual(new string('a', 159) + emoji, unicodeStarted.TaskTitle);
            Assert.AreEqual(160, StringInfo.ParseCombiningCharacters(unicodeStarted.TaskTitle).Length);
            Assert.AreEqual(new string('b', 499) + emoji, unicodeCompleted.Summary);
            Assert.AreEqual(500, StringInfo.ParseCombiningCharacters(unicodeCompleted.Summary).Length);
        }

        [TestMethod]
        public void EstablishedReceiptIndex_DoesNotRescanHistoricalTrace()
        {
            AssertSuccess(RunHook(Event("UserPromptSubmit", "session-index-1", "turn-index-1", "\"prompt\":\"Task: Indexed first\"")));
            string tracePath = TracePath();

            using (new FileStream(tracePath, FileMode.Open, FileAccess.Read, FileShare.Write))
            {
                AssertSuccess(RunHook(Event("UserPromptSubmit", "session-index-2", "turn-index-2", "\"prompt\":\"Task: Indexed second\"")));
            }

            Assert.AreEqual(2, ReadEvents().Count);
            Assert.AreEqual(2, Directory.GetFiles(_outputRoot, "*.done", SearchOption.AllDirectories).Length);
        }

        [TestMethod]
        public void GitUnavailable_StillWritesRequiredSafeEvent()
        {
            HookResult result = RunHook(
                Event("UserPromptSubmit", "session-g", "turn-g", "\"prompt\":\"Task: No git\""),
                clearPath: true);

            AssertSuccess(result);
            TraceEvent traceEvent = ReadEvents().Single();
            Assert.AreEqual(Path.GetFullPath(RepositoryRoot).TrimEnd(Path.DirectorySeparatorChar), traceEvent.ProjectIdentity);
            Assert.AreEqual("AgentSessionTracker", traceEvent.ProjectName);
            Assert.IsTrue(string.IsNullOrEmpty(traceEvent.Branch));
            Assert.IsTrue(string.IsNullOrEmpty(traceEvent.CommitHash));
        }

        [TestMethod]
        public void ConcurrentProcesses_AppendOnlyCompleteJsonLines()
        {
            const int processCount = 16;
            var processes = new List<Process>();
            try
            {
                for (int index = 0; index < processCount; index++)
                {
                    Process process = StartHookProcess(false);
                    WriteStandardInput(process, Event(
                        "UserPromptSubmit",
                        "session-c-" + index,
                        "turn-c-" + index,
                        "\"prompt\":\"Task: Concurrent event\""));
                    processes.Add(process);
                }

                foreach (Process process in processes)
                {
                    Assert.IsTrue(process.WaitForExit(10000), "Hook process timed out.");
                    Assert.AreEqual(0, process.ExitCode, process.StandardError.ReadToEnd());
                    Assert.AreEqual("{}", process.StandardOutput.ReadToEnd().Trim());
                }
            }
            finally
            {
                foreach (Process process in processes)
                {
                    process.Dispose();
                }
            }

            string[] lines = File.ReadAllLines(TracePath(), Encoding.UTF8);
            Assert.AreEqual(processCount, lines.Length);
            Assert.AreEqual(processCount, lines.Select(Parse).Select(item => item.EventId).Distinct().Count());
        }

        [TestMethod]
        public void InvalidJsonAndWriteFailure_FailOpenWithLegalWarning()
        {
            foreach (string invalidInput in new[]
            {
                "{not-json",
                "[]",
                "null",
                "{\"hook_event_name\":\"Stop\"}",
                Event("SessionEnd", "session-bad", "turn-bad", "\"reason\":\"other\"")
            })
            {
                HookResult invalid = RunHook(invalidInput);
                Assert.AreEqual(0, invalid.ExitCode);
                StringAssert.Contains(invalid.StandardOutput, "systemMessage");
                Assert.IsFalse(invalid.StandardOutput.Contains("decision"));
            }

            Directory.Delete(_outputRoot, true);
            File.WriteAllText(_outputRoot, "not a directory");
            HookResult unwritable = RunHook(Event("UserPromptSubmit", "session-e", "turn-e", "\"prompt\":\"Task: Fail open\""));
            Assert.AreEqual(0, unwritable.ExitCode);
            StringAssert.Contains(unwritable.StandardOutput, "systemMessage");
            Assert.IsFalse(unwritable.StandardOutput.Contains("decision"));
        }

        private HookResult RunHook(string input, bool clearPath = false)
        {
            using (Process process = StartHookProcess(clearPath))
            {
                WriteStandardInput(process, input);
                string standardOutput = process.StandardOutput.ReadToEnd();
                string standardError = process.StandardError.ReadToEnd();
                Assert.IsTrue(process.WaitForExit(10000), "Hook process timed out.");
                return new HookResult(process.ExitCode, standardOutput, standardError);
            }
        }

        private Process StartHookProcess(bool clearPath)
        {
            string powershell = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                "System32",
                "WindowsPowerShell",
                "v1.0",
                "powershell.exe");
            var startInfo = new ProcessStartInfo
            {
                FileName = powershell,
                Arguments = "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File " + Quote(HookPath) + " -OutputRoot " + Quote(_outputRoot),
                WorkingDirectory = RepositoryRoot,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            if (clearPath)
            {
                startInfo.EnvironmentVariables["PATH"] = string.Empty;
            }

            return Process.Start(startInfo);
        }

        private HookResult RunConfiguredHook(HookHandler handler, string input)
        {
            return RunWindowsCommand(
                handler.CommandWindows,
                RepositoryRoot,
                input);
        }

        private HookResult RunWindowsCommand(string commandWindows, string workingDirectory, string input)
        {
            int separator = commandWindows.IndexOf(' ');
            Assert.IsTrue(separator > 0);
            var startInfo = new ProcessStartInfo
            {
                FileName = commandWindows.Substring(0, separator),
                Arguments = commandWindows.Substring(separator + 1),
                WorkingDirectory = workingDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            startInfo.EnvironmentVariables["LOCALAPPDATA"] = _outputRoot;
            using (Process process = Process.Start(startInfo))
            {
                WriteStandardInput(process, input);
                string standardOutput = process.StandardOutput.ReadToEnd();
                string standardError = process.StandardError.ReadToEnd();
                Assert.IsTrue(process.WaitForExit(10000));
                return new HookResult(process.ExitCode, standardOutput, standardError);
            }
        }

        private static void WriteStandardInput(Process process, string input)
        {
            byte[] bytes = new UTF8Encoding(false).GetBytes(input);
            process.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
            process.StandardInput.BaseStream.Close();
        }

        private List<TraceEvent> ReadEvents()
        {
            return File.ReadAllLines(TracePath(), Encoding.UTF8).Select(Parse).ToList();
        }

        private string TracePath()
        {
            return Directory.GetFiles(_outputRoot, "*.jsonl", SearchOption.TopDirectoryOnly).Single();
        }

        private static TraceEvent Parse(string json)
        {
            return ParseJson<TraceEvent>(json);
        }

        private static T ParseJson<T>(string json)
        {
            var serializer = new DataContractJsonSerializer(typeof(T));
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            {
                return (T)serializer.ReadObject(stream);
            }
        }

        private static void AssertSuccess(HookResult result)
        {
            Assert.AreEqual(0, result.ExitCode, result.StandardError);
            Assert.AreEqual("{}", result.StandardOutput.Trim());
        }

        private static string Event(string eventName, string sessionId, string turnId, string eventFields)
        {
            return "{\"session_id\":" + Json(sessionId) +
                ",\"transcript_path\":\"transcript-private-marker\"" +
                ",\"cwd\":" + Json(RepositoryRoot) +
                ",\"hook_event_name\":" + Json(eventName) +
                ",\"model\":\"gpt-test\"" +
                ",\"permission_mode\":\"default\"" +
                ",\"turn_id\":" + Json(turnId) +
                "," + eventFields + "}";
        }

        private static string Json(string value)
        {
            return "\"" + value
                .Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\r", "\\r")
                .Replace("\n", "\\n")
                .Replace("\t", "\\t") + "\"";
        }

        private static string Quote(string value)
        {
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }

        private static string GitOutput(params string[] arguments)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "git.exe",
                Arguments = string.Join(" ", arguments.Select(Quote)),
                WorkingDirectory = RepositoryRoot,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (Process process = Process.Start(startInfo))
            {
                string output = process.StandardOutput.ReadToEnd().Trim();
                string error = process.StandardError.ReadToEnd();
                Assert.IsTrue(process.WaitForExit(5000));
                Assert.AreEqual(0, process.ExitCode, error);
                return output;
            }
        }

        private sealed class HookResult
        {
            public HookResult(int exitCode, string standardOutput, string standardError)
            {
                ExitCode = exitCode;
                StandardOutput = standardOutput;
                StandardError = standardError;
            }

            public int ExitCode { get; }
            public string StandardOutput { get; }
            public string StandardError { get; }
        }

        [DataContract]
        private sealed class HookConfiguration
        {
            [DataMember(Name = "hooks")] public HookEvents Hooks { get; set; }
        }

        [DataContract]
        private sealed class HookEvents
        {
            [DataMember] public List<HookGroup> UserPromptSubmit { get; set; }
            [DataMember] public List<HookGroup> Stop { get; set; }
            [DataMember] public List<HookGroup> Interrupt { get; set; }
            [DataMember] public List<HookGroup> SubagentStart { get; set; }
            [DataMember] public List<HookGroup> SubagentStop { get; set; }
            [DataMember(EmitDefaultValue = false)] public List<HookGroup> SessionEnd { get; set; }
        }

        [DataContract]
        private sealed class HookGroup
        {
            [DataMember(Name = "hooks")] public List<HookHandler> Hooks { get; set; }
        }

        [DataContract]
        private sealed class HookHandler
        {
            [DataMember(Name = "type")] public string Type { get; set; }
            [DataMember(Name = "command")] public string Command { get; set; }
            [DataMember(Name = "commandWindows")] public string CommandWindows { get; set; }
            [DataMember(Name = "timeout")] public int Timeout { get; set; }
            [DataMember(Name = "async", EmitDefaultValue = false)] public bool Async { get; set; }
        }

        [DataContract]
        private sealed class TraceEvent
        {
            [DataMember] public int SchemaVersion { get; set; }
            [DataMember] public string EventId { get; set; }
            [DataMember] public string EventType { get; set; }
            [DataMember] public string TimestampUtc { get; set; }
            [DataMember] public string ProjectIdentity { get; set; }
            [DataMember] public string ProjectName { get; set; }
            [DataMember] public string TaskId { get; set; }
            [DataMember] public string TaskTitle { get; set; }
            [DataMember] public string RunId { get; set; }
            [DataMember] public string ParentRunId { get; set; }
            [DataMember] public string ConversationId { get; set; }
            [DataMember] public string AgentName { get; set; }
            [DataMember] public string AgentRole { get; set; }
            [DataMember] public string Model { get; set; }
            [DataMember] public string Branch { get; set; }
            [DataMember] public string CommitHash { get; set; }
            [DataMember] public string Summary { get; set; }
            [DataMember] public string Error { get; set; }
        }
    }
}
