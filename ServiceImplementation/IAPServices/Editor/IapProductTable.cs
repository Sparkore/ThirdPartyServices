namespace ServiceImplementation.IAPServices.Editor
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using DataManager.Blueprint.BlueprintReader.Csv;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.UIElements;

    /// <summary>
    /// The products of the blueprint, read only: what is sold, what is wrong, and what the last check found on each store.
    /// </summary>
    public sealed class IapProductTable : VisualElement
    {
        private static readonly (string key, string title)[] Stores = { ("Google Play", "Google Play"), ("App Store", "App Store") };

        private readonly VisualElement body;

        private string                      appId;
        private string                      text;   // of the file; null = no file
        private List<IapProductCsv.Product> products = new();
        private IapStoreSync.State          stores   = new();
        private bool                        storesAreOld;

        public bool HasFile      => this.text != null;
        public int  ProblemCount => this.products.Sum(product => product.Problems.Count);
        public int  OnSaleCount  => this.products.Count(product => product.Active);

        public IapProductTable()
        {
            this.AddToClassList("iap-table");
            var scroll = new ScrollView(ScrollViewMode.Horizontal);
            scroll.contentContainer.style.flexGrow = 1;
            this.body = new VisualElement();
            this.body.AddToClassList("iap-table__body");
            scroll.Add(this.body);
            this.Add(scroll);
        }

        /// <summary>Reads the file again. The caller shows it with <see cref="SetStores"/>.</summary>
        public void Load(string csvPath, string storeAppId, string resourceCsvPath)
        {
            var currencies = File.Exists(resourceCsvPath)
                ? CsvReader.ReadAll(File.ReadAllText(resourceCsvPath)).Skip(1).Select(row => row[0].Trim()).Where(id => id.Length > 0).ToHashSet()
                : null;
            this.appId    = storeAppId;
            this.text     = File.Exists(csvPath) ? File.ReadAllText(csvPath) : null;
            this.products = this.text == null ? new List<IapProductCsv.Product>() : IapProductCsv.Parse(this.text).Read(storeAppId, currencies);
        }

        #region Stores

        /// <param name="old">True when the products changed since the check.</param>
        public void SetStores(IapStoreSync.State state, bool old)
        {
            this.stores       = state;
            this.storesAreOld = old;
            this.Rebuild();
        }

        private (string text, string state, string tooltip) StoreCell(IapProductCsv.Product product, string storeName)
        {
            if (this.stores.Report == null || !this.stores.Report.Stores.TryGetValue(storeName, out var store))
                return ("–", "off", "Not checked yet");
            if (store.Error != null) return ("Failed", "error", store.Error);

            var changes = store.Changes.Where(change => change.Product == product.Id).ToList();
            if (changes.Count == 0) return product.Active ? ("On sale", "ok", "The store matches this list") : ("Not on sale", "off", "The store matches this list");

            var tooltip = string.Join("\n", changes.Select(change => $"{change.Field}: {change.Old} → {change.New}{(string.IsNullOrEmpty(change.Error) ? "" : $"\n{change.Error}")}"));
            if (changes.Any(change => !string.IsNullOrEmpty(change.Error))) return ("Refused", "error", tooltip);
            if (changes.All(change => change.Applied)) return ("Written", "ok", tooltip);
            if (changes.Any(change => change.Field == "product")) return ("New", "info", tooltip);
            var price = changes.FirstOrDefault(change => change.Field == "price");
            return price != null ? ($"Now {price.Old}", "warn", tooltip) : ($"New {string.Join(", ", changes.Select(change => change.Field))}", "info", tooltip);
        }

        #endregion

        #region Rows

        private void Rebuild()
        {
            this.body.Clear();
            if (this.products.Count == 0)
            {
                var empty = new Label("This blueprint version sells nothing yet.");
                empty.AddToClassList("iap-empty");
                this.body.Add(empty);
                return;
            }

            var header = Row("iap-row--header");
            Cell(header, "product", new Label("Product"));
            Cell(header, "price", new Label("USD"));
            Cell(header, "reward", new Label("Gives"));
            Cell(header, "value", new Label("Per $") { tooltip = "Reward per dollar, and how much more than the cheapest product with the same reward" });
            foreach (var (_, title) in Stores) Cell(header, "store", new Label(title));
            this.body.Add(header);
            foreach (var product in this.products) this.body.Add(this.BuildRow(product));
        }

        private VisualElement BuildRow(IapProductCsv.Product product)
        {
            var group = new VisualElement();
            group.AddToClassList("iap-product");
            group.EnableInClassList("iap-product--off", !product.Active);
            group.EnableInClassList("iap-product--error", product.Problems.Count > 0);
            var row = Row(null);
            group.Add(row);

            var title = new VisualElement();
            title.AddToClassList("iap-title");
            title.Add(Value(product, product.Record, "Name", product.Name, "iap-name"));
            if (!product.Active)
            {
                var off = new Label("Off") { tooltip = "Active is FALSE in the blueprint: the stores do not sell it" };
                off.AddToClassList("gdk-badge");
                title.Add(off);
            }

            var storeId = IapStoreIds.ToStoreId(this.appId, product.Id);
            var id      = new Label(product.Id) { tooltip = $"{storeId}\nClick to copy the store id" };
            id.AddToClassList("iap-id");
            id.RegisterCallback<ClickEvent>(_ => EditorGUIUtility.systemCopyBuffer = storeId);

            var text = new VisualElement();
            text.Add(title);
            text.Add(Value(product, product.Record, "Description", product.Description, "iap-description"));
            text.Add(id);
            Cell(row, "product", text);
            Cell(row, "price", Value(product, product.Record, "PriceUsd", product.PriceUsd, "iap-number"));

            var rewards = new VisualElement();
            foreach (var reward in product.Rewards)
            {
                var line = new VisualElement();
                line.AddToClassList("iap-reward");
                line.Add(Value(product, reward.Record, "PayoutAmount", reward.Amount, "iap-number"));
                line.Add(Value(product, reward.Record, "PayoutAssetId", reward.Asset, "iap-asset"));
                rewards.Add(line);
            }

            if (product.Rewards.Count == 0) rewards.Add(Value(product, product.Record, "PayoutAssetId", "", "iap-number"));
            Cell(row, "reward", rewards);
            Cell(row, "value", new Label(this.ValueText(product)));

            foreach (var (key, _) in Stores)
            {
                var (label, state, tooltip) = this.StoreCell(product, key);
                var badge = new Label(label) { tooltip = this.storesAreOld && state != "off" ? "Checked before the last change.\n" + tooltip : tooltip };
                badge.AddToClassList("gdk-badge");
                badge.AddToClassList("iap-badge");
                badge.AddToClassList($"gdk-badge--{state}");
                badge.EnableInClassList("iap-badge--old", this.storesAreOld);
                Cell(row, "store", badge);
            }

            if (product.Problems.Count > 0)
            {
                var problems = new Label(string.Join("\n", product.Problems.Select(problem => problem.Text)));
                problems.AddToClassList("iap-problems");
                group.Add(problems);
            }

            return group;
        }

        /// <summary>One cell of the CSV; red when a check found something wrong with it.</summary>
        private static Label Value(IapProductCsv.Product product, int record, string column, string value, string className)
        {
            var label = new Label(string.IsNullOrEmpty(value) ? "–" : value);
            label.AddToClassList(className);
            label.EnableInClassList("iap-value--error", product.Problems.Any(problem => problem.Record == record && problem.Column == column));
            return label;
        }

        /// <summary>"90.2  +12%": what a dollar buys, against the cheapest product on sale with the same single reward.</summary>
        private string ValueText(IapProductCsv.Product product)
        {
            if (!TryGetValue(product, out var value)) return "–";
            var first = this.products.Where(other => other.Active && TryGetValue(other, out _) && other.Rewards[0].Asset == product.Rewards[0].Asset)
                .OrderBy(other => other.TryGetPrice(out var price) ? price : 0).FirstOrDefault();
            var text = value.ToString("0.#");
            if (first == null || first == product || !TryGetValue(first, out var cheapest)) return text;
            var bonus = Math.Round((value / cheapest - 1) * 100);
            return $"{text}  {(bonus >= 0 ? "+" : "")}{bonus}%";
        }

        private static bool TryGetValue(IapProductCsv.Product product, out decimal value)
        {
            value = 0;
            if (product.Rewards.Count != 1 || !product.TryGetPrice(out var price) || !int.TryParse(product.Rewards[0].Amount, out var amount) || amount <= 0) return false;
            value = amount / price;
            return true;
        }

        private static VisualElement Row(string className)
        {
            var row = new VisualElement();
            row.AddToClassList("iap-row");
            if (className != null) row.AddToClassList(className);
            return row;
        }

        private static void Cell(VisualElement row, string column, VisualElement content)
        {
            var cell = new VisualElement();
            cell.AddToClassList("iap-cell");
            cell.AddToClassList($"iap-cell--{column}");
            cell.Add(content);
            row.Add(cell);
        }

        #endregion
    }
}
