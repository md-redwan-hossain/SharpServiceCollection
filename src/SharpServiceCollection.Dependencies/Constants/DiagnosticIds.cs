namespace SharpServiceCollection.Constants;

internal static class DiagnosticIds
{
    internal const string EnumerableRequiresTryAdd = "SSC001";
    internal const string MatchingInterfaceMissing = "SSC002";
    internal const string InvalidLifetime = "SSC003";
    internal const string InvalidResolveBy = "SSC004";
    internal const string ServiceRegistrationMustBeSealed = "SSC005";
    internal const string ServiceRegistrationMustImplementInterface = "SSC006";
    internal const string ImplementationMustBeConcreteAndAccessible = "SSC007";
    internal const string ServiceTypeNotAssignable = "SSC008";
    internal const string ServiceRegistrationMustBeInstantiable = "SSC009";
    internal const string ServiceProviderOperationMustBeSealed = "SSC010";
    internal const string ServiceProviderOperationMustImplementInterface = "SSC011";
    internal const string ServiceProviderOperationMustBeInstantiable = "SSC012";
    internal const string ServiceProviderOperationContextCannotBeCancellationToken = "SSC013";
}
