using System;
using System.IO;
using System.Linq;
using AgentSessionTracker.Core;
using AgentSessionTracker.Wpf.Services;
using AgentSessionTracker.Wpf.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AgentSessionTracker.Tests
{
    [TestClass]
    public class JsonImportExportWorkflowTests
    {
        private string _directory;

        [TestInitialize]
        public void SetUp()
        {
            _directory = Path.Combine(
                Path.GetTempPath(),
                "AgentSessionTracker.Tests",
                Guid.NewGuid().ToString("N"));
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
        public void ImportCommand_WhenValidCandidateSelected_SavesBeforeApplyingAndRefreshesData()
        {
            AgentProject oldProject = Project("Old project");
            AgentSessionData oldData = Data(oldProject);
            oldData.Sessions.Add(Session(oldProject.Id, Guid.Empty, "Old Agent", AgentSessionResult.Failed));

            AgentProject newProject = Project("New project");
            AgentTask newTask = Task(newProject.Id, "Imported task");
            AgentSessionData candidate = Data(newProject);
            candidate.Tasks.Add(newTask);
            candidate.Sessions.Add(Session(
                newProject.Id,
                newTask.Id,
                "Imported Agent",
                AgentSessionResult.Succeeded));
            string importPath = Path.Combine(_directory, "import.json");
            new JsonAgentSessionRepository(importPath).Save(candidate);

            var repository = new TrackingRepository(oldData);
            var dialog = new FakeFileDialogService { ImportPath = importPath };
            var viewModel = new MainWindowViewModel(repository, dialog, null)
            {
                SelectedProject = oldProject
            };
            viewModel.SelectedAgentFilter = viewModel.AgentFilters.Single(option => option.AgentName == "Old Agent");
            viewModel.SelectedResultFilter = viewModel.ResultFilters.Single(
                option => option.Result == AgentSessionResult.Failed);
            bool observedOldStateDuringSave = false;
            repository.BeforeSave = ignored =>
            {
                Assert.AreSame(oldProject, viewModel.Projects.Single());
                Assert.AreSame(oldProject, viewModel.SelectedProject);
                Assert.AreEqual(1, viewModel.TotalSessions);
                observedOldStateDuringSave = true;
            };

            viewModel.ImportCommand.Execute(null);

            Assert.IsTrue(observedOldStateDuringSave);
            Assert.AreEqual(1, repository.SaveAttempts);
            Assert.AreEqual(newProject.Id, repository.LastSaved.Projects.Single().Id);
            Assert.AreEqual(newProject.Id, viewModel.Projects.Single().Id);
            Assert.IsNull(viewModel.SelectedProject);
            Assert.AreEqual(0, viewModel.Tasks.Count);
            Assert.AreEqual(0, viewModel.Sessions.Count);
            Assert.AreEqual(0, viewModel.TotalSessions);
            viewModel.SelectedProject = viewModel.Projects.Single();
            Assert.AreEqual(newTask.Id, viewModel.Tasks.Single().Id);
            Assert.AreEqual(1, viewModel.Sessions.Count);
            Assert.AreEqual(1, viewModel.TotalSessions);
            Assert.AreEqual(1, viewModel.CompletedSessions);
            Assert.AreEqual(0, viewModel.FailedSessions);
            Assert.IsTrue(viewModel.AgentFilters.Any(option => option.AgentName == "Imported Agent"));
            StringAssert.Contains(viewModel.StatusMessage, "Backup restore");
        }

        [TestMethod]
        public void Commands_WhenDialogIsCancelled_DoNotSaveWriteOrChangeState()
        {
            AgentProject project = Project("Existing");
            var repository = new TrackingRepository(Data(project));
            var dialog = new FakeFileDialogService();
            var viewModel = new MainWindowViewModel(repository, dialog, null)
            {
                SelectedProject = project
            };

            viewModel.ImportCommand.Execute(null);
            viewModel.ExportCommand.Execute(null);

            Assert.AreEqual(1, dialog.ImportCalls);
            Assert.AreEqual(1, dialog.ExportCalls);
            Assert.AreEqual(0, repository.SaveAttempts);
            Assert.AreSame(project, viewModel.Projects.Single());
            Assert.AreSame(project, viewModel.SelectedProject);
            Assert.AreEqual(string.Empty, viewModel.StatusMessage ?? string.Empty);
        }

        [TestMethod]
        public void Commands_WhenDialogServiceFails_ShowStatusWithoutChangingState()
        {
            AgentProject project = Project("Existing");
            var repository = new TrackingRepository(Data(project));
            var dialog = new FakeFileDialogService
            {
                ImportException = new InvalidOperationException("Open dialog failed")
            };
            var viewModel = new MainWindowViewModel(repository, dialog, null);

            viewModel.ImportCommand.Execute(null);

            Assert.AreSame(project, viewModel.Projects.Single());
            Assert.AreEqual(0, repository.SaveAttempts);
            StringAssert.Contains(viewModel.StatusMessage, "Backup restore failed");

            dialog.ImportException = null;
            dialog.ExportException = new InvalidOperationException("Save dialog failed");
            viewModel.ExportCommand.Execute(null);

            Assert.AreSame(project, viewModel.Projects.Single());
            Assert.AreEqual(0, repository.SaveAttempts);
            StringAssert.Contains(viewModel.StatusMessage, "Backup export failed");
        }

        [TestMethod]
        public void ImportCommand_WhenJsonIsMalformed_DoesNotSaveOrChangeViewState()
        {
            string importPath = Path.Combine(_directory, "broken.json");
            Directory.CreateDirectory(_directory);
            File.WriteAllText(importPath, "{ not json");
            AgentProject project = Project("Existing");
            AgentSessionData data = Data(project);
            data.Sessions.Add(Session(project.Id, Guid.Empty, "Codex", AgentSessionResult.Failed));
            var repository = new TrackingRepository(data);
            var dialog = new FakeFileDialogService { ImportPath = importPath };
            var viewModel = new MainWindowViewModel(repository, dialog, null)
            {
                SelectedProject = project
            };
            viewModel.SelectedResultFilter = viewModel.ResultFilters.Single(
                option => option.Result == AgentSessionResult.Failed);

            viewModel.ImportCommand.Execute(null);

            Assert.AreEqual(0, repository.SaveAttempts);
            Assert.AreSame(project, viewModel.Projects.Single());
            Assert.AreSame(project, viewModel.SelectedProject);
            Assert.AreEqual(AgentSessionResult.Failed, viewModel.SelectedResultFilter.Result);
            Assert.AreEqual(1, viewModel.TotalSessions);
            StringAssert.Contains(viewModel.StatusMessage, "failed");
        }

        [TestMethod]
        public void Validator_RejectsEmptyAndDuplicateIdsInvalidNamesAndBrokenRelationships()
        {
            AssertInvalid(candidate => candidate.Projects[0].Id = Guid.Empty, "Project ID");
            AssertInvalid(candidate => candidate.Tasks[0].Id = Guid.Empty, "Task ID");
            AssertInvalid(candidate => candidate.Sessions[0].Id = Guid.Empty, "Session ID");
            AssertInvalid(candidate => candidate.Projects.Add(ProjectWithId(
                candidate.Projects[0].Id,
                "Other")), "Duplicate project ID");
            AssertInvalid(candidate => candidate.Tasks.Add(TaskWithId(
                candidate.Tasks[0].Id,
                candidate.Projects[0].Id,
                "Other")), "Duplicate task ID");
            AssertInvalid(candidate => candidate.Sessions.Add(SessionWithId(
                candidate.Sessions[0].Id,
                candidate.Projects[0].Id,
                Guid.Empty)), "Duplicate session ID");
            AssertInvalid(candidate => candidate.Projects[0].Name = "  ", "Project name");
            AssertInvalid(candidate => candidate.Projects.Add(Project(" valid project ")), "Project name");
            AssertInvalid(candidate => candidate.Tasks[0].Title = " ", "Task title");
            AssertInvalid(candidate => candidate.Tasks[0].ProjectId = Guid.NewGuid(), "Task project");
            AssertInvalid(candidate => candidate.Sessions[0].ProjectId = Guid.NewGuid(), "Session project");
            AssertInvalid(candidate => candidate.Sessions[0].TaskId = Guid.NewGuid(), "Session task");
            AssertInvalid(candidate =>
            {
                AgentProject other = Project("Other");
                candidate.Projects.Add(other);
                candidate.Sessions[0].ProjectId = other.Id;
            }, "same project");
        }

        [TestMethod]
        public void Validator_RejectsInvalidSessionRequiredFieldsTimeAndEnums()
        {
            AssertInvalid(candidate => candidate.Sessions[0].AgentName = " ", "Agent name");
            AssertInvalid(candidate => candidate.Sessions[0].Model = null, "Model");
            AssertInvalid(candidate => candidate.Sessions[0].StartedAt = default(DateTime), "start");
            AssertInvalid(candidate => candidate.Sessions[0].EndedAt =
                candidate.Sessions[0].StartedAt.AddTicks(-1), "earlier");
            AssertInvalid(candidate => candidate.Projects[0].Status = (ProjectStatus)99, "Project status");
            AssertInvalid(candidate => candidate.Tasks[0].Status = (AgentTaskStatus)99, "Task status");
            AssertInvalid(candidate => candidate.Sessions[0].Result = (AgentSessionResult)99, "Session result");
        }

        [TestMethod]
        public void Validator_AcceptsEmptyDatasetUnlinkedSessionsEqualTimesAndCrossTypeIds()
        {
            AgentSessionData empty = new AgentSessionData();
            AgentSessionData valid = ValidData();
            Guid sharedId = valid.Projects[0].Id;
            valid.Tasks[0].Id = sharedId;
            valid.Sessions[0].Id = sharedId;
            valid.Sessions[0].TaskId = Guid.Empty;
            valid.Sessions[0].EndedAt = valid.Sessions[0].StartedAt;
            valid.Tasks.Add(Task(valid.Projects[0].Id, valid.Tasks[0].Title));

            AgentSessionDataValidator.ValidateForImport(empty);
            AgentSessionDataValidator.ValidateForImport(valid);
        }

        [TestMethod]
        public void ImportCommand_WhenValidationOrFormalSaveFails_PreservesAllCurrentState()
        {
            AgentProject oldProject = Project("Existing");
            AgentSessionData oldData = Data(oldProject);
            oldData.Sessions.Add(Session(oldProject.Id, Guid.Empty, "Codex", AgentSessionResult.Failed));
            AgentSessionData invalid = ValidData();
            invalid.Tasks[0].ProjectId = Guid.NewGuid();
            string invalidPath = Path.Combine(_directory, "invalid.json");
            new JsonAgentSessionRepository(invalidPath).Save(invalid);
            var repository = new TrackingRepository(oldData);
            var dialog = new FakeFileDialogService { ImportPath = invalidPath };
            var viewModel = new MainWindowViewModel(repository, dialog, null) { SelectedProject = oldProject };
            viewModel.SelectedAgentFilter = viewModel.AgentFilters.Single(option => option.AgentName == "Codex");
            viewModel.SelectedResultFilter = viewModel.ResultFilters.Single(
                option => option.Result == AgentSessionResult.Failed);

            viewModel.ImportCommand.Execute(null);

            AssertUnchanged(viewModel, repository, oldProject, 0);

            string validPath = Path.Combine(_directory, "valid.json");
            new JsonAgentSessionRepository(validPath).Save(ValidData());
            dialog.ImportPath = validPath;
            repository.SaveException = new IOException("Disk unavailable");
            viewModel.ImportCommand.Execute(null);

            AssertUnchanged(viewModel, repository, oldProject, 1);
            StringAssert.Contains(viewModel.StatusMessage, "failed");
        }

        [TestMethod]
        public void ImportCommand_WhenSourceDoesNotExist_DoesNotReplaceWithEmptyData()
        {
            AgentProject project = Project("Existing");
            var repository = new TrackingRepository(Data(project));
            var dialog = new FakeFileDialogService
            {
                ImportPath = Path.Combine(_directory, "missing.json")
            };
            var viewModel = new MainWindowViewModel(repository, dialog, null);

            viewModel.ImportCommand.Execute(null);

            Assert.AreEqual(0, repository.SaveAttempts);
            Assert.AreSame(project, viewModel.Projects.Single());
            StringAssert.Contains(viewModel.StatusMessage, "failed");
        }

        [TestMethod]
        public void ImportCommand_WhenExistingSourceCannotBeRead_DoesNotSaveOrChangeState()
        {
            string importPath = Path.Combine(_directory, "locked.json");
            new JsonAgentSessionRepository(importPath).Save(ValidData());
            AgentProject existing = Project("Existing");
            var repository = new TrackingRepository(Data(existing));
            var dialog = new FakeFileDialogService { ImportPath = importPath };
            var viewModel = new MainWindowViewModel(repository, dialog, null);

            using (new FileStream(importPath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                viewModel.ImportCommand.Execute(null);
            }

            Assert.AreEqual(0, repository.SaveAttempts);
            Assert.AreSame(existing, viewModel.Projects.Single());
            StringAssert.Contains(viewModel.StatusMessage, "Backup restore failed");
        }

        [TestMethod]
        public void ImportCommand_WhenRequiredSessionResultMemberIsMissing_RejectsBeforeSave()
        {
            string importPath = Path.Combine(_directory, "missing-result.json");
            new JsonAgentSessionRepository(importPath).Save(ValidData());
            string json = File.ReadAllText(importPath);
            int memberStart = json.IndexOf("\"Result\":", StringComparison.Ordinal);
            int memberEnd = json.IndexOf(',', memberStart);
            Assert.IsTrue(memberStart >= 0 && memberEnd > memberStart, "The fixture must contain Result.");
            File.WriteAllText(importPath, json.Remove(memberStart, memberEnd - memberStart + 1));
            AgentProject existing = Project("Existing");
            var repository = new TrackingRepository(Data(existing));
            var dialog = new FakeFileDialogService { ImportPath = importPath };
            var viewModel = new MainWindowViewModel(repository, dialog, null);

            viewModel.ImportCommand.Execute(null);

            Assert.AreEqual(0, repository.SaveAttempts);
            Assert.AreSame(existing, viewModel.Projects.Single());
            StringAssert.Contains(viewModel.StatusMessage, "result");
        }

        [TestMethod]
        public void ExportCommand_WhenPathSelected_WritesCompleteCompatibleDataWithoutMutation()
        {
            AgentSessionData data = ValidData();
            AgentProject hiddenProject = Project("Hidden");
            data.Projects.Add(hiddenProject);
            data.Sessions.Add(Session(hiddenProject.Id, Guid.Empty, "Other", AgentSessionResult.Failed));
            var repository = new TrackingRepository(data);
            string exportPath = Path.Combine(_directory, "export.json");
            var dialog = new FakeFileDialogService { ExportPath = exportPath };
            var viewModel = new MainWindowViewModel(repository, dialog, null)
            {
                SelectedProject = data.Projects[0]
            };
            AgentProject selected = viewModel.SelectedProject;

            viewModel.ExportCommand.Execute(null);

            AgentSessionData exported = new JsonAgentSessionRepository(exportPath).Load();
            Assert.AreEqual(2, exported.Projects.Count);
            Assert.AreEqual(1, exported.Tasks.Count);
            Assert.AreEqual(2, exported.Sessions.Count);
            Assert.AreEqual(0, repository.SaveAttempts);
            Assert.AreSame(selected, viewModel.SelectedProject);
            Assert.AreEqual(1, viewModel.Sessions.Count);
            StringAssert.Contains(viewModel.StatusMessage, "Backup export");
        }

        [TestMethod]
        public void ExportCommand_WhenDestinationFails_PreservesStateAndShowsFailure()
        {
            Directory.CreateDirectory(_directory);
            string parentFile = Path.Combine(_directory, "not-a-directory");
            File.WriteAllText(parentFile, "original");
            string exportPath = Path.Combine(parentFile, "export.json");
            AgentSessionData data = ValidData();
            var repository = new TrackingRepository(data);
            var dialog = new FakeFileDialogService { ExportPath = exportPath };
            var viewModel = new MainWindowViewModel(repository, dialog, null)
            {
                SelectedProject = data.Projects[0]
            };

            viewModel.ExportCommand.Execute(null);

            Assert.AreEqual("original", File.ReadAllText(parentFile));
            Assert.AreEqual(0, repository.SaveAttempts);
            Assert.AreSame(data.Projects[0], viewModel.SelectedProject);
            StringAssert.Contains(viewModel.StatusMessage, "failed");
        }

        [TestMethod]
        public void ExportCommand_WhenOfficialStoragePathSelected_RejectsWithoutWriting()
        {
            Directory.CreateDirectory(_directory);
            string officialPath = Path.Combine(_directory, "sessions.json");
            File.WriteAllText(officialPath, "official bytes");
            var repository = new TrackingRepository(ValidData());
            var dialog = new FakeFileDialogService { ExportPath = officialPath };
            var viewModel = new MainWindowViewModel(repository, dialog, officialPath);

            viewModel.ExportCommand.Execute(null);

            Assert.AreEqual("official bytes", File.ReadAllText(officialPath));
            Assert.AreEqual(0, repository.SaveAttempts);
            StringAssert.Contains(viewModel.StatusMessage, "official");
        }

        private static void AssertInvalid(Action<AgentSessionData> mutate, string messagePart)
        {
            AgentSessionData candidate = ValidData();
            mutate(candidate);
            try
            {
                AgentSessionDataValidator.ValidateForImport(candidate);
                Assert.Fail("Expected import validation to reject the candidate.");
            }
            catch (ArgumentException exception)
            {
                StringAssert.Contains(exception.Message, messagePart);
            }
        }

        private static void AssertUnchanged(
            MainWindowViewModel viewModel,
            TrackingRepository repository,
            AgentProject oldProject,
            int expectedSaveAttempts)
        {
            Assert.AreEqual(expectedSaveAttempts, repository.SaveAttempts);
            Assert.AreSame(oldProject, viewModel.Projects.Single());
            Assert.AreSame(oldProject, viewModel.SelectedProject);
            Assert.AreEqual("Codex", viewModel.SelectedAgentFilter.AgentName);
            Assert.AreEqual(AgentSessionResult.Failed, viewModel.SelectedResultFilter.Result);
            Assert.AreEqual(1, viewModel.TotalSessions);
            Assert.AreEqual(1, viewModel.FailedSessions);
        }

        private static AgentSessionData ValidData()
        {
            AgentProject project = Project("Valid project");
            AgentTask task = Task(project.Id, "Valid task");
            AgentSessionData data = Data(project);
            data.Tasks.Add(task);
            data.Sessions.Add(Session(project.Id, task.Id, "Codex", AgentSessionResult.Succeeded));
            return data;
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
                Status = AgentTaskStatus.Planned,
                CreatedAt = DateTime.UtcNow
            };
        }

        private static AgentProject ProjectWithId(Guid id, string name)
        {
            AgentProject project = Project(name);
            project.Id = id;
            return project;
        }

        private static AgentTask TaskWithId(Guid id, Guid projectId, string title)
        {
            AgentTask task = Task(projectId, title);
            task.Id = id;
            return task;
        }

        private static AgentSessionRecord SessionWithId(Guid id, Guid projectId, Guid taskId)
        {
            AgentSessionRecord session = Session(projectId, taskId, "Codex", AgentSessionResult.Succeeded);
            session.Id = id;
            return session;
        }

        private static AgentSessionRecord Session(
            Guid projectId,
            Guid taskId,
            string agentName,
            AgentSessionResult result)
        {
            return new AgentSessionRecord
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                TaskId = taskId,
                AgentName = agentName,
                Model = "GPT-5",
                StartedAt = DateTime.UtcNow,
                Result = result
            };
        }

        private sealed class FakeFileDialogService : IFileDialogService
        {
            public string ImportPath { get; set; }

            public string ExportPath { get; set; }

            public int ImportCalls { get; private set; }

            public int ExportCalls { get; private set; }

            public Exception ImportException { get; set; }

            public Exception ExportException { get; set; }

            public string SelectImportPath()
            {
                ImportCalls++;
                if (ImportException != null)
                {
                    throw ImportException;
                }

                return ImportPath;
            }

            public string SelectExportPath()
            {
                ExportCalls++;
                if (ExportException != null)
                {
                    throw ExportException;
                }

                return ExportPath;
            }

            public string SelectGitRepositoryPath()
            {
                return null;
            }

            public string SelectAgentTracePath()
            {
                return null;
            }
        }

        private sealed class TrackingRepository : IAgentSessionRepository
        {
            private readonly AgentSessionData _data;

            public TrackingRepository(AgentSessionData data)
            {
                _data = data;
            }

            public Action<AgentSessionData> BeforeSave { get; set; }

            public int SaveAttempts { get; private set; }

            public AgentSessionData LastSaved { get; private set; }

            public Exception SaveException { get; set; }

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

                LastSaved = data;
            }
        }
    }
}
