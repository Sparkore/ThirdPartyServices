namespace ServiceImplementation.FireBaseRemoteConfig.AppUpdate
{
    using GameFoundation.Scripts.AppUpdate;
    using Zenject;

    /// <summary>
    /// Force / optional update driven by remote config, in one call for the project installer, after
    /// <see cref="RemoteConfigServicesInstaller"/>:
    /// <code>RemoteConfigAppUpdateInstaller.Install(this.Container);</code>
    /// The com.gdk.core AppUpdate module is already installed by GameFoundationInstaller with updates turned off; this makes it
    /// read its policy from the remote config key <c>app_update_config_v1</c>.
    /// Then call <c>await appUpdateGateService.CheckForUpdateAsync()</c> in the loading screen after the remote config fetch.
    /// The update popup is the module's default <see cref="IAppUpdatePromptService"/>; a game with other popup art rebinds it
    /// (e.g. <c>Container.Rebind&lt;IAppUpdatePromptService&gt;().To&lt;MyPrompt&gt;().AsSingle()</c>).
    /// </summary>
    public class RemoteConfigAppUpdateInstaller : Installer<RemoteConfigAppUpdateInstaller>
    {
        public override void InstallBindings()
        {
            this.Container.Rebind<IAppUpdateConfigProvider>().To<RemoteConfigAppUpdateConfigProvider>().AsSingle();
        }
    }
}
