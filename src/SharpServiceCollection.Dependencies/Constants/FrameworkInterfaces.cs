namespace SharpServiceCollection.Constants;

internal static class FrameworkInterfaces
{
    internal static readonly HashSet<string> Ignored = new(StringComparer.Ordinal)
    {
        "System.IDisposable",
        "System.IAsyncDisposable",
        "System.ICloneable",
        "System.IComparable",
        "System.IComparable`1",
        "System.IEquatable`1",
        "System.Collections.IStructuralComparable",
        "System.Collections.IStructuralEquatable",
        "System.Runtime.Serialization.ISerializable"
    };
}
