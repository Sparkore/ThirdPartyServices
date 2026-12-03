#if !UNITY_IAP
namespace UnityEngine.Purchasing
{
    /// <summary>Stand-ins for the Unity IAP types in <c>IIapServices</c>, so the project (and the GDK Manager page that installs
    /// com.unity.purchasing) still compiles while the package is missing. Never created.</summary>
    public abstract class Order
    {
    }

    public sealed class Product
    {
        private Product()
        {
        }
    }
}
#endif
