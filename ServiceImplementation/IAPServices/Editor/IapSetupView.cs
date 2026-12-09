namespace ServiceImplementation.IAPServices.Editor
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using GameFoundation.Editor.Packages;
    using UnityEditor;
    using UnityEditor.Build;
    using UnityEngine;
    using UnityEngine.UIElements;

    /// <summary>
    /// Setup of the IAP page: three checklists (this project, Google Play, App Store) under one progress bar. The project steps check
    /// themselves; the store steps are done by hand on the store and ticked here, which is saved in the config for the whole team.
    /// </summary>
    public sealed class IapSetupView : VisualElement
    {
        private const string PackageName  = "com.unity.purchasing";
        private const string PlayConsole  = "https://play.google.com/console";
        private const string AppStore     = "https://appstoreconnect.apple.com";
        private const string FoldoutState = "GDK.Iap.SetupOpen";

        private readonly struct Step
        {
            public readonly string Key, Title, Help, Url;

            public Step(string key, string title, string help, string url)
            {
                this.Key   = key;
                this.Title = title;
                this.Help  = help;
                this.Url   = url;
            }
        }

        private static readonly Step[] GoogleSteps =
        {
            new("google_payments", "Payments profile", "Settings > Payments profile. Nothing can be sold without it.", PlayConsole),
            new("google_access", "Rights of the service account", "Users and permissions: the account of the GOOGLE_PLAY_SERVICE_ACCOUNT_JSON secret may view financial data and manage store presence.", PlayConsole),
            new("google_build", "Build on internal testing", "Upload one build that contains Unity IAP. A purchase only works in an app that came from Google Play.", PlayConsole),
            new("google_testers", "Licence testers", "Settings > Licence testing: test accounts buy without paying.", PlayConsole),
        };

        private static readonly Step[] AppleSteps =
        {
            new("apple_agreement", "Paid Apps agreement", "Business: accept the agreement and fill in bank and tax.", AppStore + "/business"),
            new("apple_key", "Role of the API key", "Users and Access > Integrations: the key of the APP_STORE_CONNECT_* secrets is App Manager or Admin.", AppStore + "/access/integrations/api"),
            new("apple_tester", "Sandbox tester", "Users and Access > Sandbox: a test account.", AppStore + "/access/users/sandbox"),
            new("apple_screenshots", "Review screenshots", "After the first write: one screenshot per product, or it stays at MISSING_METADATA.", AppStore + "/apps"),
        };

        private readonly IapConfig     config;
        private readonly Foldout       foldout;
        private readonly Label         progressText;
        private readonly VisualElement progressFill;
        private readonly VisualElement cards;

        private string gitHubProblem   = "Checking...";
        private string workflowProblem = "Checking...";
        private bool   editingKey;

        /// <summary>A setting changed that the rest of the page depends on.</summary>
        public event Action Changed;

        public static string AndroidId => PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android);
        public static string IosId     => PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.iOS);

        public IapSetupView(IapConfig config)
        {
            this.config = config;
            this.AddToClassList("gdk-section");

            this.foldout = new Foldout { text = "Setup", value = SessionState.GetBool(FoldoutState, true) };
            this.foldout.AddToClassList("iap-foldout");
            this.foldout.RegisterValueChangedCallback(evt =>
            {
                if (evt.target == this.foldout) SessionState.SetBool(FoldoutState, evt.newValue);
            });

            // The progress is in the foldout's header, so it still shows when the foldout is closed.
            var progress = new VisualElement { pickingMode = PickingMode.Ignore };
            progress.AddToClassList("iap-progress");
            this.progressText = new Label { pickingMode = PickingMode.Ignore };
            progress.Add(this.progressText);
            var track = new VisualElement { pickingMode = PickingMode.Ignore };
            track.AddToClassList("iap-progress__track");
            this.progressFill = new VisualElement();
            this.progressFill.AddToClassList("iap-progress__fill");
            track.Add(this.progressFill);
            progress.Add(track);
            this.foldout.Q<Toggle>().Add(progress);

            this.cards = new VisualElement();
            this.cards.AddToClassList("iap-cards");
            this.foldout.Add(this.cards);
            this.Add(this.foldout);
        }

        public static bool IsPackageReady(IapConfig config) => GdkPackageInstaller.GetInstalledVersion(PackageName) == config.PackageVersion;

        /// <summary>A DER sequence of a plausible size: catches a half-copied key or a wrong text.</summary>
        public static bool IsLicenceKey(string text) => IapConfig.DecodeKey(text) is { Length: > 150 } key && key[0] == 0x30;

        public void SetGitHub(string cliProblem, string workflow)
        {
            this.gitHubProblem   = cliProblem;
            this.workflowProblem = workflow;
            this.Refresh();
        }

        public void Refresh()
        {
            this.cards.Clear();
            var done  = 0;
            var total = 0;

            VisualElement Card(string title)
            {
                var card = new VisualElement();
                card.AddToClassList("iap-card");
                var label = new Label(title);
                label.AddToClassList("iap-card__title");
                card.Add(label);
                this.cards.Add(card);
                return card;
            }

            void Count(bool isDone)
            {
                total++;
                if (isDone) done++;
            }

            var project = Card("This project");
            foreach (var (title, problem, action, actionText) in this.ProjectSteps())
            {
                Count(problem == null);
                project.Add(StepRow(problem == null, title, problem, null, action, actionText));
                if (title == LicenceTitle && this.editingKey) project.Add(this.BuildKeyField());
            }

            foreach (var (title, steps) in new[] { ("Google Play, by hand", GoogleSteps), ("App Store, by hand", AppleSteps) })
            {
                var card = Card(title);
                foreach (var step in steps)
                {
                    var isDone = this.config.IsSetupStepDone(step.Key);
                    Count(isDone);
                    card.Add(StepRow(isDone, step.Title, isDone ? null : step.Help, value =>
                    {
                        this.config.SetSetupStepDone(step.Key, value);
                        this.Refresh();
                    }, () => Application.OpenURL(step.Url), "Open"));
                }
            }

            this.progressText.text        = done == total ? "Complete" : $"{done} of {total} done";
            this.progressFill.style.width = Length.Percent(100f * done / total);
            this.progressFill.EnableInClassList("iap-progress__fill--done", done == total);
        }

        private const string LicenceTitle = "Google Play licence key";

        /// <summary>Steps the page checks itself: title, problem (null = done), and the button that solves it.</summary>
        private IEnumerable<(string title, string problem, Action action, string actionText)> ProjectSteps()
        {
            var installed = GdkPackageInstaller.GetInstalledVersion(PackageName);
            yield return IsPackageReady(this.config)
                ? ($"Unity IAP {installed}", null, null, null)
                : ("Unity IAP", installed == null ? "Not installed: the game uses a store that sells nothing" : $"{installed} is installed, {this.config.PackageVersion} is wanted",
                    this.InstallPackage, installed == null ? "Install" : "Update");

            var key = this.config.GooglePlayLicenceKey;
            yield return (LicenceTitle,
                IsLicenceKey(key) ? null
                : string.IsNullOrWhiteSpace(key) ? "Without it no Android purchase is granted. Play Console > Monetize > Monetization setup > Licensing"
                : "This is not a licence key: copy the whole Base64 text",
                () =>
                {
                    this.editingKey = !this.editingKey;
                    this.Refresh();
                },
                this.editingKey ? "Close" : IsLicenceKey(key) ? "Change" : "Enter");

            yield return ("App id", AndroidId == IosId ? null : $"Android is {AndroidId}, iOS is {IosId}: the sync uses one id for both stores",
                () => SettingsService.OpenProjectSettings("Project/Player"), "Player settings");
            yield return ("Installed in the game", IsInstalledInGame() ? null : "No installer calls EconomyInstaller.Install (IAP ticked in Economy) or IapInstaller.Install",
                () => GDKManagerEditor.Open("Economy"), "Economy");
            yield return ("GitHub CLI", this.gitHubProblem, () => Application.OpenURL("https://cli.github.com"), "Get it");
            if (this.gitHubProblem == null) yield return ("Sync workflow on GitHub", this.workflowProblem, null, null);
        }

        private static VisualElement StepRow(bool done, string title, string help, Action<bool> tick, Action action, string actionText)
        {
            var row = new VisualElement();
            row.AddToClassList("iap-step");

            if (tick != null)
            {
                var toggle = new Toggle { value = done, tooltip = "Tick it when it is done" };
                toggle.AddToClassList("iap-step__mark");
                toggle.RegisterValueChangedCallback(evt => tick(evt.newValue));
                row.Add(toggle);
            }
            else
            {
                var mark = new Label(done ? "✓" : "!");
                mark.AddToClassList("iap-step__mark");
                mark.AddToClassList(done ? "iap-step__mark--done" : "iap-step__mark--todo");
                row.Add(mark);
            }

            var text = new VisualElement();
            text.AddToClassList("iap-step__text");
            var label = new Label(title);
            label.AddToClassList("iap-step__title");
            label.EnableInClassList("iap-step__title--done", done);
            text.Add(label);
            if (!string.IsNullOrEmpty(help))
            {
                var hint = new Label(help);
                hint.AddToClassList("gdk-hint");
                text.Add(hint);
            }

            row.Add(text);
            // A finished step needs no button, except the licence key, which can be changed.
            if (action != null && (!done || title == LicenceTitle)) row.Add(new Button(action) { text = actionText });
            return row;
        }

        private VisualElement BuildKeyField()
        {
            var field = new TextField { value = this.config.GooglePlayLicenceKey, multiline = true, isDelayed = true };
            field.AddToClassList("iap-key");
            field.textEdition.placeholder = "Paste the Base64 key here. It is a public key, not a secret.";
            field.RegisterValueChangedCallback(evt =>
            {
                var serialized = new SerializedObject(this.config);
                serialized.FindProperty("googlePlayLicenceKey").stringValue = evt.newValue.Trim();
                serialized.ApplyModifiedProperties();
                AssetDatabase.SaveAssetIfDirty(this.config);
                this.editingKey = !IsLicenceKey(evt.newValue);
                this.Refresh();
                this.Changed?.Invoke();
            });
            return field;
        }

        private async void InstallPackage() =>
            await GdkPackageInstaller.InstallAsync(new[] { GdkTarballPackage.FromRegistry(PackageName, "Unity IAP", this.config.PackageVersion, true) }, "Packages");

        private static bool? installedInGame;   // scripts only change with a reload, which clears this

        /// <summary>A game installer calls the GDK EconomyInstaller (which installs IAP when it is ticked there) or IapInstaller.</summary>
        private static bool IsInstalledInGame() => installedInGame ??=
            AssetDatabase.FindAssets("Installer t:MonoScript", new[] { "Assets" }).Select(AssetDatabase.GUIDToAssetPath).Select(File.ReadAllText)
                .Any(text => text.Contains("EconomyInstaller.Install(") || text.Contains(nameof(IapInstaller) + ".Install("));
    }
}
