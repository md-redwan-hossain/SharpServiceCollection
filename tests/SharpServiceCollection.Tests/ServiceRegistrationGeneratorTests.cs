using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using SharpServiceCollection.Attributes;
using SharpServiceCollection.Generators;
using Xunit;
using static Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree;

namespace SharpServiceCollection.Tests;

public sealed class ServiceRegistrationGeneratorTests
{
    [Fact]
    public void Root_CallsHostAggregatorMethods_NotInlineTypes()
    {
        var (aggregator, root) = RunRootGenerator(
            assemblyName: "Api.Host",
            source: """
                    using System.Threading;
                    using System.Threading.Tasks;
                    using Microsoft.Extensions.DependencyInjection;
                    using SharpServiceCollection.Attributes;
                    using SharpServiceCollection.Interfaces;

                    namespace Api.Host.ServiceRegistrations;

                    [ServiceRegistrationItem]
                    public sealed class ConfigureApiSecurity : IServiceRegistration
                    {
                        public Task RegisterAsync(IServiceCollection services) => Task.CompletedTask;
                    }

                    [ServiceRegistrationItem(Priority = 1)]
                    public sealed class ConfigureOpenTelemetry : IServiceRegistration
                    {
                        public Task RegisterAsync(IServiceCollection services) => Task.CompletedTask;
                    }
                    """);

        Assert.Contains(
            "ServiceRegistrationAggregator_Api_Host_",
            aggregator,
            StringComparison.Ordinal);
        Assert.Contains("RegisterAsync_1_000000", aggregator, StringComparison.Ordinal);
        Assert.Contains("RegisterAsync_0_000001", aggregator, StringComparison.Ordinal);

        Assert.Contains(".RegisterAsync_1_000000(services)", root, StringComparison.Ordinal);
        Assert.Contains(".RegisterAsync_0_000001(services)", root, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "new global::Api.Host.ServiceRegistrations.ConfigureOpenTelemetry()",
            root,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "new global::Api.Host.ServiceRegistrations.ConfigureApiSecurity()",
            root,
            StringComparison.Ordinal);

        var priorityOne = root.IndexOf(".RegisterAsync_1_000000", StringComparison.Ordinal);
        var priorityZero = root.IndexOf(".RegisterAsync_0_000001", StringComparison.Ordinal);
        Assert.True(priorityOne >= 0 && priorityZero >= 0);
        Assert.True(priorityOne < priorityZero, "Higher Priority should run before lower Priority");
    }

    [Fact]
    public void Root_SortsHostAggregatorWithReferencedModuleByPriority()
    {
        var moduleReference = CompileModuleAggregator(
            """
            using System.Threading.Tasks;
            using Microsoft.Extensions.DependencyInjection;
            using SharpServiceCollection.Attributes;

            namespace SharpServiceCollection.Generated;

            [ServiceRegistrationAggregator]
            public static class ServiceRegistrationAggregator_Common_Application
            {
                public static async Task<IServiceCollection> RegisterAsync_9000_0(IServiceCollection services)
                {
                    await Task.CompletedTask;
                    return services;
                }

                public static async Task<IServiceCollection> RegisterAsync_0_1(IServiceCollection services)
                {
                    await Task.CompletedTask;
                    return services;
                }
            }
            """);

        var (_, root) = RunRootGenerator(
            assemblyName: "Api.Host",
            source: """
                    using System.Threading.Tasks;
                    using Microsoft.Extensions.DependencyInjection;
                    using SharpServiceCollection.Attributes;
                    using SharpServiceCollection.Interfaces;

                    namespace Api.Host.ServiceRegistrations;

                    [ServiceRegistrationItem]
                    public sealed class ConfigureMvc : IServiceRegistration
                    {
                        public Task RegisterAsync(IServiceCollection services) => Task.CompletedTask;
                    }

                    [ServiceRegistrationItem(Priority = 1)]
                    public sealed class ConfigureOpenTelemetry : IServiceRegistration
                    {
                        public Task RegisterAsync(IServiceCollection services) => Task.CompletedTask;
                    }
                    """,
            additionalReferences: [moduleReference]);

        Assert.DoesNotContain("new global::Api.Host", root, StringComparison.Ordinal);

        var highModule = root.IndexOf(
            "ServiceRegistrationAggregator_Common_Application.RegisterAsync_9000_0",
            StringComparison.Ordinal);
        var hostPriorityOne = root.IndexOf(".RegisterAsync_1_000000", StringComparison.Ordinal);
        var hostPriorityZero = root.IndexOf(".RegisterAsync_0_000001", StringComparison.Ordinal);
        var lowModule = root.IndexOf(
            "ServiceRegistrationAggregator_Common_Application.RegisterAsync_0_1",
            StringComparison.Ordinal);

        Assert.True(highModule >= 0 && hostPriorityOne >= 0 && hostPriorityZero >= 0 && lowModule >= 0);
        Assert.True(highModule < hostPriorityOne);
        Assert.True(hostPriorityOne < hostPriorityZero);
        Assert.True(hostPriorityZero < lowModule);
    }

    [Fact]
    public void Root_NegativePriority_RunsAfterZero_EncodedAsNPrefix()
    {
        var (aggregator, root) = RunRootGenerator(
            assemblyName: "Api.Host",
            source: """
                    using System.Threading.Tasks;
                    using Microsoft.Extensions.DependencyInjection;
                    using SharpServiceCollection.Attributes;
                    using SharpServiceCollection.Interfaces;

                    namespace Api.Host.ServiceRegistrations;

                    [ServiceRegistrationItem]
                    public sealed class ConfigureMvc : IServiceRegistration
                    {
                        public Task RegisterAsync(IServiceCollection services) => Task.CompletedTask;
                    }

                    [ServiceRegistrationItem(Priority = -5)]
                    public sealed class ConfigureLate : IServiceRegistration
                    {
                        public Task RegisterAsync(IServiceCollection services) => Task.CompletedTask;
                    }
                    """);

        Assert.Contains("RegisterAsync_0_000000", aggregator, StringComparison.Ordinal);
        Assert.Contains("RegisterAsync_neg5_000001", aggregator, StringComparison.Ordinal);

        var zero = root.IndexOf(".RegisterAsync_0_000000", StringComparison.Ordinal);
        var negative = root.IndexOf(".RegisterAsync_neg5_000001", StringComparison.Ordinal);
        Assert.True(zero >= 0 && negative >= 0);
        Assert.True(zero < negative, "Priority 0 should run before Priority -5");
    }

    private static (string Aggregator, string Root) RunRootGenerator(
        string assemblyName,
        string source,
        IEnumerable<MetadataReference>? additionalReferences = null)
    {
        var compilation = CSharpCompilation.Create(
            assemblyName: assemblyName,
            syntaxTrees: [ParseText(source)],
            references: GetReferences(additionalReferences),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var options = new Dictionary<string, string>
        {
            ["build_property.ServiceRegistrationRoot"] = "true"
        };

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new ServiceRegistrationGenerator().AsSourceGenerator()],
            optionsProvider: new TestAnalyzerConfigOptionsProvider(options));

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out _);
        var runResult = driver.GetRunResult();

        var aggregator = Assert.Single(
            runResult.GeneratedTrees.Where(tree =>
                tree.FilePath.EndsWith("SharpServiceCollection.ServiceRegistration.Aggregator.g.cs",
                    StringComparison.Ordinal)));
        var root = Assert.Single(
            runResult.GeneratedTrees.Where(tree =>
                tree.FilePath.EndsWith("SharpServiceCollection.ServiceRegistration.g.cs",
                    StringComparison.Ordinal)));

        return (aggregator.GetText().ToString(), root.GetText().ToString());
    }

    [Fact]
    public void AssemblyAttribute_ServiceRegistrationRoot_GeneratesRootExtensionWithoutBuildProperty()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using Microsoft.Extensions.DependencyInjection;
                              using SharpServiceCollection.Attributes;
                              using SharpServiceCollection.Interfaces;

                              [assembly: ServiceRegistrationRoot]

                              namespace DemoApp;

                              [ServiceRegistrationItem]
                              public sealed class AppRegistration : IServiceRegistration
                              {
                                  public Task RegisterAsync(IServiceCollection services) => Task.CompletedTask;
                              }
                              """;

        var compilation = CSharpCompilation.Create(
            assemblyName: "DemoApp",
            syntaxTrees: [ParseText(source, cancellationToken: TestContext.Current.CancellationToken)],
            references: GetReferences(),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(new ServiceRegistrationGenerator());
        driver = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);
        var runResult = driver.GetRunResult();

        Assert.Contains(runResult.GeneratedTrees, t =>
            t.FilePath.EndsWith("SharpServiceCollection.ServiceRegistration.g.cs", StringComparison.Ordinal));
    }

    [Fact]
    public void AssemblyAttribute_DisableServiceRegistrationItemDiscovery_SuppressesGeneratedOutput()
    {
        const string source = """
                              using System.Threading;
                              using System.Threading.Tasks;
                              using Microsoft.Extensions.DependencyInjection;
                              using SharpServiceCollection.Attributes;
                              using SharpServiceCollection.Interfaces;

                              [assembly: ServiceRegistrationRoot]
                              [assembly: DisableServiceRegistrationItemDiscovery]

                              namespace DisabledApp;

                              [ServiceRegistrationItem]
                              public sealed class AppRegistration : IServiceRegistration
                              {
                                  public Task RegisterAsync(IServiceCollection services) => Task.CompletedTask;
                              }
                              """;

        var compilation = CSharpCompilation.Create(
            assemblyName: "DisabledApp",
            syntaxTrees: [ParseText(source, cancellationToken: TestContext.Current.CancellationToken)],
            references: GetReferences(),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(new ServiceRegistrationGenerator());
        driver = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);
        var runResult = driver.GetRunResult();

        Assert.Empty(runResult.GeneratedTrees);
    }

    [Fact]
    public void IncrementalCaching_UnrelatedEdit_ReusesCachedOutputs()
    {
        const string regSource = """
                                 using System.Threading;
                                 using System.Threading.Tasks;
                                 using Microsoft.Extensions.DependencyInjection;
                                 using SharpServiceCollection.Attributes;
                                 using SharpServiceCollection.Interfaces;

                                 [assembly: ServiceRegistrationRoot]

                                 namespace CacheDemo;

                                 [ServiceRegistrationItem]
                                 public sealed class AppRegistration : IServiceRegistration
                                 {
                                     public Task RegisterAsync(IServiceCollection services) => Task.CompletedTask;
                                 }
                                 """;

        var regTree = ParseText(regSource, path: "AppRegistration.cs",
            cancellationToken: TestContext.Current.CancellationToken);
        var helperTree = ParseText("namespace CacheDemo; public sealed class Helper { }",
            path: "Helper.cs", cancellationToken: TestContext.Current.CancellationToken);

        var compilation = CSharpCompilation.Create(
            assemblyName: "CacheDemo",
            syntaxTrees: [regTree, helperTree],
            references: GetReferences(),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators:
            [
                new ServiceRegistrationGenerator().AsSourceGenerator(),
                new InjectableDependencyGenerator().AsSourceGenerator()
            ],
            driverOptions: new GeneratorDriverOptions(default, trackIncrementalGeneratorSteps: true));

        driver = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var updatedHelper =
            ParseText("namespace CacheDemo; public sealed class Helper { public int X => 42; }", path: "Helper.cs",
                cancellationToken: TestContext.Current.CancellationToken);
        driver = driver.RunGenerators(compilation.ReplaceSyntaxTree(helperTree, updatedHelper),
            TestContext.Current.CancellationToken);

        var runResult = driver.GetRunResult();
        foreach (var genResult in runResult.Results)
        {
            var outputSteps = genResult.TrackedOutputSteps
                .SelectMany(kv => kv.Value)
                .SelectMany(step => step.Outputs)
                .ToList();

            Assert.NotEmpty(outputSteps);
            Assert.All(outputSteps, output =>
                Assert.True(
                    output.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
                    $"Expected Cached/Unchanged for {genResult.Generator.GetGeneratorType().Name}, got {output.Reason}"));
        }
    }

    [Fact]
    public void ReferencedAggregatorCache_InternalsVisibleToContext_DoesNotLeakAcrossCompilations()
    {
        var ct = TestContext.Current.CancellationToken;

        const string moduleSource = """
            using System.Runtime.CompilerServices;
            using System.Threading.Tasks;
            using Microsoft.Extensions.DependencyInjection;
            using SharpServiceCollection.Attributes;

            [assembly: InternalsVisibleTo("FriendRootApp")]

            namespace InternalCtx.Module
            {
                internal sealed class SecretContext;
            }

            namespace SharpServiceCollection.Generated
            {
                [ServiceRegistrationAggregator]
                internal static class ServiceRegistrationAggregator_Common_Application
                {
                    public static Task RegisterAsync_10(IServiceCollection services, global::InternalCtx.Module.SecretContext context) => Task.CompletedTask;
                    public static Task RegisterAsync_20(IServiceCollection services) => Task.CompletedTask;
                }
            }
            """;

        var moduleCompilation = CSharpCompilation.Create(
            assemblyName: "Common.Application",
            syntaxTrees: [ParseText(moduleSource, cancellationToken: ct)],
            references: GetReferences(),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        using var moduleStream = new MemoryStream();
        var emitResult = moduleCompilation.Emit(moduleStream, cancellationToken: ct);
        Assert.True(emitResult.Success, string.Join(Environment.NewLine, emitResult.Diagnostics.Select(d => d.ToString())));
        moduleStream.Position = 0;
        var moduleRef = MetadataReference.CreateFromStream(moduleStream);

        static (CSharpCompilation OutputComp, string Generated) RunRoot(string rootAssemblyName, MetadataReference sharedRef, CancellationToken token)
        {
            var rootSource = """
                using SharpServiceCollection.Attributes;
                [assembly: ServiceRegistrationRoot]
                namespace RootApp;
                public static class Marker;
                """;
            var rootComp = CSharpCompilation.Create(
                assemblyName: rootAssemblyName,
                syntaxTrees: [ParseText(rootSource, cancellationToken: token)],
                references: GetReferences([sharedRef]),
                options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            GeneratorDriver driver = CSharpGeneratorDriver.Create(new ServiceRegistrationGenerator());
            driver = driver.RunGeneratorsAndUpdateCompilation(rootComp, out var outComp, out _, token);
            var generated = string.Join(
                Environment.NewLine,
                driver.GetRunResult().GeneratedTrees.Select(t => t.GetText(token).ToString()));
            return ((CSharpCompilation)outComp, generated);
        }

        // 1. Warm cache via FriendRootApp (has InternalsVisibleTo access to aggregator & SecretContext)
        var (friendOut, friendGen) = RunRoot("FriendRootApp", moduleRef, ct);
        Assert.Empty(friendOut.GetDiagnostics(ct).Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Contains("SecretContext", friendGen, StringComparison.Ordinal);
        Assert.Contains("RegisterAsync_10", friendGen, StringComparison.Ordinal);
        Assert.Contains("RegisterAsync_20", friendGen, StringComparison.Ordinal);

        // 2. StrangerRootApp reuses the same MetadataReference but cannot see the internal aggregator or SecretContext
        var (strangerOut, strangerGen) = RunRoot("StrangerRootApp", moduleRef, ct);
        Assert.Empty(strangerOut.GetDiagnostics(ct).Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.DoesNotContain("SecretContext", strangerGen, StringComparison.Ordinal);
        Assert.DoesNotContain("RegisterAsync_10", strangerGen, StringComparison.Ordinal);
        Assert.DoesNotContain("RegisterAsync_20", strangerGen, StringComparison.Ordinal);

        // 3. Re-running FriendRootApp still includes SecretContext
        var (friendOut2, friendGen2) = RunRoot("FriendRootApp", moduleRef, ct);
        Assert.Empty(friendOut2.GetDiagnostics(ct).Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Contains("SecretContext", friendGen2, StringComparison.Ordinal);
    }

    private static MetadataReference CompileModuleAggregator(string source)
    {
        var compilation = CSharpCompilation.Create(
            assemblyName: "Common.Application",
            syntaxTrees: [ParseText(source)],
            references: GetReferences(),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        using var stream = new MemoryStream();
        var emitResult = compilation.Emit(stream);
        Assert.True(
            emitResult.Success,
            string.Join(Environment.NewLine, emitResult.Diagnostics.Select(d => d.ToString())));

        stream.Position = 0;
        return MetadataReference.CreateFromStream(stream);
    }

    private static ImmutableArray<MetadataReference> GetReferences(
        IEnumerable<MetadataReference>? additional = null)
    {
        var paths = (string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty;
        var references = paths
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(MetadataReference (path) => MetadataReference.CreateFromFile(path))
            .ToList();

        references.Add(MetadataReference.CreateFromFile(typeof(IServiceCollection).Assembly.Location));
        references.Add(MetadataReference.CreateFromFile(typeof(ServiceRegistrationItemAttribute).Assembly.Location));

        if (additional is not null)
        {
            references.AddRange(additional);
        }

        return [.. references];
    }

    private sealed class TestAnalyzerConfigOptionsProvider(Dictionary<string, string> globalOptions)
        : AnalyzerConfigOptionsProvider
    {
        private readonly AnalyzerConfigOptions _options = new TestAnalyzerConfigOptions(globalOptions);

        public override AnalyzerConfigOptions GlobalOptions => _options;

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _options;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _options;
    }

    private sealed class TestAnalyzerConfigOptions(Dictionary<string, string> options) : AnalyzerConfigOptions
    {
        private readonly ReadOnlyDictionary<string, string> _options = new(options);

        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
        {
            return _options.TryGetValue(key, out value);
        }
    }
}