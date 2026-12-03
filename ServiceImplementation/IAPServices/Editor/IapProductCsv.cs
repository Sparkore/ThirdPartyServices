namespace ServiceImplementation.IAPServices.Editor
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Text.RegularExpressions;
    using DataManager.Blueprint.BlueprintReader.Csv;

    /// <summary>
    /// The product CSV as the GDK Manager shows it. Read only: products are edited in the blueprint, like all other data.
    /// The checks are the ones of the store sync script (unity-build-workflows: scripts/iap/sync_iap_products.py), so a mistake shows before a run on GitHub.
    /// </summary>
    public sealed class IapProductCsv
    {
        public sealed class Product
        {
            public int           Record;   // line of the CSV, without the header
            public string        Id, Type, PriceUsd, Name, Description;
            public bool          Active;
            public List<Reward>  Rewards  = new();
            public List<Problem> Problems = new();

            public bool TryGetPrice(out decimal price) =>
                decimal.TryParse(this.PriceUsd, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out price) && price > 0 && price == Math.Round(price, 2);
        }

        /// <summary>The first reward is on the product's own record, the others on records without an Id below it.</summary>
        public sealed class Reward
        {
            public int    Record;
            public string Asset, Amount;
        }

        /// <summary>What is wrong, and the column (and record) of the cell to fix.</summary>
        public sealed class Problem
        {
            public int    Record;
            public string Column, Text;
        }

        private readonly List<string[]> records;

        private IapProductCsv(List<string[]> records) => this.records = records;

        public static IapProductCsv Parse(string text) => new(CsvReader.ReadAll(text.TrimStart('\uFEFF')));

        private string Get(int record, string column)
        {
            var index = Array.IndexOf(this.records[0], column);
            return index >= 0 && index < this.records[record].Length ? this.records[record][index].Trim() : "";
        }

        /// <param name="currencyIds">Known currency ids; null skips that check.</param>
        public List<Product> Read(string appId, ICollection<string> currencyIds)
        {
            var products = new List<Product>();
            for (var record = 1; record < this.records.Count; record++)
            {
                if (this.Get(record, "Id").Length > 0)
                {
                    var product = new Product
                    {
                        Record      = record,
                        Id          = this.Get(record, "Id"),
                        Type        = this.Get(record, "Type"),
                        PriceUsd    = this.Get(record, "PriceUsd"),
                        Name        = this.Get(record, "Name"),
                        Description = this.Get(record, "Description"),
                        Active      = this.Get(record, "Active").ToUpperInvariant() == "TRUE",
                    };
                    this.Check(product, appId, products);
                    products.Add(product);
                }

                var asset = this.Get(record, "PayoutAssetId");
                if (asset.Length == 0 || products.Count == 0) continue;
                var amount = this.Get(record, "PayoutAmount");
                var owner  = products[^1];
                owner.Rewards.Add(new Reward { Record = record, Asset = asset, Amount = amount });
                if (!int.TryParse(amount, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number <= 0)
                    owner.Problems.Add(new Problem { Record = record, Column = "PayoutAmount", Text = $"The amount of {asset} must be a whole number above 0" });
                if (this.Get(record, "AssetType") == "Currency" && currencyIds != null && !currencyIds.Contains(asset))
                    owner.Problems.Add(new Problem { Record = record, Column = "PayoutAssetId", Text = $"'{asset}' is not in Resource.csv" });
            }

            foreach (var product in products.Where(product => product.Rewards.Count == 0))
                product.Problems.Add(new Problem { Record = product.Record, Column = "PayoutAssetId", Text = "It gives nothing" });
            return products;
        }

        private void Check(Product product, string appId, List<Product> before)
        {
            void Require(bool ok, string column, string text)
            {
                if (!ok) product.Problems.Add(new Problem { Record = product.Record, Column = column, Text = text });
            }

            Require(before.All(other => other.Id != product.Id), "Id", "The Id is used twice");
            Require(Regex.IsMatch(product.Id, "^[a-z0-9][a-z0-9_]*$"), "Id", "The Id may only have a-z, 0-9 and _");
            Require(IapStoreIds.ToStoreId(appId, product.Id).Length <= 100, "Id", "The store id is longer than 100 characters");
            Require(product.Type == nameof(ProductType.Consumable), "Type", "Only Consumable products are synced");
            Require(product.TryGetPrice(out _), "PriceUsd", "The price must be above 0 with at most 2 decimals, e.g. 4.99");
            Require(product.Name.Length is >= 2 and <= 30, "Name", $"The name must have 2 to 30 characters (it has {product.Name.Length})");
            Require(product.Description.Length is >= 1 and <= 45, "Description", $"The description must have 1 to 45 characters (it has {product.Description.Length})");
            Require(this.Get(product.Record, "Active").ToUpperInvariant() is "TRUE" or "FALSE", "Active", "Active must be TRUE or FALSE");
        }
    }
}
