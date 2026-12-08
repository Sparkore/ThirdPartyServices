namespace ServiceImplementation.FireBaseRemoteConfig.RemoteContent
{
    using System.Threading;
    using Cysharp.Threading.Tasks;
    using GameFoundation.Scripts.RemoteContent;

    /// <summary>
    /// Remote content override source <c>remote-config</c>: the data release / assets build this player uses, read from the remote
    /// config keys set in RemoteContentConfig (default <c>content_data_release</c>, <c>content_assets_build</c>). Works with any
    /// <see cref="IRemoteConfig"/> provider (Firebase, ByteBrew, UGS), so app version conditions and A/B experiments are the
    /// provider's own. Sparkore Hub writes the per-app-version values; experiments override them for their groups.
    /// Values count only when fetched this session: a stale cached mapping must not pin a player to an old release.
    /// </summary>
    public sealed class RemoteConfigContentOverrideSource : IContentOverrideSource
    {
        public const string SourceId = "remote-config";

        private readonly IRemoteConfig      remoteConfig;
        private readonly RemoteConfigLoader loader;

        public RemoteConfigContentOverrideSource(IRemoteConfig remoteConfig, RemoteConfigLoader loader)
        {
            this.remoteConfig = remoteConfig;
            this.loader       = loader;
        }

        public string Id => SourceId;

        public async UniTask<ContentOverride> ResolveAsync(ContentOverrideContext context, CancellationToken cancellation)
        {
            // Bounded by the remote content service (RemoteContentConfig → Override wait seconds).
            if (!await this.loader.WaitAsync(cancellation)) return null;

            return new ContentOverride
            {
                source        = SourceId,
                dataReleaseId = this.remoteConfig.GetRemoteConfigStringValue(context.Config.DataReleaseKey, string.Empty)?.Trim(),
                assetsBuildId = this.remoteConfig.GetRemoteConfigStringValue(context.Config.AssetsBuildKey, string.Empty)?.Trim(),
            };
        }
    }
}
