namespace ServiceImplementation.FireBaseRemoteConfig.RemoteContent
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using Cysharp.Threading.Tasks;
    using GameFoundation.Scripts.RemoteContent;
    using UnityEngine;

    /// <summary>
    /// Remote content delivery through Remote Config (contract: Sparkore Hub <c>docs/technical/remote-config-delivery.md</c>): the
    /// four <see cref="ContentDeliveryKeys"/> parameters, read with any <see cref="IRemoteConfig"/> provider. Firebase is the one
    /// the Hub writes: it sets the custom signal <c>sparkore_env</c> (<see cref="RemoteContentCustomSignals"/>) before its first
    /// fetch and sends Realtime updates. Other providers (ByteBrew, UGS) read the same keys without signal or Realtime.
    /// <list type="bullet">
    ///     <item><see cref="FetchAsync"/> starts the shared fetch (<see cref="RemoteConfigLoader"/>) and waits for it at most the timeout,
    ///         also on a first launch.</item>
    ///     <item><see cref="Get"/> reads the activated values: this session's, or the last activated ones (Firebase keeps them on
    ///         the device) when the fetch failed.</item>
    ///     <item>A Realtime update touching one of the four keys is activated and raises <see cref="Changed"/>.</item>
    /// </list>
    /// </summary>
    public sealed class RemoteConfigContentDeliverySource : IContentDeliverySource, IDisposable
    {
        private readonly IRemoteConfig      remoteConfig;
        private readonly RemoteConfigLoader loader;
        private          bool               listening;

        public RemoteConfigContentDeliverySource(IRemoteConfig remoteConfig, RemoteConfigLoader loader)
        {
            this.remoteConfig = remoteConfig;
            this.loader       = loader;
        }

        public event Action Changed;

        public async UniTask<bool> FetchAsync(TimeSpan timeout, CancellationToken cancellation)
        {
            this.Listen();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            using var timer    = deadline.CancelAfterSlim(timeout, DelayType.Realtime);
            var fresh = await this.loader.WaitAsync(deadline.Token);
            cancellation.ThrowIfCancellationRequested();
            return fresh;
        }

        public string Get(string key)
        {
            var value = this.remoteConfig.GetRemoteConfigStringValue(key, string.Empty);
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }

        private void Listen()
        {
            if (this.listening) return;
            this.listening = true;
            this.remoteConfig.AddUpdateListener(this.OnUpdated);
        }

        private void OnUpdated(IReadOnlyCollection<string> keys)
        {
            if (keys == null || !keys.Any(k => ContentDeliveryKeys.All.Contains(k))) return;
            this.ActivateAndNotify().Forget();
        }

        private async UniTaskVoid ActivateAndNotify()
        {
            // False when another listener already activated these values: the content may still have changed, so notify anyway.
            var activated = await this.remoteConfig.ActivateAsync();
            await UniTask.SwitchToMainThread();
            Debug.Log($"[RemoteContent] Realtime Remote Config update of the content parameters (activated now: {activated}).");
            this.Changed?.Invoke();
        }

        public void Dispose()
        {
            if (!this.listening) return;
            this.listening = false;
            this.remoteConfig.RemoveUpdateListener(this.OnUpdated);
        }
    }
}
