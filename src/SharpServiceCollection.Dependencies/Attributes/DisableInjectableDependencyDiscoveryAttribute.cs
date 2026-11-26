namespace SharpServiceCollection.Attributes;

/// <summary>
/// Opts this assembly out of compile-time <see cref="InjectableDependencyAttribute"/>
/// discovery and attributed service registration source generation.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = false)]
public sealed class DisableInjectableDependencyDiscoveryAttribute : Attribute;
