using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AgentSessionTracker.Core;
using AgentSessionTracker.Wpf.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AgentSessionTracker.Tests
{
    [TestClass]
    public class SessionManagementViewModelTests
    {
        private static readonly DateTime Start =
            new DateTime(2026, 9, 14, 8, 30, 0, DateTimeKind.Utc);

        [TestMethod]
        public void AddSession_WithTask_TrimsFieldsSavesSnapshotAndUpdatesStatistics()
        {
            AgentProject project = Project("Alpha");
            AgentTask task = Task(project.Id, "Build UI");
            AgentSessionData data = Data(project);
            data.Tasks.Add(task);
            var repository = new FakeRepository(data);
            var viewModel = new MainWindowViewModel(repository)
            {
                SelectedProject = project,
                SelectedSessionTask = task,
                NewSessionAgentName = "  Codex  ",
                NewSessionModel = "  GPT-5  ",
                NewSessionBranch = "  codex/task  ",
                NewSessionCommitHash = "  abc123  ",
                NewSessionStartedAt = Start,
                NewSessionEndedAt = Start.AddMinutes(15),
                NewSessionResult = AgentSessionResult.Succeeded,
                NewSessionSummary = "  Finished work.  "
            };

            viewModel.AddSessionCommand.Execute(null);

            Assert.AreEqual(1, repository.SaveCount);
            Assert.AreEqual(1, repository.LastSaved.Sessions.Count);
            AgentSessionRecord session = repository.LastSaved.Sessions[0];
            Assert.AreEqual(project.Id, session.ProjectId);
            Assert.AreEqual(task.Id, session.TaskId);
            Assert.AreEqual("Build UI", session.TaskTitleSnapshot);
            Assert.AreEqual("Codex", session.AgentName);
            Assert.AreEqual("GPT-5", session.Model);
            Assert.AreEqual("codex/task", session.Branch);
            Assert.AreEqual("abc123", session.CommitHash);
            Assert.AreEqual("Finished work.", session.Summary);
            Assert.AreEqual(Start, session.StartedAt);
            Assert.AreEqual(Start.AddMinutes(15), session.EndedAt);
            Assert.AreEqual(AgentSessionResult.Succeeded, session.Result);
            Assert.AreEqual(1, viewModel.Sessions.Count);
            Assert.AreEqual(1, viewModel.TotalSessions);
            Assert.AreEqual(1, viewModel.CompletedSessions);
            Assert.AreEqual(0, viewModel.FailedSessions);
            Assert.AreEqual(0, viewModel.InProgressSessions);
            Assert.AreEqual(string.Empty, viewModel.NewSessionAgentName);
            Assert.IsNull(viewModel.NewSessionStartedAt);
            Assert.IsNull(viewModel.NewSessionResult);
        }

        [TestMethod]
        public void AddSession_WithoutTask_UsesEmptyTaskIdAndAllowsEqualTimes()
        {
            AgentProject project = Project("Alpha");
            var repository = new FakeRepository(Data(project));
            var viewModel = ValidSessionViewModel(repository, project);
            viewModel.NewSessionEndedAt = Start;

            viewModel.AddSessionCommand.Execute(null);

            AgentSessionRecord session = repository.LastSaved.Sessions.Single();
            Assert.AreEqual(Guid.Empty, session.TaskId);
            Assert.AreEqual(string.Empty, session.TaskTitleSnapshot);
            Assert.AreEqual(Start, session.EndedAt);
        }

        [TestMethod]
        public void AddSession_RequiresProjectAndRequiredInputs()
        {
            AgentProject project = Project("Alpha");
            var repository = new FakeRepository(Data(project));
            var viewModel = new MainWindowViewModel(repository)
            {
                NewSessionAgentName = "Codex",
                NewSessionModel = "GPT-5",
                NewSessionStartedAt = Start,
                NewSessionResult = AgentSessionResult.Succeeded
            };

            Assert.IsFalse(viewModel.AddSessionCommand.CanExecute(null));
            viewModel.AddSessionCommand.Execute(null);
            Assert.AreEqual(0, repository.SaveAttempts);

            viewModel.SelectedProject = project;
            viewModel.NewSessionAgentName = "  ";
            viewModel.AddSessionCommand.Execute(null);
            StringAssert.Contains(viewModel.ErrorMessage, "Agent name");

            viewModel.NewSessionAgentName = "Codex";
            viewModel.NewSessionModel = " ";
            viewModel.AddSessionCommand.Execute(null);
            StringAssert.Contains(viewModel.ErrorMessage, "Model");

            viewModel.NewSessionModel = "GPT-5";
            viewModel.NewSessionStartedAt = null;
            viewModel.AddSessionCommand.Execute(null);
            StringAssert.Contains(viewModel.ErrorMessage, "Start time");

            viewModel.NewSessionStartedAt = Start;
            viewModel.NewSessionResult = null;
            viewModel.AddSessionCommand.Execute(null);
            StringAssert.Contains(viewModel.ErrorMessage, "Result status");
            Assert.AreEqual(0, repository.SaveAttempts);
        }

        [TestMethod]
        public void AddSession_RejectsEndBeforeStartAndTaskFromAnotherProject()
        {
            AgentProject first = Project("First");
            AgentProject second = Project("Second");
            AgentTask foreignTask = Task(second.Id, "Foreign");
            AgentSessionData data = Data(first, second);
            data.Tasks.Add(foreignTask);
            var repository = new FakeRepository(data);
            MainWindowViewModel viewModel = ValidSessionViewModel(repository, first);
            viewModel.NewSessionEndedAt = Start.AddTicks(-1);

            viewModel.AddSessionCommand.Execute(null);
            Assert.AreEqual(0, repository.SaveAttempts);
            StringAssert.Contains(viewModel.ErrorMessage, "earlier");

            viewModel.NewSessionEndedAt = null;
            viewModel.SelectedSessionTask = foreignTask;
            viewModel.AddSessionCommand.Execute(null);
            Assert.AreEqual(0, repository.SaveAttempts);
            StringAssert.Contains(viewModel.ErrorMessage, "selected project");
        }

        [TestMethod]
        public void AddSession_WhenSaveFails_LeavesSourceVisibleStatisticsAndInputUnchanged()
        {
            AgentProject project = Project("Alpha");
            AgentSessionData data = Data(project);
            var repository = new FakeRepository(data) { SaveException = new IOException("Disk unavailable") };
            MainWindowViewModel viewModel = ValidSessionViewModel(repository, project);

            viewModel.AddSessionCommand.Execute(null);

            Assert.AreEqual(1, repository.SaveAttempts);
            Assert.AreEqual(0, data.Sessions.Count);
            Assert.AreEqual(0, viewModel.Sessions.Count);
            Assert.AreEqual(0, viewModel.TotalSessions);
            Assert.AreEqual("Codex", viewModel.NewSessionAgentName);
            Assert.AreEqual(Start, viewModel.NewSessionStartedAt);
            Assert.AreEqual(AgentSessionResult.Succeeded, viewModel.NewSessionResult);
            StringAssert.Contains(viewModel.ErrorMessage, "could not be saved");
        }

        [TestMethod]
        public void SelectionFiltersAndStatisticsUseOnlyVisibleSessionsWithoutMutatingSource()
        {
            AgentProject first = Project("First");
            AgentProject second = Project("Second");
            AgentSessionData data = Data(first, second);
            data.Sessions.Add(Session(first.Id, "Codex", AgentSessionResult.Succeeded));
            data.Sessions.Add(Session(first.Id, "CODEX", AgentSessionResult.Failed));
            data.Sessions.Add(Session(first.Id, "Codex CLI", AgentSessionResult.InProgress));
            data.Sessions.Add(Session(first.Id, "Claude", AgentSessionResult.Cancelled));
            data.Sessions.Add(Session(second.Id, "Codex", AgentSessionResult.Failed));
            var repository = new FakeRepository(data);
            var viewModel = new MainWindowViewModel(repository) { SelectedProject = first };

            Assert.AreEqual(4, viewModel.TotalSessions);
            Assert.AreEqual(1, viewModel.CompletedSessions);
            Assert.AreEqual(1, viewModel.FailedSessions);
            Assert.AreEqual(1, viewModel.InProgressSessions);

            viewModel.SelectedAgentFilter = viewModel.AgentFilters.Single(option => option.AgentName == "Codex");
            Assert.AreEqual(2, viewModel.Sessions.Count);
            viewModel.SelectedResultFilter = viewModel.ResultFilters.Single(option => option.Result == AgentSessionResult.Failed);
            Assert.AreEqual(1, viewModel.Sessions.Count);
            Assert.AreEqual("CODEX", viewModel.Sessions[0].AgentName);
            Assert.AreEqual(1, viewModel.TotalSessions);
            Assert.AreEqual(1, viewModel.FailedSessions);

            viewModel.SelectedAgentFilter = viewModel.AgentFilters.Single(option => option.AgentName == null);
            viewModel.SelectedResultFilter = viewModel.ResultFilters.Single(option => option.Result == null);
            Assert.AreEqual(4, viewModel.Sessions.Count);
            Assert.AreEqual(5, data.Sessions.Count);
            Assert.AreEqual(0, repository.SaveAttempts);

            viewModel.SelectedProject = second;
            Assert.AreEqual(1, viewModel.Sessions.Count);
            Assert.AreEqual(1, viewModel.FailedSessions);
            viewModel.SelectedProject = null;
            Assert.AreEqual(0, viewModel.Sessions.Count);
            Assert.AreEqual(0, viewModel.TotalSessions);
        }

        [TestMethod]
        public void AgentFilterUsesTrimmedCaseInsensitiveExactNames()
        {
            AgentProject project = Project("Alpha");
            AgentSessionData data = Data(project);
            data.Sessions.Add(Session(project.Id, " Codex ", AgentSessionResult.Succeeded));
            data.Sessions.Add(Session(project.Id, "CODEX", AgentSessionResult.Failed));
            data.Sessions.Add(Session(project.Id, "Codex CLI", AgentSessionResult.Succeeded));
            var viewModel = new MainWindowViewModel(new FakeRepository(data)) { SelectedProject = project };

            viewModel.SelectedAgentFilter = viewModel.AgentFilters.Single(option => option.AgentName == "Codex");

            Assert.AreEqual(2, viewModel.Sessions.Count);
            Assert.IsFalse(viewModel.Sessions.Any(session => session.AgentName == "Codex CLI"));
        }

        [TestMethod]
        public void SelectedTaskStatusAndAgentFilters_UpdateVisibleSessionsAndStatistics()
        {
            AgentProject project = Project("Alpha");
            AgentTask firstTask = Task(project.Id, "First task");
            AgentTask secondTask = Task(project.Id, "Second task");
            AgentSessionData data = Data(project);
            data.Tasks.AddRange(new[] { firstTask, secondTask });
            AgentSessionRecord firstSucceeded = Session(project.Id, "Codex", AgentSessionResult.Succeeded);
            firstSucceeded.TaskId = firstTask.Id;
            AgentSessionRecord firstFailed = Session(project.Id, "Other", AgentSessionResult.Failed);
            firstFailed.TaskId = firstTask.Id;
            AgentSessionRecord secondFailed = Session(project.Id, "Reviewer", AgentSessionResult.Failed);
            secondFailed.TaskId = secondTask.Id;
            data.Sessions.AddRange(new[] { firstSucceeded, firstFailed, secondFailed });
            var viewModel = new MainWindowViewModel(new FakeRepository(data)) { SelectedProject = project };

            Assert.AreEqual(3, viewModel.TotalSessions);
            viewModel.SelectedTask = firstTask;
            Assert.AreEqual(2, viewModel.TotalSessions);
            Assert.AreEqual(1, viewModel.CompletedSessions);
            Assert.AreEqual(1, viewModel.FailedSessions);
            Assert.IsFalse(viewModel.AgentFilters.Any(option => option.AgentName == "Reviewer"));

            viewModel.SelectedAgentFilter = viewModel.AgentFilters.Single(option => option.AgentName == "Codex");
            Assert.AreEqual(1, viewModel.TotalSessions);
            Assert.AreEqual(1, viewModel.CompletedSessions);
            viewModel.SelectedResultFilter = viewModel.ResultFilters.Single(option => option.Result == AgentSessionResult.Failed);
            Assert.AreEqual(0, viewModel.TotalSessions);

            viewModel.SelectedTask = null;
            Assert.IsTrue(viewModel.AgentFilters.Any(option => option.AgentName == "Reviewer"));
            viewModel.SelectedAgentFilter = viewModel.AgentFilters.Single(option => option.AgentName == "Reviewer");
            Assert.AreEqual(1, viewModel.TotalSessions);
            Assert.AreEqual(secondTask.Id, viewModel.Sessions.Single().TaskId);
        }

        [TestMethod]
        public void TraceChildDisplay_PreservesMetadataAndResolvesParentAgentName()
        {
            AgentProject project = Project("Alpha");
            project.RepositoryIdentity = "repo/alpha";
            AgentTask task = Task(project.Id, "Trace task");
            task.TraceTaskId = "task/1";
            AgentSessionRecord parent = Session(project.Id, "Main Codex", AgentSessionResult.InProgress);
            parent.TaskId = task.Id;
            parent.SourceType = SessionSourceType.AgentTrace;
            parent.AgentRole = AgentRole.Main;
            parent.TraceRunId = "run/main";
            AgentSessionRecord child = Session(project.Id, "Explorer", AgentSessionResult.Failed);
            child.TaskId = task.Id;
            child.SourceType = SessionSourceType.AgentTrace;
            child.AgentRole = AgentRole.Explorer;
            child.TraceRunId = "run/child";
            child.ParentRunId = "run/main";
            child.ConversationId = "conversation/1";
            child.Branch = "codex/trace";
            child.CommitHash = "abc123";
            child.Summary = "summary";
            child.Error = "error";
            AgentSessionData data = Data(project);
            data.Tasks.Add(task);
            data.Sessions.AddRange(new[] { parent, child });

            var viewModel = new MainWindowViewModel(new FakeRepository(data)) { SelectedProject = project };
            AgentSessionRecord displayed = viewModel.Sessions.Single(item => item.TraceRunId == "run/child");

            Assert.AreEqual("Trace task", displayed.TaskTitleSnapshot);
            Assert.AreEqual("Main Codex", displayed.ParentAgentName);
            Assert.AreEqual(SessionSourceType.AgentTrace, displayed.SourceType);
            Assert.AreEqual(AgentRole.Explorer, displayed.AgentRole);
            Assert.AreEqual("run/main", displayed.ParentRunId);
            Assert.AreEqual("conversation/1", displayed.ConversationId);
            Assert.AreEqual("codex/trace", displayed.Branch);
            Assert.AreEqual("abc123", displayed.CommitHash);
            Assert.AreEqual("summary", displayed.Summary);
            Assert.AreEqual("error", displayed.Error);
            Assert.IsNull(child.ParentAgentName);
        }

        [TestMethod]
        public void ClearSessionTask_AllowsReturningToOptionalNoTaskState()
        {
            AgentProject project = Project("Alpha");
            AgentTask task = Task(project.Id, "Task");
            AgentSessionData data = Data(project);
            data.Tasks.Add(task);
            var viewModel = new MainWindowViewModel(new FakeRepository(data))
            {
                SelectedProject = project,
                SelectedSessionTask = task
            };

            Assert.IsTrue(viewModel.ClearSessionTaskCommand.CanExecute(null));
            viewModel.ClearSessionTaskCommand.Execute(null);

            Assert.IsNull(viewModel.SelectedSessionTask);
            Assert.IsFalse(viewModel.ClearSessionTaskCommand.CanExecute(null));
        }

        [TestMethod]
        public void LegacyLinkedSession_DisplaysCurrentTaskTitleWithoutMutatingSource()
        {
            AgentProject project = Project("Alpha");
            AgentTask task = Task(project.Id, "Legacy task");
            AgentSessionRecord legacy = Session(project.Id, "Codex", AgentSessionResult.Succeeded);
            legacy.TaskId = task.Id;
            AgentSessionData data = Data(project);
            data.Tasks.Add(task);
            data.Sessions.Add(legacy);
            var viewModel = new MainWindowViewModel(new FakeRepository(data)) { SelectedProject = project };

            Assert.AreEqual("Legacy task", viewModel.Sessions.Single().TaskTitleSnapshot);
            Assert.IsNull(legacy.TaskTitleSnapshot);
        }

        [TestMethod]
        public void AddSession_RejectsInvalidStartOrEndTextWithoutSaving()
        {
            AgentProject project = Project("Alpha");
            var repository = new FakeRepository(Data(project));
            MainWindowViewModel viewModel = ValidSessionViewModel(repository, project);

            viewModel.NewSessionStartedAtText = "not a date";
            viewModel.AddSessionCommand.Execute(null);
            StringAssert.Contains(viewModel.ErrorMessage, "valid start time");

            viewModel.NewSessionStartedAtText = Start.ToString("o");
            viewModel.NewSessionEndedAtText = "still not a date";
            viewModel.AddSessionCommand.Execute(null);
            StringAssert.Contains(viewModel.ErrorMessage, "valid end time");
            Assert.AreEqual(0, repository.SaveAttempts);
        }

        [TestMethod]
        public void DeleteTask_ThroughJsonRepository_PersistsUnlinkedHistoryAndSnapshot()
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                "AgentSessionTracker.Tests",
                Guid.NewGuid().ToString("N"));
            string storagePath = Path.Combine(directory, "sessions.json");
            try
            {
                AgentProject project = Project("Alpha");
                AgentTask task = Task(project.Id, "Persisted task");
                AgentSessionRecord session = Session(project.Id, "Codex", AgentSessionResult.Succeeded);
                session.TaskId = task.Id;
                AgentSessionData data = Data(project);
                data.Tasks.Add(task);
                data.Sessions.Add(session);
                var repository = new JsonAgentSessionRepository(storagePath);
                repository.Save(data);
                var viewModel = new MainWindowViewModel(repository);
                viewModel.SelectedProject = viewModel.Projects.Single();
                viewModel.SelectedTask = viewModel.Tasks.Single();

                viewModel.DeleteTaskCommand.Execute(null);
                AgentSessionData reloaded = repository.Load();

                Assert.AreEqual(0, reloaded.Tasks.Count);
                Assert.AreEqual(1, reloaded.Sessions.Count);
                Assert.AreEqual(Guid.Empty, reloaded.Sessions[0].TaskId);
                Assert.AreEqual("Persisted task", reloaded.Sessions[0].TaskTitleSnapshot);
            }
            finally
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }
        }

        [TestMethod]
        public void DeleteTask_PreservesSessionSnapshotAndSaveFailureDoesNotLeakChanges()
        {
            AgentProject project = Project("Alpha");
            AgentTask task = Task(project.Id, "Original task");
            AgentSessionRecord session = Session(project.Id, "Codex", AgentSessionResult.Succeeded);
            session.TaskId = task.Id;
            AgentSessionData data = Data(project);
            data.Tasks.Add(task);
            data.Sessions.Add(session);
            var repository = new FakeRepository(data) { SaveException = new IOException("Disk unavailable") };
            var viewModel = new MainWindowViewModel(repository)
            {
                SelectedProject = project,
                SelectedTask = task
            };

            viewModel.DeleteTaskCommand.Execute(null);

            Assert.AreEqual(task.Id, session.TaskId);
            Assert.IsNull(session.TaskTitleSnapshot);
            Assert.AreEqual(1, data.Tasks.Count);
            Assert.AreEqual(1, viewModel.Sessions.Count);
            Assert.AreSame(task, viewModel.SelectedTask);

            repository.SaveException = null;
            viewModel.DeleteTaskCommand.Execute(null);
            AgentSessionRecord savedSession = repository.LastSaved.Sessions.Single();
            Assert.AreEqual(Guid.Empty, savedSession.TaskId);
            Assert.AreEqual("Original task", savedSession.TaskTitleSnapshot);
            Assert.AreEqual(1, viewModel.Sessions.Count);
            Assert.AreEqual(1, viewModel.TotalSessions);
        }

        [TestMethod]
        public void DeleteTask_WhenAgentTraceSessionReferencesIt_IsRejectedWithoutSaving()
        {
            AgentProject project = Project("Alpha");
            project.RepositoryIdentity = "repo/alpha";
            AgentTask task = Task(project.Id, "Trace task");
            task.TraceTaskId = "task/trace";
            AgentSessionRecord session = Session(project.Id, "Codex", AgentSessionResult.InProgress);
            session.TaskId = task.Id;
            session.SourceType = SessionSourceType.AgentTrace;
            session.AgentRole = AgentRole.Main;
            session.TraceRunId = "run/main";
            AgentSessionData data = Data(project);
            data.Tasks.Add(task);
            data.Sessions.Add(session);
            var repository = new FakeRepository(data);
            var viewModel = new MainWindowViewModel(repository)
            {
                SelectedProject = project,
                SelectedTask = task
            };

            viewModel.DeleteTaskCommand.Execute(null);

            Assert.AreEqual(0, repository.SaveAttempts);
            Assert.AreEqual(1, data.Tasks.Count);
            Assert.AreEqual(task.Id, session.TaskId);
            Assert.AreSame(task, viewModel.SelectedTask);
            StringAssert.Contains(viewModel.ErrorMessage, "Agent Trace");
        }

        private static MainWindowViewModel ValidSessionViewModel(FakeRepository repository, AgentProject project)
        {
            return new MainWindowViewModel(repository)
            {
                SelectedProject = project,
                NewSessionAgentName = "Codex",
                NewSessionModel = "GPT-5",
                NewSessionStartedAt = Start,
                NewSessionResult = AgentSessionResult.Succeeded
            };
        }

        private static AgentSessionData Data(params AgentProject[] projects)
        {
            var data = new AgentSessionData();
            data.Projects.AddRange(projects);
            return data;
        }

        private static AgentProject Project(string name)
        {
            return new AgentProject
            {
                Id = Guid.NewGuid(),
                Name = name,
                Status = ProjectStatus.Active,
                CreatedAt = Start.AddDays(-1)
            };
        }

        private static AgentTask Task(Guid projectId, string title)
        {
            return new AgentTask
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                Title = title,
                Status = AgentTaskStatus.Planned,
                CreatedAt = Start.AddHours(-1)
            };
        }

        private static AgentSessionRecord Session(
            Guid projectId,
            string agentName,
            AgentSessionResult result)
        {
            return new AgentSessionRecord
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                AgentName = agentName,
                Model = "GPT-5",
                StartedAt = Start,
                Result = result
            };
        }

        private sealed class FakeRepository : IAgentSessionRepository
        {
            private readonly AgentSessionData _data;

            public FakeRepository(AgentSessionData data)
            {
                _data = data;
            }

            public Exception SaveException { get; set; }

            public int SaveAttempts { get; private set; }

            public int SaveCount { get; private set; }

            public AgentSessionData LastSaved { get; private set; }

            public AgentSessionData Load()
            {
                return _data;
            }

            public void Save(AgentSessionData data)
            {
                SaveAttempts++;
                if (SaveException != null)
                {
                    throw SaveException;
                }

                SaveCount++;
                LastSaved = data;
            }
        }
    }
}
