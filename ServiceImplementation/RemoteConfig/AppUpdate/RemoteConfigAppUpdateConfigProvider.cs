namespace ServiceImplementation.FireBaseRemoteConfig.AppUpdate
{
    using System;
    using Cysharp.Threading.Tasks;
    using GameFoundation.Scripts.AppUpdate;
    using Newtonsoft.Json;
    using UnityEngine;

    /// <summary>
    /// Reads the app update policy (force / optional update, store URLs) from the remote config key <see cref="RemoteConfigKey"/>
    /// (JSON format: com.gdk.core AppUpdate/docs/app_update_module.md §8).
    /// Returns nothing unless remote config was fetched successfully in this session, so an old cached minimum version can never
    /// lock players out. Moved here from BackpackAdventures' game code unchanged.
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
            if (string.IsNullOrWhiteSpace(json)) return UniTask.FromResult<AppUpdateConfig>(null);

            try
            {
                return UniTask.FromResult(JsonConvert.DeserializeObject<AppUpdateConfig>(json));
            }
            catch (Exception ex)
            {
                Debug.LogError($"[AppUpdate] Failed to parse remote config key '{RemoteConfigKey}': {ex.Message}\n{json}");
                return UniTask.FromResult<AppUpdateConfig>(null);
            }
        }
    }
}
