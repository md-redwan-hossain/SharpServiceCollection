using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using SharpServiceCollection.InternalTypes;

namespace SharpServiceCollection.Helpers;

internal static class AggregatorGeneratorHelpers
{
    private const string LibraryNamespaceName = "SharpServiceCollection";
    private const string AttributesNamespaceName = "Attributes";
    private const string InterfacesNamespaceName = "Interfaces";
    private const string SetsRequiredMembersAttributeName = "SetsRequiredMembersAttribute";

    private static readonly SymbolDisplayFormat ExactCastFormat =
        SymbolDisplayFormat.FullyQualifiedFormat.AddMiscellaneousOptions(
            SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    internal static bool IsLibraryAttribute(INamedTypeSymbol attributeClass, string expectedName)
    {
        if (attributeClass.Name != expectedName)
        {
            return false;
        }

        var attributesNamespace = attributeClass.ContainingNamespace;
        var libraryNamespace = attributesNamespace.ContainingNamespace;

        return attributesNamespace.Name == AttributesNamespaceName &&
               libraryNamespace.Name == LibraryNamespaceName &&
               libraryNamespace.ContainingNamespace.IsGlobalNamespace;
    }

    internal static bool IsLibraryInterface(INamedTypeSymbol interfaceSymbol, string expectedName)
    {
        if (interfaceSymbol.Name != expectedName || interfaceSymbol.Arity is not (0 or 1))
        {
            return false;
        }

        var interfacesNamespace = interfaceSymbol.ContainingNamespace;
        var libraryNamespace = interfacesNamespace.ContainingNamespace;

        return interfacesNamespace.Name == InterfacesNamespaceName &&
               libraryNamespace.Name == LibraryNamespaceName &&
               libraryNamespace.ContainingNamespace.IsGlobalNamespace;
    }

    internal static bool IsInstantiableFromGeneratedCode(INamedTypeSymbol classSymbol)
    {
        if (classSymbol.TypeKind != TypeKind.Class ||
            classSymbol.IsAbstract ||
            classSymbol.IsStatic ||
            classSymbol.IsGenericType ||
            classSymbol.IsFileLocal)
        {
            return false;
        }

        for (INamedTypeSymbol? current = classSymbol; current is not null; current = current.ContainingType)
        {
            if (current.TypeParameters.Length > 0 ||
                current.IsFileLocal ||
                current.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal or Accessibility.ProtectedOrInternal))
            {
                return false;
            }
        }

        var hasRequiredMembers = HasRequiredMembers(classSymbol);
        IMethodSymbol? zeroParamCtor = null;
        IMethodSymbol? optionalCtor = null;
        var optionalCtorCount = 0;

        foreach (var ctor in classSymbol.InstanceConstructors)
        {
            if (ctor.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal or Accessibility.ProtectedOrInternal))
            {
                continue;
            }

            if (ctor.Parameters.Length == 0)
            {
                zeroParamCtor = ctor;
                break;
            }

            if (AllParametersOptional(ctor))
            {
                optionalCtor = ctor;
                optionalCtorCount++;
            }
        }

        var selectedCtor = zeroParamCtor ?? (optionalCtorCount == 1 ? optionalCtor : null);
        if (selectedCtor is null)
        {
            return false;
        }

        return !hasRequiredMembers || HasSetsRequiredMembers(selectedCtor);
    }

    private static bool AllParametersOptional(IMethodSymbol ctor)
    {
        foreach (var param in ctor.Parameters)
        {
            if (!param.IsOptional)
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasRequiredMembers(INamedTypeSymbol type)
    {
        for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
        {
            foreach (var member in current.GetMembers())
            {
                if (member is IPropertySymbol { IsRequired: true } or IFieldSymbol { IsRequired: true })
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool HasSetsRequiredMembers(IMethodSymbol ctor)
    {
        foreach (var attr in ctor.GetAttributes())
        {
            if (attr.AttributeClass?.Name == SetsRequiredMembersAttributeName)
            {
                return true;
            }
        }

        return false;
    }

    internal static bool IsPubliclyAccessibleType(ITypeSymbol type)
    {
        if (type is IDynamicTypeSymbol || type.SpecialType != SpecialType.None)
        {
            return true;
        }

        if (type is IArrayTypeSymbol arrayType)
        {
            return IsPubliclyAccessibleType(arrayType.ElementType);
        }

        if (type is IPointerTypeSymbol pointerType)
        {
            return IsPubliclyAccessibleType(pointerType.PointedAtType);
        }

        if (type is not INamedTypeSymbol namedType)
        {
            return true;
        }

        for (INamedTypeSymbol? current = namedType; current is not null; current = current.ContainingType)
        {
            if (current.IsFileLocal || current.DeclaredAccessibility != Accessibility.Public)
            {
                return false;
            }
        }

        foreach (var arg in namedType.TypeArguments)
        {
            if (!IsPubliclyAccessibleType(arg))
            {
                return false;
            }
        }

        return true;
    }

    internal static bool IsAccessibleFromGeneratedCode(ITypeSymbol type)
    {
        if (type is IDynamicTypeSymbol || type.SpecialType != SpecialType.None)
        {
            return true;
        }

        if (type is IArrayTypeSymbol arrayType)
        {
            return IsAccessibleFromGeneratedCode(arrayType.ElementType);
        }

        if (type is IPointerTypeSymbol pointerType)
        {
            return IsAccessibleFromGeneratedCode(pointerType.PointedAtType);
        }

        if (type is not INamedTypeSymbol namedType)
        {
            return true;
        }

        for (INamedTypeSymbol? current = namedType; current is not null; current = current.ContainingType)
        {
            if (current.IsFileLocal ||
                current.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal or Accessibility.ProtectedOrInternal))
            {
                return false;
            }
        }

        foreach (var arg in namedType.TypeArguments)
        {
            if (!IsAccessibleFromGeneratedCode(arg))
            {
                return false;
            }
        }

        return true;
    }

    internal static bool ContainsErrorType(ITypeSymbol type)
    {
        if (type.TypeKind == TypeKind.Error)
        {
            return true;
        }

        if (type is INamedTypeSymbol namedType)
        {
            if (namedType.ContainingType is not null && ContainsErrorType(namedType.ContainingType))
            {
                return true;
            }

            foreach (var arg in namedType.TypeArguments)
            {
                if (ContainsErrorType(arg))
                {
                    return true;
                }
            }
        }
        else if (type is IArrayTypeSymbol arrayType)
        {
            return ContainsErrorType(arrayType.ElementType);
        }
        else if (type is IPointerTypeSymbol pointerType)
        {
            return ContainsErrorType(pointerType.PointedAtType);
        }
        else if (type is IFunctionPointerTypeSymbol fnPtr)
        {
            if (ContainsErrorType(fnPtr.Signature.ReturnType))
            {
                return true;
            }

            foreach (var param in fnPtr.Signature.Parameters)
            {
                if (ContainsErrorType(param.Type))
                {
                    return true;
                }
            }
        }

        return false;
    }

    internal static string FormatCanonicalContextType(ITypeSymbol type)
    {
        if (type is IDynamicTypeSymbol)
        {
            return "object";
        }

        if (type is IArrayTypeSymbol arrayType)
        {
            var rank = arrayType.Rank == 1 ? "[]" : $"[{new string(',', arrayType.Rank - 1)}]";
            return FormatCanonicalContextType(arrayType.ElementType) + rank;
        }

        if (type is INamedTypeSymbol namedType)
        {
            if (namedType.IsTupleType && namedType.TupleUnderlyingType is not null)
            {
                return FormatCanonicalContextType(namedType.TupleUnderlyingType);
            }

            if (namedType.IsGenericType && !namedType.IsUnboundGenericType)
            {
                var def = namedType.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                var genericStart = def.IndexOf('<');
                if (genericStart > 0)
                {
                    var sb = new StringBuilder(def.Length + 32);
                    sb.Append(def, 0, genericStart).Append('<');
                    for (var i = 0; i < namedType.TypeArguments.Length; i++)
                    {
                        if (i > 0)
                        {
                            sb.Append(", ");
                        }

                        sb.Append(FormatCanonicalContextType(namedType.TypeArguments[i]));
                    }

                    sb.Append('>');
                    return sb.ToString();
                }
            }
        }

        return type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    }

    internal static string FormatExactContextCastType(ITypeSymbol type) =>
        type.ToDisplayString(ExactCastFormat);

    internal static bool IsSystemOrMicrosoftAssembly(string assemblyName) =>
        assemblyName.Equals("System", StringComparison.OrdinalIgnoreCase) ||
        assemblyName.StartsWith("System.", StringComparison.OrdinalIgnoreCase) ||
        assemblyName.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase) ||
        assemblyName.Equals("mscorlib", StringComparison.OrdinalIgnoreCase) ||
        assemblyName.Equals("netstandard", StringComparison.OrdinalIgnoreCase);

    internal static int GetPriority(ImmutableArray<AttributeData> attributes, string priorityPropertyName)
    {
        foreach (var attribute in attributes)
        {
            foreach (var argument in attribute.NamedArguments)
            {
                if (argument.Key == priorityPropertyName)
                {
                    return argument.Value.Value switch
                    {
                        int value => value,
                        uint value when value <= int.MaxValue => (int)value,
                        _ => 0
                    };
                }
            }
        }

        return 0;
    }

    internal static string FormatPriorityToken(int priority) =>
        priority >= 0 ? priority.ToString() : "neg" + (-(long)priority);

    internal static bool TryGetPriority(string methodName, string methodPrefix, out int priority)
    {
        if (!methodName.StartsWith(methodPrefix, StringComparison.Ordinal))
        {
            priority = 0;
            return false;
        }

        var priorityStart = methodPrefix.Length;
        var priorityEnd = methodName.IndexOf('_', priorityStart);
        var priorityText = priorityEnd < 0
            ? methodName.Substring(priorityStart)
            : methodName.Substring(priorityStart, priorityEnd - priorityStart);

        const string negPrefix = "neg";
        if (priorityText.StartsWith(negPrefix, StringComparison.Ordinal) &&
            long.TryParse(priorityText.Substring(negPrefix.Length), out var magnitude))
        {
            if (magnitude == (long)int.MaxValue + 1)
            {
                priority = int.MinValue;
                return true;
            }

            if (magnitude is >= 0 and <= int.MaxValue)
            {
                priority = -(int)magnitude;
                return true;
            }
        }

        return int.TryParse(priorityText, out priority);
    }

    internal static int CompareDescriptors(RegistrationDescriptor left, RegistrationDescriptor right)
    {
        var priorityComparison = right.Priority.CompareTo(left.Priority);
        if (priorityComparison != 0)
        {
            return priorityComparison;
        }

        var implComparison = StringComparer.Ordinal.Compare(
            left.ImplementationTypeName,
            right.ImplementationTypeName);
        return implComparison != 0
            ? implComparison
            : StringComparer.Ordinal.Compare(left.ContextTypeName, right.ContextTypeName);
    }

    internal static int CompareRootCalls(RootRegistrationCall left, RootRegistrationCall right)
    {
        var priorityComparison = right.Priority.CompareTo(left.Priority);
        return priorityComparison != 0
            ? priorityComparison
            : StringComparer.Ordinal.Compare(left.SortKey, right.SortKey);
    }

    internal static List<RegistrationDescriptor> FlattenDescriptors(
        EquatableArray<EquatableArray<RegistrationDescriptor>> groups)
    {
        var descriptors = new List<RegistrationDescriptor>();

        foreach (var group in groups)
        {
            foreach (var descriptor in group)
            {
                descriptors.Add(descriptor);
            }
        }

        descriptors.Sort(CompareDescriptors);
        return descriptors;
    }
}
