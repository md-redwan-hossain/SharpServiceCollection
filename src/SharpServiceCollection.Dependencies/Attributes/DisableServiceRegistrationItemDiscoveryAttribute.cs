namespace SharpServiceCollection.Attributes;

/// <summary>
/// Opts this assembly out of compile-time <see cref="ServiceRegistrationItemAttribute"/>
/// discovery and service registration source generation.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = false)]
public sealed class DisableServiceRegistrationItemDiscoveryAttribute : Attribute;
