using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace AgentSessionTracker.Core
{
    public sealed class GitCommandResult
    {
        public GitCommandResult(int exitCode, string standardOutput, string standardError)
        {
            ExitCode = exitCode;
            StandardOutput = standardOutput ?? string.Empty;
            StandardError = standardError ?? string.Empty;
        }

        public int ExitCode { get; }

        public string StandardOutput { get; }

        public string StandardError { get; }
    }

    public interface IGitCommandRunner
    {
        GitCommandResult Run(IReadOnlyList<string> arguments);
    }

    public sealed class GitCommitRecord
    {
        public GitCommitRecord(string hash, string message, string author, DateTime timestampUtc)
        {
            Hash = hash;
            Message = message;
            Author = author;
            TimestampUtc = timestampUtc;
        }

        public string Hash { get; }

        public string Message { get; }

        public string Author { get; }

        public DateTime TimestampUtc { get; }
    }

    public sealed class GitImportPlan
    {
        public GitImportPlan(
            string repositoryName,
            string repositoryIdentity,
            IReadOnlyList<GitCommitRecord> commits,
            AgentSessionData candidateData)
        {
            RepositoryName = repositoryName;
            RepositoryIdentity = repositoryIdentity;
            Commits = commits;
            CandidateData = candidateData;
        }

        public string RepositoryName { get; }

        public string RepositoryIdentity { get; }

        public IReadOnlyList<GitCommitRecord> Commits { get; }

        public AgentSessionData CandidateData { get; }
    }

    public interface IGitImportService
    {
        GitImportPlan Prepare(string repositoryPath, AgentSessionData currentData);
    }

    public sealed class GitImportException : Exception
    {
        public GitImportException(string message)
            : base(message)
        {
        }
    }

    public sealed class GitImportService : IGitImportService
    {
        private static readonly string[] IdentityArgumentsPrefix =
        {
            "-c", "color.ui=false", "-C"
        };

        private readonly IGitCommandRunner _runner;

        public GitImportService(IGitCommandRunner runner)
        {
            _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        }

        public GitImportPlan Prepare(string repositoryPath, AgentSessionData currentData)
        {
            if (string.IsNullOrWhiteSpace(repositoryPath))
            {
                throw new ArgumentException("A repository path is required.", nameof(repositoryPath));
            }

            if (currentData == null)
            {
                throw new ArgumentNullException(nameof(currentData));
            }

            GitCommandResult bareResult = Run(
                IdentityArgumentsPrefix.Concat(new[]
                {
                    repositoryPath,
                    "rev-parse",
                    "--is-bare-repository"
                }).ToArray(),
                "The selected folder is not a readable Git repository.");
            bool isBare;
            if (!bool.TryParse(bareResult.StandardOutput.Trim(), out isBare))
            {
                throw new GitImportException("Git did not return a valid repository type.");
            }

            GitCommandResult identityResult = Run(
                IdentityArgumentsPrefix.Concat(new[]
                {
                    repositoryPath,
                    "rev-parse",
                    isBare ? "--absolute-git-dir" : "--show-toplevel"
                }).ToArray(),
                "Git could not resolve the repository identity.");
            string identity = NormalizeRepositoryIdentity(identityResult.StandardOutput);
            string repositoryName = new DirectoryInfo(identity).Name;

            GitCommandResult logResult = Run(
                new[]
                {
                    "-c", "color.ui=false",
                    "-c", "i18n.logOutputEncoding=utf-8",
                    "-C", identity,
                    "log", "--all", "-z", "--no-color", "--no-show-signature",
                    "--format=%H%x00%an%x00%aI%x00%B"
                },
                "Git could not read the commit history.");
            List<GitCommitRecord> history = ParseHistory(logResult.StandardOutput);
            return BuildPlan(repositoryName, identity, history, currentData);
        }

        private GitCommandResult Run(IReadOnlyList<string> arguments, string failureMessage)
        {
            GitCommandResult result = _runner.Run(arguments);
            if (result == null)
            {
                throw new GitImportException(failureMessage + " Git returned no result.");
            }

            if (result.ExitCode != 0)
            {
                string detail = result.StandardError.Trim();
                throw new GitImportException(
                    detail.Length == 0 ? failureMessage : failureMessage + " " + detail);
            }

            return result;
        }

        private static string NormalizeRepositoryIdentity(string output)
        {
            string path = (output ?? string.Empty).Trim();
            if (path.Length == 0)
            {
                throw new GitImportException("Git did not return a repository identity.");
            }

            try
            {
                string fullPath = Path.GetFullPath(path);
                string root = Path.GetPathRoot(fullPath);
                if (!string.Equals(fullPath, root, StringComparison.OrdinalIgnoreCase))
                {
                    fullPath = fullPath.TrimEnd(
                        Path.DirectorySeparatorChar,
                        Path.AltDirectorySeparatorChar);
                }

                return fullPath;
            }
            catch (Exception exception) when (
                exception is ArgumentException ||
                exception is NotSupportedException ||
                exception is PathTooLongException)
            {
                throw new GitImportException("Git returned an invalid repository identity.");
            }
        }

        private static List<GitCommitRecord> ParseHistory(string output)
        {
            var commits = new List<GitCommitRecord>();
            if (string.IsNullOrEmpty(output))
            {
                return commits;
            }

            string[] fields = output.Split(new[] { '\0' }, StringSplitOptions.None);
            int fieldCount = fields.Length;
            if (fieldCount != 0 && fields[fieldCount - 1].Length == 0)
            {
                fieldCount--;
            }

            if (fieldCount % 4 != 0)
            {
                throw new GitImportException("Git returned a commit record that could not be parsed.");
            }

            for (int index = 0; index < fieldCount; index += 4)
            {
                string rawHash = fields[index].TrimStart('\r', '\n');
                string hash = rawHash.Trim();

                if (!IsFullHash(hash))
                {
                    throw new GitImportException("Git returned an invalid full commit hash.");
                }

                DateTimeOffset timestamp;
                if (!DateTimeOffset.TryParse(
                    fields[index + 2].Trim(),
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind,
                    out timestamp))
                {
                    throw new GitImportException("Git returned an invalid commit timestamp.");
                }

                commits.Add(new GitCommitRecord(
                    hash,
                    fields[index + 3].TrimEnd('\r', '\n'),
                    fields[index + 1],
                    timestamp.UtcDateTime));
            }

            return commits;
        }

        private static bool IsFullHash(string hash)
        {
            if (hash.Length != 40 && hash.Length != 64)
            {
                return false;
            }

            return hash.All(character =>
                (character >= '0' && character <= '9') ||
                (character >= 'a' && character <= 'f') ||
                (character >= 'A' && character <= 'F'));
        }

        private static GitImportPlan BuildPlan(
            string repositoryName,
            string identity,
            IEnumerable<GitCommitRecord> history,
            AgentSessionData currentData)
        {
            var candidate = new AgentSessionData
            {
                Projects = new List<AgentProject>(currentData.Projects),
                Tasks = new List<AgentTask>(currentData.Tasks),
                Sessions = new List<AgentSessionRecord>(currentData.Sessions),
                ProcessedTraceEvents = new List<AgentTraceEventReceipt>(
                    currentData.ProcessedTraceEvents ?? new List<AgentTraceEventReceipt>())
            };
            var importedHashes = new HashSet<string>(
                candidate.Sessions
                    .Where(session =>
                        session != null &&
                        string.Equals(
                            session.RepositoryIdentity,
                            identity,
                            StringComparison.OrdinalIgnoreCase))
                    .Select(session => session.CommitHash ?? string.Empty),
                StringComparer.OrdinalIgnoreCase);
            List<GitCommitRecord> newCommits = history
                .Where(commit => importedHashes.Add(commit.Hash))
                .ToList();

            AgentProject project = candidate.Projects.FirstOrDefault(item =>
                item != null &&
                string.Equals(item.RepositoryIdentity, identity, StringComparison.OrdinalIgnoreCase));
            if (newCommits.Count != 0 && project == null)
            {
                project = new AgentProject
                {
                    Id = Guid.NewGuid(),
                    Name = UniqueProjectName(repositoryName, candidate.Projects),
                    Description = "Imported from local Git repository.",
                    RepositoryIdentity = identity,
                    Status = ProjectStatus.Active,
                    CreatedAt = newCommits.Min(commit => commit.TimestampUtc)
                };
                candidate.Projects.Add(project);
            }

            foreach (GitCommitRecord commit in newCommits)
            {
                string title = FirstMessageLine(commit.Message);
                var task = new AgentTask
                {
                    Id = Guid.NewGuid(),
                    ProjectId = project.Id,
                    Title = title,
                    Description = commit.Message,
                    Status = AgentTaskStatus.Completed,
                    CreatedAt = commit.TimestampUtc,
                    CompletedAt = commit.TimestampUtc
                };
                candidate.Tasks.Add(task);
                candidate.Sessions.Add(new AgentSessionRecord
                {
                    Id = Guid.NewGuid(),
                    ProjectId = project.Id,
                    TaskId = task.Id,
                    TaskTitleSnapshot = title,
                    AgentName = "Unknown",
                    Model = "Unknown",
                    Branch = string.Empty,
                    CommitHash = commit.Hash,
                    RepositoryIdentity = identity,
                    GitAuthor = commit.Author,
                    StartedAt = commit.TimestampUtc,
                    EndedAt = commit.TimestampUtc,
                    Result = AgentSessionResult.Succeeded,
                    Summary = commit.Message,
                    SourceType = SessionSourceType.GitHistory
                });
            }

            AgentSessionDataValidator.ValidateForImport(candidate);
            return new GitImportPlan(repositoryName, identity, newCommits, candidate);
        }

        private static string FirstMessageLine(string message)
        {
            string firstLine = (message ?? string.Empty)
                .Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None)[0]
                .Trim();
            return firstLine.Length == 0 ? "(no commit message)" : firstLine;
        }

        private static string UniqueProjectName(string repositoryName, IEnumerable<AgentProject> projects)
        {
            var names = new HashSet<string>(
                projects.Where(project => project != null).Select(project => (project.Name ?? string.Empty).Trim()),
                StringComparer.OrdinalIgnoreCase);
            if (!names.Contains(repositoryName))
            {
                return repositoryName;
            }

            string baseName = repositoryName + " (Git import)";
            string candidate = baseName;
            int suffix = 2;
            while (names.Contains(candidate))
            {
                candidate = baseName + " " + suffix.ToString(CultureInfo.InvariantCulture);
                suffix++;
            }

            return candidate;
        }
    }
}
