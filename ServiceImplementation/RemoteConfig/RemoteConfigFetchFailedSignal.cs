namespace ServiceImplementation.FireBaseRemoteConfig
{
    /// <summary>
    /// Fired when this session's remote config fetch ended without fresh values (offline, throttled, failed or cancelled), so code
    /// that waits for the fetch (<see cref="RemoteConfigLoader"/>) stops at once instead of running into its timeout. The last
    /// activated values stay readable.
    /// </summary>
    public class RemoteConfigFetchFailedSignal
    {
        public IRemoteConfig RemoteConfig { get; }
        public string        Reason       { get; }

        public RemoteConfigFetchFailedSignal(IRemoteConfig remoteConfig, string reason)
        {
            this.RemoteConfig = remoteConfig;
            this.Reason       = reason;
        }
    }
}
