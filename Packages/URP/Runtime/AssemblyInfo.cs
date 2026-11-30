// Makes the managed code stripper always process this assembly. Its adapters are found by reflection
// (AdapterRegistrationAttribute) and no scene references them, so without this the whole assembly can be
// skipped and the [Preserve] on their constructors never takes effect.
[assembly: UnityEngine.Scripting.AlwaysLinkAssembly]
