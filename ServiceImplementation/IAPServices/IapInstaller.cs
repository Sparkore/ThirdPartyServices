namespace ServiceImplementation.IAPServices
{
    using GameConfigs;
    using GameFoundation.Scripts.Utilities.Extension;
    using Zenject;

    public class IapInstaller : Installer<IapInstaller>
    {
        public override void InstallBindings()
        {
            if (!this.Container.HasBinding<UnityIapReceiptValidationKeys>())
            {
                // The key set in GDK Manager > Economy > IAP; a game may bind its own keys instead.
                this.Container.Bind<UnityIapReceiptValidationKeys>()
                    .FromMethod(ctx =>
                    {
                        var gdkConfig = ctx.Container.TryResolve<GDKConfig>();
                        var config    = gdkConfig != null && gdkConfig.HasGameConfig<IapConfig>() ? gdkConfig.GetGameConfig<IapConfig>() : null;
                        return new UnityIapReceiptValidationKeys(config != null ? config.GetGooglePlayPublicKey() : null);
                    })
                    .AsSingle();
            }

            this.Container.BindInterfacesAndSelfToAllTypeDriveFrom<IIapReceiptValidator>();
            this.Container.BindInterfacesAndSelfToAllTypeDriveFrom<IIapOrderObserver>();
            this.Container.Bind<IIapReceiptValidationService>().To<IapReceiptValidationService>().AsCached();

#if UNITY_IAP
            this.Container.BindInterfacesTo<UnityIAPHandler>().AsCached().NonLazy();
#else
            this.Container.Bind<IIapServices>().To<DummyIapServices>().AsCached().NonLazy();
#endif
        }
    }
}
