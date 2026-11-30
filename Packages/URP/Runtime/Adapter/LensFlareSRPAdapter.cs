using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Scripting;
using Yu5h1Lib.Common;

namespace Yu5h1Lib
{
    /// <summary>
    /// Lets common's <see cref="LightAddon"/> drive a URP <see cref="LensFlareComponentSRP"/>. Nothing
    /// references this class directly: <see cref="AdapterFactoryBootstrap"/> finds it by its
    /// <see cref="AdapterRegistrationAttribute"/>, which is why the constructor carries
    /// <see cref="PreserveAttribute"/> and this assembly is marked <c>AlwaysLinkAssembly</c>.
    /// </summary>
    [AdapterRegistration(typeof(LensFlareComponentSRP), typeof(IFlareOps))]
    public sealed class LensFlareSRPAdapter : OpsBase<LensFlareComponentSRP>, IFlareOps
    {
        [Preserve] public LensFlareSRPAdapter(LensFlareComponentSRP flare) : base(flare) { }

        public float intensity { get => c.intensity; set => c.intensity = value; }
    }
}
