namespace SharpServiceCollection.Attributes;

[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class ServiceProviderOperationItemAttribute : Attribute
{
    public int Priority { get; set; }
}
