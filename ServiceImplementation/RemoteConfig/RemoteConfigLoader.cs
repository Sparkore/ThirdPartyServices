namespace ServiceImplementation.FireBaseRemoteConfig
{
    using System;
    using Cysharp.Threading.Tasks;
    using UnityEngine;
    using Zenject;

    /// <summary>
    /// Fetches remote config once per session for the loading screen, never longer than the timeout set in the "Remote Config" tab.
    /// A provider that reports a failed fetch (<see cref="RemoteConfigFetchFailedSignal"/>, Firebase) ends the wait at once; one that only
    /// reports success would leave callers waiting, so the wait is always bounded by a timeout as well. The wait is skipped on the first
    /// launch (the fetch then serves the next launch).
    /// </summary>
    public sealed class RemoteConfigLoader
    {
        // Set after the first successful fetch: later launches have fetched before and may wait for fresh values.
        private const string FetchedBeforeKey = "gdk.remote_config.fetched_before";

        private readonly IRemoteConfig            remoteConfig;
        private readonly SignalBus                signalBus;
        private readonly RemoteConfigFetchConfig  config;
        private readonly UniTaskCompletionSource  fetched = new();
        private          bool                     started;

        public RemoteConfigLoader(IRemoteConfig remoteConfig, SignalBus signalBus, [InjectOptional] RemoteConfigFetchConfig config = null)
        {
            this.remoteConfig = remoteConfig;
            this.signalBus    = signalBus;
            this.config       = config;
        }

        /// <summary>True when this session fetched remote config successfully (values are fresh).</summary>
        public bool IsFetched => this.remoteConfig.IsConfigFetchedSucceed;

        /// <summary>
        /// Starts the fetch (once per session) and waits for it, at most the configured timeout.
        /// Returns true when fresh values are available. On the first launch it returns at once unless "Wait on first launch" is on.
        /// </summary>
        public async UniTask<bool> FetchAsync()
        {
            var firstLaunch = PlayerPrefs.GetInt(FetchedBeforeKey, 0) == 0;
            this.StartFetch();
            if (this.IsFetched) return true;

            if (firstLaunch && (this.config == null || !this.config.WaitOnFirstLaunch))
            {
                Debug.Log("[RemoteConfig] First launch: fetching in the background, the values are used from the next launch.");
                return false;
            }

            var timeout = this.config?.FetchTimeoutSeconds ?? 5f;
            var winner  = await UniTask.WhenAny(this.fetched.Task, UniTask.Delay(TimeSpan.FromSeconds(timeout), DelayType.Realtime));
            if (winner == 1) Debug.LogWarning($"[RemoteConfig] Fetch did not finish within {timeout}s. Continuing without fresh values.");
            else if (!this.IsFetched) Debug.LogWarning("[RemoteConfig] Fetch failed (offline, throttled or an error). Continuing without fresh values.");
            return this.IsFetched;
        }

        /// <summary>
        /// Starts the fetch (once per session) and waits for it until <paramref name="cancellation"/>, also on the first launch:
        /// for callers that need this session's values when they can get them (remote content overrides, A/B tests) and bound the
        /// wait themselves. Returns true when fresh values are available.
        /// </summary>
        public async UniTask<bool> WaitAsync(System.Threading.CancellationToken cancellation)
        {
            this.StartFetch();
            if (this.IsFetched) return true;
            try
            {
                await this.fetched.Task.AttachExternalCancellation(cancellation);
            }
            catch (OperationCanceledException)
            {
                // The caller's time is up: it continues without fresh values.
            }

            // External cancellation tokens or provider signals may resume off the Unity main thread.
            await UniTask.SwitchToMainThread();
            return this.IsFetched;
        }

        private void StartFetch()
        {
            if (this.started) return;
            this.started = true;

            if (this.remoteConfig.IsConfigFetchedSucceed)
            {
                this.OnFetched();
                return;
            }

            this.signalBus.Subscribe<RemoteConfigFetchedSucceededSignal>(this.OnFetched);
            this.signalBus.Subscribe<RemoteConfigFetchFailedSignal>(this.OnFetchFailed);
            this.remoteConfig.Initialize();
        }

        private void OnFetched()
        {
            PlayerPrefs.SetInt(FetchedBeforeKey, 1);
            this.fetched.TrySetResult();
        }

        // The fetch is over without fresh values: the waits end now (IsFetched stays false) instead of at their timeout.
        private void OnFetchFailed() => this.fetched.TrySetResult();
    }
}
