using System;
using System.IO;
using System.Linq;
using AgentSessionTracker.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AgentSessionTracker.Tests
{
    [TestClass]
    public class JsonAgentSessionRepositoryTests
    {
        private string _testDirectory;
        private string _storagePath;

        [TestInitialize]
        public void Initialize()
        {
            _testDirectory = Path.Combine(Path.GetTempPath(), "AgentSessionTracker.Tests", Guid.NewGuid().ToString("N"));
            _storagePath = Path.Combine(_testDirectory, "sessions.json");
        }

        [TestCleanup]
        public void Cleanup()
        {
            if (Directory.Exists(_testDirectory))
            {
                Directory.Delete(_testDirectory, true);
            }
        }

        [TestMethod]
        public void Load_WhenFileDoesNotExist_ReturnsEmptyData()
        {
            var repository = new JsonAgentSessionRepository(_storagePath);

            AgentSessionData data = repository.Load();

            Assert.IsNotNull(data);
            Assert.AreEqual(0, data.Projects.Count);
            Assert.AreEqual(0, data.Tasks.Count);
            Assert.AreEqual(0, data.Sessions.Count);
            Assert.IsFalse(File.Exists(_storagePath));
        }

        [TestMethod]
        public void LoadExisting_WhenFileDoesNotExist_ThrowsInsteadOfReturningEmptyData()
        {
            Directory.CreateDirectory(_testDirectory);
            var repository = new JsonAgentSessionRepository(_storagePath);

            Exception loadException = null;
            try
            {
                repository.LoadExisting();
            }
            catch (Exception caught)
            {
                loadException = caught;
            }

            Assert.IsInstanceOfType(loadException, typeof(FileNotFoundException));
        }

        [TestMethod]
        public void SaveThenLoad_RestoresRequiredProjectTaskAndSessionFields()
        {
            var projectId = Guid.NewGuid();
            var taskId = Guid.NewGuid();
            var sessionId = Guid.NewGuid();
            var startedAt = new DateTime(2026, 9, 14, 6, 30, 0, DateTimeKind.Utc);
            var endedAt = startedAt.AddMinutes(25);
            var data = new AgentSessionData();
            data.Projects.Add(new AgentProject
            {
                Id = projectId,
                Name = "Agent Session Tracker",
                Description = "Track local agent work",
                Status = ProjectStatus.Active,
                CreatedAt = startedAt.AddDays(-1),
                RepositoryIdentity = @"D:\Code\AgentSessionTracker"
            });
            data.Tasks.Add(new AgentTask
            {
                Id = taskId,
                ProjectId = projectId,
                Title = "Core persistence",
                Description = "Persist sessions as JSON",
                Status = AgentTaskStatus.Completed,
                CreatedAt = startedAt.AddHours(-1),
                CompletedAt = endedAt
            });
            data.Sessions.Add(new AgentSessionRecord
            {
                Id = sessionId,
                ProjectId = projectId,
                TaskId = taskId,
                AgentName = "Codex",
                Model = "GPT-5",
                Branch = "codex/task-001-core-persistence",
                CommitHash = "0123456789abcdef",
                StartedAt = startedAt,
                EndedAt = endedAt,
                Result = AgentSessionResult.Succeeded,
                Summary = "Added tested JSON persistence.",
                TaskTitleSnapshot = "Core persistence",
                RepositoryIdentity = @"D:\Code\AgentSessionTracker",
                GitAuthor = "Test Author"
            });
            var repository = new JsonAgentSessionRepository(_storagePath);

            repository.Save(new AgentSessionData());
            repository.Save(data);
            AgentSessionData loaded = repository.Load();

            Assert.AreEqual(1, loaded.Projects.Count);
            Assert.AreEqual(projectId, loaded.Projects[0].Id);
            Assert.AreEqual("Agent Session Tracker", loaded.Projects[0].Name);
            Assert.AreEqual("Track local agent work", loaded.Projects[0].Description);
            Assert.AreEqual(ProjectStatus.Active, loaded.Projects[0].Status);
            Assert.AreEqual(startedAt.AddDays(-1), loaded.Projects[0].CreatedAt);
            Assert.AreEqual(@"D:\Code\AgentSessionTracker", loaded.Projects[0].RepositoryIdentity);

            Assert.AreEqual(1, loaded.Tasks.Count);
            Assert.AreEqual(taskId, loaded.Tasks[0].Id);
            Assert.AreEqual(projectId, loaded.Tasks[0].ProjectId);
            Assert.AreEqual("Core persistence", loaded.Tasks[0].Title);
            Assert.AreEqual("Persist sessions as JSON", loaded.Tasks[0].Description);
            Assert.AreEqual(AgentTaskStatus.Completed, loaded.Tasks[0].Status);
            Assert.AreEqual(startedAt.AddHours(-1), loaded.Tasks[0].CreatedAt);
            Assert.AreEqual(endedAt, loaded.Tasks[0].CompletedAt);

            Assert.AreEqual(1, loaded.Sessions.Count);
            Assert.AreEqual(sessionId, loaded.Sessions[0].Id);
            Assert.AreEqual(projectId, loaded.Sessions[0].ProjectId);
            Assert.AreEqual(taskId, loaded.Sessions[0].TaskId);
            Assert.AreEqual("Codex", loaded.Sessions[0].AgentName);
            Assert.AreEqual("GPT-5", loaded.Sessions[0].Model);
            Assert.AreEqual("codex/task-001-core-persistence", loaded.Sessions[0].Branch);
            Assert.AreEqual("0123456789abcdef", loaded.Sessions[0].CommitHash);
            Assert.AreEqual(startedAt, loaded.Sessions[0].StartedAt);
            Assert.AreEqual(endedAt, loaded.Sessions[0].EndedAt);
            Assert.AreEqual(AgentSessionResult.Succeeded, loaded.Sessions[0].Result);
            Assert.AreEqual("Added tested JSON persistence.", loaded.Sessions[0].Summary);
            Assert.AreEqual("Core persistence", loaded.Sessions[0].TaskTitleSnapshot);
            Assert.AreEqual(@"D:\Code\AgentSessionTracker", loaded.Sessions[0].RepositoryIdentity);
            Assert.AreEqual("Test Author", loaded.Sessions[0].GitAuthor);
        }

        [TestMethod]
        public void SaveThenLoad_RestoresUnlinkedSessionAndTaskSnapshot()
        {
            Guid projectId = Guid.NewGuid();
            var data = new AgentSessionData();
            data.Sessions.Add(new AgentSessionRecord
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                TaskId = Guid.Empty,
                TaskTitleSnapshot = "Deleted task",
                AgentName = "Codex",
                Model = "GPT-5",
                StartedAt = DateTime.UtcNow,
                Result = AgentSessionResult.Succeeded
            });
            var repository = new JsonAgentSessionRepository(_storagePath);

            repository.Save(data);
            AgentSessionRecord loaded = repository.Load().Sessions[0];

            Assert.AreEqual(Guid.Empty, loaded.TaskId);
            Assert.AreEqual("Deleted task", loaded.TaskTitleSnapshot);
        }

        [TestMethod]
        public void SaveThenLoad_RoundTripsTraceMetadataAndEventReceipts()
        {
            Guid projectId = Guid.NewGuid();
            Guid taskId = Guid.NewGuid();
            var data = new AgentSessionData();
            data.Projects.Add(new AgentProject
            {
                Id = projectId,
                Name = "Trace project",
                RepositoryIdentity = "repo/trace",
                Status = ProjectStatus.Active,
                CreatedAt = DateTime.UtcNow
            });
            data.Tasks.Add(new AgentTask
            {
                Id = taskId,
                ProjectId = projectId,
                Title = "Trace task",
                TraceTaskId = "task/trace",
                Status = AgentTaskStatus.InProgress,
                CreatedAt = DateTime.UtcNow
            });
            data.Sessions.Add(new AgentSessionRecord
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                TaskId = taskId,
                AgentName = "Explorer",
                AgentRole = AgentRole.Explorer,
                Model = string.Empty,
                Branch = "codex/trace",
                CommitHash = "abc123",
                StartedAt = DateTime.UtcNow,
                EndedAt = DateTime.UtcNow.AddMinutes(1),
                Result = AgentSessionResult.Failed,
                SourceType = SessionSourceType.AgentTrace,
                TraceRunId = "run/child",
                ParentRunId = "run/main",
                ConversationId = "conversation/1",
                Summary = "summary",
                Error = "error"
            });
            data.Sessions.Add(new AgentSessionRecord
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                TaskId = taskId,
                AgentName = "Main",
                AgentRole = AgentRole.Main,
                Model = "gpt-test",
                StartedAt = DateTime.UtcNow,
                Result = AgentSessionResult.InProgress,
                SourceType = SessionSourceType.AgentTrace,
                TraceRunId = "run/main"
            });
            data.ProcessedTraceEvents.Add(new AgentTraceEventReceipt
            {
                EventId = "event/1",
                Fingerprint = "fingerprint",
                ProjectIdentity = "repo/trace",
                RunId = "run/child"
            });
            var repository = new JsonAgentSessionRepository(_storagePath);

            repository.Save(data);
            AgentSessionData loaded = repository.Load();

            AgentSessionRecord child = loaded.Sessions[0];
            Assert.AreEqual(SessionSourceType.AgentTrace, child.SourceType);
            Assert.AreEqual(AgentRole.Explorer, child.AgentRole);
            Assert.AreEqual("run/child", child.TraceRunId);
            Assert.AreEqual("run/main", child.ParentRunId);
            Assert.AreEqual("conversation/1", child.ConversationId);
            Assert.AreEqual("error", child.Error);
            Assert.AreEqual("task/trace", loaded.Tasks.Single().TraceTaskId);
            Assert.AreEqual(1, loaded.ProcessedTraceEvents.Count);
            Assert.AreEqual("event/1", loaded.ProcessedTraceEvents[0].EventId);
            Assert.AreEqual("fingerprint", loaded.ProcessedTraceEvents[0].Fingerprint);
        }

        [TestMethod]
        public void Load_LegacyJsonWithoutTaskSnapshot_RemainsCompatible()
        {
            Guid projectId = Guid.NewGuid();
            Guid taskId = Guid.NewGuid();
            string json = "{\"Projects\":[],\"Tasks\":[],\"Sessions\":[{" +
                "\"Id\":\"" + Guid.NewGuid() + "\"," +
                "\"ProjectId\":\"" + projectId + "\"," +
                "\"TaskId\":\"" + taskId + "\"," +
                "\"AgentName\":\"Codex\",\"Model\":\"GPT-5\"," +
                "\"StartedAt\":\"\\/Date(1789372800000)\\/\",\"Result\":1}]}";
            Directory.CreateDirectory(_testDirectory);
            File.WriteAllText(_storagePath, json);
            var repository = new JsonAgentSessionRepository(_storagePath);

            AgentSessionRecord loaded = repository.Load().Sessions[0];

            Assert.AreEqual(taskId, loaded.TaskId);
            Assert.IsNull(loaded.TaskTitleSnapshot);
            Assert.IsNull(loaded.RepositoryIdentity);
            Assert.IsNull(loaded.GitAuthor);
            Assert.AreEqual(SessionSourceType.Manual, loaded.SourceType);
            Assert.AreEqual(AgentRole.Other, loaded.AgentRole);
            Assert.IsNull(loaded.TraceRunId);
            Assert.IsNotNull(repository.Load().ProcessedTraceEvents);
            Assert.AreEqual(0, repository.Load().ProcessedTraceEvents.Count);
        }

        [TestMethod]
        public void Load_WhenJsonIsInvalid_ThrowsControlledErrorAndPreservesFile()
        {
            const string invalidJson = "{ this is not valid JSON";
            Directory.CreateDirectory(_testDirectory);
            File.WriteAllText(_storagePath, invalidJson);
            var repository = new JsonAgentSessionRepository(_storagePath);

            AgentSessionDataException exception = null;
            try
            {
                repository.Load();
            }
            catch (AgentSessionDataException caught)
            {
                exception = caught;
            }

            Assert.IsNotNull(exception, "Invalid JSON should produce a controlled data exception.");
            StringAssert.Contains(exception.Message, "could not be read");
            Assert.AreEqual(_storagePath, exception.StoragePath);
            Assert.AreEqual(invalidJson, File.ReadAllText(_storagePath));
        }

        [TestMethod]
        public void Save_WhenDataIsInvalid_PreservesExistingFile()
        {
            var repository = new JsonAgentSessionRepository(_storagePath);
            var originalData = new AgentSessionData();
            originalData.Projects.Add(new AgentProject
            {
                Id = Guid.NewGuid(),
                Name = "Existing project",
                Status = ProjectStatus.Active,
                CreatedAt = new DateTime(2026, 9, 14, 7, 0, 0, DateTimeKind.Utc)
            });
            repository.Save(originalData);
            string originalJson = File.ReadAllText(_storagePath);
            var invalidData = new AgentSessionData();
            invalidData.Projects.Add(new AgentProject
            {
                Id = Guid.NewGuid(),
                Name = "Invalid project",
                Status = (ProjectStatus)999,
                CreatedAt = DateTime.UtcNow
            });

            Exception saveException = null;
            try
            {
                repository.Save(invalidData);
            }
            catch (Exception caught)
            {
                saveException = caught;
            }

            Assert.IsNotNull(saveException, "Invalid enum data should be rejected.");
            Assert.AreEqual(originalJson, File.ReadAllText(_storagePath));
            Assert.AreEqual("Existing project", repository.Load().Projects[0].Name);
        }

        [TestMethod]
        public void Save_WhenAtomicReplaceFails_PreservesOriginalAndRemovesTemporaryFile()
        {
            var repository = new JsonAgentSessionRepository(_storagePath);
            var originalData = new AgentSessionData();
            originalData.Projects.Add(new AgentProject
            {
                Id = Guid.NewGuid(),
                Name = "Original",
                Status = ProjectStatus.Active,
                CreatedAt = DateTime.UtcNow
            });
            repository.Save(originalData);
            string originalJson = File.ReadAllText(_storagePath);
            var replacementData = new AgentSessionData();
            replacementData.Projects.Add(new AgentProject
            {
                Id = Guid.NewGuid(),
                Name = "Replacement",
                Status = ProjectStatus.Active,
                CreatedAt = DateTime.UtcNow
            });

            Exception saveException = null;
            using (new FileStream(_storagePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                try
                {
                    repository.Save(replacementData);
                }
                catch (Exception caught)
                {
                    saveException = caught;
                }
            }

            Assert.IsNotNull(saveException, "Replacing a locked destination should fail.");
            Assert.AreEqual(originalJson, File.ReadAllText(_storagePath));
            Assert.AreEqual(0, Directory.GetFiles(_testDirectory, "sessions.json.*.tmp").Length);
        }
    }
}
