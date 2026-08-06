using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace SharpServiceCollection.Helpers;

internal static class MatchingInterfaceResolver
{
    internal const string InterfaceNamePrefix = "I";

    internal static ImmutableArray<INamedTypeSymbol> FindCandidates(INamedTypeSymbol implementationType)
    {
        var interfaceName = $"{InterfaceNamePrefix}{implementationType.Name}";
        return implementationType.Interfaces
            .Where(interfaceType => interfaceType.Name == interfaceName)
            .ToImmutableArray();
    }
}
