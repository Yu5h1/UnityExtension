// Inspector and runtime share source discovery so a drag, a batch bind and playback agree.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Scripting;
using Yu5h1Lib.Common;

namespace Yu5h1Lib
{
    /// <summary>Resolves one explicit component. Candidate discovery stays on the given object.</summary>
    public static class FragmentSourceResolver
    {
        public static IFragmentOps Resolve(Object source)
        {
            if (!source) return null;
            if (source is IFragmentOps direct) return direct;
            if (source is IAdapterShell shell && shell.adapter is IFragmentOps wrapped) return wrapped;
            return source is Component component &&
                   AdapterFactory<Component>.TryCreate(component, out IAdapter<Component> adapter)
                ? adapter as IFragmentOps : null;
        }

        public static List<Component> Candidates(GameObject target)
        {
            var result = new List<Component>();
            if (!target) return result;
            foreach (var component in target.GetComponents<Component>())
            {
                var source = Resolve(component);
                if (source != null && source.Raw && source.Validate(out _))
                    result.Add(component);
            }
            return result;
        }
    }

    /// <summary>Uses the shared mesh so source checks never instantiate geometry.</summary>
    [AdapterRegistration(typeof(MeshRenderer), typeof(IFragmentOps))]
    public sealed class MeshFragmentAdapter : OpsBase<MeshRenderer>, IFragmentSource
    {
        [Preserve] public MeshFragmentAdapter(MeshRenderer renderer) : base(renderer) { }

        public Object Asset => c && c.TryGetComponent<MeshFilter>(out var filter) ? filter.sharedMesh : null;

        public bool Validate(out string error)
        {
            error = Asset is Mesh mesh && mesh && mesh.vertexCount > 0
                ? null : "The MeshRenderer source needs a MeshFilter with a non-empty shared mesh.";
            return error == null;
        }
    }
}
