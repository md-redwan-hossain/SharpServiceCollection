namespace SharpServiceCollection.InternalTypes;

internal readonly record struct RegistrationDescriptor
{
    public required string ImplementationTypeName { get; init; }
    public required string? ContextTypeName { get; init; }
    public string? ContextCastTypeName { get; init; }
    public required int Priority { get; init; }
}
