namespace ServiceImplementation.IAPServices.Editor
{
    using System;
    using System.Collections.Generic;
    using System.ComponentModel;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Threading.Tasks;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;
    using UnityEditor;
    using UnityEngine;

    /// <summary>
    /// Starts the store sync workflow on GitHub through the GitHub CLI and reads its result. The store keys stay on GitHub: this machine
    /// only needs <c>gh auth login</c>. The run in progress and the last result survive a script reload.
    /// </summary>
    public static class IapStoreSync
    {
        private const string StateKey = "GDK.Iap.Sync";

        /// <summary>The run in progress or the last one.</summary>
        public sealed class State
        {
            public string Mode, Store, AppId, RequestId, RunId, Url;

            /// <summary>Commit of the CSV on GitHub the run works with. Apply needs a check of the same commit.</summary>
            public string Commit;

            public bool   Running;
            public long   FinishedAt;   // UTC ticks
            public string Message;   // progress, or what went wrong
            public Report Report;
        }

        /// <summary>iap-products.json, written by the sync script (unity-build-workflows: scripts/iap/sync_iap_products.py).</summary>
        public sealed class Report
        {
            [JsonProperty("problems")] public List<string>                    Problems = new();
            [JsonProperty("stores")]   public Dictionary<string, StoreReport> Stores   = new();
        }

        public sealed class StoreReport
        {
            /// <summary>same, changes, applied or error.</summary>
            [JsonProperty("status")] public string Status;

            [JsonProperty("error")]   public string       Error;
            [JsonProperty("changes")] public List<Change> Changes = new();
            [JsonProperty("notes")]   public List<string> Notes   = new();
        }

        public sealed class Change
        {
            [JsonProperty("product")] public string Product;
            [JsonProperty("field")]   public string Field;
            [JsonProperty("old")]     public string Old;
            [JsonProperty("new")]     public string New;
            [JsonProperty("applied")] public bool   Applied;
            [JsonProperty("error")]   public string Error;
        }

        private static State current;
        private static bool  following;

        public static event Action Changed;

        public static State Current
        {
            get
            {
                if (current != null) return current;
                var saved = SessionState.GetString(StateKey, "");
                return current = saved.Length == 0 ? new State() : JsonConvert.DeserializeObject<State>(saved);
            }
        }

        public enum GitStep
        {
            Unknown,

            /// <summary>The CSV on GitHub is the one on this machine: a run can start.</summary>
            Ready,

            /// <summary>The CSV is not on GitHub yet: <see cref="PushAsync"/>.</summary>
            Push,

            /// <summary>Something to do in git by hand; see <see cref="GitState.Message"/>.</summary>
            ByHand,
        }

        public sealed class GitState
        {
            public GitStep Step;
            public string  Message;
            public string  Branch;         // local
            public string  RemoteBranch;   // the workflow runs on it
            public string  Commit;         // last commit of the CSV on GitHub
            public bool    NeedsCommit;
            public int     OtherCommits;   // commits a push would also send
        }

        /// <summary>Branches the page never pushes to: changes reach them through a pull request.</summary>
        private static readonly string[] SharedBranches = { "develop", "staging", "prod", "main", "master" };

        public static async Task<GitState> ReadGitAsync(string csvPath)
        {
            var (code, branch) = await RunAsync("git", "rev-parse", "--abbrev-ref", "HEAD");
            if (code != 0) return new GitState { Step = GitStep.ByHand, Message = "This project is not in a git repository." };
            if (branch == "HEAD") return new GitState { Step = GitStep.ByHand, Message = "No branch is checked out. Switch to a branch first." };

            var state    = new GitState { Branch = branch, NeedsCommit = (await RunAsync("git", "status", "--porcelain", "--", csvPath)).output.Length > 0 };
            var upstream = await RunAsync("git", "rev-parse", "--abbrev-ref", "@{upstream}");
            var hasUpstream = upstream.code == 0;
            if (hasUpstream)
            {
                state.RemoteBranch = upstream.output.Substring(upstream.output.IndexOf('/') + 1);
                if (!state.NeedsCommit && (await RunAsync("git", "diff", "--quiet", "@{upstream}", "--", csvPath)).code == 0)
                {
                    state.Step   = GitStep.Ready;
                    state.Commit = (await RunAsync("git", "log", "-1", "--format=%H", "@{upstream}", "--", csvPath)).output;
                    return state;
                }

                if ((await RunAsync("git", "merge-base", "--is-ancestor", "@{upstream}", "HEAD")).code != 0)
                {
                    state.Step    = GitStep.ByHand;
                    state.Message = $"GitHub has newer commits on {branch}. Pull first.";
                    return state;
                }
            }

            if (SharedBranches.Contains(branch))
            {
                state.Step    = GitStep.ByHand;
                state.Message = $"You are on {branch}. Switch to a feature branch to publish a change of the products.";
                return state;
            }

            var ahead = await RunAsync("git", "rev-list", "--count", hasUpstream ? "@{upstream}..HEAD" : "HEAD", "--not", "--remotes");
            int.TryParse(ahead.output, out state.OtherCommits);
            state.Step    = GitStep.Push;
            state.Message = "The products on this machine are not on GitHub yet.";
            return state;
        }

        /// <summary>Commits only the product CSV (anything else that is staged stays staged) and pushes the branch. Null, or what went wrong.</summary>
        public static async Task<string> PushAsync(string csvPath, GitState git)
        {
            if (git.NeedsCommit)
            {
                var files = new[] { csvPath, csvPath + ".meta" }.Where(File.Exists).ToArray();
                var add   = await RunAsync("git", new[] { "add", "--" }.Concat(files).ToArray());
                if (add.code != 0) return add.output;
                var commit = await RunAsync("git", new[] { "commit", "-m", "IAP products: update the product list", "--" }.Concat(files).ToArray());
                if (commit.code != 0) return commit.output;
            }

            // "check": stops when a commit points at a submodule commit that is not on GitHub.
            var push = await RunAsync("git", "push", "--recurse-submodules=check", "-u", "origin", $"HEAD:refs/heads/{git.RemoteBranch ?? git.Branch}");
            return push.code == 0 ? null : push.output;
        }

        /// <summary>True when the last run was a check without errors of this app and commit, so its changes are what Apply would write.</summary>
        public static bool CanApply(string appId, string commit) =>
            Current is { Running: false, Mode: "check", Report: not null } state && state.AppId == appId && state.Commit == commit && commit != null &&
            state.Report.Problems.Count == 0 && state.Report.Stores.Values.All(store => store.Status != "error") &&
            state.Report.Stores.Values.Any(store => store.Changes.Count > 0);

        public static async Task StartAsync(string workflow, string mode, string store, string appId, string branch, string commit, string version)
        {
            if (Current.Running) return;
            var id = Guid.NewGuid().ToString("N").Substring(0, 8);
            current = new State { Mode = mode, Store = store, AppId = appId, Commit = commit, RequestId = id, Running = true, Message = "Starting the run on GitHub..." };
            Save();

            var (code, output) = await RunAsync("gh", "workflow", "run", workflow, "--ref", branch, "-f", $"mode={mode}", "-f", $"store={store}",
                "-f", $"app-id={appId}", "-f", $"version={version}", "-f", $"request-id={id}");
            if (code != 0)
            {
                Finish(output.Contains("404") ? $"{workflow} is not on the default branch of the repository yet, so GitHub cannot start it.\n{output}" : output);
                return;
            }

            await FollowAsync(workflow);
        }

        /// <summary>Continues to watch a run that was started before a script reload.</summary>
        public static void Resume(string workflow)
        {
            if (Current.Running && !following) _ = FollowAsync(workflow);
        }

        private static async Task FollowAsync(string workflow)
        {
            if (following) return;
            following = true;
            try
            {
                var state = Current;
                for (var i = 0; state.RunId == null; i++)
                {
                    if (i == 20)
                    {
                        Finish("GitHub did not list the new run within a minute. Look at the Actions tab of the repository before starting another one.");
                        return;
                    }

                    await Task.Delay(3000);
                    var (code, output) = await RunAsync("gh", "run", "list", "--workflow", workflow, "--limit", "20", "--json", "databaseId,displayTitle,url");
                    var run = code != 0 ? null : JArray.Parse(output).FirstOrDefault(r => r["displayTitle"]!.ToString().Contains(state.RequestId));
                    if (run == null) continue;
                    state.RunId = run["databaseId"]!.ToString();
                    state.Url   = run["url"]!.ToString();
                }

                while (true)
                {
                    var (code, output) = await RunAsync("gh", "run", "view", state.RunId, "--json", "status,conclusion");
                    if (code == 0)
                    {
                        var run = JObject.Parse(output);
                        if (run["status"]!.ToString() == "completed")
                        {
                            await ReadReportAsync(state, run["conclusion"]!.ToString());
                            return;
                        }

                        state.Message = $"The {state.Mode} run is {run["status"]!.ToString().Replace('_', ' ')} on GitHub...";
                        Save();
                    }

                    await Task.Delay(5000);
                }
            }
            catch (Exception e)
            {
                Finish(e.Message);
            }
            finally
            {
                following = false;
            }
        }

        private static async Task ReadReportAsync(State state, string conclusion)
        {
            var folder = Path.Combine(Path.GetTempPath(), "gdk-iap-" + state.RequestId);
            try
            {
                var (code, output) = await RunAsync("gh", "run", "download", state.RunId, "--name", "iap-products", "--dir", folder);
                if (code == 0) state.Report = JsonConvert.DeserializeObject<Report>(File.ReadAllText(Path.Combine(folder, "iap-products.json")));
                Finish(code == 0 ? null : $"The run ended with '{conclusion}' and no result. Open the log. {output}");
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        private static void Finish(string message)
        {
            Current.Running    = false;
            Current.FinishedAt = DateTime.UtcNow.Ticks;
            Current.Message = message;
            Save();
        }

        private static void Save()
        {
            SessionState.SetString(StateKey, JsonConvert.SerializeObject(current));
            Changed?.Invoke();
        }

        /// <summary>Null when the GitHub CLI is installed and signed in, else what to do.</summary>
        public static async Task<string> CheckGitHubCliAsync()
        {
            var (code, _) = await RunAsync("gh", "auth", "status");
            return code == 0 ? null : code == NotFound ? "Not installed" : "Not signed in: run 'gh auth login' in a terminal";
        }

        /// <summary>Null when GitHub can start the workflow, else what to do. GitHub only starts workflows of the default branch.</summary>
        public static async Task<string> CheckWorkflowAsync(string workflow)
        {
            var (code, output) = await RunAsync("gh", "api", "--silent", $"repos/{{owner}}/{{repo}}/contents/.github/workflows/{workflow}");
            return code == 0 ? null : output.Contains("404") ? "Not on the default branch yet: merge the pull request that adds it" : "Could not ask GitHub";
        }

        private const int NotFound = -1;

        /// <summary>Runs a command in the project folder. The output is trimmed; a failed command gives its error text.</summary>
        private static async Task<(int code, string output)> RunAsync(string command, params string[] arguments)
        {
            var project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            return await Task.Run(() =>
            {
                // A Mac app started from the Dock does not see the Homebrew folders.
                var file = new[] { "/opt/homebrew/bin/", "/usr/local/bin/" }.Select(folder => folder + command).FirstOrDefault(File.Exists) ?? command;
                var info = new ProcessStartInfo(file)
                {
                    WorkingDirectory       = project, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
                };
                foreach (var argument in arguments) info.ArgumentList.Add(argument);
                try
                {
                    using var process = Process.Start(info)!;
                    var error  = process.StandardError.ReadToEndAsync();
                    var output = process.StandardOutput.ReadToEnd();
                    process.WaitForExit();
                    return (process.ExitCode, (process.ExitCode == 0 ? output : error.Result + output).Trim());
                }
                catch (Win32Exception)
                {
                    return (NotFound, $"'{command}' was not found on this machine.");
                }
            });
        }
    }
}
