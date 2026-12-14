namespace ServiceImplementation.FireBaseRemoteConfig
{
    using System.Collections.Generic;

    /// <summary>
    /// Custom signals the Remote Config provider sets before its first fetch, so conditions can target them (Firebase: custom
    /// signal conditions, Firebase Unity SDK 13.17.0 or later). Bind any number; the provider merges them (a later binding wins a
    /// key). Providers without custom signals (ByteBrew, UGS, WebGL) ignore them.
    /// </summary>
    public interface IRemoteConfigCustomSignals
    {
        /// <summary> Signal name to value (string, long or double). </summary>
        IReadOnlyDictionary<string, object> CustomSignals { get; }
    }
}
