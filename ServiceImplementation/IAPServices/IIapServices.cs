namespace ServiceImplementation.IAPServices
{
    using System;
    using System.Collections.Generic;
    using Cysharp.Threading.Tasks;
    using UnityEngine.Purchasing;

    public interface IIapServices
    {
        event Action<Order> OnPurchaseConfirmed;

        /// <summary>Each step of a purchase (click, store result, delivery, confirmation, audit), for analytics.</summary>
        event Action<IapFlowEvent> OnPurchaseFlow;

        /// <summary>Connects to the store and fetches the products. Later calls return the first one's task, so it is safe to call again
        /// (e.g. after the user data was reloaded).</summary>
        /// <param name="environment">Unity Services environment, used only when nothing else has started Unity Services.</param>
        UniTask          Initialize(Dictionary<string, ProductType> iapPacks, string environment = "production");
        UniTask          PurchaseProduct(string productId);
        Product          FindProduct(string productId);
        UniTask<Product> FetchProduct(string productId);
        string           GetLocalizedPriceString(string productId, string defaultValue = "");
        decimal          GetLocalizedPrice(string productId, decimal defaultValue = 0);
        bool             IsProductAvailable(string productId);
    }
}
