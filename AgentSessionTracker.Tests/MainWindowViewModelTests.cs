using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Input;
using AgentSessionTracker.Core;
using AgentSessionTracker.Wpf.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AgentSessionTracker.Tests
{
    [TestClass]
    public class MainWindowViewModelTests
    {
        [TestMethod]
        public void AddProject_TrimsNameUsesInitialStatusSelectsAndSaves()
        {
            var repository = new FakeAgentSessionRepository(new AgentSessionData());
            var viewModel = new MainWindowViewModel(repository);
            DateTime before = DateTime.UtcNow;
            viewModel.NewProjectName = "  Alpha  ";

            viewModel.AddProjectCommand.Execute(null);

            DateTime after = DateTime.UtcNow;
            Assert.AreEqual(1, viewModel.Projects.Count);
            AgentProject project = viewModel.Projects[0];
            Assert.AreEqual("Alpha", project.Name);
            Assert.AreEqual(ProjectStatus.Active, project.Status);
            Assert.AreNotEqual(Guid.Empty, project.Id);
            Assert.IsTrue(project.CreatedAt >= before && project.CreatedAt <= after);
            Assert.AreSame(project, viewModel.SelectedProject);
            Assert.AreEqual(string.Empty, viewModel.NewProjectName);
            Assert.AreEqual(1, repository.SaveCount);
            Assert.AreSame(project, repository.LastSaved.Projects[0]);
        }

        [TestMethod]
        public void AddProject_RejectsBlankAndCaseInsensitiveDuplicateWithoutSaving()
        {
            var data = new AgentSessionData();
            data.Projects.Add(Project("Alpha"));
            var repository = new FakeAgentSessionRepository(data);
            var viewModel = new MainWindowViewModel(repository);

            viewModel.NewProjectName = "   ";
            viewModel.AddProjectCommand.Execute(null);
            StringAssert.Contains(viewModel.ErrorMessage, "name");

            viewModel.NewProjectName = " alpha ";
            viewModel.AddProjectCommand.Execute(null);

            Assert.AreEqual(1, viewModel.Projects.Count);
            Assert.AreEqual(0, repository.SaveAttempts);
            StringAssert.Contains(viewModel.ErrorMessage, "already exists");
        }

        [TestMethod]
        public void SelectingProject_ShowsOnlyItsTasksAndNoSelectionShowsNone()
        {
            AgentProject first = Project("First");
            AgentProject second = Project("Second");
            AgentTask firstTask = Task(first.Id, "First task");
            AgentTask secondTask = Task(second.Id, "Second task");
            var data = Data(first, second);
            data.Tasks.Add(firstTask);
            data.Tasks.Add(secondTask);
            var viewModel = new MainWindowViewModel(new FakeAgentSessionRepository(data));

            Assert.AreEqual(0, viewModel.Tasks.Count);
            viewModel.SelectedProject = first;
            Assert.AreEqual(1, viewModel.Tasks.Count);
            Assert.AreSame(firstTask, viewModel.Tasks[0]);

            viewModel.SelectedProject = second;
            Assert.AreEqual(1, viewModel.Tasks.Count);
            Assert.AreSame(secondTask, viewModel.Tasks[0]);

            viewModel.SelectedProject = null;
            Assert.AreEqual(0, viewModel.Tasks.Count);
        }

        [TestMethod]
        public void DeleteProject_RemovesItsTasksAndSessionsOnlyAndSaves()
        {
            AgentProject first = Project("First");
            AgentProject second = Project("Second");
            AgentTask firstTask = Task(first.Id, "First task");
            AgentTask secondTask = Task(second.Id, "Second task");
            AgentSessionRecord firstSession = Session(first.Id, firstTask.Id);
            AgentSessionRecord secondSession = Session(second.Id, secondTask.Id);
            var data = Data(first, second);
            data.Tasks.AddRange(new[] { firstTask, secondTask });
            data.Sessions.AddRange(new[] { firstSession, secondSession });
            var repository = new FakeAgentSessionRepository(data);
            var viewModel = new MainWindowViewModel(repository) { SelectedProject = first };

            viewModel.DeleteProjectCommand.Execute(null);

            Assert.AreEqual(1, viewModel.Projects.Count);
            Assert.AreSame(second, viewModel.Projects[0]);
            Assert.IsNull(viewModel.SelectedProject);
            Assert.AreEqual(0, viewModel.Tasks.Count);
            Assert.AreEqual(1, repository.SaveCount);
            Assert.AreSame(second, repository.LastSaved.Projects[0]);
            Assert.AreSame(secondTask, repository.LastSaved.Tasks[0]);
            Assert.AreSame(secondSession, repository.LastSaved.Sessions[0]);
        }

        [TestMethod]
        public void AddTask_TrimsTitleUsesPlannedStatusAndSaves()
        {
            AgentProject project = Project("Alpha");
            var repository = new FakeAgentSessionRepository(Data(project));
            var viewModel = new MainWindowViewModel(repository) { SelectedProject = project };
            DateTime before = DateTime.UtcNow;
            viewModel.NewTaskTitle = "  Build UI  ";

            viewModel.AddTaskCommand.Execute(null);

            DateTime after = DateTime.UtcNow;
            Assert.AreEqual(1, viewModel.Tasks.Count);
            AgentTask task = viewModel.Tasks[0];
            Assert.AreEqual("Build UI", task.Title);
            Assert.AreEqual(project.Id, task.ProjectId);
            Assert.AreEqual(AgentTaskStatus.Planned, task.Status);
            Assert.AreNotEqual(Guid.Empty, task.Id);
            Assert.IsTrue(task.CreatedAt >= before && task.CreatedAt <= after);
            Assert.AreSame(task, viewModel.SelectedTask);
            Assert.AreEqual(string.Empty, viewModel.NewTaskTitle);
            Assert.AreEqual(1, repository.SaveCount);
            Assert.AreSame(task, repository.LastSaved.Tasks[0]);
        }

        [TestMethod]
        public void AddTask_RejectsMissingProjectAndBlankTitleWithoutSaving()
        {
            AgentProject project = Project("Alpha");
            var repository = new FakeAgentSessionRepository(Data(project));
            var viewModel = new MainWindowViewModel(repository) { NewTaskTitle = "Task" };

            Assert.IsFalse(viewModel.AddTaskCommand.CanExecute(null));
            viewModel.AddTaskCommand.Execute(null);
            Assert.AreEqual(0, repository.SaveAttempts);

            viewModel.SelectedProject = project;
            viewModel.NewTaskTitle = "  ";
            viewModel.AddTaskCommand.Execute(null);

            Assert.AreEqual(0, viewModel.Tasks.Count);
            Assert.AreEqual(0, repository.SaveAttempts);
            StringAssert.Contains(viewModel.ErrorMessage, "title");
        }

        [TestMethod]
        public void DeleteTask_RequiresSelectionThenRemovesAndSavesOnce()
        {
            AgentProject project = Project("Alpha");
            AgentTask task = Task(project.Id, "Task");
            AgentSessionRecord session = Session(project.Id, task.Id);
            var data = Data(project);
            data.Tasks.Add(task);
            data.Sessions.Add(session);
            var repository = new FakeAgentSessionRepository(data);
            var viewModel = new MainWindowViewModel(repository) { SelectedProject = project };

            Assert.IsFalse(viewModel.DeleteTaskCommand.CanExecute(null));
            viewModel.DeleteTaskCommand.Execute(null);
            Assert.AreEqual(0, repository.SaveAttempts);

            viewModel.SelectedTask = task;
            viewModel.DeleteTaskCommand.Execute(null);

            Assert.AreEqual(0, viewModel.Tasks.Count);
            Assert.IsNull(viewModel.SelectedTask);
            Assert.AreEqual(1, repository.SaveCount);
            Assert.AreEqual(0, repository.LastSaved.Tasks.Count);
            Assert.AreEqual(1, repository.LastSaved.Sessions.Count);
            Assert.AreEqual(Guid.Empty, repository.LastSaved.Sessions[0].TaskId);
        }

        [TestMethod]
        public void Commands_AreICommandAndSelectionControlsAvailability()
        {
            AgentProject project = Project("Alpha");
            AgentTask task = Task(project.Id, "Task");
            var data = Data(project);
            data.Tasks.Add(task);
            var viewModel = new MainWindowViewModel(new FakeAgentSessionRepository(data));

            Assert.IsInstanceOfType(viewModel.AddProjectCommand, typeof(ICommand));
            Assert.IsInstanceOfType(viewModel.DeleteProjectCommand, typeof(ICommand));
            Assert.IsInstanceOfType(viewModel.AddTaskCommand, typeof(ICommand));
            Assert.IsInstanceOfType(viewModel.DeleteTaskCommand, typeof(ICommand));
            Assert.IsFalse(viewModel.DeleteProjectCommand.CanExecute(null));
            Assert.IsFalse(viewModel.AddTaskCommand.CanExecute(null));

            viewModel.SelectedProject = project;
            Assert.IsTrue(viewModel.DeleteProjectCommand.CanExecute(null));
            Assert.IsTrue(viewModel.AddTaskCommand.CanExecute(null));
            Assert.IsFalse(viewModel.DeleteTaskCommand.CanExecute(null));

            viewModel.SelectedTask = task;
            Assert.IsTrue(viewModel.DeleteTaskCommand.CanExecute(null));
        }

        [TestMethod]
        public void AddProject_WhenSaveFails_KeepsStateAndShowsMessage()
        {
            var repository = FailingRepository(new AgentSessionData());
            var viewModel = new MainWindowViewModel(repository) { NewProjectName = "Alpha" };

            viewModel.AddProjectCommand.Execute(null);

            Assert.AreEqual(0, viewModel.Projects.Count);
            Assert.AreEqual("Alpha", viewModel.NewProjectName);
            Assert.AreEqual(1, repository.SaveAttempts);
            StringAssert.Contains(viewModel.ErrorMessage, "could not be saved");
        }

        [TestMethod]
        public void DeleteProject_WhenSaveFails_KeepsCascadeDataAndSelection()
        {
            AgentProject project = Project("Alpha");
            AgentTask task = Task(project.Id, "Task");
            var data = Data(project);
            data.Tasks.Add(task);
            data.Sessions.Add(Session(project.Id, task.Id));
            var repository = FailingRepository(data);
            var viewModel = new MainWindowViewModel(repository) { SelectedProject = project };

            viewModel.DeleteProjectCommand.Execute(null);

            Assert.AreEqual(1, viewModel.Projects.Count);
            Assert.AreEqual(1, viewModel.Tasks.Count);
            Assert.AreSame(project, viewModel.SelectedProject);
            Assert.AreEqual(1, data.Tasks.Count);
            Assert.AreEqual(1, data.Sessions.Count);
            StringAssert.Contains(viewModel.ErrorMessage, "could not be saved");
        }

        [TestMethod]
        public void AddTask_WhenSaveFails_KeepsStateAndInput()
        {
            AgentProject project = Project("Alpha");
            var repository = FailingRepository(Data(project));
            var viewModel = new MainWindowViewModel(repository)
            {
                SelectedProject = project,
                NewTaskTitle = "Task"
            };

            viewModel.AddTaskCommand.Execute(null);

            Assert.AreEqual(0, viewModel.Tasks.Count);
            Assert.AreEqual("Task", viewModel.NewTaskTitle);
            StringAssert.Contains(viewModel.ErrorMessage, "could not be saved");
        }

        [TestMethod]
        public void DeleteTask_WhenSaveFails_KeepsStateAndSelection()
        {
            AgentProject project = Project("Alpha");
            AgentTask task = Task(project.Id, "Task");
            var data = Data(project);
            data.Tasks.Add(task);
            var repository = FailingRepository(data);
            var viewModel = new MainWindowViewModel(repository)
            {
                SelectedProject = project,
                SelectedTask = task
            };

            viewModel.DeleteTaskCommand.Execute(null);

            Assert.AreEqual(1, viewModel.Tasks.Count);
            Assert.AreSame(task, viewModel.SelectedTask);
            StringAssert.Contains(viewModel.ErrorMessage, "could not be saved");
        }

        [TestMethod]
        public void LoadFailure_DisablesAllMutationsAndNeverAttemptsSave()
        {
            var repository = new FakeAgentSessionRepository(new AgentSessionData())
            {
                LoadException = new IOException("File is unavailable")
            };
            var viewModel = new MainWindowViewModel(repository);
            AgentProject detachedProject = Project("Detached");
            viewModel.SelectedProject = detachedProject;
            viewModel.SelectedTask = Task(detachedProject.Id, "Detached task");
            viewModel.NewProjectName = "New project";
            viewModel.NewTaskTitle = "New task";

            Assert.IsFalse(viewModel.AddProjectCommand.CanExecute(null));
            Assert.IsFalse(viewModel.DeleteProjectCommand.CanExecute(null));
            Assert.IsFalse(viewModel.AddTaskCommand.CanExecute(null));
            Assert.IsFalse(viewModel.DeleteTaskCommand.CanExecute(null));
            Assert.IsFalse(viewModel.AddSessionCommand.CanExecute(null));
            viewModel.AddProjectCommand.Execute(null);
            viewModel.DeleteProjectCommand.Execute(null);
            viewModel.AddTaskCommand.Execute(null);
            viewModel.DeleteTaskCommand.Execute(null);
            viewModel.AddSessionCommand.Execute(null);

            Assert.AreEqual(0, repository.SaveAttempts);
            Assert.AreEqual(0, viewModel.Projects.Count);
            Assert.AreEqual(0, viewModel.Tasks.Count);
            StringAssert.Contains(viewModel.ErrorMessage, "could not be loaded");
        }

        private static FakeAgentSessionRepository FailingRepository(AgentSessionData data)
        {
            return new FakeAgentSessionRepository(data)
            {
                SaveException = new IOException("Disk unavailable")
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

        private static AgentSessionRecord Session(Guid projectId, Guid taskId)
        {
            return new AgentSessionRecord
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                TaskId = taskId,
                AgentName = "Codex",
                StartedAt = DateTime.UtcNow,
                Result = AgentSessionResult.Succeeded
            };
        }

        private sealed class FakeAgentSessionRepository : IAgentSessionRepository
        {
            private readonly AgentSessionData _data;

            public FakeAgentSessionRepository(AgentSessionData data)
            {
                _data = data;
            }

            public Exception SaveException { get; set; }

            public Exception LoadException { get; set; }

            public int SaveAttempts { get; private set; }

            public int SaveCount { get; private set; }

            public AgentSessionData LastSaved { get; private set; }

            public AgentSessionData Load()
            {
                if (LoadException != null)
                {
                    throw LoadException;
                }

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
