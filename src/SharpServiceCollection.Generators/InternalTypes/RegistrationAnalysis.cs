namespace SharpServiceCollection.InternalTypes;

internal readonly record struct RegistrationAnalysis
{
    public required EquatableArray<RegistrationDescriptor> Descriptors { get; init; }
    public required EquatableArray<PendingDiagnostic> Diagnostics { get; init; }

    public bool HasDescriptors => !Descriptors.IsEmpty;
}
