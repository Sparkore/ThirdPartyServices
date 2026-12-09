namespace ServiceImplementation.IAPServices
{
    using System;
    using System.Collections.Generic;
    using GameConfigs;
    using UnityEngine;

    /// <summary>In-app purchase settings, edited in the GDK Manager "Economy > IAP" page.</summary>
    public class IapConfig : ScriptableObject, IGameConfig
    {
        [Tooltip("com.unity.purchasing version the IAP page installs.")]
        [SerializeField] private string packageVersion = "5.4.3";

        [Tooltip("Google Play Console > Monetize > Monetization setup > Licensing: the Base64 RSA public key of this app. " +
                 "Receipts of Android purchases are checked with it. It is a public key, not a secret.")]
        [TextArea(3, 6)]
        [SerializeField] private string googlePlayLicenceKey = "";

        [Tooltip("Blueprint CSV that lists the products (in the active blueprint version folder).")]
        [SerializeField] private string productBlueprint = "IapProduct";

        [Tooltip("GitHub workflow that compares the products with Google Play and the App Store, and updates them.")]
        [SerializeField] private string syncWorkflow = "40-sync-iap-products.yml";

        [Tooltip("Store setup steps someone ticked as done on the IAP page, so the whole team sees them. Only used by the editor.")]
        [SerializeField] private List<string> doneSetupSteps = new();

        public string PackageVersion       => this.packageVersion;
        public string GooglePlayLicenceKey => this.googlePlayLicenceKey;
        public string ProductBlueprint     => this.productBlueprint;
        public string SyncWorkflow         => this.syncWorkflow;

        public bool IsSetupStepDone(string step) => this.doneSetupSteps.Contains(step);

#if UNITY_EDITOR
        public void SetSetupStepDone(string step, bool done)
        {
            this.doneSetupSteps.Remove(step);
            if (done) this.doneSetupSteps.Add(step);
            UnityEditor.EditorUtility.SetDirty(this);
            UnityEditor.AssetDatabase.SaveAssetIfDirty(this);
        }
#endif

        /// <summary>The licence key as bytes; null when it is empty or not Base64.</summary>
        public byte[] GetGooglePlayPublicKey() => DecodeKey(this.googlePlayLicenceKey);

        public static byte[] DecodeKey(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return null;
            try
            {
                return Convert.FromBase64String(string.Concat(key.Split((char[])null, StringSplitOptions.RemoveEmptyEntries)));
            }
            catch (FormatException)
            {
                return null;
            }
        }
    }
}
