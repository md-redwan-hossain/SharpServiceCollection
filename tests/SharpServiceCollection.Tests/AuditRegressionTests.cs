using System.Collections.Immutable;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.DependencyInjection;
using SharpServiceCollection.Attributes;
using SharpServiceCollection.Extensions;
using SharpServiceCollection.Generators;
using Xunit;
using static Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree;

namespace SharpServiceCollection.Tests;

public sealed class AuditRegressionTests
{
    [Fact]
    public void SourceGen_KeyedEnumerable_EmitsTryAddEnumerableWithDescribeKeyed()
    {
        const string source = """
                              using SharpServiceCollection.Attributes;
                              using SharpServiceCollection.Enums;

                              namespace Demo;

                              public interface IHandler { }

                              [InjectableDependency<IHandler>(InstanceLifetime.Scoped, Key = "billing", Enumerable = true)]
                              public sealed class BillingHandlerA : IHandler { }

                              [InjectableDependency<IHandler>(InstanceLifetime.Scoped, Key = "billing", Enumerable = true)]
                              public sealed class BillingHandlerB : IHandler { }
                              """;

        var (generated, diagnostics) = RunInjectableGenerator("Demo.KeyedEnum", source);
        Assert.Empty(diagnostics);
        Assert.Contains("ServiceDescriptor.DescribeKeyed(typeof(global::Demo.IHandler), \"billing\", typeof(global::Demo.BillingHandlerA)", generated);
        Assert.Contains("ServiceDescriptor.DescribeKeyed(typeof(global::Demo.IHandler), \"billing\", typeof(global::Demo.BillingHandlerB)", generated);
        Assert.Contains("TryAddEnumerable", generated);
    }

    [Fact]
    public void SourceGen_AbstractOrInaccessibleClass_ReportsSSC007()
    {
        const string source = """
                              using SharpServiceCollection.Attributes;
                              using SharpServiceCollection.Enums;

                              namespace Demo;

                              [InjectableDependency(InstanceLifetime.Scoped, ResolveBy.Self)]
                              public abstract class AbstractSvc { }

                              public sealed class Outer
                              {
                                  [InjectableDependency(InstanceLifetime.Scoped, ResolveBy.Self)]
                                  private sealed class PrivateNestedSvc { }
                              }
                              """;

        var (_, diagnostics) = RunInjectableGenerator("Demo.Invalid", source);
        Assert.Equal(2, diagnostics.Count(d => d.Id == "SSC007"));
    }

    [Fact]
    public void SourceGen_UnassignableExplicitServiceType_ReportsSSC008()
    {
        const string source = """
                              using SharpServiceCollection.Attributes;
                              using SharpServiceCollection.Enums;

                              namespace Demo;

                              public interface IOther { }

                              [InjectableDependency<IOther>(InstanceLifetime.Scoped)]
                              public sealed class WrongService { }
                              """;

        var (_, diagnostics) = RunInjectableGenerator("Demo.Mismatch", source);
        Assert.Single(diagnostics, d => d.Id == "SSC008");
    }

    [Fact]
    public void SourceGen_OpenGeneric_EmitsUnboundTypeOf()
    {
        const string source = """
                              using SharpServiceCollection.Attributes;
                              using SharpServiceCollection.Enums;

                              namespace Demo;

                              public interface IRepository<T> { }

                              [InjectableDependency(InstanceLifetime.Scoped, ResolveBy.MatchingInterface)]
                              public sealed class Repository<T> : IRepository<T> { }
                              """;

        var (generated, diagnostics) = RunInjectableGenerator("Demo.OpenGeneric", source);
        Assert.Empty(diagnostics);
        Assert.Contains("typeof(global::Demo.IRepository<>), typeof(global::Demo.Repository<>)", generated);
    }

    [Fact]
    public void SourceGen_InheritedInterfaces_MatchedAndFrameworkInterfacesExcluded()
    {
        const string source = """
                              using System;
                              using SharpServiceCollection.Attributes;
                              using SharpServiceCollection.Enums;

                              namespace Demo;

                              public interface IOrderService { }
                              public interface IAuditMarker { }
                              public abstract class BaseOrderService : IOrderService, IAuditMarker, IDisposable
                              {
                                  public void Dispose() { }
                              }

                              [InjectableDependency(InstanceLifetime.Scoped, ResolveBy.MatchingInterface)]
                              [InjectableDependency(InstanceLifetime.Scoped, ResolveBy.ImplementedInterface)]
                              public sealed class OrderService : BaseOrderService { }
                              """;

        var (generated, diagnostics) = RunInjectableGenerator("Demo.Inherited", source);
        Assert.Empty(diagnostics);
        Assert.Contains("typeof(global::Demo.IOrderService), typeof(global::Demo.OrderService)", generated);
        Assert.Contains("typeof(global::Demo.IAuditMarker), typeof(global::Demo.OrderService)", generated);
        Assert.DoesNotContain("IDisposable", generated);
    }

    [Fact]
    public void SourceGen_SameShortNameAcrossNamespaces_SortsByFullNameDeterministically()
    {
        const string source = """
                              using SharpServiceCollection.Attributes;
                              using SharpServiceCollection.Enums;

                              namespace Shared { public interface IWorker { } }

                              namespace NsZ
                              {
                                  [InjectableDependency<Shared.IWorker>(InstanceLifetime.Scoped)]
                                  public sealed class Worker : Shared.IWorker { }
                              }

                              namespace NsA
                              {
                                  [InjectableDependency<Shared.IWorker>(InstanceLifetime.Scoped)]
                                  public sealed class Worker : Shared.IWorker { }
                              }
                              """;

        var (generated, diagnostics) = RunInjectableGenerator("Demo.SameName", source);
        Assert.Empty(diagnostics);
        var idxA = generated.IndexOf("global::NsA.Worker", StringComparison.Ordinal);
        var idxZ = generated.IndexOf("global::NsZ.Worker", StringComparison.Ordinal);
        Assert.True(idxA >= 0 && idxZ >= 0 && idxA < idxZ);
    }

    [Fact]
    public void ServiceRegistration_NonParameterlessCtor_ReportsSSC009()
    {
        const string source = """
                              using System.Threading.Tasks;
                              using Microsoft.Extensions.DependencyInjection;
                              using SharpServiceCollection.Attributes;
                              using SharpServiceCollection.Interfaces;

                              namespace Demo;

                              [ServiceRegistrationItem]
                              public sealed class BadRegistration(int value) : IServiceRegistration
                              {
                                  public Task RegisterAsync(IServiceCollection services) => Task.CompletedTask;
                              }
                              """;

        var (_, _, diagnostics) = RunServiceRegistrationGenerator("Demo.BadReg", source);
        Assert.Single(diagnostics, d => d.Id == "SSC009");
    }

    [Fact]
    public void ServiceRegistration_ExplicitInterfaceAndTwelveSamePriorityItems_PreserveAlphabeticalOrder()
    {
        var items = string.Join(Environment.NewLine, Enumerable.Range(1, 12).Select(i => $$"""
            [ServiceRegistrationItem]
            public sealed class Reg{{i:D2}} : IServiceRegistration
            {
                Task IServiceRegistration.RegisterAsync(IServiceCollection services) => Task.CompletedTask;
            }
            """));

        var source = $$"""
                       using System.Threading.Tasks;
                       using Microsoft.Extensions.DependencyInjection;
                       using SharpServiceCollection.Attributes;
                       using SharpServiceCollection.Interfaces;

                       [assembly: ServiceRegistrationRoot]

                       namespace Demo;
                       {{items}}
                       """;

        var (aggregator, root, diagnostics) = RunServiceRegistrationGenerator("Demo.Twelve", source);
        Assert.Empty(diagnostics);
        Assert.Contains("((global::SharpServiceCollection.Interfaces.IServiceRegistration)new global::Demo.Reg01()).RegisterAsync(services);", aggregator);

        var idx02 = root.IndexOf("RegisterAsync_0_000002", StringComparison.Ordinal);
        var idx10 = root.IndexOf("RegisterAsync_0_000010", StringComparison.Ordinal);
        Assert.True(idx02 >= 0 && idx10 >= 0 && idx02 < idx10);
    }

    [Fact]
    public void ReflectionApi_NullArguments_ThrowArgumentNullException()
    {
        IServiceCollection? nullServices = null;
        IServiceCollection services = new ServiceCollection();
        Assembly? nullAssembly = null;
        Type? nullType = null;

        Assert.Throws<ArgumentNullException>(() => nullServices!.AddServicesFromAssembly(typeof(AuditRegressionTests).Assembly));
        Assert.Throws<ArgumentNullException>(() => services.AddServicesFromAssembly(nullAssembly!));
        Assert.Throws<ArgumentNullException>(() => services.AddServicesFromAssemblyContaining(nullType!));
    }

    private static (string Generated, ImmutableArray<Diagnostic> Diagnostics) RunInjectableGenerator(
        string assemblyName,
        string source)
    {
        var compilation = CSharpCompilation.Create(
            assemblyName: assemblyName,
            syntaxTrees: [ParseText(source)],
            references: GetReferences(),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(new InjectableDependencyGenerator());
        driver = driver.RunGenerators(compilation);
        var result = driver.GetRunResult();
        var generated = result.GeneratedTrees.FirstOrDefault()?.GetText().ToString() ?? string.Empty;
        return (generated, result.Diagnostics);
    }

    private static (string Aggregator, string Root, ImmutableArray<Diagnostic> Diagnostics) RunServiceRegistrationGenerator(
        string assemblyName,
        string source)
    {
        var compilation = CSharpCompilation.Create(
            assemblyName: assemblyName,
            syntaxTrees: [ParseText(source)],
            references: GetReferences(),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(new ServiceRegistrationGenerator());
        driver = driver.RunGenerators(compilation);
        var result = driver.GetRunResult();
        var aggregator = result.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.EndsWith(".Aggregator.g.cs", StringComparison.Ordinal))
            ?.GetText().ToString() ?? string.Empty;
        var root = result.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.EndsWith(".ServiceRegistration.g.cs", StringComparison.Ordinal))
            ?.GetText().ToString() ?? string.Empty;
        return (aggregator, root, result.Diagnostics);
    }

    private static ImmutableArray<MetadataReference> GetReferences()
    {
        var paths = (string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty;
        var references = paths
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(MetadataReference (path) => MetadataReference.CreateFromFile(path))
            .ToList();

        references.Add(MetadataReference.CreateFromFile(typeof(IServiceCollection).Assembly.Location));
        references.Add(MetadataReference.CreateFromFile(typeof(InjectableDependencyAttribute).Assembly.Location));
        return [.. references];
    }
}
