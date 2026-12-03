namespace ServiceImplementation.FireBaseRemoteConfig.Editor
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Threading.Tasks;
    using UnityEngine;

    /// <summary>
    /// Signs the person at this machine in with their own Google account through the Google Cloud CLI (gcloud). The CLI opens the browser
    /// for the sign-in and keeps the session itself; editor tools only ask it for a short-lived access token and store nothing.
    /// </summary>
    public static class GcloudCli
    {
        public const string InstallUrl = "https://cloud.google.com/sdk/docs/install";

        private const int CommandTimeoutMs = 30_000;
        private const int SignInTimeoutMs  = 300_000;   // the person signs in in the browser meanwhile

        /// <summary>
        /// Path of the CLI; null when it is not installed. The usual install folders are checked as well as PATH, because an editor that was
        /// open during the install still has the old PATH.
        /// </summary>
        public static string FindPath()
        {
            var windows = Application.platform == RuntimePlatform.WindowsEditor;
            var file    = windows ? "gcloud.cmd" : "gcloud";
            var folders = new List<string>((Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator));
            if (windows)
            {
                foreach (var root in new[] { Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles })
                    folders.Add(Path.Combine(Environment.GetFolderPath(root), "Google", "Cloud SDK", "google-cloud-sdk", "bin"));
            }
            else
            {
                folders.Add("/opt/homebrew/bin");
                folders.Add("/usr/local/bin");
                folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "google-cloud-sdk", "bin"));
            }

            return folders.Select(f => f.Trim().Trim('"')).Where(f => f.Length > 0).Select(f => Path.Combine(f, file)).FirstOrDefault(File.Exists);
        }

        /// <summary>The signed-in account's e-mail; null when nobody is signed in.</summary>
        public static async Task<string> GetAccountAsync()
        {
            var account = await RunAsync("config get-value account", CommandTimeoutMs);
            return account.Contains("@") ? account : null;
        }

        /// <summary>Opens the browser to sign in and waits until that is done.</summary>
        public static Task SignInAsync() => RunAsync("auth login --brief", SignInTimeoutMs);

        /// <summary>A short-lived access token of the signed-in account.</summary>
        public static Task<string> GetAccessTokenAsync() => RunAsync("auth print-access-token", CommandTimeoutMs);

        // Returns the trimmed standard output. Errors carry the CLI's own message (standard error, which never holds the token).
        private static Task<string> RunAsync(string arguments, int timeoutMs)
        {
            var path = FindPath();
            if (path == null) throw new InvalidOperationException("The Google Cloud CLI (gcloud) is not installed on this machine.");
            var windows = Application.platform == RuntimePlatform.WindowsEditor;

            return Task.Run(() =>
            {
                var start = new ProcessStartInfo
                {
                    // gcloud is a .cmd file on Windows, which only cmd.exe can run without a shell window.
                    FileName               = windows ? "cmd.exe" : path,
                    Arguments              = windows ? $"/c \"\"{path}\" {arguments}\"" : arguments,
                    UseShellExecute        = false,
                    CreateNoWindow         = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError  = true,
                };
                start.EnvironmentVariables["CLOUDSDK_CORE_DISABLE_PROMPTS"] = "1";

                using var process = Process.Start(start);
                var output = process.StandardOutput.ReadToEndAsync();
                var error  = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(timeoutMs))
                {
                    process.Kill();
                    throw new TimeoutException($"gcloud did not finish within {timeoutMs / 1000} s.");
                }

                if (process.ExitCode != 0) throw new InvalidOperationException($"gcloud: {error.Result.Trim()}");
                return output.Result.Trim();
            });
        }
    }
}
