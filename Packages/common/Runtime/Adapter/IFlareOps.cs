using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>
    /// Brightness of a lens flare, whatever component draws it. A render-pipeline package registers an
    /// adapter for its own flare component with <see cref="AdapterRegistrationAttribute"/>, so code here
    /// (<see cref="LightAddon"/>) drives a flare without referencing that pipeline.
    /// </summary>
    public interface IFlareOps : IAdapter<Component>
    {
        float intensity { get; set; }
    }
}
