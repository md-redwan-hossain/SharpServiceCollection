namespace SharpServiceCollection.Attributes;

/// <summary>
/// Marks the startup/root assembly so the generator emits the cross-assembly
/// <c>ExecuteServiceProviderOperationsAsync</c> extension aggregating all referenced projects.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = false)]
public sealed class ServiceProviderOperationRootAttribute : Attribute;
