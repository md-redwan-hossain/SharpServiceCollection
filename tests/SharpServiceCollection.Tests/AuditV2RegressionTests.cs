using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.DependencyInjection;
using SharpServiceCollection.Attributes;
using SharpServiceCollection.Enums;
using SharpServiceCollection.Extensions;
using SharpServiceCollection.Generators;
using SharpServiceCollection.Interfaces;
using Xunit;
using static Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree;

namespace SharpServiceCollection.Tests;

public sealed class AuditV2RegressionTests
{
    [Fact]
    public void RecordDeclarations_AreDiscoveredByAllThreeGenerators()
    {
        const string source = """
                              using System;
                              using System.Threading;
                              using System.Threading.Tasks;
                              using Microsoft.Extensions.DependencyInjection;
                              using SharpServiceCollection.Attributes;
                              using SharpServiceCollection.Enums;
                              using SharpServiceCollection.Interfaces;

                              [assembly: ServiceRegistrationRoot]
                              [assembly: ServiceProviderOperationRoot]

                              namespace Demo;

                              [InjectableDependency(InstanceLifetime.Scoped, ResolveBy.Self)]
                              public sealed record MyRecordService();

                              [ServiceRegistrationItem]
                              public sealed record MyRecordReg() : IServiceRegistration
                              {
                                  public Task RegisterAsync(IServiceCollection services) => Task.CompletedTask;
                              }

                              [ServiceProviderOperationItem]
                              public sealed record MyRecordOp() : IServiceProviderOperation
                              {
                                  public Task ExecuteAsync(IServiceProvider sp, CancellationToken ct = default) => Task.CompletedTask;
                              }
                              """;

        var ct = TestContext.Current.CancellationToken;
        var compilation = CreateCompilation("Demo.Records", source);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            new InjectableDependencyGenerator(),
            new ServiceRegistrationGenerator(),
            new ServiceProviderOperationGenerator());
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out var genDiags, ct);

        Assert.Empty(genDiags);
        Assert.DoesNotContain(outputCompilation.GetDiagnostics(ct), d => d.Severity == DiagnosticSeverity.Error);

        var allGenerated = string.Join(Environment.NewLine, outputCompilation.SyntaxTrees.Skip(1).Select(t => t.GetText(ct).ToString()));
        Assert.Contains("typeof(global::Demo.MyRecordService)", allGenerated);
        Assert.Contains("new global::Demo.MyRecordReg()", allGenerated);
        Assert.Contains("new global::Demo.MyRecordOp()", allGenerated);
    }

    [Fact]
    public void TContext_DynamicTupleAndNullable_MergeWithoutCS0111OrCS8619()
    {
        const string source = """
                              #nullable enable
                              using System;
                              using System.Collections.Generic;
                              using System.Threading;
                              using System.Threading.Tasks;
                              using Microsoft.Extensions.DependencyInjection;
                              using SharpServiceCollection.Attributes;
                              using SharpServiceCollection.Interfaces;

                              [assembly: ServiceRegistrationRoot]
                              [assembly: ServiceProviderOperationRoot]

                              namespace Demo;

                              [ServiceRegistrationItem]
                              public sealed class ObjReg : IServiceRegistration<List<object>>
                              {
                                  public Task RegisterAsync(IServiceCollection services, List<object> ctx) => Task.CompletedTask;
                              }

                              [ServiceRegistrationItem]
                              public sealed class TupleAReg : IServiceRegistration<(int A, string B)>
                              {
                                  public Task RegisterAsync(IServiceCollection services, (int A, string B) ctx) => Task.CompletedTask;
                              }

                              [ServiceRegistrationItem]
                              public sealed class TupleBReg : IServiceRegistration<(int X, string Y)>
                              {
                                  public Task RegisterAsync(IServiceCollection services, (int X, string Y) ctx) => Task.CompletedTask;
                              }

                              [ServiceProviderOperationItem]
                              public sealed class NullableStrOp : IServiceProviderOperation<string?>
                              {
                                  public Task ExecuteAsync(IServiceProvider sp, string? ctx, CancellationToken ct = default) => Task.CompletedTask;
                              }
                              """;

        var ct = TestContext.Current.CancellationToken;
        var compilation = CreateCompilation("Demo.Contexts", source);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            new ServiceRegistrationGenerator(),
            new ServiceProviderOperationGenerator());
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out var genDiags, ct);

        Assert.Empty(genDiags);
        var errors = outputCompilation.GetDiagnostics(ct).Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.Empty(errors);
    }

    [Fact]
    public void NonPublicTContext_AndRequiredMembers_AreRejectedWithoutBrokenGeneratedCode()
    {
        const string source = """
                              using System.Threading.Tasks;
                              using Microsoft.Extensions.DependencyInjection;
                              using SharpServiceCollection.Attributes;
                              using SharpServiceCollection.Interfaces;

                              namespace Demo;

                              internal sealed class InternalCtx { }

                              [ServiceRegistrationItem]
                              internal sealed class InternalCtxReg : IServiceRegistration<InternalCtx>
                              {
                                  public Task RegisterAsync(IServiceCollection services, InternalCtx ctx) => Task.CompletedTask;
                              }

                              [ServiceRegistrationItem]
                              public sealed class RequiredMemberReg : IServiceRegistration
                              {
                                  public required string Name { get; init; }
                                  public Task RegisterAsync(IServiceCollection services) => Task.CompletedTask;
                              }

                              [ServiceRegistrationItem]
                              public sealed class OptionalCtorReg(int x = 0) : IServiceRegistration
                              {
                                  public int Value { get; } = x;
                                  public Task RegisterAsync(IServiceCollection services) => Task.CompletedTask;
                              }
                              """;

        var ct = TestContext.Current.CancellationToken;
        var compilation = CreateCompilation("Demo.Accessibility", source);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new ServiceRegistrationGenerator());
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out var genDiags, ct);

        Assert.Equal(2, genDiags.Count(d => d.Id == "SSC009"));
        Assert.DoesNotContain(outputCompilation.GetDiagnostics(ct), d => d.Severity == DiagnosticSeverity.Error);
        var generated = string.Join(Environment.NewLine, outputCompilation.SyntaxTrees.Skip(1).Select(t => t.GetText(ct).ToString()));
        Assert.Contains("new global::Demo.OptionalCtorReg()", generated);
        Assert.DoesNotContain("RequiredMemberReg", generated);
        Assert.DoesNotContain("InternalCtxReg", generated);
    }

    [Fact]
    public void OpenGenericEdgeCases_AndFileLocalInterface_DoNotEmitBrokenCode()
    {
        const string source = """
                              using SharpServiceCollection.Attributes;
                              using SharpServiceCollection.Enums;

                              namespace Demo;

                              file interface IFileOnly { }
                              public interface IRepo<T> { }
                              public interface IMap<T1, T2> { }
                              public interface IGood<T> { }

                              [InjectableDependency(InstanceLifetime.Scoped, ResolveBy.ImplementedInterface)]
                              public sealed class PartialSpec<T> : IRepo<string>, IGood<T> { }

                              [InjectableDependency(InstanceLifetime.Scoped, ResolveBy.ImplementedInterface)]
                              public sealed class Swapped<T1, T2> : IMap<T2, T1> { }

                              [InjectableDependency(InstanceLifetime.Scoped, ResolveBy.ImplementedInterface)]
                              public sealed class WithFileInterface : IFileOnly { }

                              public sealed class Outer<T>
                              {
                                  [InjectableDependency(InstanceLifetime.Scoped, ResolveBy.Self)]
                                  public sealed class NestedInGeneric { }
                              }
                              """;

        var ct = TestContext.Current.CancellationToken;
        var compilation = CreateCompilation("Demo.Generics", source);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new InjectableDependencyGenerator());
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out var genDiags, ct);

        Assert.Single(genDiags, d => d.Id == "SSC007");
        Assert.DoesNotContain(outputCompilation.GetDiagnostics(ct), d => d.Severity == DiagnosticSeverity.Error);

        var generated = string.Join(Environment.NewLine, outputCompilation.SyntaxTrees.Skip(1).Select(t => t.GetText(ct).ToString()));
        Assert.Contains("typeof(global::Demo.IGood<>), typeof(global::Demo.PartialSpec<>)", generated);
        Assert.DoesNotContain("typeof(global::Demo.IRepo<>)", generated);
        Assert.DoesNotContain("typeof(global::Demo.IMap<,>)", generated);
        Assert.DoesNotContain("IFileOnly", generated);
        Assert.DoesNotContain("NestedInGeneric", generated);
    }

    [Fact]
    public void DiagnosticWhitespaceShift_DoesNotBustAggregatorCaching()
    {
        const string validSource = """
                                   using System.Threading.Tasks;
                                   using Microsoft.Extensions.DependencyInjection;
                                   using SharpServiceCollection.Attributes;
                                   using SharpServiceCollection.Interfaces;

                                   namespace Demo;

                                   [ServiceRegistrationItem]
                                   public sealed class ValidReg : IServiceRegistration
                                   {
                                       public Task RegisterAsync(IServiceCollection services) => Task.CompletedTask;
                                   }
                                   """;

        const string diagV1 = """
                              using SharpServiceCollection.Attributes;
                              namespace Demo;
                              [ServiceRegistrationItem]
                              public class BadReg { }
                              """;

        const string diagV2 = """
                              using SharpServiceCollection.Attributes;


                              namespace Demo;
                              [ServiceRegistrationItem]
                              public class BadReg { }
                              """;

        var ct = TestContext.Current.CancellationToken;
        var validTree = ParseText(validSource, path: "Valid.cs", cancellationToken: ct);
        var badTreeV1 = ParseText(diagV1, path: "Bad.cs", cancellationToken: ct);
        var badTreeV2 = ParseText(diagV2, path: "Bad.cs", cancellationToken: ct);

        var compilation1 = CSharpCompilation.Create(
            "Demo.DiagCache",
            [validTree, badTreeV1],
            GetReferences(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new ServiceRegistrationGenerator().AsSourceGenerator()],
            driverOptions: new GeneratorDriverOptions(
                IncrementalGeneratorOutputKind.None,
                trackIncrementalGeneratorSteps: true));

        driver = driver.RunGenerators(compilation1, ct);
        driver = driver.RunGenerators(compilation1.ReplaceSyntaxTree(badTreeV1, badTreeV2), ct);

        var runResult = driver.GetRunResult().Results.Single();
        var collectedStep = runResult.TrackedSteps["ServiceRegistration_CollectedDescriptors"].Single();
        Assert.All(collectedStep.Outputs, o =>
            Assert.True(o.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged));
    }

    [Fact]
    public async Task CodeFixes_PreserveXmlDocs_GenerateMethodStub_AndProtectTryAdd()
    {
        const string xmlDocCode = """
                                  /// <summary>Keep this doc comment.</summary>
                                  [ServiceRegistrationItem]
                                  public sealed class MyReg;
                                  """;

        var removed = await ApplyFixAsync(
            xmlDocCode,
            "SSC006",
            "Remove ServiceRegistrationItem attribute",
            xmlDocCode.IndexOf("class", StringComparison.Ordinal));
        Assert.Contains("/// <summary>Keep this doc comment.</summary>", removed);
        Assert.DoesNotContain("ServiceRegistrationItem", removed);

        const string aliasCode = """
                                 using I = SharpServiceCollection.Interfaces;
                                 [ServiceRegistrationItem]
                                 public sealed class MyReg;
                                 """;
        var withInterface = await ApplyFixAsync(
            aliasCode,
            "SSC006",
            "Implement IServiceRegistration interface",
            aliasCode.IndexOf("class", StringComparison.Ordinal));
        Assert.Contains("using SharpServiceCollection.Interfaces;", withInterface);
        Assert.Contains("RegisterAsync", withInterface);

        const string namedArgCode =
            "[InjectableDependency(InstanceLifetime.Scoped, TryAdd = false)] public sealed class MySvc;";
        var unchanged = await ApplyFixAsync(
            namedArgCode,
            "SSC002",
            "Resolve by implementation type",
            namedArgCode.IndexOf('['));
        Assert.Contains("TryAdd = false", unchanged);
    }

    private static async Task<string> ApplyFixAsync(
        string source,
        string diagnosticId,
        string title,
        int diagnosticStart)
    {
        var ct = TestContext.Current.CancellationToken;
        using var workspace = new AdhocWorkspace();
        var project = workspace.AddProject("CodeFixAuditTest", LanguageNames.CSharp);
        var document = workspace.AddDocument(project.Id, "Test.cs", SourceText.From(source));
        var diagnostic = Diagnostic.Create(
            new DiagnosticDescriptor(diagnosticId, diagnosticId, diagnosticId, "Test", DiagnosticSeverity.Error, true),
            Location.Create(await document.GetSyntaxTreeAsync(ct) ?? throw new InvalidOperationException(), new TextSpan(diagnosticStart, 1)));

        var actions = new List<CodeAction>();
        var provider = new SharpServiceCollectionCodeFixProvider();
        await provider.RegisterCodeFixesAsync(new CodeFixContext(document, diagnostic, (a, _) => actions.Add(a), ct));

        var action = actions.Single(a => a.Title == title);
        var operations = await action.GetOperationsAsync(ct);
        var updatedSolution = operations.OfType<ApplyChangesOperation>().Single().ChangedSolution;
        var updatedText = await updatedSolution.GetDocument(document.Id)!.GetTextAsync(ct);
        return updatedText.ToString();
    }

    private static CSharpCompilation CreateCompilation(string assemblyName, string source) =>
        CSharpCompilation.Create(
            assemblyName: assemblyName,
            syntaxTrees: [ParseText(source, cancellationToken: TestContext.Current.CancellationToken)],
            references: GetReferences(),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

    private static IEnumerable<MetadataReference> GetReferences()
    {
        var coreDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var assemblies = new[]
        {
            typeof(object).Assembly.Location,
            Path.Combine(coreDir, "System.Runtime.dll"),
            Path.Combine(coreDir, "System.Collections.dll"),
            Path.Combine(coreDir, "System.ComponentModel.dll"),
            Path.Combine(coreDir, "System.Linq.Expressions.dll"),
            Path.Combine(coreDir, "System.Threading.dll"),
            Path.Combine(coreDir, "netstandard.dll"),
            typeof(IServiceCollection).Assembly.Location,
            typeof(ServiceCollection).Assembly.Location,
            typeof(ServiceProviderOptions).Assembly.Location,
            typeof(ServiceProviderOperationItemAttribute).Assembly.Location,
            typeof(IServiceProviderOperation).Assembly.Location,
            typeof(ServiceCollectionExtensions).Assembly.Location
        };

        return assemblies
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(path => MetadataReference.CreateFromFile(path));
    }
}
