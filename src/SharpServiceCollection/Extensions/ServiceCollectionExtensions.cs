using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SharpServiceCollection.Attributes;
using SharpServiceCollection.Enums;

namespace SharpServiceCollection.Extensions;

public static class ServiceCollectionExtensions
{
    private static readonly Type AttributeBaseType = typeof(InjectableDependencyAttributeBase);
    private static readonly Type GenericAttributeDef = typeof(InjectableDependencyAttribute<>);

    private static readonly HashSet<string> IgnoredFrameworkInterfaces = new(StringComparer.Ordinal)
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

    private readonly record struct RegistrationEntry
    {
        public required Type ServiceType { get; init; }
        public required Type ImplementationType { get; init; }
        public required InstanceLifetime Lifetime { get; init; }
        public required string Key { get; init; }
        public required bool TryAdd { get; init; }
        public required bool Enumerable { get; init; }
        public required int Priority { get; init; }
    }

    public static IServiceCollection AddServicesFromAssemblyContaining<T>(this IServiceCollection services) =>
        services.AddServicesFromAssembly(typeof(T).Assembly);

    public static IServiceCollection AddServicesFromAssemblyContaining(this IServiceCollection services, Type type)
    {
        if (services is null) throw new ArgumentNullException(nameof(services));
        if (type is null) throw new ArgumentNullException(nameof(type));
        return services.AddServicesFromAssembly(type.Assembly);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static IServiceCollection AddServicesFromCurrentAssembly(this IServiceCollection services) =>
        services.AddServicesFromAssembly(Assembly.GetCallingAssembly());

    public static IServiceCollection AddServicesFromAssembly(this IServiceCollection services, Assembly assembly)
    {
        if (services is null) throw new ArgumentNullException(nameof(services));
        if (assembly is null) throw new ArgumentNullException(nameof(assembly));

        var entries = CollectEntries(assembly);
        entries.Sort(static (a, b) =>
        {
            var cmp = b.Priority.CompareTo(a.Priority);
            return cmp != 0
                ? cmp
                : StringComparer.Ordinal.Compare(
                    a.ImplementationType.FullName ?? a.ImplementationType.Name,
                    b.ImplementationType.FullName ?? b.ImplementationType.Name);
        });

        foreach (var entry in entries)
        {
            RegisterEntry(services, entry);
        }

        return services;
    }

    private static List<RegistrationEntry> CollectEntries(Assembly assembly)
    {
        var entries = new List<RegistrationEntry>();

        foreach (var implType in GetLoadableTypes(assembly))
        {
            if (!implType.IsClass || implType.IsAbstract)
            {
                continue;
            }

            if (!implType.IsDefined(AttributeBaseType, inherit: false))
            {
                continue;
            }

            foreach (var attr in implType.GetCustomAttributes(AttributeBaseType, inherit: false))
            {
                if (attr is InjectableDependencyAttribute nonGeneric)
                {
                    AddNonGenericEntries(entries, implType, nonGeneric);
                    continue;
                }

                if (attr is InjectableDependencyAttributeBase genericBase)
                {
                    var attrType = attr.GetType();
                    if (attrType.IsGenericType &&
                        attrType.GetGenericTypeDefinition() == GenericAttributeDef)
                    {
                        var serviceType = attrType.GetGenericArguments()[0];
                        if (!IsAssignableService(serviceType, implType))
                        {
                            throw new InvalidOperationException(
                                $"Type '{implType.FullName}' is not assignable to service type '{serviceType.FullName}'.");
                        }

                        entries.Add(CreateEntry(serviceType, implType, genericBase));
                    }
                }
            }
        }

        return entries;
    }

    private static void AddNonGenericEntries(
        List<RegistrationEntry> entries,
        Type implType,
        InjectableDependencyAttribute attr)
    {
        switch (attr.ResolveBy)
        {
            case ResolveBy.Self:
                entries.Add(CreateEntry(implType, implType, attr));
                break;

            case ResolveBy.MatchingInterface:
            {
                var expectedName = $"I{implType.Name}";
                foreach (var iface in implType.GetInterfaces())
                {
                    if (string.Equals(iface.Name, expectedName, StringComparison.Ordinal) &&
                        TryResolveInterfaceServiceType(iface, implType, out var serviceType))
                    {
                        entries.Add(CreateEntry(serviceType, implType, attr));
                    }
                }
                break;
            }

            case ResolveBy.ImplementedInterface:
                foreach (var iface in implType.GetInterfaces())
                {
                    if (!IsIgnoredFrameworkInterface(iface) &&
                        TryResolveInterfaceServiceType(iface, implType, out var serviceType))
                    {
                        entries.Add(CreateEntry(serviceType, implType, attr));
                    }
                }
                break;

            default:
                throw new InvalidEnumArgumentException(nameof(attr.ResolveBy), (int)attr.ResolveBy, typeof(ResolveBy));
        }
    }

    private static bool TryResolveInterfaceServiceType(Type iface, Type implType, out Type serviceType)
    {
        if (implType.IsGenericTypeDefinition)
        {
            if (iface.IsGenericType &&
                iface.GetGenericArguments().Length == implType.GetGenericArguments().Length)
            {
                serviceType = iface.GetGenericTypeDefinition();
                return true;
            }

            serviceType = null!;
            return false;
        }

        if (iface.IsAssignableFrom(implType))
        {
            serviceType = iface;
            return true;
        }

        serviceType = null!;
        return false;
    }

    private static bool IsAssignableService(Type serviceType, Type implType)
    {
        if (serviceType.IsAssignableFrom(implType))
        {
            return true;
        }

        if (!implType.IsGenericTypeDefinition || !serviceType.IsGenericTypeDefinition)
        {
            return false;
        }

        foreach (var iface in implType.GetInterfaces())
        {
            if (iface.IsGenericType && iface.GetGenericTypeDefinition() == serviceType)
            {
                return true;
            }
        }

        for (var baseType = implType.BaseType; baseType is not null; baseType = baseType.BaseType)
        {
            if (baseType.IsGenericType && baseType.GetGenericTypeDefinition() == serviceType)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsIgnoredFrameworkInterface(Type iface)
    {
        var fullName = iface.IsGenericType
            ? iface.GetGenericTypeDefinition().FullName
            : iface.FullName;
        return fullName is not null && IgnoredFrameworkInterfaces.Contains(fullName);
    }

    private static RegistrationEntry CreateEntry(Type serviceType, Type implType, InjectableDependencyAttributeBase attr) =>
        new()
        {
            ServiceType = serviceType,
            ImplementationType = implType,
            Lifetime = attr.Lifetime,
            Key = attr.Key,
            TryAdd = attr.TryAdd,
            Enumerable = attr.Enumerable,
            Priority = attr.Priority
        };

    private static void RegisterEntry(IServiceCollection services, RegistrationEntry entry)
    {
        if (entry.Enumerable && !entry.TryAdd)
        {
            throw new InvalidOperationException(
                $"{nameof(InjectableDependencyAttribute.Enumerable)} can't be true when {nameof(InjectableDependencyAttribute.TryAdd)} is false");
        }

        var lifetime = ToServiceLifetime(entry.Lifetime);
        var descriptor = !string.IsNullOrEmpty(entry.Key)
            ? ServiceDescriptor.DescribeKeyed(entry.ServiceType, entry.Key, entry.ImplementationType, lifetime)
            : ServiceDescriptor.Describe(entry.ServiceType, entry.ImplementationType, lifetime);

        if (entry.TryAdd)
        {
            if (entry.Enumerable)
                services.TryAddEnumerable(descriptor);
            else
                services.TryAdd(descriptor);
        }
        else
        {
            services.Add(descriptor);
        }
    }

    private static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(static t => t is not null)!;
        }
    }

    private static ServiceLifetime ToServiceLifetime(InstanceLifetime lifetime) =>
        lifetime switch
        {
            InstanceLifetime.Singleton => ServiceLifetime.Singleton,
            InstanceLifetime.Scoped => ServiceLifetime.Scoped,
            InstanceLifetime.Transient => ServiceLifetime.Transient,
            _ => throw new InvalidEnumArgumentException(nameof(lifetime), (int)lifetime, typeof(InstanceLifetime))
        };
}
