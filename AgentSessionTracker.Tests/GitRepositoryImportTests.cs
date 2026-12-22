using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using AgentSessionTracker.Core;
using AgentSessionTracker.Wpf.Services;
using AgentSessionTracker.Wpf.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AgentSessionTracker.Tests
{
    [TestClass]
    public class GitRepositoryImportTests
    {
        [TestMethod]
        public void Prepare_WhenHistoryIsValid_BuildsPreviewAndCandidateFromReliableFields()
        {
            string identity = Path.GetFullPath(".");
            const string hash = "0123456789abcdef0123456789abcdef01234567";
            const string message = "修正 parser | quotes \" ' % & < > \u001e\n\n保留完整訊息";
            var runner = new FakeGitCommandRunner(
                new GitCommandResult(0, "false\n", string.Empty),
                new GitCommandResult(0, identity + "\n", string.Empty),
                new GitCommandResult(
                    0,
                    hash + "\0王小明\0" +
                    "2026-09-14T10:30:45+08:00\0" + message + "\n\0",
                    string.Empty));
            var service = new GitImportService(runner);

            GitImportPlan plan = service.Prepare(identity, new AgentSessionData());

            Assert.AreEqual(new DirectoryInfo(identity).Name, plan.RepositoryName);
            Assert.AreEqual(identity, plan.RepositoryIdentity);
            Assert.AreEqual(1, plan.Commits.Count);
            Assert.AreEqual(hash, plan.Commits[0].Hash);
            Assert.AreEqual(message, plan.Commits[0].Message);
            Assert.AreEqual("王小明", plan.Commits[0].Author);
            Assert.AreEqual(
                new DateTime(2026, 9, 14, 2, 30, 45, DateTimeKind.Utc),
                plan.Commits[0].TimestampUtc);
            Assert.AreEqual(1, plan.CandidateData.Projects.Count);
            Assert.AreEqual(1, plan.CandidateData.Tasks.Count);
            Assert.AreEqual(1, plan.CandidateData.Sessions.Count);
            Assert.AreEqual("Unknown", plan.CandidateData.Sessions.Single().AgentName);
            Assert.AreEqual(hash, plan.CandidateData.Sessions.Single().CommitHash);
            Assert.AreEqual(identity, plan.CandidateData.Sessions.Single().RepositoryIdentity);
            Assert.AreEqual("王小明", plan.CandidateData.Sessions.Single().GitAuthor);
            Assert.AreEqual(SessionSourceType.GitHistory, plan.CandidateData.Sessions.Single().SourceType);
        }

        [TestMethod]
        public void Prepare_UsesSafeReadOnlyArgumentListsAndRejectsGitOrParseFailures()
        {
            string selectedPath = Path.Combine(Path.GetFullPath("."), "folder with spaces & 中文");
            string identity = Path.GetFullPath(".");
            var runner = new FakeGitCommandRunner(
                new GitCommandResult(0, "false", string.Empty),
                new GitCommandResult(0, identity, string.Empty),
                new GitCommandResult(0, string.Empty, string.Empty));

            new GitImportService(runner).Prepare(selectedPath, new AgentSessionData());

            CollectionAssert.Contains(runner.Calls[0].ToArray(), selectedPath);
            Assert.AreEqual(1, runner.Calls[0].Count(argument => argument == selectedPath));
            CollectionAssert.Contains(runner.Calls[0].ToArray(), "rev-parse");
            CollectionAssert.Contains(runner.Calls[2].ToArray(), "log");
            Assert.IsFalse(runner.Calls.SelectMany(call => call).Any(argument =>
                string.Equals(argument, "commit", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(argument, "checkout", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(argument, "reset", StringComparison.OrdinalIgnoreCase)));

            AssertGitImportFails(new FakeGitCommandRunner(
                new GitCommandResult(128, string.Empty, "not a git repository")));
            AssertGitImportFails(new FakeGitCommandRunner(
                new GitCommandResult(0, "false", string.Empty),
                new GitCommandResult(0, identity, string.Empty),
                new GitCommandResult(1, "partial output", "log failed")));
            AssertGitImportFails(new FakeGitCommandRunner(
                new GitCommandResult(0, "false", string.Empty),
                new GitCommandResult(0, identity, string.Empty),
                new GitCommandResult(
                    0,
                    "0123456789abcdef0123456789abcdef01234567\0Author\0bad timestamp\0message\0",
                    string.Empty)));
            AssertGitImportFails(new FakeGitCommandRunner(
                new GitCommandResult(0, "false", string.Empty),
                new GitCommandResult(0, identity, string.Empty),
                new GitCommandResult(0, "short\0Author\02026-09-14T10:30:45Z\0message\0", string.Empty)));
        }

        [TestMethod]
        public void Prepare_ReimportSkipsSameIdentityAndHashButAddsOnlyNewCommit()
        {
            string identity = Path.GetFullPath(".");
            const string firstHash = "1111111111111111111111111111111111111111";
            const string secondHash = "2222222222222222222222222222222222222222";
            GitImportPlan first = Prepare(identity, History(firstHash, "first"), new AgentSessionData());

            GitImportPlan duplicate = Prepare(identity, History(firstHash, "first"), first.CandidateData);
            GitImportPlan incremental = Prepare(
                identity,
                History(secondHash, "second") + History(firstHash, "first"),
                first.CandidateData);

            Assert.AreEqual(0, duplicate.Commits.Count);
            Assert.AreEqual(1, duplicate.CandidateData.Projects.Count);
            Assert.AreEqual(1, duplicate.CandidateData.Tasks.Count);
            Assert.AreEqual(1, duplicate.CandidateData.Sessions.Count);
            Assert.AreEqual(1, incremental.Commits.Count);
            Assert.AreEqual(secondHash, incremental.Commits.Single().Hash);
            Assert.AreEqual(1, incremental.CandidateData.Projects.Count);
            Assert.AreEqual(2, incremental.CandidateData.Tasks.Count);
            Assert.AreEqual(2, incremental.CandidateData.Sessions.Count);
        }

        [TestMethod]
        public void Prepare_PreservesAgentTraceEventReceipts()
        {
            string identity = Path.GetFullPath(".");
            var current = new AgentSessionData();
            current.ProcessedTraceEvents.Add(new AgentTraceEventReceipt
            {
                EventId = "event/1",
                Fingerprint = "fingerprint",
                ProjectIdentity = "repo/trace",
                RunId = "run/1"
            });

            GitImportPlan plan = Prepare(identity, string.Empty, current);

            Assert.AreEqual(1, plan.CandidateData.ProcessedTraceEvents.Count);
            Assert.AreSame(current.ProcessedTraceEvents[0], plan.CandidateData.ProcessedTraceEvents[0]);
        }

        [TestMethod]
        public void ImportGitPreview_CancelDoesNotModifyFormalDataSelectionFiltersOrStatistics()
        {
            AgentProject existing = Project("Existing");
            AgentSessionData current = Data(existing);
            current.Sessions.Add(Session(existing.Id, "old", "Other", AgentSessionResult.Failed));
            AgentSessionData candidate = Data(existing, Project("Imported"));
            candidate.Sessions.AddRange(current.Sessions);
            GitImportPlan plan = Plan(candidate, "new");
            var repository = new TrackingRepository(current);
            var dialog = new FakeFileDialogService { GitRepositoryPath = @"D:\repo" };
            var viewModel = new MainWindowViewModel(
                repository,
                dialog,
                null,
                new FakeGitImportService(plan))
            {
                SelectedProject = existing
            };
            viewModel.SelectedAgentFilter = viewModel.AgentFilters.Single(option => option.AgentName == "Other");
            viewModel.SelectedResultFilter = viewModel.ResultFilters.Single(
                option => option.Result == AgentSessionResult.Failed);

            viewModel.ImportGitCommand.Execute(null);

            Assert.IsTrue(viewModel.HasGitImportPreview);
            Assert.AreEqual(0, repository.SaveAttempts);
            Assert.AreSame(existing, viewModel.Projects.Single());
            Assert.AreSame(existing, viewModel.SelectedProject);
            Assert.AreEqual("Other", viewModel.SelectedAgentFilter.AgentName);
            Assert.AreEqual(AgentSessionResult.Failed, viewModel.SelectedResultFilter.Result);
            Assert.AreEqual(1, viewModel.TotalSessions);
            Assert.AreEqual(1, viewModel.FailedSessions);
            Assert.IsFalse(viewModel.AddProjectCommand.CanExecute(null));
            Assert.IsFalse(viewModel.ImportCommand.CanExecute(null));
            Assert.IsFalse(viewModel.ImportGitCommand.CanExecute(null));

            viewModel.CancelGitImportCommand.Execute(null);

            Assert.IsFalse(viewModel.HasGitImportPreview);
            Assert.AreEqual(0, repository.SaveAttempts);
            Assert.AreSame(existing, viewModel.Projects.Single());
            Assert.AreSame(existing, viewModel.SelectedProject);
            Assert.AreEqual("Other", viewModel.SelectedAgentFilter.AgentName);
            Assert.AreEqual(AgentSessionResult.Failed, viewModel.SelectedResultFilter.Result);
            Assert.AreEqual(1, viewModel.TotalSessions);
            Assert.AreEqual(1, viewModel.FailedSessions);
            Assert.IsTrue(viewModel.AddProjectCommand.CanExecute(null));
            Assert.IsTrue(viewModel.ImportCommand.CanExecute(null));
            Assert.IsTrue(viewModel.ImportGitCommand.CanExecute(null));
        }

        [TestMethod]
        public void ConfirmGitImport_SavesBeforeApplyAndSaveFailurePreservesCurrentState()
        {
            AgentProject existing = Project("Existing");
            AgentProject imported = Project("Imported");
            AgentSessionData current = Data(existing);
            AgentSessionData candidate = Data(existing, imported);
            GitImportPlan plan = Plan(candidate, "new");
            var repository = new TrackingRepository(current);
            var viewModel = new MainWindowViewModel(
                repository,
                new FakeFileDialogService { GitRepositoryPath = @"D:\repo" },
                null,
                new FakeGitImportService(plan))
            {
                SelectedProject = existing
            };
            repository.BeforeSave = ignored =>
            {
                Assert.AreEqual(1, viewModel.Projects.Count);
                Assert.AreSame(existing, viewModel.SelectedProject);
            };

            viewModel.ImportGitCommand.Execute(null);
            repository.SaveException = new IOException("disk unavailable");
            viewModel.ConfirmGitImportCommand.Execute(null);

            Assert.AreEqual(1, repository.SaveAttempts);
            Assert.AreEqual(1, viewModel.Projects.Count);
            Assert.AreSame(existing, viewModel.SelectedProject);
            Assert.IsTrue(viewModel.HasGitImportPreview);

            repository.SaveException = null;
            viewModel.ConfirmGitImportCommand.Execute(null);

            Assert.AreEqual(2, repository.SaveAttempts);
            Assert.AreEqual(2, viewModel.Projects.Count);
            Assert.IsFalse(viewModel.HasGitImportPreview);
            StringAssert.Contains(viewModel.StatusMessage, "completed");
        }

        [TestMethod]
        public void ImportGit_WhenFolderSelectionIsCancelled_DoesNotReadOrChangeData()
        {
            AgentProject existing = Project("Existing");
            var repository = new TrackingRepository(Data(existing));
            var importer = new FakeGitImportService(null);
            var viewModel = new MainWindowViewModel(
                repository,
                new FakeFileDialogService(),
                null,
                importer)
            {
                SelectedProject = existing
            };

            viewModel.ImportGitCommand.Execute(null);

            Assert.AreEqual(0, importer.Calls);
            Assert.AreEqual(0, repository.SaveAttempts);
            Assert.AreSame(existing, viewModel.Projects.Single());
            Assert.AreSame(existing, viewModel.SelectedProject);
        }

        [TestMethod]
        public void ProcessReader_RealRepositoryPreservesSourceAndImportsUnicodeSpecialMessage()
        {
            string root = NewTemporaryDirectory("repo with spaces & 中文");
            try
            {
                InitializeRepository(root);
                const string message = "功能：安全匯入 | \"quotes\" % & <tag> \u001e";
                Commit(root, "first.txt", "content", message);
                Dictionary<string, string> before = SnapshotDirectory(root);

                GitImportPlan plan = new GitImportService(new ProcessGitCommandRunner())
                    .Prepare(root, new AgentSessionData());

                CollectionAssert.AreEquivalent(
                    before.Keys.ToArray(),
                    SnapshotDirectory(root).Keys.ToArray());
                AssertSnapshotsEqual(before, SnapshotDirectory(root));
                Assert.AreEqual(1, plan.Commits.Count);
                Assert.AreEqual(message, plan.Commits[0].Message);
                Assert.AreEqual("測試作者", plan.Commits[0].Author);
                Assert.IsTrue(plan.Commits[0].Hash.Length == 40 || plan.Commits[0].Hash.Length == 64);
                Assert.AreEqual(plan.Commits[0].Hash, plan.CandidateData.Sessions.Single().CommitHash);
            }
            finally
            {
                DeleteTemporaryDirectory(root);
            }
        }

        [TestMethod]
        public void ProcessReader_NonGitDirectoryFailsWithoutChangingSource()
        {
            string root = NewTemporaryDirectory("not a repo");
            File.WriteAllText(Path.Combine(root, "keep.txt"), "unchanged", Encoding.UTF8);
            Dictionary<string, string> before = SnapshotDirectory(root);
            try
            {
                try
                {
                    new GitImportService(new ProcessGitCommandRunner())
                        .Prepare(root, new AgentSessionData());
                    Assert.Fail("Expected a non-Git directory to be rejected.");
                }
                catch (GitImportException)
                {
                }

                AssertSnapshotsEqual(before, SnapshotDirectory(root));
            }
            finally
            {
                DeleteTemporaryDirectory(root);
            }
        }

        [TestMethod]
        public void ProcessReader_BareRepositoryProducesPreviewWithoutChangingRepository()
        {
            string root = NewTemporaryDirectory("bare fixture");
            string source = Path.Combine(root, "source");
            string bare = Path.Combine(root, "archive.git");
            try
            {
                Directory.CreateDirectory(source);
                InitializeRepository(source);
                Commit(source, "first.txt", "content", "bare history");
                GitCommandResult clone = new ProcessGitCommandRunner().Run(
                    new[] { "clone", "--bare", source, bare });
                Assert.AreEqual(0, clone.ExitCode, clone.StandardError);
                Dictionary<string, string> before = SnapshotDirectory(bare);

                GitImportPlan plan = new GitImportService(new ProcessGitCommandRunner())
                    .Prepare(bare, new AgentSessionData());

                Assert.AreEqual("archive.git", plan.RepositoryName);
                Assert.AreEqual(1, plan.Commits.Count);
                Assert.AreEqual("bare history", plan.Commits.Single().Message);
                AssertSnapshotsEqual(before, SnapshotDirectory(bare));
            }
            finally
            {
                DeleteTemporaryDirectory(root);
            }
        }

        [TestMethod]
        public void ProcessRunner_WhenCommandHangs_StopsAtTheConfiguredTimeout()
        {
            string pingPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                "ping.exe");
            var runner = new ProcessGitCommandRunner(pingPath, TimeSpan.FromMilliseconds(100));
            var stopwatch = Stopwatch.StartNew();
            GitImportException exception = null;

            try
            {
                runner.Run(new[] { "127.0.0.1", "-n", "6", "-w", "1000" });
            }
            catch (GitImportException caught)
            {
                exception = caught;
            }
            stopwatch.Stop();

            Assert.IsNotNull(exception);
            StringAssert.Contains(exception.Message, "timed out");
            Assert.IsTrue(stopwatch.Elapsed < TimeSpan.FromSeconds(3));
        }

        [TestMethod]
        public void ProcessReader_ReimportAfterNewCommitOnlyAddsTheNewCommit()
        {
            string root = NewTemporaryDirectory("incremental repo");
            try
            {
                InitializeRepository(root);
                Commit(root, "first.txt", "first", "first commit");
                var service = new GitImportService(new ProcessGitCommandRunner());
                GitImportPlan first = service.Prepare(root, new AgentSessionData());

                GitImportPlan duplicate = service.Prepare(root, first.CandidateData);
                Commit(root, "second.txt", "second", "second commit");
                Dictionary<string, string> beforeIncrementalRead = SnapshotDirectory(root);
                GitImportPlan incremental = service.Prepare(root, first.CandidateData);

                Assert.AreEqual(0, duplicate.Commits.Count);
                Assert.AreEqual(1, incremental.Commits.Count);
                Assert.AreEqual("second commit", incremental.Commits[0].Message);
                Assert.AreEqual(1, incremental.CandidateData.Projects.Count);
                Assert.AreEqual(2, incremental.CandidateData.Tasks.Count);
                Assert.AreEqual(2, incremental.CandidateData.Sessions.Count);
                AssertSnapshotsEqual(beforeIncrementalRead, SnapshotDirectory(root));
            }
            finally
            {
                DeleteTemporaryDirectory(root);
            }
        }

        [TestMethod]
        public void Prepare_SameHashFromDifferentRepositoryIdentityIsNotADuplicate()
        {
            string firstIdentity = Path.GetFullPath(".");
            string secondIdentity = Path.Combine(firstIdentity, "different repository");
            const string hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
            AgentSessionData current = Data(Project("Existing"));
            current.Sessions.Add(new AgentSessionRecord
            {
                Id = Guid.NewGuid(),
                ProjectId = current.Projects[0].Id,
                AgentName = "Unknown",
                Model = "Unknown",
                CommitHash = hash,
                RepositoryIdentity = firstIdentity,
                StartedAt = DateTime.UtcNow,
                Result = AgentSessionResult.Succeeded
            });

            GitImportPlan plan = Prepare(secondIdentity, History(hash, "same hash"), current);

            Assert.AreEqual(1, plan.Commits.Count);
            Assert.AreEqual(2, plan.CandidateData.Sessions.Count);
            Assert.AreEqual(secondIdentity, plan.CandidateData.Sessions.Last().RepositoryIdentity);
        }

        [TestMethod]
        public void ImportGit_WhenPreparationFailsOrHasNoNewCommits_NeverSavesOrApplies()
        {
            AgentProject existing = Project("Existing");
            AgentSessionData current = Data(existing);
            var repository = new TrackingRepository(current);
            var importer = new FakeGitImportService(null)
            {
                Exception = new GitImportException("invalid repository")
            };
            var viewModel = new MainWindowViewModel(
                repository,
                new FakeFileDialogService { GitRepositoryPath = @"D:\invalid" },
                null,
                importer)
            {
                SelectedProject = existing
            };

            viewModel.ImportGitCommand.Execute(null);

            Assert.IsFalse(viewModel.HasGitImportPreview);
            Assert.AreEqual(0, repository.SaveAttempts);
            Assert.AreSame(existing, viewModel.Projects.Single());
            Assert.AreSame(existing, viewModel.SelectedProject);
            StringAssert.Contains(viewModel.StatusMessage, "failed");

            importer.Exception = null;
            importer.Plan = new GitImportPlan(
                "repo",
                @"D:\repo",
                new GitCommitRecord[0],
                current);
            viewModel.ImportGitCommand.Execute(null);
            viewModel.ConfirmGitImportCommand.Execute(null);

            Assert.IsTrue(viewModel.HasGitImportPreview);
            Assert.IsFalse(viewModel.ConfirmGitImportCommand.CanExecute(null));
            Assert.AreEqual(0, repository.SaveAttempts);
            Assert.AreSame(existing, viewModel.Projects.Single());
        }

        [TestMethod]
        public void ConfirmGitImport_WhenPersistedSaveFails_PreservesMemoryAndOfficialFileBytes()
        {
            string root = NewTemporaryDirectory("save failure");
            string storagePath = Path.Combine(root, "sessions.json");
            try
            {
                AgentSessionData current = Data(Project("Existing"));
                var repository = new JsonAgentSessionRepository(storagePath);
                repository.Save(current);
                byte[] originalBytes = File.ReadAllBytes(storagePath);
                var importer = new FakeGitImportService(null);
                var viewModel = new MainWindowViewModel(
                    repository,
                    new FakeFileDialogService { GitRepositoryPath = @"D:\repo" },
                    null,
                    importer);
                AgentProject existing = viewModel.Projects.Single();
                importer.Plan = Plan(Data(existing, Project("Imported")), "new");
                viewModel.SelectedProject = existing;

                viewModel.ImportGitCommand.Execute(null);
                using (new FileStream(storagePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    viewModel.ConfirmGitImportCommand.Execute(null);
                }

                CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(storagePath));
                Assert.AreEqual(0, Directory.GetFiles(root, "sessions.json.*.tmp").Length);
                Assert.AreSame(existing, viewModel.Projects.Single());
                Assert.AreSame(existing, viewModel.SelectedProject);
                Assert.IsTrue(viewModel.HasGitImportPreview);
            }
            finally
            {
                DeleteTemporaryDirectory(root);
            }
        }

        private static string NewTemporaryDirectory(string leafName)
        {
            string root = Path.Combine(
                Path.GetTempPath(),
                "AgentSessionTracker.GitImportTests",
                Guid.NewGuid().ToString("N"),
                leafName);
            Directory.CreateDirectory(root);
            return root;
        }

        private static void DeleteTemporaryDirectory(string root)
        {
            foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(root, true);
        }

        private static void InitializeRepository(string root)
        {
            RunGit(root, "init");
            RunGit(root, "config", "user.name", "測試作者");
            RunGit(root, "config", "user.email", "test@example.invalid");
        }

        private static void Commit(string root, string fileName, string content, string message)
        {
            File.WriteAllText(Path.Combine(root, fileName), content, Encoding.UTF8);
            RunGit(root, "add", "--", fileName);
            RunGit(root, "commit", "--no-gpg-sign", "-m", message);
        }

        private static void RunGit(string root, params string[] commandArguments)
        {
            var arguments = new List<string> { "-C", root };
            arguments.AddRange(commandArguments);
            GitCommandResult result = new ProcessGitCommandRunner().Run(arguments);
            if (result.ExitCode != 0)
            {
                Assert.Fail("Test Git command failed: " + result.StandardError);
            }
        }

        private static Dictionary<string, string> SnapshotDirectory(string root)
        {
            return Directory.GetFiles(root, "*", SearchOption.AllDirectories).ToDictionary(
                path => path.Substring(root.Length).Replace('\\', '/'),
                path => Convert.ToBase64String(File.ReadAllBytes(path)),
                StringComparer.OrdinalIgnoreCase);
        }

        private static void AssertSnapshotsEqual(
            IDictionary<string, string> expected,
            IDictionary<string, string> actual)
        {
            CollectionAssert.AreEquivalent(expected.Keys.ToArray(), actual.Keys.ToArray());
            foreach (KeyValuePair<string, string> file in expected)
            {
                Assert.AreEqual(file.Value, actual[file.Key], file.Key);
            }
        }

        private static GitImportPlan Prepare(string identity, string history, AgentSessionData current)
        {
            return new GitImportService(new FakeGitCommandRunner(
                new GitCommandResult(0, "false", string.Empty),
                new GitCommandResult(0, identity, string.Empty),
                new GitCommandResult(0, history, string.Empty))).Prepare(identity, current);
        }

        private static string History(string hash, string message)
        {
            return hash + "\0Author\02026-09-14T10:30:45+08:00\0" + message + "\n\0";
        }

        private static void AssertGitImportFails(FakeGitCommandRunner runner)
        {
            try
            {
                new GitImportService(runner).Prepare(Path.GetFullPath("."), new AgentSessionData());
                Assert.Fail("Expected Git import preparation to fail.");
            }
            catch (GitImportException)
            {
            }
        }

        private static GitImportPlan Plan(AgentSessionData candidate, string hash)
        {
            return new GitImportPlan(
                "repo",
                @"D:\repo",
                new[] { new GitCommitRecord(hash, "message", "Author", DateTime.UtcNow) },
                candidate);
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

        private static AgentSessionData Data(params AgentProject[] projects)
        {
            var data = new AgentSessionData();
            data.Projects.AddRange(projects);
            return data;
        }

        private static AgentSessionRecord Session(
            Guid projectId,
            string hash,
            string agentName,
            AgentSessionResult result)
        {
            return new AgentSessionRecord
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                AgentName = agentName,
                Model = "model",
                CommitHash = hash,
                StartedAt = DateTime.UtcNow,
                Result = result
            };
        }

        private sealed class FakeGitCommandRunner : IGitCommandRunner
        {
            private readonly Queue<GitCommandResult> _results;

            public FakeGitCommandRunner(params GitCommandResult[] results)
            {
                _results = new Queue<GitCommandResult>(results);
            }

            public List<IReadOnlyList<string>> Calls { get; } = new List<IReadOnlyList<string>>();

            public GitCommandResult Run(IReadOnlyList<string> arguments)
            {
                Calls.Add(arguments.ToArray());
                return _results.Dequeue();
            }
        }

        private sealed class FakeGitImportService : IGitImportService
        {
            public FakeGitImportService(GitImportPlan plan)
            {
                Plan = plan;
            }

            public int Calls { get; private set; }

            public Exception Exception { get; set; }

            public GitImportPlan Plan { get; set; }

            public GitImportPlan Prepare(string repositoryPath, AgentSessionData currentData)
            {
                Calls++;
                if (Exception != null)
                {
                    throw Exception;
                }

                return Plan;
            }
        }

        private sealed class FakeFileDialogService : IFileDialogService
        {
            public string GitRepositoryPath { get; set; }

            public string SelectImportPath()
            {
                return null;
            }

            public string SelectExportPath()
            {
                return null;
            }

            public string SelectGitRepositoryPath()
            {
                return GitRepositoryPath;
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
