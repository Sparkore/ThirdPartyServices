namespace ServiceImplementation.FireBaseRemoteConfig.RemoteContent
{
    using GameFoundation.Scripts.RemoteContent;
    using Zenject;

    /// <summary>
    /// Lets Remote Config choose the remote content (the Data and Assets versions, storages and minimum app version written by
    /// Sparkore Hub), in one call for the project installer, after <see cref="RemoteConfigServicesInstaller"/>:
    /// <code>RemoteConfigContentDeliveryInstaller.Install(this.Container);</code>
    /// Binds <see cref="IContentDeliverySource"/> and the custom signal <c>sparkore_env</c> set before the first fetch.
    /// </summary>
    public class RemoteConfigContentDeliveryInstaller : Installer<RemoteConfigContentDeliveryInstaller>
    {
        public override void InstallBindings()
        {
            this.Container.BindInterfacesTo<RemoteConfigContentDeliverySource>().AsSingle();
            this.Container.Bind<IRemoteConfigCustomSignals>().To<RemoteContentCustomSignals>().AsSingle();
        }
    }
}
