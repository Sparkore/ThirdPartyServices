namespace ServiceImplementation.IAPServices
{
    using System;

    /// <summary>
    /// Store product id of a product in the product CSV: "app id.product id". With the app id in front, the sandbox and the production
    /// app never use the same id. The store sync script (unity-build-workflows: scripts/iap) builds the same ids.
    /// </summary>
    public static class IapStoreIds
    {
        public static string ToStoreId(string appId, string productId) => $"{appId}.{productId}";

        /// <summary>False when the store id belongs to another app.</summary>
        public static bool TryGetProductId(string appId, string storeId, out string productId)
        {
            var prefix = appId + ".";
            var ok     = storeId != null && storeId.Length > prefix.Length && storeId.StartsWith(prefix, StringComparison.Ordinal);
            productId = ok ? storeId.Substring(prefix.Length) : null;
            return ok;
        }
    }
}
