using System.ComponentModel;

namespace SharpServiceCollection.Attributes;

[EditorBrowsable(EditorBrowsableState.Never)]
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class ServiceProviderOperationAggregatorAttribute : Attribute
{
}
