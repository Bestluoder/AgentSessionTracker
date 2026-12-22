using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AgentSessionTracker.Core;
using AgentSessionTracker.Wpf.Services;
using AgentSessionTracker.Wpf.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AgentSessionTracker.Tests
{
    [TestClass]
    public sealed class AgentTraceImportWorkflowTests
    {
        [TestMethod]
        public void PreviewAndCancel_PreserveDataSelectionFiltersStatisticsAndReceipts()
        {
            AgentProject project = Project("Existing");
            AgentTask task = Task(project.Id, "Existing task");
            AgentSessionData current = Data(project, task);
            current.Sessions.Add(Session(project.Id, task.Id, "Codex", AgentSessionResult.Failed));
            current.ProcessedTraceEvents.Add(new AgentTraceEventReceipt
            {
                EventId = "old-event",
                Fingerprint = "old-fingerprint"
            });
            AgentSessionData candidate = Data(project, task, Project("Imported"));
            candidate.Sessions.AddRange(current.Sessions);
            candidate.ProcessedTraceEvents.AddRange(current.ProcessedTraceEvents);
            var repository = new TrackingRepository(current);
            var importer = new FakeTraceImportService(Plan(candidate, 1, 0));
            var viewModel = ViewModel(repository, importer, "trace.jsonl");
            viewModel.SelectedProject = project;
            viewModel.SelectedTask = task;
            viewModel.SelectedAgentFilter = viewModel.AgentFilters.Single(item => item.AgentName == "Codex");
            viewModel.SelectedResultFilter = viewModel.ResultFilters.Single(item => item.Result == AgentSessionResult.Failed);

            viewModel.ImportAgentTraceCommand.Execute(null);

            Assert.IsTrue(viewModel.HasAgentTraceImportPreview);
            Assert.AreEqual(0, repository.SaveAttempts);
            Assert.AreSame(project, viewModel.SelectedProject);
            Assert.AreSame(task, viewModel.SelectedTask);
            Assert.AreEqual(1, viewModel.TotalSessions);
            Assert.AreEqual(1, importer.LastCurrentData.ProcessedTraceEvents.Count);
            Assert.IsFalse(viewModel.AddProjectCommand.CanExecute(null));
            Assert.IsFalse(viewModel.ImportGitCommand.CanExecute(null));

            viewModel.CancelAgentTraceImportCommand.Execute(null);

            Assert.IsFalse(viewModel.HasAgentTraceImportPreview);
            Assert.AreEqual(0, repository.SaveAttempts);
            Assert.AreSame(project, viewModel.SelectedProject);
            Assert.AreSame(task, viewModel.SelectedTask);
            Assert.AreEqual(AgentSessionResult.Failed, viewModel.SelectedResultFilter.Result);
            Assert.AreEqual("Codex", viewModel.SelectedAgentFilter.AgentName);
            Assert.AreEqual(1, viewModel.TotalSessions);
        }

        [TestMethod]
        public void Confirm_SavesBeforeApplyAndFailureKeepsPreviewForRetry()
        {
            AgentProject existing = Project("Existing");
            AgentProject imported = Project("Imported");
            AgentSessionData current = Data(existing);
            AgentSessionData candidate = Data(existing, imported);
            var repository = new TrackingRepository(current);
            var viewModel = ViewModel(
                repository,
                new FakeTraceImportService(Plan(candidate, 2, 1)),
                "trace.jsonl");
            viewModel.SelectedProject = existing;
            repository.BeforeSave = ignored =>
            {
                Assert.AreEqual(1, viewModel.Projects.Count);
                Assert.AreSame(existing, viewModel.SelectedProject);
            };

            viewModel.ImportAgentTraceCommand.Execute(null);
            repository.SaveException = new IOException("disk unavailable");
            viewModel.ConfirmAgentTraceImportCommand.Execute(null);

            Assert.AreEqual(1, repository.SaveAttempts);
            Assert.AreEqual(1, viewModel.Projects.Count);
            Assert.AreSame(existing, viewModel.SelectedProject);
            Assert.IsTrue(viewModel.HasAgentTraceImportPreview);

            repository.SaveException = null;
            viewModel.ConfirmAgentTraceImportCommand.Execute(null);

            Assert.AreEqual(2, repository.SaveAttempts);
            Assert.AreEqual(2, viewModel.Projects.Count);
            Assert.IsFalse(viewModel.HasAgentTraceImportPreview);
            StringAssert.Contains(viewModel.StatusMessage, "completed");
        }

        [TestMethod]
        public void SelectionCancelAndPrepareFailure_DoNotSaveOrChangeState()
        {
            AgentProject project = Project("Existing");
            var repository = new TrackingRepository(Data(project));
            var importer = new FakeTraceImportService(null);
            var viewModel = ViewModel(repository, importer, null);
            viewModel.SelectedProject = project;

            viewModel.ImportAgentTraceCommand.Execute(null);

            Assert.AreEqual(0, importer.Calls);
            Assert.AreEqual(0, repository.SaveAttempts);
            Assert.AreSame(project, viewModel.SelectedProject);
            Assert.IsFalse(viewModel.HasAgentTraceImportPreview);

            importer.Exception = new AgentTraceImportException("broken line");
            viewModel = ViewModel(repository, importer, "trace.jsonl");
            viewModel.SelectedProject = project;
            viewModel.ImportAgentTraceCommand.Execute(null);

            Assert.AreEqual(1, importer.Calls);
            Assert.AreEqual(0, repository.SaveAttempts);
            Assert.AreSame(project, viewModel.SelectedProject);
            Assert.IsFalse(viewModel.HasAgentTraceImportPreview);
            StringAssert.Contains(viewModel.StatusMessage, "failed");
        }

        [TestMethod]
        public void Confirm_WhenAtomicSaveFails_PreservesOfficialBytesMemoryAndPreview()
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                "AgentSessionTracker.Tests",
                Guid.NewGuid().ToString("N"));
            string storagePath = Path.Combine(directory, "sessions.json");
            try
            {
                AgentProject project = Project("Existing");
                var repository = new JsonAgentSessionRepository(storagePath);
                repository.Save(Data(project));
                string original = File.ReadAllText(storagePath);
                AgentSessionData candidate = Data(project, Project("Imported"));
                var importer = new FakeTraceImportService(Plan(candidate, 1, 0));
                var viewModel = new MainWindowViewModel(
                    repository,
                    new FakeFileDialogService { TracePath = "trace.jsonl" },
                    storagePath,
                    null,
                    importer);
                viewModel.SelectedProject = viewModel.Projects.Single();
                AgentProject selected = viewModel.SelectedProject;
                viewModel.ImportAgentTraceCommand.Execute(null);

                using (new FileStream(storagePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    viewModel.ConfirmAgentTraceImportCommand.Execute(null);
                }

                Assert.AreEqual(original, File.ReadAllText(storagePath));
                Assert.AreSame(selected, viewModel.SelectedProject);
                Assert.AreEqual(1, viewModel.Projects.Count);
                Assert.IsTrue(viewModel.HasAgentTraceImportPreview);
                Assert.AreEqual(0, Directory.GetFiles(directory, "sessions.json.*.tmp").Length);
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
        public void PreviewWithNoNewEvents_DisablesConfirmAndNeverSaves()
        {
            AgentProject project = Project("Existing");
            var repository = new TrackingRepository(Data(project));
            var viewModel = ViewModel(
                repository,
                new FakeTraceImportService(Plan(Data(project), 0, 2)),
                "trace.jsonl");

            viewModel.ImportAgentTraceCommand.Execute(null);

            Assert.IsTrue(viewModel.HasAgentTraceImportPreview);
            Assert.AreEqual(0, viewModel.AgentTracePreviewAppliedCount);
            Assert.AreEqual(2, viewModel.AgentTracePreviewIgnoredCount);
            Assert.IsFalse(viewModel.ConfirmAgentTraceImportCommand.CanExecute(null));
            viewModel.ConfirmAgentTraceImportCommand.Execute(null);
            Assert.AreEqual(0, repository.SaveAttempts);
        }

        private static MainWindowViewModel ViewModel(
            TrackingRepository repository,
            FakeTraceImportService importer,
            string path)
        {
            importer.TracePath = path;
            return new MainWindowViewModel(
                repository,
                new FakeFileDialogService { TracePath = path },
                null,
                null,
                importer);
        }

        private static AgentTraceImportPlan Plan(AgentSessionData candidate, int applied, int ignored)
        {
            return new AgentTraceImportPlan(
                new List<AgentTracePreviewItem>(),
                candidate,
                applied,
                ignored);
        }

        private static AgentSessionData Data(params object[] items)
        {
            var data = new AgentSessionData();
            foreach (object item in items)
            {
                var project = item as AgentProject;
                if (project != null)
                {
                    data.Projects.Add(project);
                }

                var task = item as AgentTask;
                if (task != null)
                {
                    data.Tasks.Add(task);
                }
            }

            return data;
        }

        private static AgentProject Project(string name)
        {
            return new AgentProject
            {
                Id = Guid.NewGuid(),
                Name = name,
                Status = ProjectStatus.Active,
                CreatedAt = DateTime.UtcNow
            };
        }

        private static AgentTask Task(Guid projectId, string title)
        {
            return new AgentTask
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                Title = title,
                Status = AgentTaskStatus.InProgress,
                CreatedAt = DateTime.UtcNow
            };
        }

        private static AgentSessionRecord Session(
            Guid projectId,
            Guid taskId,
            string agent,
            AgentSessionResult result)
        {
            return new AgentSessionRecord
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                TaskId = taskId,
                AgentName = agent,
                Model = "model",
                StartedAt = DateTime.UtcNow,
                Result = result
            };
        }

        private sealed class FakeTraceImportService : IAgentTraceImportService
        {
            public FakeTraceImportService(AgentTraceImportPlan plan)
            {
                Plan = plan;
            }

            public int Calls { get; private set; }
            public string TracePath { get; set; }
            public Exception Exception { get; set; }
            public AgentTraceImportPlan Plan { get; set; }
            public AgentSessionData LastCurrentData { get; private set; }

            public AgentTraceImportPlan Prepare(string tracePath, AgentSessionData currentData)
            {
                Calls++;
                LastCurrentData = currentData;
                if (Exception != null)
                {
                    throw Exception;
                }

                return Plan;
            }
        }

        private sealed class FakeFileDialogService : IFileDialogService
        {
            public string TracePath { get; set; }
            public string SelectImportPath() { return null; }
            public string SelectExportPath() { return null; }
            public string SelectGitRepositoryPath() { return null; }
            public string SelectAgentTracePath() { return TracePath; }
        }

        private sealed class TrackingRepository : IAgentSessionRepository
        {
            private readonly AgentSessionData _data;

            public TrackingRepository(AgentSessionData data)
            {
                _data = data;
            }

            public Action<AgentSessionData> BeforeSave { get; set; }
            public Exception SaveException { get; set; }
            public int SaveAttempts { get; private set; }

            public AgentSessionData Load()
            {
                return _data;
            }

            public void Save(AgentSessionData data)
            {
                SaveAttempts++;
                BeforeSave?.Invoke(data);
                if (SaveException != null)
                {
                    throw SaveException;
                }
            }
        }
    }
}
