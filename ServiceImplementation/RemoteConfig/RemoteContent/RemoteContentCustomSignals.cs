namespace ServiceImplementation.FireBaseRemoteConfig.RemoteContent
{
    using System.Collections.Generic;
    using GameConfigs;
    using GameFoundation.Scripts.RemoteContent;

    /// <summary>
    /// The custom signal <c>sparkore_env</c> = this build's environment (<see cref="RemoteContentConfig.Environment"/>: dev,
    /// staging or prod), set by the Remote Config provider before its first fetch so the Hub's environment conditions match. None
    /// when the game has no RemoteContentConfig or uses Embedded delivery.
    /// </summary>
    public sealed class RemoteContentCustomSignals : IRemoteConfigCustomSignals
    {
        private readonly IReadOnlyDictionary<string, object> signals;

        public RemoteContentCustomSignals(GDKConfig gdkConfig)
        {
            var config = gdkConfig != null && gdkConfig.HasGameConfig<RemoteContentConfig>() ? gdkConfig.GetGameConfig<RemoteContentConfig>() : null;
            this.signals = config != null && config.DeliveryMode == RemoteContentDeliveryMode.Remote && !string.IsNullOrWhiteSpace(config.Environment)
                ? new Dictionary<string, object> { [ContentDeliveryKeys.EnvironmentSignal] = config.Environment.Trim() }
                : new Dictionary<string, object>();
        }

        public IReadOnlyDictionary<string, object> CustomSignals => this.signals;
    }
}
