namespace ServiceImplementation.FirebaseServices
{
    using Zenject;

    /// <summary>
    /// Firebase Crashlytics in one call, for the project installer:
    /// <code>FirebaseCrashlyticsInstaller.Install(this.Container);</code>
    /// Installs the shared Firebase start-up and the <see cref="CrashlyticsReporter"/>, which sends Unity logs to Crashlytics once Firebase
    /// has started and gives the game <see cref="ICrashContext"/> for report context. Crashes and uncaught exceptions are reported by the SDK
    /// with or without this line; the line adds the logs and the context. Without the Crashlytics package every call is a no-op.
    /// </summary>
    public class FirebaseCrashlyticsInstaller : Installer<FirebaseCrashlyticsInstaller>
    {
        public override void InstallBindings()
        {
            FirebaseInstaller.Install(this.Container);
            this.Container.BindInterfacesAndSelfTo<CrashlyticsReporter>().AsSingle();
        }
    }
}
