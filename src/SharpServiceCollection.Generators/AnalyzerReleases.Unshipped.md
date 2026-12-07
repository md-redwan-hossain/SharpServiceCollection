; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

 Rule ID | Category                          | Severity | Notes
---------|-----------------------------------|----------|------------------------------------------------------------------------------------------------------
 SSC007  | SharpServiceCollection.Generators | Error    | InjectableDependency target must be a concrete, accessible class
 SSC008  | SharpServiceCollection.Generators | Error    | Implementation type must be assignable to the explicit service type in InjectableDependency<T>
 SSC009  | SharpServiceCollection.Generators | Error    | Types annotated with [ServiceRegistrationItem] must be non-generic, accessible, and have an accessible parameterless constructor
 SSC010  | SharpServiceCollection.Generators | Error    | Types annotated with [ServiceProviderOperationItem] must be sealed
 SSC011  | SharpServiceCollection.Generators | Error    | Types annotated with [ServiceProviderOperationItem] must implement IServiceProviderOperation or IServiceProviderOperation<TContext>
 SSC012  | SharpServiceCollection.Generators | Error    | Types annotated with [ServiceProviderOperationItem] must be non-generic, accessible, and have an accessible parameterless constructor
 SSC013  | SharpServiceCollection.Generators | Error    | Types annotated with [ServiceProviderOperationItem] cannot use CancellationToken as TContext
