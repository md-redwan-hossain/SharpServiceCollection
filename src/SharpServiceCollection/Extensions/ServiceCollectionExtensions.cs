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
using SharpServiceCollection.Interfaces.Internal;

namespace SharpServiceCollection.Extensions;

public static class ServiceCollectionExtensions
{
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

    public static IServiceCollection AddServicesFromAssemblyContaining(this IServiceCollection services, Type type) =>
        services.AddServicesFromAssembly(type.Assembly);

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static IServiceCollection AddServicesFromCurrentAssembly(this IServiceCollection services) =>
        services.AddServicesFromAssembly(Assembly.GetCallingAssembly());

    public static IServiceCollection AddServicesFromAssembly(this IServiceCollection services, Assembly assembly)
    {
        var entries = CollectEntries(assembly);
        entries.Sort(static (a, b) =>
        {
            var cmp = b.Priority.CompareTo(a.Priority);
            return cmp != 0
                ? cmp
                : StringComparer.InvariantCulture.Compare(a.ImplementationType.Name, b.ImplementationType.Name);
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
        var genericAttrDef = typeof(InjectableDependencyAttribute<>);

        foreach (var implType in GetLoadableTypes(assembly))
        {
            if (!implType.IsClass || implType.IsAbstract)
            {
                continue;
            }

            foreach (var attr in implType.GetCustomAttributes(inherit: false))
            {
                if (attr is InjectableDependencyAttribute nonGeneric)
                {
                    AddNonGenericEntries(entries, implType, nonGeneric);
                    continue;
                }

                var attrType = attr.GetType();
                if (attrType.IsGenericType &&
                    attrType.GetGenericTypeDefinition() == genericAttrDef &&
                    attr is IServiceLifetime lifetimeAttr &&
                    attr is IServiceKey keyAttr &&
                    attr is ITryAddService tryAddAttr &&
                    attr is IServicePriority priorityAttr)
                {
                    entries.Add(new RegistrationEntry
                    {
                        ServiceType = attrType.GetGenericArguments()[0],
                        ImplementationType = implType,
                        Lifetime = lifetimeAttr.Lifetime,
                        Key = keyAttr.Key,
                        TryAdd = tryAddAttr.TryAdd,
                        Enumerable = tryAddAttr.Enumerable,
                        Priority = priorityAttr.Priority
                    });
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
                        iface.IsAssignableFrom(implType))
                    {
                        entries.Add(CreateEntry(iface, implType, attr));
                    }
                }
                break;
            }

            case ResolveBy.ImplementedInterface:
                foreach (var iface in implType.GetInterfaces())
                {
                    if (iface.IsAssignableFrom(implType))
                    {
                        entries.Add(CreateEntry(iface, implType, attr));
                    }
                }
                break;

            default:
                throw new InvalidEnumArgumentException(nameof(attr.ResolveBy), (int)attr.ResolveBy, typeof(ResolveBy));
        }
    }

    private static RegistrationEntry CreateEntry(Type serviceType, Type implType, InjectableDependencyAttribute attr) =>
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
