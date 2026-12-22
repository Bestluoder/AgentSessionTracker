using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace AgentSessionTracker.Core
{
    public sealed class ProcessGitCommandRunner : IGitCommandRunner
    {
        private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);
        private readonly string _executablePath;
        private readonly int _timeoutMilliseconds;

        public ProcessGitCommandRunner()
            : this(DefaultTimeout)
        {
        }

        public ProcessGitCommandRunner(TimeSpan timeout)
            : this("git.exe", timeout)
        {
        }

        internal ProcessGitCommandRunner(string executablePath, TimeSpan timeout)
        {
            if (string.IsNullOrWhiteSpace(executablePath))
            {
                throw new ArgumentException("An executable path is required.", nameof(executablePath));
            }

            if (timeout <= TimeSpan.Zero || timeout.TotalMilliseconds > int.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(timeout));
            }

            _executablePath = executablePath;
            _timeoutMilliseconds = (int)Math.Ceiling(timeout.TotalMilliseconds);
        }

        public GitCommandResult Run(IReadOnlyList<string> arguments)
        {
            if (arguments == null)
            {
                throw new ArgumentNullException(nameof(arguments));
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = _executablePath,
                Arguments = string.Join(" ", arguments.Select(QuoteArgument)),
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                StandardErrorEncoding = Encoding.UTF8,
                StandardOutputEncoding = Encoding.UTF8,
                UseShellExecute = false
            };
            startInfo.EnvironmentVariables["GIT_OPTIONAL_LOCKS"] = "0";
            startInfo.EnvironmentVariables["GIT_NO_LAZY_FETCH"] = "1";
            startInfo.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0";

            using (var process = new Process { StartInfo = startInfo })
            {
                process.Start();
                Task<string> standardOutput = process.StandardOutput.ReadToEndAsync();
                Task<string> standardError = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(_timeoutMilliseconds))
                {
                    try
                    {
                        process.Kill();
                    }
                    finally
                    {
                        process.WaitForExit();
                        Task.WaitAll(standardOutput, standardError);
                    }

                    throw new GitImportException("Git command timed out and was stopped.");
                }

                Task.WaitAll(standardOutput, standardError);
                return new GitCommandResult(
                    process.ExitCode,
                    standardOutput.Result,
                    standardError.Result);
            }
        }

        private static string QuoteArgument(string argument)
        {
            if (argument == null)
            {
                throw new ArgumentException("Git arguments cannot contain null values.", nameof(argument));
            }

            if (argument.Length != 0 && argument.All(character =>
                !char.IsWhiteSpace(character) && character != '"'))
            {
                return argument;
            }

            var result = new StringBuilder();
            result.Append('"');
            int backslashes = 0;
            foreach (char character in argument)
            {
                if (character == '\\')
                {
                    backslashes++;
                    continue;
                }

                if (character == '"')
                {
                    result.Append('\\', backslashes * 2 + 1);
                    result.Append('"');
                    backslashes = 0;
                    continue;
                }

                result.Append('\\', backslashes);
                backslashes = 0;
                result.Append(character);
            }

            result.Append('\\', backslashes * 2);
            result.Append('"');
            return result.ToString();
        }
    }
}
