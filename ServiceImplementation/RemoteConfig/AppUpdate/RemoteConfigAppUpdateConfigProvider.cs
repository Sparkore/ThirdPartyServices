namespace ServiceImplementation.FireBaseRemoteConfig.AppUpdate
{
    using System;
    using System.Text.RegularExpressions;
    using Cysharp.Threading.Tasks;
    using GameFoundation.Scripts.AppUpdate;
    using GameFoundation.Scripts.RemoteContent;
    using GameFoundation.Scripts.Utilities.ApplicationServices;
    using Newtonsoft.Json;
    using UnityEngine;

    /// <summary>
    /// Reads the app update policy (force / optional update, store URLs) from the remote config key <see cref="RemoteConfigKey"/>
    /// (JSON format: com.gdk.core AppUpdate/docs/app_update_module.md §8), raised to the remote content minimum
    /// <see cref="ContentDeliveryKeys.MinAppVersion"/> (<c>sparkore_min_app_version</c>, written by Sparkore Hub per platform): below
    /// it the app must update (force update) and loads no remote content.
    /// Returns nothing unless remote config was fetched successfully in this session, so an old cached minimum version can never
    /// lock players out. Moved here from BackpackAdventures' game code.
    /// </summary>
    public class RemoteConfigAppUpdateConfigProvider : IAppUpdateConfigProvider
    {
        public const string RemoteConfigKey = "app_update_config_v1";

        private readonly IRemoteConfig remoteConfig;

        public RemoteConfigAppUpdateConfigProvider(IRemoteConfig remoteConfig) { this.remoteConfig = remoteConfig; }

        public UniTask<AppUpdateConfig> GetConfigAsync()
        {
            if (!this.remoteConfig.IsConfigFetchedSucceed)
            {
                Debug.LogWarning("[AppUpdate] Remote Config was not fetched successfully in this session. Ignoring cached app-update values.");
                return UniTask.FromResult<AppUpdateConfig>(null);
            }

            var json = this.remoteConfig.GetRemoteConfigStringValue(RemoteConfigKey, string.Empty);
            if (Debug.isDebugBuild) Debug.Log($"[AppUpdate] Remote config '{RemoteConfigKey}' raw value: {json}");

            AppUpdateConfig config = null;
            if (!string.IsNullOrWhiteSpace(json))
            {
                try
                {
                    config = JsonConvert.DeserializeObject<AppUpdateConfig>(json);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[AppUpdate] Failed to parse remote config key '{RemoteConfigKey}': {ex.Message}\n{json}");
                }
            }

            var contentMinimum = this.remoteConfig.GetRemoteConfigStringValue(ContentDeliveryKeys.MinAppVersion, string.Empty)?.Trim();
            return UniTask.FromResult(WithMinimum(config, contentMinimum));
        }

        private static readonly Regex NumericVersion = new(@"^\d+(\.\d+)*$", RegexOptions.CultureInvariant);

        /// <summary>
        /// <paramref name="config"/> with every platform's minimum version raised to <paramref name="minimum"/> (the value Remote Config
        /// serves this device already is its platform's). A missing config is created for it; an empty or non-numeric minimum changes nothing.
        /// </summary>
        public static AppUpdateConfig WithMinimum(AppUpdateConfig config, string minimum)
        {
            if (string.IsNullOrWhiteSpace(minimum)) return config;
            if (!NumericVersion.IsMatch(minimum))
            {
                Debug.LogWarning($"[AppUpdate] Remote config '{ContentDeliveryKeys.MinAppVersion}' ignored: '{minimum}' is not a numeric version.");
                return config;
            }

            config ??= new AppUpdateConfig();
            config.Android = Raise(config.Android, minimum);
            config.Ios     = Raise(config.Ios, minimum);
            config.WebGL   = Raise(config.WebGL, minimum);
            config.Editor  = Raise(config.Editor, minimum);
            return config;
        }

        private static AppUpdatePlatformConfig Raise(AppUpdatePlatformConfig platform, string minimum)
        {
            platform ??= new AppUpdatePlatformConfig();
            if (string.IsNullOrWhiteSpace(platform.MinVersion) || VersionComparer.IsBelow(platform.MinVersion, minimum)) platform.MinVersion = minimum;
            return platform;
        }
    }
}
