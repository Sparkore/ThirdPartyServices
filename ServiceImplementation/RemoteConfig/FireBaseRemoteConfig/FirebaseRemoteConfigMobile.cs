#if FIREBASE_REMOTE_CONFIG
namespace ServiceImplementation.FireBaseRemoteConfig
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading.Tasks;
    using Cysharp.Threading.Tasks;
    using Firebase;
    using Firebase.Extensions;
    using Firebase.RemoteConfig;
    using GameFoundation.Scripts.Utilities.LogService;
    using UnityEngine;
    using Zenject;

    /// <summary>
    /// We need to use MonoBehaviour to use Firebase Remote Config
    /// </summary>
    internal class FirebaseRemoteConfigMobile : MonoBehaviour, IRemoteConfig
    {
        [Inject] private readonly ILogService logger;
        [Inject] private readonly SignalBus   signalBus;

        // The shared Firebase start-up (FirebaseInstaller). Games that do not bind it get the old behaviour: this class starts Firebase itself.
        [InjectOptional] private readonly ServiceImplementation.FirebaseServices.IFirebaseAppService firebaseApp;

        // Custom signals set before the first fetch (e.g. sparkore_env from remote content), so conditions on them match it.
        [InjectOptional] private readonly List<IRemoteConfigCustomSignals> customSignals;

        private readonly List<Action<IReadOnlyCollection<string>>> updateListeners = new();
        private volatile bool                                      firebaseReady;
        private          bool                                      realtimeSubscribed;

        public bool IsConfigFetchedSucceed { get; private set; }

        public void Initialize() { this.InitFirebase(); }

        private void InitFirebase()
        {
            this.logger.Log($"onelog: FirebaseRemoteConfig InitFirebase");
            if (this.firebaseApp != null)
            {
                this.InitWithSharedStartUp();
                return;
            }

            FirebaseApp.CheckAndFixDependenciesAsync().ContinueWith(task =>
            {
                var dependencyStatus = task.Result;

                this.logger.Log($"onelog: FirebaseRemoteConfig CheckAndFixDependenciesAsync {dependencyStatus}");
                if (dependencyStatus == DependencyStatus.Available)
                {
                    this.FetchDataAsync();
                }
                else
                {
                    this.logger.Error($"Could not resolve all Firebase dependencies: {dependencyStatus}");
                    UniTask.Post(() => this.ReportFetchFailed($"Firebase dependencies {dependencyStatus}"));
                }
            });
        }

        private async void InitWithSharedStartUp()
        {
            // The shared service logs why Firebase could not start (e.g. no google-services file).
            if (!await this.firebaseApp.WhenReady())
            {
                this.ReportFetchFailed("Firebase did not start");
                return;
            }

            await this.FetchDataAsync();
        }

        private async Task FetchDataAsync()
        {
            this.firebaseReady = true;
            await this.ApplyCustomSignalsAsync();

            var fetchTask =
                FirebaseRemoteConfig.DefaultInstance.FetchAsync(
                    TimeSpan.Zero);

            await fetchTask.ContinueWithOnMainThread(this.FetchComplete);
        }

        private async Task ApplyCustomSignalsAsync()
        {
            if (this.customSignals == null || this.customSignals.Count == 0) return;

            var signals = new Dictionary<string, object>();
            foreach (var provider in this.customSignals)
            {
                IReadOnlyDictionary<string, object> values;
                try
                {
                    values = provider?.CustomSignals;
                }
                catch (Exception e)
                {
                    this.logger.Error($"onelog: FirebaseRemoteConfig custom signals of {provider?.GetType().Name} failed: {e.Message}");
                    continue;
                }

                if (values == null) continue;
                foreach (var pair in values)
                    if (!string.IsNullOrEmpty(pair.Key) && pair.Value != null) signals[pair.Key] = pair.Value;
            }

            if (signals.Count == 0) return;
            try
            {
                await FirebaseRemoteConfig.DefaultInstance.SetCustomSignalsAsync(signals);
                this.logger.Log($"onelog: FirebaseRemoteConfig custom signals set: {string.Join(", ", signals.Select(p => $"{p.Key}={p.Value}"))}");
            }
            catch (Exception e)
            {
                // The fetch still runs; conditions on these signals then do not match it.
                this.logger.Error($"onelog: FirebaseRemoteConfig could not set custom signals: {e.Message}");
            }
        }

        private void FetchComplete(Task fetchTask)
        {
            if (fetchTask.IsCanceled)
            {
                this.logger.Log($"onelog: FirebaseRemoteConfig Fetch canceled.");
            }
            else if (fetchTask.IsFaulted)
            {
                this.logger.Log($"onelog: FirebaseRemoteConfig Fetch encountered an error.");
            }
            else if (fetchTask.IsCompleted)
            {
                this.logger.Log($"onelog: FirebaseRemoteConfig Fetch completed successfully!");
            }

            var info = FirebaseRemoteConfig.DefaultInstance.Info;
            this.logger.Log($"onelog: FirebaseRemoteConfig FetchComplete {info.LastFetchStatus}");
            this.TrySubscribeRealtime();

            switch (info.LastFetchStatus)
            {
                case LastFetchStatus.Success:
                    FirebaseRemoteConfig.DefaultInstance.ActivateAsync().ContinueWithOnMainThread(task =>
                    {
                        if (task.IsFaulted || task.IsCanceled)
                        {
                            this.ReportFetchFailed("activate failed");
                            return;
                        }

                        this.logger.Log($"onelog: FirebaseRemoteConfig Remote data loaded and ready (last fetch time {info.FetchTime}).");
                        this.IsConfigFetchedSucceed = true;
                        this.signalBus.Fire(new RemoteConfigFetchedSucceededSignal(this));
                    });

                    break;
                case LastFetchStatus.Failure:
                    switch (info.LastFetchFailureReason)
                    {
                        case FetchFailureReason.Error:
                            this.logger.Log($"onelog: FirebaseRemoteConfig Fetch failed for unknown reason");

                            break;
                        case FetchFailureReason.Throttled:
                            this.logger.Log($"onelog: FirebaseRemoteConfig Fetch throttled until " + info.ThrottledEndTime);

                            break;
                        case FetchFailureReason.Invalid:
                            break;
                        default:
                            throw new ArgumentOutOfRangeException();
                    }

                    this.ReportFetchFailed(info.LastFetchFailureReason.ToString());
                    break;
                case LastFetchStatus.Pending:
                    this.logger.Log($"onelog: FirebaseRemoteConfig Latest Fetch call still pending.");
                    this.ReportFetchFailed("still pending");
                    break;
                default:
                    throw new ArgumentOutOfRangeException();
            }
        }

        // A fetch that ends without fresh values is reported too, so whoever waits for it (RemoteConfigLoader) stops now rather than
        // at its timeout. TryFire: projects that install this provider without RemoteConfigServicesInstaller do not declare the signal.
        private void ReportFetchFailed(string reason)
        {
            this.logger.Log($"onelog: FirebaseRemoteConfig fetch ended without fresh values ({reason}).");
            this.signalBus.TryFire(new RemoteConfigFetchFailedSignal(this, reason));
        }

        #region Activate and Realtime

        public async UniTask<bool> ActivateAsync()
        {
            if (!this.firebaseReady) return false;
            try
            {
                var activated = await FirebaseRemoteConfig.DefaultInstance.ActivateAsync();
                if (activated) this.IsConfigFetchedSucceed = true;
                return activated;
            }
            catch (Exception e)
            {
                this.logger.Error($"onelog: FirebaseRemoteConfig activate failed: {e.Message}");
                return false;
            }
        }

        public void AddUpdateListener(Action<IReadOnlyCollection<string>> onUpdated)
        {
            if (onUpdated == null || this.updateListeners.Contains(onUpdated)) return;
            this.updateListeners.Add(onUpdated);
            this.TrySubscribeRealtime();
        }

        public void RemoveUpdateListener(Action<IReadOnlyCollection<string>> onUpdated) { this.updateListeners.Remove(onUpdated); }

        // Realtime Remote Config: Firebase opens its connection when the first handler is added (after start-up, once someone listens).
        private void TrySubscribeRealtime()
        {
            if (this.realtimeSubscribed || !this.firebaseReady || this.updateListeners.Count == 0) return;
            this.realtimeSubscribed = true;
            FirebaseRemoteConfig.DefaultInstance.OnConfigUpdateListener += this.OnConfigUpdate;
            this.logger.Log("onelog: FirebaseRemoteConfig Realtime updates on.");
        }

        // Called on a Firebase thread: the keys go to the listeners on the main thread.
        private void OnConfigUpdate(object sender, ConfigUpdateEventArgs args)
        {
            if (args.Error != RemoteConfigError.None)
            {
                this.logger.Warning($"onelog: FirebaseRemoteConfig Realtime update error: {args.Error}");
                return;
            }

            var keys = (IReadOnlyCollection<string>)(args.UpdatedKeys?.ToList() ?? new List<string>());
            UniTask.Post(() =>
            {
                foreach (var listener in this.updateListeners.ToList())
                {
                    try
                    {
                        listener(keys);
                    }
                    catch (Exception e)
                    {
                        this.logger.Exception(e);
                    }
                }
            });
        }

        private void OnDestroy()
        {
            if (!this.realtimeSubscribed) return;
            this.realtimeSubscribed = false;
            FirebaseRemoteConfig.DefaultInstance.OnConfigUpdateListener -= this.OnConfigUpdate;
        }

        #endregion

        #region Get Data Remote Config
        public string GetRemoteConfigStringValue(string key, string defaultValue) { return !this.HasKey(key) ? defaultValue : FirebaseRemoteConfig.DefaultInstance.GetValue(key).StringValue; }

        public bool GetRemoteConfigBoolValue(string key, bool defaultValue)
        {
            if (!this.HasKey(key) || !this.IsConfigFetchedSucceed)
            {
                return defaultValue;
            }

            var value = FirebaseRemoteConfig.DefaultInstance.GetValue(key).StringValue;

            return bool.TryParse(value, out var result) && result;
        }

        public long GetRemoteConfigLongValue(string key, long defaultValue)
        {
            if (!this.HasKey(key) || !this.IsConfigFetchedSucceed)
            {
                return defaultValue;
            }

            var value = FirebaseRemoteConfig.DefaultInstance.GetValue(key).StringValue;

            return long.TryParse(value, out var result) ? result : defaultValue;
        }

        public double GetRemoteConfigDoubleValue(string key, double defaultValue)
        {
            if (!this.HasKey(key) || !this.IsConfigFetchedSucceed)
            {
                return defaultValue;
            }

            var value = FirebaseRemoteConfig.DefaultInstance.GetValue(key).StringValue;

            return double.TryParse(value, out var result) ? result : defaultValue;
        }

        public int GetRemoteConfigIntValue(string key, int defaultValue)
        {
            if (!this.HasKey(key) || !this.IsConfigFetchedSucceed)
            {
                return defaultValue;
            }

            var value = FirebaseRemoteConfig.DefaultInstance.GetValue(key).StringValue;

            return int.TryParse(value, out var result) ? result : defaultValue;
        }

        public float GetRemoteConfigFloatValue(string key, float defaultValue)
        {
            if (!this.HasKey(key) || !this.IsConfigFetchedSucceed)
            {
                return defaultValue;
            }

            var value = FirebaseRemoteConfig.DefaultInstance.GetValue(key).StringValue;

            return float.TryParse(value, out var result) ? result : defaultValue;
        }

        private bool HasKey(string key) { return FirebaseRemoteConfig.DefaultInstance.Keys != null && FirebaseRemoteConfig.DefaultInstance.Keys.Contains(key); }
        #endregion
    }
}
#endif
