namespace ServiceImplementation.IAPServices.Editor
{
    using System;
    using System.IO;
    using System.Linq;
    using System.Threading.Tasks;
    using DataManager.Blueprint.BlueprintController;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.UIElements;

    /// <summary>
    /// GDK Manager "Economy > IAP" page. The top card always has one button: the next step that brings the products of the blueprint to the
    /// stores (push, check, write). Below it the products, read only, and the setup checklists. Products are edited in the blueprint.
    /// The settings live in Resources/GameConfigs/IapConfig.asset.
    /// </summary>
    public class IapConfigEditor : BaseGameConfigEditor<IapConfig>
    {
        private const string StylePath = "Packages/com.gdk.3rd/ServiceImplementation/IAPServices/Editor/IapPage.uss";

        private static readonly string[] StepTitles   = { "Blueprint", "Push", "Check", "Write" };
        private static readonly string[] StoreChoices = { "both", "google", "apple" };

        protected override string ConfigName { get; } = nameof(IapConfig);
        protected override string ConfigPath { get; } = "GameConfigs";

        public override string              MenuPath        => "Economy/IAP";
        public override int                 MenuOrder       => GdkMenuOrder.Economy + 10;
        public override string              MenuDescription => "Products sold for real money on Google Play and the App Store.";
        public override Func<GdkPageStatus> MenuStatus      => this.Status;

        private IapProductTable table;
        private IapSetupView    setup;
        private VisualElement   steps;
        private Label           headline;
        private Label           detail;
        private Button          nextButton;
        private Button          checkAgainButton;
        private Button          logButton;
        private DropdownField   storeField;
        private VisualElement   footer;
        private Foldout         notes;
        private Label           productSummary;

        private Action nextAction;

        private IapStoreSync.GitState git = new() { Message = "Reading git..." };
        private string gitHubProblem   = "Checking the GitHub CLI...";
        private string workflowProblem;
        private bool   pushing;
        private bool   refreshing;
        private string pushError;

        private static string AppId => IapSetupView.AndroidId;

        private string CsvPath => BlueprintPaths.Csv(this.Config.ProductBlueprint);

        /// <summary>Red for a wrong product, amber while the package or the licence key is missing.</summary>
        private GdkPageStatus Status()
        {
            if (File.Exists(this.CsvPath) && IapProductCsv.Parse(File.ReadAllText(this.CsvPath)).Read(AppId, null).Any(product => product.Problems.Count > 0)) return GdkPageStatus.Error;
            return IapSetupView.IsPackageReady(this.Config) && IapSetupView.IsLicenceKey(this.Config.GooglePlayLicenceKey) && File.Exists(this.CsvPath)
                ? GdkPageStatus.Ok
                : GdkPageStatus.Pending;
        }

        public override VisualElement LoadView()
        {
            this.Clear();
            this.AddToClassList("iap-page");
            var style = AssetDatabase.LoadAssetAtPath<StyleSheet>(StylePath);
            if (style != null) this.styleSheets.Add(style);

            this.Add(this.BuildPublishCard());
            this.Add(this.BuildProductSection());
            this.setup         =  new IapSetupView(this.Config);
            this.setup.Changed += this.ShowState;
            this.Add(this.setup);

            this.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                IapStoreSync.Changed          += this.ShowState;
                EditorApplication.focusChanged += this.OnEditorFocus;
                IapStoreSync.Resume(this.Config.SyncWorkflow);
                this.Refresh();
            });
            this.RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                IapStoreSync.Changed          -= this.ShowState;
                EditorApplication.focusChanged -= this.OnEditorFocus;
            });
            return this;
        }

        private void OnEditorFocus(bool hasFocus)
        {
            if (hasFocus) this.Refresh();   // git, the CSV or a store may have been changed in another program
        }

        private async void Refresh()
        {
            this.table.Load(this.CsvPath, AppId, BlueprintPaths.Csv("Resource"));
            this.setup.Refresh();
            this.ShowState();
            if (this.refreshing) return;
            this.refreshing = true;
            try
            {
                await this.ReadGitAsync();
                this.gitHubProblem   = await IapStoreSync.CheckGitHubCliAsync();
                this.workflowProblem = this.gitHubProblem == null ? await IapStoreSync.CheckWorkflowAsync(this.Config.SyncWorkflow) : null;
                this.setup.SetGitHub(this.gitHubProblem, this.workflowProblem);
                this.ShowState();
            }
            finally
            {
                this.refreshing = false;
            }
        }

        private async Task ReadGitAsync()
        {
            this.git = await IapStoreSync.ReadGitAsync(Path.GetFullPath(this.CsvPath));
            this.ShowState();
        }

        #region Publish card

        private VisualElement BuildPublishCard()
        {
            var card = new VisualElement();
            card.AddToClassList("gdk-section");
            card.AddToClassList("iap-publish");

            this.steps = new VisualElement();
            this.steps.AddToClassList("iap-steps");
            card.Add(this.steps);

            var main = new VisualElement();
            main.AddToClassList("iap-publish__main");
            var text = new VisualElement();
            text.AddToClassList("iap-publish__text");
            this.headline = new Label();
            this.headline.AddToClassList("iap-publish__headline");
            this.detail = new Label();
            this.detail.AddToClassList("gdk-hint");
            text.Add(this.headline);
            text.Add(this.detail);
            main.Add(text);

            this.nextButton = new Button(() => this.nextAction?.Invoke());
            this.nextButton.AddToClassList("gdk-button--primary");
            this.nextButton.AddToClassList("iap-next");
            main.Add(this.nextButton);
            card.Add(main);

            this.notes = new Foldout { text = "Notes from the stores", value = false, viewDataKey = "iap-notes" };
            card.Add(this.notes);

            this.footer = new VisualElement();
            this.footer.AddToClassList("iap-publish__footer");
            this.storeField = new DropdownField("Stores", StoreChoices.ToList(), 0,
                choice => choice switch { "google" => "Google Play only", "apple" => "App Store only", _ => "Both stores" },
                choice => choice switch { "google" => "Google Play only", "apple" => "App Store only", _ => "Both stores" });
            this.footer.Add(this.storeField);
            this.checkAgainButton = new Button(() => this.StartRun("check")) { text = "Check again", tooltip = "Compares with the stores. Changes nothing." };
            this.footer.Add(this.checkAgainButton);
            this.logButton = new Button(() => Application.OpenURL(IapStoreSync.Current.Url)) { text = "Open the log" };
            this.footer.Add(this.logButton);
            card.Add(this.footer);
            return card;
        }

        /// <summary>One look at everything: which step is next, why, and what the button does.</summary>
        private void ShowState()
        {
            if (this.table == null || this.nextButton == null) return;
            var run      = IapStoreSync.Current;
            var current  = this.git.Step == IapStoreSync.GitStep.Ready && run.Commit == this.git.Commit && run.AppId == AppId;
            var ready    = this.git.Step == IapStoreSync.GitStep.Ready && this.gitHubProblem == null && this.workflowProblem == null &&
                           this.table.HasFile && this.table.ProblemCount == 0 && AppId == IapSetupView.IosId && !run.Running && !this.pushing;

            void Next(int step, string title, string text, string button = null, Action action = null, string tone = null)
            {
                this.headline.text = title;
                this.detail.text   = text;
                this.headline.ClearClassList();
                this.headline.AddToClassList("iap-publish__headline");
                if (tone != null) this.headline.AddToClassList($"gdk-status--{tone}");
                this.detail.style.display = string.IsNullOrEmpty(text) ? DisplayStyle.None : DisplayStyle.Flex;
                this.nextAction               = action;
                this.nextButton.text          = button ?? "";
                this.nextButton.style.display = button == null ? DisplayStyle.None : DisplayStyle.Flex;
                this.nextButton.SetEnabled(action != null);
                this.nextButton.EnableInClassList("iap-next--write", step == 3 && action != null);
                this.ShowSteps(step);
            }

            var problems = this.table.ProblemCount;
            if (!this.table.HasFile) Next(0, "No products yet", $"Blueprint {BlueprintPaths.ActiveVersion} has no {this.Config.ProductBlueprint}.csv. Add it in the blueprint.", "Open Blueprint", OpenBlueprint);
            else if (problems > 0) Next(0, $"{Count(problems, "problem")} to fix in the blueprint", "They are marked red in the list below.", "Open Blueprint", OpenBlueprint, "error");
            else if (this.pushing) Next(1, "Pushing to GitHub...", null, "Pushing...");
            else if (run.Running) Next(run.Mode == "apply" ? 3 : 2, run.Mode == "apply" ? "Writing to the stores..." : "Checking the stores...", run.Message, "Running...");
            else if (this.git.Step == IapStoreSync.GitStep.Unknown) Next(1, this.git.Message, null);
            else if (this.git.Step == IapStoreSync.GitStep.Push)
                Next(1, this.pushError == null ? "The product list changed. Next: push to GitHub" : "The push failed", this.pushError ?? "The stores are updated from GitHub, so the list has to be there first.", "Push...", this.ConfirmPush,
                    this.pushError == null ? null : "error");
            else if (this.git.Step == IapStoreSync.GitStep.ByHand) Next(1, "Git needs you", this.git.Message, tone: "pending");
            else if (this.gitHubProblem != null) Next(2, "GitHub CLI: " + this.gitHubProblem, "It starts the check on GitHub, which has the store keys.", tone: "pending");
            else if (this.workflowProblem != null) Next(2, "The sync workflow cannot start yet", this.workflowProblem + ".", tone: "pending");
            else if (AppId != IapSetupView.IosId) Next(2, "Android and iOS have different app ids", "The sync uses one id for both stores. See Setup.", tone: "error");
            else if (!current || run.Mode == null) Next(2, "Ready to check", "Compares this list with the stores. Changes nothing there.", "Check the stores", () => this.StartRun("check"));
            else if (run.Report == null) Next(2, "The run gave no result", run.Message, "Check again", () => this.StartRun("check"), "error");
            else
            {
                var stores = run.Report.Stores;
                var failed = stores.Where(store => store.Value.Status == "error").ToList();
                var ago    = Ago(run.FinishedAt);
                if (run.Report.Problems.Count > 0) Next(2, "The product list was refused", string.Join("\n", run.Report.Problems), "Check again", () => this.StartRun("check"), "error");
                else if (failed.Count > 0)
                    Next(run.Mode == "apply" ? 3 : 2, $"{string.Join(" and ", failed.Select(store => store.Key))}: {(run.Mode == "apply" ? "not everything was written" : "the check failed")}",
                        string.Join("\n", failed.Select(store => store.Value.Error ?? store.Value.Changes.Select(change => change.Error).FirstOrDefault(error => !string.IsNullOrEmpty(error)) ?? "See the notes below.").Distinct()),
                        "Check again", () => this.StartRun("check"), "error");
                else if (IapStoreSync.CanApply(AppId, this.git.Commit))
                {
                    var changes = stores.Sum(store => store.Value.Changes.Count);
                    Next(3, $"{Count(changes, "change")} to write", $"{string.Join(", ", stores.Select(store => $"{store.Key}: {store.Value.Changes.Count}"))}. Checked {ago}. The list below shows what differs.",
                        $"Write {Count(changes, "change")}...", this.ConfirmApply, "pending");
                }
                else Next(4, stores.Count > 1 ? "Both stores match this list" : $"{stores.Keys.FirstOrDefault()} matches this list", $"{(run.Mode == "apply" ? "Written" : "Checked")} {ago}.", tone: "ok");
            }

            this.checkAgainButton.style.display = current && run.Report != null ? DisplayStyle.Flex : DisplayStyle.None;
            this.checkAgainButton.SetEnabled(ready);
            this.logButton.style.display = run.Url != null ? DisplayStyle.Flex : DisplayStyle.None;
            this.storeField.SetEnabled(!run.Running);
            this.footer.style.display = this.git.Step == IapStoreSync.GitStep.Ready || run.Url != null ? DisplayStyle.Flex : DisplayStyle.None;

            this.notes.contentContainer.Clear();
            var lines = run.Report?.Stores.SelectMany(store => store.Value.Notes.Select(note => $"{store.Key}: {note}")).ToList();
            this.notes.style.display = lines is { Count: > 0 } ? DisplayStyle.Flex : DisplayStyle.None;
            if (lines is { Count: > 0 })
            {
                this.notes.text = $"Notes from the stores ({lines.Count})";
                foreach (var line in lines) this.notes.Add(Hint(line));
            }

            this.table.SetStores(run, !current);
            this.productSummary.text = this.table.HasFile ? $"{this.table.OnSaleCount} on sale  ·  blueprint {BlueprintPaths.ActiveVersion}  ·  {AppId}" : $"blueprint {BlueprintPaths.ActiveVersion}";
        }

        /// <param name="active">Index of the step in progress; all the steps before it are done.</param>
        private void ShowSteps(int active)
        {
            this.steps.Clear();
            for (var i = 0; i < StepTitles.Length; i++)
            {
                if (i > 0)
                {
                    var line = new VisualElement();
                    line.AddToClassList("iap-steps__line");
                    line.EnableInClassList("iap-steps__line--done", i <= active);
                    this.steps.Add(line);
                }

                var step = new VisualElement();
                step.AddToClassList("iap-steps__step");
                step.EnableInClassList("iap-steps__step--done", i < active);
                step.EnableInClassList("iap-steps__step--active", i == active);
                var number = new Label(i < active ? "✓" : (i + 1).ToString());
                number.AddToClassList("iap-steps__number");
                step.Add(number);
                var title = new Label(StepTitles[i]);
                title.AddToClassList("iap-steps__title");
                step.Add(title);
                this.steps.Add(step);
            }
        }

        private async void ConfirmPush()
        {
            await this.ReadGitAsync();   // the branch may have changed since the page was opened
            if (this.git.Step != IapStoreSync.GitStep.Push) return;

            var name   = Path.GetFileName(this.CsvPath);
            var what   = this.git.NeedsCommit ? $"Commits only {name} and pushes the branch {this.git.Branch}." : $"Pushes the branch {this.git.Branch}.";
            var others = this.git.OtherCommits > 0 ? $"\n\n{Count(this.git.OtherCommits, "commit")} that you already made on this branch will be pushed too." : "";
            if (!EditorUtility.DisplayDialog("Push to GitHub?", what + others, "Push", "Cancel")) return;

            this.pushing   = true;
            this.pushError = null;
            this.ShowState();
            try
            {
                this.pushError = await IapStoreSync.PushAsync(Path.GetFullPath(this.CsvPath), this.git);
            }
            finally
            {
                this.pushing = false;
            }

            await this.ReadGitAsync();
        }

        private void ConfirmApply()
        {
            var lines = IapStoreSync.Current.Report.Stores.SelectMany(store =>
                store.Value.Changes.OrderBy(change => change.Field != "price").Select(change => $"{store.Key}  ·  {change.Product}  ·  {change.Field}: {change.Old} → {change.New}")).ToList();
            if (EditorUtility.DisplayDialog("Write to the stores?", $"App: {AppId}\n\n{string.Join("\n", lines.Take(20))}{(lines.Count > 20 ? $"\n... and {lines.Count - 20} more" : "")}",
                    "Write to the stores", "Cancel"))
                this.StartRun("apply");
        }

        private async void StartRun(string mode)
        {
            // Read git again: Apply must write what was checked.
            await this.ReadGitAsync();
            if (this.git.Step != IapStoreSync.GitStep.Ready || mode == "apply" && !IapStoreSync.CanApply(AppId, this.git.Commit)) return;
            var store = mode == "apply" ? IapStoreSync.Current.Store : this.storeField.value;
            await IapStoreSync.StartAsync(this.Config.SyncWorkflow, mode, store, AppId, this.git.RemoteBranch, this.git.Commit, BlueprintPaths.ActiveVersion);
        }

        #endregion

        private VisualElement BuildProductSection()
        {
            var section = new VisualElement();
            section.AddToClassList("gdk-section");

            var header = new VisualElement();
            header.AddToClassList("iap-header");
            var title = new Label("Products");
            title.AddToClassList("gdk-section__title");
            header.Add(title);
            this.productSummary = new Label();
            this.productSummary.AddToClassList("iap-header__summary");
            header.Add(this.productSummary);
            header.Add(new Button(OpenBlueprint) { text = "Edit in Blueprint", tooltip = "Products are data: change them in the blueprint (sheet or CSV)" });
            header.Add(new Button(() => EditorUtility.OpenWithDefaultApp(this.CsvPath)) { text = "Open CSV" });
            section.Add(header);

            this.table = new IapProductTable();
            section.Add(this.table);
            return section;
        }

        private static void OpenBlueprint() => GDKManagerEditor.Open("Data/Blueprint");

        private static Label Hint(string text)
        {
            var label = new Label(text);
            label.AddToClassList("gdk-hint");
            return label;
        }

        private static string Count(int count, string noun) => $"{count} {noun}{(count == 1 ? "" : "s")}";

        private static string Ago(long ticks)
        {
            var time = DateTime.UtcNow - new DateTime(ticks, DateTimeKind.Utc);
            return time.TotalMinutes < 1 ? "just now" : time.TotalHours < 1 ? $"{time.TotalMinutes:0} min ago" : $"at {new DateTime(ticks, DateTimeKind.Utc).ToLocalTime():HH:mm}";
        }
    }
}
