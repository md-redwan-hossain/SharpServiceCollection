namespace SharpServiceCollection.Attributes;

/// <summary>
/// Opts this assembly out of compile-time <see cref="ServiceProviderOperationItemAttribute"/>
/// discovery and service provider operation source generation.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = false)]
public sealed class DisableServiceProviderOperationItemDiscoveryAttribute : Attribute;
