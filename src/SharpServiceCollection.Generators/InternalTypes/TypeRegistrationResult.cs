namespace SharpServiceCollection.InternalTypes;

internal readonly record struct TypeRegistrationResult
{
    public required EquatableArray<ServiceRegistrationDescriptor> Descriptors { get; init; }
    public required EquatableArray<PendingDiagnostic> Diagnostics { get; init; }
}
