namespace ServiceImplementation.FireBaseRemoteConfig.RemoteContent
{
    using GameFoundation.Scripts.RemoteContent;
    using Zenject;

    /// <summary>
    /// Lets remote config choose the remote content (app version mappings, data A/B tests), in one call for the project installer,
    /// after <see cref="RemoteConfigServicesInstaller"/>:
    /// <code>RemoteConfigContentOverrideInstaller.Install(this.Container);</code>
    /// Then list <c>remote-config</c> in GDKManager → Data → Remote Content → Override sources.
    /// </summary>
    public class RemoteConfigContentOverrideInstaller : Installer<RemoteConfigContentOverrideInstaller>
    {
        public override void InstallBindings()
        {
            this.Container.Bind<IContentOverrideSource>().To<RemoteConfigContentOverrideSource>().AsSingle();
        }
    }
}
