using System.Runtime.CompilerServices;

[assembly: IgnoresAccessChecksTo("Barotrauma")]

namespace System.Runtime.CompilerServices;

// The publicized references expose private HUD, PvP and client data at compile time.
// CoreCLR recognizes this attribute by name when loading the actual game assembly.
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
internal sealed class IgnoresAccessChecksToAttribute(string assemblyName) : Attribute
{
    public string AssemblyName { get; } = assemblyName;
}
