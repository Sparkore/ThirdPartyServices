namespace ServiceImplementation.FireBaseRemoteConfig.Editor
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using Newtonsoft.Json.Linq;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.UIElements;

    /// <summary>
    /// The "Firebase" part of the GDK Manager Remote Config page: loads the live Remote Config of this game's Firebase project, shows each
    /// key next to the key list, lets the values be edited and publishes them (after a confirmation that lists every change).
    /// Only the default value of the keys you change (and keys you create) is touched: other keys, conditional values, groups and
    /// conditions are sent back as they are. Nothing is ever deleted.
    /// </summary>
    internal sealed class FirebaseRemoteConfigSection : VisualElement
    {
        private const string ServiceAccountsUrl = "https://console.cloud.google.com/iam-admin/serviceaccounts?project=";
        private const string ConsoleUrl         = "https://console.firebase.google.com/project/{0}/config";

        private readonly Func<RemoteConfigFetchConfig> config;
        private readonly Action<string, string, string> addToKeyList;
        private readonly VisualElement keyRows;
        private readonly VisualElement entryRows;
        private readonly Label         status;
        private readonly Button        loadButton;
        private readonly Button        publishButton;
        private readonly List<Entry>   entries = new();

        private string  projectId;
        private JObject template;
        private string  etag;
        private bool    busy;
        private string  googleAccount;   // null: not signed in, or not checked yet
        private bool    googleChecked;

        public FirebaseRemoteConfigSection(Func<RemoteConfigFetchConfig> config, Action<string, string, string> addToKeyList)
        {
            this.config       = config;
            this.addToKeyList = addToKeyList;

            this.keyRows = new VisualElement();
            this.Add(this.keyRows);

            var buttons = new VisualElement { style = { flexDirection = FlexDirection.Row, marginTop = 4 } };
            this.loadButton    = new Button(() => this.Load()) { text = "Load from Firebase" };
            this.publishButton = new Button(() => this.Publish()) { text = "Publish changes" };
            var console = new Button(() => Application.OpenURL(string.Format(ConsoleUrl, this.projectId))) { text = "Open console" };
            buttons.Add(this.loadButton);
            buttons.Add(this.publishButton);
            buttons.Add(console);
            this.Add(buttons);

            this.status = new Label();
            this.status.AddToClassList("gdk-hint");
            this.Add(this.status);

            this.entryRows = new VisualElement();
            this.Add(this.entryRows);

            this.RefreshKeyRows();
            this.RefreshButtons();
        }

        #region Sign-in

        private static bool UsesGoogle => FirebaseRemoteConfigClient.SignIn == FirebaseSignIn.GoogleAccount;

        private bool IsSignedIn => UsesGoogle ? this.googleAccount != null : FirebaseRemoteConfigClient.HasKey;

        private void RefreshKeyRows()
        {
            this.keyRows.Clear();
            this.projectId = FirebaseRemoteConfigClient.FindProjectId();
            this.keyRows.Add(RemoteConfigEditor.Row("Firebase project",
                this.projectId ?? "Not found - add google-services.json (Firebase > Setup)", this.projectId == null ? "pending" : "ok"));

            var signIn = new EnumField("Sign in with", FirebaseRemoteConfigClient.SignIn);
            signIn.RegisterValueChangedCallback(e =>
            {
                FirebaseRemoteConfigClient.SignIn = (FirebaseSignIn)e.newValue;
                this.RefreshKeyRows();
                this.RefreshButtons();
            });
            this.keyRows.Add(signIn);

            if (UsesGoogle) this.AddGoogleRows();
            else this.AddKeyFileRows();
        }

        private void AddGoogleRows()
        {
            var installed = GcloudCli.FindPath() != null;
            this.keyRows.Add(RemoteConfigEditor.Row("Google account",
                !installed ? "Google Cloud CLI not installed"
                : this.googleAccount ?? (this.googleChecked ? "Not signed in" : "Checking..."),
                this.googleAccount != null ? "ok" : "pending"));

            var buttons = new VisualElement { style = { flexDirection = FlexDirection.Row } };
            if (installed)
            {
                var signIn = new Button(this.SignInWithGoogle) { text = this.googleAccount == null ? "Sign in with Google" : "Switch account" };
                signIn.SetEnabled(!this.busy);
                buttons.Add(signIn);
            }
            else
            {
                buttons.Add(new Button(() => Application.OpenURL(GcloudCli.InstallUrl)) { text = "Install Google Cloud CLI" });
                buttons.Add(new Button(() => { this.googleChecked = false; this.RefreshKeyRows(); }) { text = "Check again" });
            }

            this.keyRows.Add(buttons);
            this.keyRows.Add(RemoteConfigEditor.Hint("Your own account needs the role \"Firebase Remote Config Admin\" on this project. " +
                                                     "The sign-in happens in the browser and is kept by the Google Cloud CLI, not by the project."));

            if (installed && !this.googleChecked) this.CheckGoogleAccount();
        }

        private async void CheckGoogleAccount()
        {
            this.googleChecked = true;
            try
            {
                this.googleAccount = await GcloudCli.GetAccountAsync();
            }
            catch (Exception e)
            {
                this.googleAccount = null;
                this.SetStatus("Could not read the Google account: " + e.Message);
            }

            this.RefreshKeyRows();
            this.RefreshButtons();
        }

        private async void SignInWithGoogle()
        {
            if (this.busy) return;
            this.busy = true;
            this.RefreshKeyRows();
            this.RefreshButtons();
            this.SetStatus("Sign in in the browser window that opened...");
            try
            {
                await GcloudCli.SignInAsync();
                this.googleAccount = await GcloudCli.GetAccountAsync();
                this.googleChecked = true;
                this.SetStatus($"Signed in as {this.googleAccount}. Load from Firebase next.");
            }
            catch (Exception e)
            {
                this.SetStatus("Sign-in failed: " + e.Message);
            }
            finally
            {
                this.busy = false;
                this.RefreshKeyRows();
                this.RefreshButtons();
            }
        }

        private void AddKeyFileRows()
        {
            var account = FirebaseRemoteConfigClient.KeyAccount();
            this.keyRows.Add(RemoteConfigEditor.Row("Service-account key (this machine)",
                FirebaseRemoteConfigClient.HasKey ? account ?? FirebaseRemoteConfigClient.KeyPath : "None - choose the JSON key file",
                FirebaseRemoteConfigClient.HasKey && account != null ? "ok" : "pending"));

            var keyButtons = new VisualElement { style = { flexDirection = FlexDirection.Row } };
            keyButtons.Add(new Button(this.ChooseKey) { text = FirebaseRemoteConfigClient.HasKey ? "Change key file" : "Choose key file" });
            if (FirebaseRemoteConfigClient.HasKey)
                keyButtons.Add(new Button(() => { FirebaseRemoteConfigClient.KeyPath = null; this.RefreshKeyRows(); this.RefreshButtons(); }) { text = "Remove key" });
            keyButtons.Add(new Button(() => Application.OpenURL(ServiceAccountsUrl + this.projectId)) { text = "Open service accounts" });
            this.keyRows.Add(keyButtons);

            if (!FirebaseRemoteConfigClient.HasKey)
            {
                this.keyRows.Add(RemoteConfigEditor.Hint(
                    "Once per team: Google Cloud console > IAM & Admin > Service accounts (project " + (this.projectId ?? "?") + ") > Create, " +
                    "role \"Firebase Remote Config Admin\", then Keys > Add key > JSON; keep the file in the team's password manager. " +
                    "Each machine: choose that file here. Only its path is saved, in this user's editor preferences."));
            }
        }

        private void ChooseKey()
        {
            var path = EditorUtility.OpenFilePanel("Service-account JSON key (Firebase Remote Config Admin)", "", "json");
            if (string.IsNullOrEmpty(path)) return;

            FirebaseRemoteConfigClient.KeyPath = path;
            if (FirebaseRemoteConfigClient.KeyAccount() == null)
                this.SetStatus("That file is not a service-account key (no client_email). Download a JSON key for a service account.");
            this.RefreshKeyRows();
            this.RefreshButtons();
        }

        #endregion

        #region Load

        private async void Load() => await this.LoadAsync();

        private async System.Threading.Tasks.Task LoadAsync()
        {
            if (this.busy || this.projectId == null) return;
            this.busy = true;
            this.RefreshButtons();
            this.SetStatus($"Loading Remote Config of {this.projectId}...");
            try
            {
                (this.template, this.etag) = await FirebaseRemoteConfigClient.GetTemplateAsync(this.projectId);
                this.BuildEntries();
                var version = this.template["version"]?["versionNumber"]?.ToString() ?? "?";
                this.SetStatus($"Loaded version {version}: {this.entries.Count(e => e.Remote != null)} keys in Firebase. " +
                               "Edit a value, then Publish changes. Changes here are not saved until published.");
            }
            catch (Exception e)
            {
                this.template = null;
                this.entries.Clear();
                this.SetStatus("Load failed: " + e.Message);
                Debug.LogWarning("[RemoteConfig] Load from Firebase failed: " + e);
            }
            finally
            {
                this.busy = false;
                this.RefreshEntries();
                this.RefreshButtons();
            }
        }

        private void BuildEntries()
        {
            this.entries.Clear();
            var remote = AllParameters(this.template);
            var listed = this.config()?.Keys?.Where(k => !string.IsNullOrEmpty(k.key)).ToList() ?? new List<RemoteConfigKeyInfo>();

            foreach (var key in listed)
            {
                remote.TryGetValue(key.key, out var parameter);
                this.entries.Add(new Entry(key.key, parameter, inList: true, listDefault: key.defaultValue, note: key.note));
            }

            foreach (var pair in remote.Where(p => listed.All(k => k.key != p.Key)).OrderBy(p => p.Key))
                this.entries.Add(new Entry(pair.Key, pair.Value, inList: false, listDefault: null, note: null));
        }

        /// <summary>Every parameter of the template by key, top level and inside parameter groups.</summary>
        private static Dictionary<string, JObject> AllParameters(JObject template)
        {
            var result = new Dictionary<string, JObject>();
            if (template["parameters"] is JObject top)
                foreach (var p in top.Properties()) result[p.Name] = (JObject)p.Value;
            if (template["parameterGroups"] is JObject groups)
                foreach (var group in groups.Properties())
                    if (group.Value["parameters"] is JObject inGroup)
                        foreach (var p in inGroup.Properties()) result[p.Name] = (JObject)p.Value;
            return result;
        }

        #endregion

        #region Rows

        private void RefreshEntries()
        {
            this.entryRows.Clear();
            foreach (var entry in this.entries) this.entryRows.Add(this.EntryView(entry));
        }

        private VisualElement EntryView(Entry entry)
        {
            var box = new VisualElement { style = { marginTop = 6 } };
            var header = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
            var name = new Label(entry.Key) { style = { unityFontStyleAndWeight = FontStyle.Bold, flexGrow = 1 } };
            header.Add(name);

            var state = new Label();
            state.AddToClassList("gdk-status");
            header.Add(state);
            box.Add(header);

            var value = new TextField { value = entry.Value, multiline = true };
            value.style.whiteSpace = WhiteSpace.Normal;
            value.RegisterValueChangedCallback(e =>
            {
                entry.Value = e.newValue;
                UpdateState(entry, state);
                this.RefreshButtons();
            });
            box.Add(value);

            var info = new List<string> { entry.Type ?? "type from value" };
            if (entry.ConditionCount > 0) info.Add($"{entry.ConditionCount} conditional value(s), kept as they are");
            if (entry.UsesInAppDefault) info.Add("default: use in-app default");
            if (!string.IsNullOrEmpty(entry.Description)) info.Add(entry.Description);
            box.Add(RemoteConfigEditor.Hint(string.Join("  ·  ", info)));

            if (entry.Remote == null)
            {
                var create = new Toggle("Create in Firebase") { value = entry.Create };
                create.RegisterValueChangedCallback(e =>
                {
                    entry.Create = e.newValue;
                    UpdateState(entry, state);
                    this.RefreshButtons();
                });
                box.Add(create);
            }

            if (!entry.InList)
            {
                box.Add(new Button(() =>
                {
                    this.addToKeyList(entry.Key, string.Empty, entry.Description ?? string.Empty);
                    entry.InList = true;
                    this.RefreshEntries();
                }) { text = "Add to key list" });
            }

            UpdateState(entry, state);
            return box;
        }

        private static void UpdateState(Entry entry, Label state)
        {
            foreach (var c in new[] { "ok", "pending", "off" }) state.RemoveFromClassList($"gdk-status--{c}");
            var (text, kind) = entry.Remote == null
                ? entry.Create ? ("New - will be created", "pending") : ("Not in Firebase", "off")
                : entry.IsChanged ? ("Changed", "pending")
                : entry.InList ? ("Live", "ok")
                : ("Live, not in key list", "off");
            state.text = text;
            state.AddToClassList($"gdk-status--{kind}");
        }

        private void RefreshButtons()
        {
            var ready = this.projectId != null && this.IsSignedIn && !this.busy;
            this.loadButton.SetEnabled(ready);
            this.publishButton.SetEnabled(ready && this.template != null && this.entries.Any(e => e.IsPending));
        }

        private void SetStatus(string text) => this.status.text = text;

        #endregion

        #region Publish

        private async void Publish()
        {
            var changes = this.entries.Where(e => e.IsPending).ToList();
            if (this.busy || this.template == null || changes.Count == 0) return;

            foreach (var change in changes)
            {
                var type = change.Type ?? InferType(change.Value);
                if (type == "JSON" && !IsJson(change.Value))
                {
                    this.SetStatus($"{change.Key}: the value is not valid JSON. Fix it before publishing.");
                    return;
                }
            }

            var summary = string.Join("\n\n", changes.Select(c =>
                $"{(c.Remote == null ? "CREATE" : "CHANGE")} {c.Key}\n" +
                (c.Remote == null ? "" : $"  from: {Shorten(c.RemoteValue)}\n") +
                $"  to:   {Shorten(c.Value)}"));
            if (!EditorUtility.DisplayDialog($"Publish to Firebase ({this.projectId})?",
                    summary + "\n\nPlayers get the new values on their next launch.", "Publish", "Cancel"))
                return;

            this.busy = true;
            this.RefreshButtons();
            this.SetStatus("Publishing...");
            try
            {
                var updated = (JObject)this.template.DeepClone();
                foreach (var change in changes) Apply(updated, change);
                var version = await FirebaseRemoteConfigClient.PublishAsync(this.projectId, updated, this.etag);
                Debug.Log($"[RemoteConfig] Published Remote Config version {version} to {this.projectId}: {string.Join(", ", changes.Select(c => c.Key))}");
                this.busy = false;
                await this.LoadAsync();
                this.SetStatus($"Published version {version}. Players get it on their next launch.");
            }
            catch (Exception e)
            {
                this.busy = false;
                this.SetStatus("Publish failed: " + e.Message);
                Debug.LogWarning("[RemoteConfig] Publish to Firebase failed: " + e);
                this.RefreshButtons();
            }
        }

        /// <summary>Writes one change into the template: the parameter's default value (and for a new parameter its type and description).</summary>
        private static void Apply(JObject template, Entry change)
        {
            var parameter = FindParameter(template, change.Key);
            if (parameter == null)
            {
                if (template["parameters"] is not JObject top) template["parameters"] = top = new JObject();
                parameter = new JObject { ["valueType"] = InferType(change.Value) };
                if (!string.IsNullOrEmpty(change.Description)) parameter["description"] = change.Description;
                top[change.Key] = parameter;
            }

            parameter["defaultValue"] = new JObject { ["value"] = change.Value ?? string.Empty };
        }

        private static JObject FindParameter(JObject template, string key)
        {
            if (template["parameters"]?[key] is JObject top) return top;
            if (template["parameterGroups"] is JObject groups)
                foreach (var group in groups.Properties())
                    if (group.Value["parameters"]?[key] is JObject inGroup)
                        return inGroup;
            return null;
        }

        /// <summary>Firebase value type for a new key: JSON for an object or array, BOOLEAN for true/false, NUMBER for a number, else STRING.</summary>
        private static string InferType(string value)
        {
            var text = (value ?? string.Empty).Trim();
            if ((text.StartsWith("{") || text.StartsWith("[")) && IsJson(text)) return "JSON";
            if (text == "true" || text == "false") return "BOOLEAN";
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) return "NUMBER";
            return "STRING";
        }

        private static bool IsJson(string value)
        {
            try
            {
                JToken.Parse(value ?? string.Empty);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static string Shorten(string value) => string.IsNullOrEmpty(value) ? "(empty)" : value.Length > 160 ? value.Substring(0, 160) + "..." : value;

        #endregion

        /// <summary>One key: its live parameter (null when Firebase does not have it) and the value being edited.</summary>
        private sealed class Entry
        {
            public readonly string  Key;
            public readonly JObject Remote;
            public readonly string  RemoteValue;
            public readonly string  Type;
            public readonly string  Description;
            public readonly int     ConditionCount;
            public readonly bool    UsesInAppDefault;
            public          bool    InList;
            public          bool    Create = true;
            public          string  Value;

            public Entry(string key, JObject remote, bool inList, string listDefault, string note)
            {
                this.Key              = key;
                this.Remote           = remote;
                this.InList           = inList;
                this.Type             = remote?["valueType"]?.ToString();
                this.Description      = remote?["description"]?.ToString() ?? note;
                this.ConditionCount   = (remote?["conditionalValues"] as JObject)?.Count ?? 0;
                this.UsesInAppDefault = remote?["defaultValue"]?["useInAppDefault"]?.Value<bool>() ?? false;
                this.RemoteValue      = remote?["defaultValue"]?["value"]?.ToString();
                this.Value            = remote != null ? this.RemoteValue ?? string.Empty : listDefault ?? string.Empty;
            }

            public bool IsChanged => this.Remote != null && (this.UsesInAppDefault ? !string.IsNullOrEmpty(this.Value) : this.Value != (this.RemoteValue ?? string.Empty));
            public bool IsPending => this.Remote == null ? this.Create && this.InList : this.IsChanged;
        }
    }
}
