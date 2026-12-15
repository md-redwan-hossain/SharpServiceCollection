using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.DependencyInjection;
using SharpServiceCollection.Attributes;
using SharpServiceCollection.Generators;
using SharpServiceCollection.Interfaces;
using Xunit;
using static Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree;

namespace SharpServiceCollection.Tests;

public sealed class ServiceProviderOperationGeneratorTests
{
    [Fact]
    public void Diagnostics_UnsealedMissingInterfaceAndNonInstantiable_ReportSSC010ToSSC012()
    {
        const string source = """
                              using System;
                              using System.Threading;
                              using System.Threading.Tasks;
                              using SharpServiceCollection.Attributes;
                              using SharpServiceCollection.Interfaces;

                              namespace Demo;

                              [ServiceProviderOperationItem]
                              public class UnsealedOp : IServiceProviderOperation
                              {
                                  public Task ExecuteAsync(IServiceProvider sp, CancellationToken cancellationToken = default) => Task.CompletedTask;
                              }

                              [ServiceProviderOperationItem]
                              public sealed class MissingInterfaceOp { }

                              [ServiceProviderOperationItem]
                              public sealed class ParamCtorOp(int value) : IServiceProviderOperation
                              {
                                  public Task ExecuteAsync(IServiceProvider sp, CancellationToken cancellationToken = default) => Task.CompletedTask;
                              }

                              [ServiceProviderOperationItem]
                              public sealed class GenericOp<T> : IServiceProviderOperation
                              {
                                  public Task ExecuteAsync(IServiceProvider sp, CancellationToken cancellationToken = default) => Task.CompletedTask;
                              }

                              public sealed class Outer
                              {
                                  [ServiceProviderOperationItem]
                                  private sealed class PrivateNestedOp : IServiceProviderOperation
                                  {
                                      public Task ExecuteAsync(IServiceProvider sp, CancellationToken cancellationToken = default) => Task.CompletedTask;
                                  }
                              }
                              """;

        var (_, _, diagnostics) = RunOperationGenerator("Demo.Diag", source);
        Assert.Single(diagnostics, d => d.Id == "SSC010");
        Assert.Single(diagnostics, d => d.Id == "SSC011");
        Assert.Equal(3, diagnostics.Count(d => d.Id == "SSC012"));
    }

    [Fact]
    public void Diagnostics_CancellationTokenContext_ReportsSSC013()
    {
        const string source = """
                              using System;
                              using System.Threading;
                              using System.Threading.Tasks;
                              using SharpServiceCollection.Attributes;
                              using SharpServiceCollection.Interfaces;

                              [assembly: ServiceProviderOperationRoot]

                              namespace Demo;

                              [ServiceProviderOperationItem]
                              public sealed class BadContextOp : IServiceProviderOperation<CancellationToken>
                              {
                                  public Task ExecuteAsync(IServiceProvider sp, CancellationToken context, CancellationToken cancellationToken = default)
                                      => Task.CompletedTask;
                              }
                              """;

        var (aggregator, root, diagnostics) = RunOperationGenerator("Demo.BadCtx", source);
        Assert.Single(diagnostics, d => d.Id == "SSC013");
        Assert.Empty(aggregator);
        Assert.Empty(root);
    }

    [Fact]
    public void ExplicitInterfaceAndTwelveSamePriorityItems_PreserveAlphabeticalOrder()
    {
        var items = string.Join(Environment.NewLine, Enumerable.Range(1, 12).Select(i => $$"""
            [ServiceProviderOperationItem]
            public sealed class Op{{i:D2}} : IServiceProviderOperation
            {
                Task IServiceProviderOperation.ExecuteAsync(IServiceProvider sp, CancellationToken ct) => Task.CompletedTask;
            }
            """));

        var source = $$"""
                       using System;
                       using System.Threading;
                       using System.Threading.Tasks;
                       using SharpServiceCollection.Attributes;
                       using SharpServiceCollection.Interfaces;

                       [assembly: ServiceProviderOperationRoot]

                       namespace Demo;
                       {{items}}
                       """;

        var (aggregator, root, diagnostics) = RunOperationGenerator("Demo.Twelve", source);
        Assert.Empty(diagnostics);
        Assert.Contains("((global::SharpServiceCollection.Interfaces.IServiceProviderOperation)new global::Demo.Op01()).ExecuteAsync(scope.ServiceProvider, cancellationToken);", aggregator);
        Assert.Contains("CreateAsyncScope(serviceProvider)", aggregator);

        var idx02 = root.IndexOf("ExecuteAsync_0_000002", StringComparison.Ordinal);
        var idx10 = root.IndexOf("ExecuteAsync_0_000010", StringComparison.Ordinal);
        Assert.True(idx02 >= 0 && idx10 >= 0 && idx02 < idx10);
    }

    [Fact]
    public void NullableContext_AndSeparateRootOptIn_WorkCleanly()
    {
        const string source = """
                              using System;
                              using System.Threading;
                              using System.Threading.Tasks;
                              using SharpServiceCollection.Attributes;
                              using SharpServiceCollection.Interfaces;

                              [assembly: ServiceRegistrationRoot]

                              namespace Demo;

                              [ServiceProviderOperationItem]
                              public sealed class NonNullOp : IServiceProviderOperation<string>
                              {
                                  public Task ExecuteAsync(IServiceProvider sp, string ctx, CancellationToken ct = default) => Task.CompletedTask;
                              }

                              [ServiceProviderOperationItem]
                              public sealed class NullableOp : IServiceProviderOperation<string?>
                              {
                                  public Task ExecuteAsync(IServiceProvider sp, string? ctx, CancellationToken ct = default) => Task.CompletedTask;
                              }
                              """;

        // ServiceRegistrationRoot alone must NOT emit operation root extensions
        var (aggregatorWithoutRoot, rootWithoutRoot, diagsWithoutRoot) = RunOperationGenerator("Demo.NoOpRoot", source);
        Assert.Empty(diagsWithoutRoot);
        Assert.NotEmpty(aggregatorWithoutRoot);
        Assert.Empty(rootWithoutRoot);

        // With ServiceProviderOperationRoot, both string and string? merge into one overload without CS0111
        var withRootSource = source.Replace("[assembly: ServiceRegistrationRoot]", "[assembly: ServiceProviderOperationRoot]");
        var compilation = CreateCompilation("Demo.WithOpRoot", withRootSource);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new ServiceProviderOperationGenerator());
        var ct = TestContext.Current.CancellationToken;
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out var genDiags, ct);
        Assert.Empty(genDiags);
        Assert.DoesNotContain(outputCompilation.GetDiagnostics(ct), d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void DisableDiscoveryAttribute_EmitsNothing()
    {
        const string source = """
                              using System;
                              using System.Threading;
                              using System.Threading.Tasks;
                              using SharpServiceCollection.Attributes;
                              using SharpServiceCollection.Interfaces;

                              [assembly: ServiceProviderOperationRoot]
                              [assembly: DisableServiceProviderOperationItemDiscovery]

                              namespace Demo;

                              [ServiceProviderOperationItem]
                              public sealed class DisabledOp : IServiceProviderOperation
                              {
                                  public Task ExecuteAsync(IServiceProvider sp, CancellationToken ct = default) => Task.CompletedTask;
                              }
                              """;

        var (aggregator, root, diagnostics) = RunOperationGenerator("Demo.Disabled", source);
        Assert.Empty(diagnostics);
        Assert.Empty(aggregator);
        Assert.Empty(root);
    }

    [Fact]
    public void IncrementalCaching_UnrelatedAndRegistrationEdits_ReuseCachedOutputs()
    {
        const string opSource = """
                                using System;
                                using System.Threading;
                                using System.Threading.Tasks;
                                using SharpServiceCollection.Attributes;
                                using SharpServiceCollection.Interfaces;

                                [assembly: ServiceProviderOperationRoot]

                                namespace Demo;

                                [ServiceProviderOperationItem(Priority = 10)]
                                public sealed class CachedOp : IServiceProviderOperation
                                {
                                    public Task ExecuteAsync(IServiceProvider sp, CancellationToken ct = default) => Task.CompletedTask;
                                }
                                """;

        const string otherSourceV1 = """
                                     using System.Threading.Tasks;
                                     using Microsoft.Extensions.DependencyInjection;
                                     using SharpServiceCollection.Attributes;
                                     using SharpServiceCollection.Interfaces;

                                     namespace Demo;

                                     [ServiceRegistrationItem]
                                     public sealed class RegA : IServiceRegistration
                                     {
                                         public Task RegisterAsync(IServiceCollection services) => Task.CompletedTask;
                                     }
                                     """;

        const string otherSourceV2 = """
                                     using System.Threading.Tasks;
                                     using Microsoft.Extensions.DependencyInjection;
                                     using SharpServiceCollection.Attributes;
                                     using SharpServiceCollection.Interfaces;

                                     namespace Demo;

                                     [ServiceRegistrationItem(Priority = 5)]
                                     public sealed class RegA : IServiceRegistration
                                     {
                                         public Task RegisterAsync(IServiceCollection services) => Task.CompletedTask;
                                     }

                                     public sealed class UnrelatedHelper { public int Value => 42; }
                                     """;

        var ct = TestContext.Current.CancellationToken;
        var opTree = ParseText(opSource, path: "Op.cs", cancellationToken: ct);
        var otherTreeV1 = ParseText(otherSourceV1, path: "Other.cs", cancellationToken: ct);
        var otherTreeV2 = ParseText(otherSourceV2, path: "Other.cs", cancellationToken: ct);

        var compilation1 = CSharpCompilation.Create(
            "Demo.Cache",
            [opTree, otherTreeV1],
            GetReferences(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new ServiceProviderOperationGenerator().AsSourceGenerator()],
            driverOptions: new GeneratorDriverOptions(
                IncrementalGeneratorOutputKind.None,
                trackIncrementalGeneratorSteps: true));

        driver = driver.RunGenerators(compilation1, ct);

        var compilation2 = compilation1.ReplaceSyntaxTree(otherTreeV1, otherTreeV2);
        driver = driver.RunGenerators(compilation2, ct);

        var runResult = driver.GetRunResult().Results.Single();
        Assert.NotEmpty(runResult.TrackedOutputSteps);

        foreach (var step in runResult.TrackedOutputSteps.SelectMany(kvp => kvp.Value))
        {
            foreach (var output in step.Outputs)
            {
                Assert.True(
                    output.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
                    $"Expected Cached or Unchanged, got {output.Reason}");
            }
        }
    }

    [Fact]
    public async Task RuntimeExecution_CrossAssemblyScopeIsolationPriorityAndCancellation_WorkEndToEnd()
    {
        const string moduleSource = """
                                    using System;
                                    using System.Collections.Generic;
                                    using System.Threading;
                                    using System.Threading.Tasks;
                                    using Microsoft.Extensions.DependencyInjection;
                                    using SharpServiceCollection.Attributes;
                                    using SharpServiceCollection.Interfaces;

                                    namespace RefModule;

                                    public sealed class ExecutionLog
                                    {
                                        public List<string> Entries { get; } = [];
                                        public HashSet<Guid> ScopedIds { get; } = [];
                                        public int AsyncDisposedCount { get; set; }
                                    }

                                    public sealed class ScopedProbe(ExecutionLog log) : IAsyncDisposable
                                    {
                                        public Guid Id { get; } = Guid.NewGuid();
                                        public ValueTask DisposeAsync()
                                        {
                                            log.AsyncDisposedCount++;
                                            return ValueTask.CompletedTask;
                                        }
                                    }

                                    public sealed record DbSetupContext(string Tag);

                                    [ServiceProviderOperationItem(Priority = 200)]
                                    internal sealed class InternalModuleOp : IServiceProviderOperation<DbSetupContext>
                                    {
                                        public Task ExecuteAsync(IServiceProvider sp, DbSetupContext context, CancellationToken cancellationToken = default)
                                        {
                                            var log = sp.GetRequiredService<ExecutionLog>();
                                            var probe = sp.GetRequiredService<ScopedProbe>();
                                            log.ScopedIds.Add(probe.Id);
                                            log.Entries.Add($"Mod200:{context.Tag}:cancelled={cancellationToken.IsCancellationRequested}");
                                            return Task.CompletedTask;
                                        }
                                    }

                                    [ServiceProviderOperationItem(Priority = int.MinValue)]
                                    public sealed class MinPriorityModuleOp : IServiceProviderOperation<DbSetupContext>
                                    {
                                        public Task ExecuteAsync(IServiceProvider sp, DbSetupContext context, CancellationToken cancellationToken = default)
                                        {
                                            var log = sp.GetRequiredService<ExecutionLog>();
                                            var probe = sp.GetRequiredService<ScopedProbe>();
                                            log.ScopedIds.Add(probe.Id);
                                            log.Entries.Add($"ModMin:{context.Tag}");
                                            return Task.CompletedTask;
                                        }
                                    }
                                    """;

        const string rootSource = """
                                  using System;
                                  using System.Threading;
                                  using System.Threading.Tasks;
                                  using Microsoft.Extensions.DependencyInjection;
                                  using RefModule;
                                  using SharpServiceCollection.Attributes;
                                  using SharpServiceCollection.Generated;
                                  using SharpServiceCollection.Interfaces;

                                  [assembly: ServiceRegistrationRoot]
                                  [assembly: ServiceProviderOperationRoot]

                                  namespace RootApp;

                                  [ServiceRegistrationItem(Priority = 10)]
                                  [ServiceProviderOperationItem(Priority = 50)]
                                  public sealed class DualItem : IServiceRegistration, IServiceProviderOperation<DbSetupContext>
                                  {
                                      public Task RegisterAsync(IServiceCollection services)
                                      {
                                          services.AddSingleton<ExecutionLog>();
                                          services.AddScoped<ScopedProbe>();
                                          return Task.CompletedTask;
                                      }

                                      public Task ExecuteAsync(IServiceProvider sp, DbSetupContext context, CancellationToken cancellationToken = default)
                                      {
                                          var log = sp.GetRequiredService<ExecutionLog>();
                                          var probe = sp.GetRequiredService<ScopedProbe>();
                                          log.ScopedIds.Add(probe.Id);
                                          log.Entries.Add($"Root50:{context.Tag}:disposedBeforeMe={log.AsyncDisposedCount}");
                                          return Task.CompletedTask;
                                      }
                                  }

                                  public static class Runner
                                  {
                                      public static async Task<(string[] Entries, int DistinctScopes, int AsyncDisposed)> RunAsync()
                                      {
                                          var services = new ServiceCollection();
                                          await services.AddServiceRegistrationItemsAsync();
                                          await using var provider = services.BuildServiceProvider(new ServiceProviderOptions
                                          {
                                              ValidateScopes = true,
                                              ValidateOnBuild = true
                                          });

                                          await provider.ExecuteServiceProviderOperationsAsync(new DbSetupContext("mig"));

                                          var log = provider.GetRequiredService<ExecutionLog>();
                                          return (log.Entries.ToArray(), log.ScopedIds.Count, log.AsyncDisposedCount);
                                      }

                                      public static async Task RunCancelledAsync()
                                      {
                                          var services = new ServiceCollection();
                                          await services.AddServiceRegistrationItemsAsync();
                                          await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
                                          using var cts = new CancellationTokenSource();
                                          cts.Cancel();
                                          await provider.ExecuteServiceProviderOperationsAsync(new DbSetupContext("mig"), cts.Token);
                                      }

                                      public static Task RunNullAsync()
                                      {
                                          IServiceProvider? nullProvider = null;
                                          return nullProvider!.ExecuteServiceProviderOperationsAsync(new DbSetupContext("mig"));
                                      }
                                  }
                                  """;

        var ct = TestContext.Current.CancellationToken;

        // 1. Compile referenced module with ServiceProviderOperationGenerator
        var moduleCompilation = CreateCompilation("RefModule", moduleSource);
        GeneratorDriver moduleDriver = CSharpGeneratorDriver.Create(new ServiceProviderOperationGenerator());
        moduleDriver.RunGeneratorsAndUpdateCompilation(moduleCompilation, out var moduleOut, out var moduleGenDiags, ct);
        Assert.Empty(moduleGenDiags);

        using var moduleStream = new MemoryStream();
        var moduleEmit = moduleOut.Emit(moduleStream, cancellationToken: ct);
        Assert.True(moduleEmit.Success, string.Join(Environment.NewLine, moduleEmit.Diagnostics));
        var moduleBytes = moduleStream.ToArray();

        // 2. Compile root with BOTH ServiceRegistrationGenerator and ServiceProviderOperationGenerator
        var rootCompilation = CreateCompilation(
            "RootApp",
            rootSource,
            extraReferences: [MetadataReference.CreateFromImage(moduleBytes)]);
        GeneratorDriver rootDriver = CSharpGeneratorDriver.Create(
            new ServiceRegistrationGenerator(),
            new ServiceProviderOperationGenerator());
        rootDriver.RunGeneratorsAndUpdateCompilation(rootCompilation, out var rootOut, out var rootGenDiags, ct);
        Assert.Empty(rootGenDiags);

        using var rootStream = new MemoryStream();
        var rootEmit = rootOut.Emit(rootStream, cancellationToken: ct);
        Assert.True(rootEmit.Success, string.Join(Environment.NewLine, rootEmit.Diagnostics));

        // 3. Load and execute in isolated collectible AssemblyLoadContext
        var alc = new AssemblyLoadContext("OpTestContext", isCollectible: true);
        try
        {
            using var modLoadStream = new MemoryStream(moduleBytes);
            alc.LoadFromStream(modLoadStream);
            rootStream.Position = 0;
            var rootAssembly = alc.LoadFromStream(rootStream);
            var runnerType = rootAssembly.GetType("RootApp.Runner")!;

            var runTask = (Task<(string[] Entries, int DistinctScopes, int AsyncDisposed)>)
                runnerType.GetMethod("RunAsync")!.Invoke(null, null)!;
            var (entries, distinctScopes, asyncDisposed) = await runTask;

            Assert.Equal(
                ["Mod200:mig:cancelled=False", "Root50:mig:disposedBeforeMe=1", "ModMin:mig"],
                entries);
            Assert.Equal(3, distinctScopes);
            Assert.Equal(3, asyncDisposed);

            var cancelledTask = (Task)runnerType.GetMethod("RunCancelledAsync")!.Invoke(null, null)!;
            await Assert.ThrowsAsync<OperationCanceledException>(async () => await cancelledTask);

            var nullTask = (Task)runnerType.GetMethod("RunNullAsync")!.Invoke(null, null)!;
            await Assert.ThrowsAsync<ArgumentNullException>(async () => await nullTask);
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void ReferencedAggregatorCache_InternalsVisibleToAggregator_DoesNotLeakAcrossCompilations()
    {
        var ct = TestContext.Current.CancellationToken;

        // Discover the exact sanitized aggregator class name for "OpInternal.Module"
        var (sampleAgg, _, _) = RunOperationGenerator("OpInternal.Module", """
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            using SharpServiceCollection.Attributes;
            using SharpServiceCollection.Interfaces;
            namespace OpInternal.Module;
            [ServiceProviderOperationItem(Priority = 20)]
            public sealed class DummyOp : IServiceProviderOperation
            {
                public Task ExecuteAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken = default) => Task.CompletedTask;
            }
            """);
        var aggClassLine = sampleAgg
            .Split('\n')
            .Select(l => l.Trim())
            .Single(l => l.StartsWith("public static class ServiceProviderOperationAggregator_", StringComparison.Ordinal));
        var aggClassName = aggClassLine["public static class ".Length..];

        var moduleSource = $$"""
            using System;
            using System.Runtime.CompilerServices;
            using System.Threading;
            using System.Threading.Tasks;
            using SharpServiceCollection.Attributes;

            [assembly: InternalsVisibleTo("OpFriendRootApp")]

            namespace OpInternal.Module
            {
                internal sealed class SecretOpContext;
            }

            namespace SharpServiceCollection.Generated
            {
                [ServiceProviderOperationAggregator]
                internal static class {{aggClassName}}
                {
                    public static Task ExecuteAsync_10(IServiceProvider serviceProvider, global::OpInternal.Module.SecretOpContext context, CancellationToken cancellationToken) => Task.CompletedTask;
                    public static Task ExecuteAsync_20(IServiceProvider serviceProvider, CancellationToken cancellationToken) => Task.CompletedTask;
                }
            }
            """;

        var moduleCompilation = CreateCompilation("OpInternal.Module", moduleSource);
        using var moduleStream = new MemoryStream();
        var emitResult = moduleCompilation.Emit(moduleStream, cancellationToken: ct);
        Assert.True(emitResult.Success, string.Join(Environment.NewLine, emitResult.Diagnostics.Select(d => d.ToString())));
        moduleStream.Position = 0;
        var moduleRef = MetadataReference.CreateFromStream(moduleStream);

        static (CSharpCompilation OutputComp, string Generated) RunRoot(string rootAssemblyName, MetadataReference sharedRef, CancellationToken token)
        {
            var rootSource = """
                using SharpServiceCollection.Attributes;
                [assembly: ServiceProviderOperationRoot]
                namespace OpRootApp;
                public static class Marker;
                """;
            var rootComp = CreateCompilation(rootAssemblyName, rootSource, [sharedRef]);
            GeneratorDriver driver = CSharpGeneratorDriver.Create(new ServiceProviderOperationGenerator());
            driver = driver.RunGeneratorsAndUpdateCompilation(rootComp, out var outComp, out _, token);
            var generated = string.Join(
                Environment.NewLine,
                driver.GetRunResult().GeneratedTrees.Select(t => t.GetText(token).ToString()));
            return ((CSharpCompilation)outComp, generated);
        }

        // 1. Warm cache via OpFriendRootApp (has InternalsVisibleTo access to aggregator & SecretOpContext)
        var (friendOut, friendGen) = RunRoot("OpFriendRootApp", moduleRef, ct);
        Assert.Empty(friendOut.GetDiagnostics(ct).Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Contains("SecretOpContext", friendGen, StringComparison.Ordinal);
        Assert.Contains("ExecuteAsync_10", friendGen, StringComparison.Ordinal);
        Assert.Contains("ExecuteAsync_20", friendGen, StringComparison.Ordinal);

        // 2. OpStrangerRootApp reuses the same MetadataReference but cannot see the internal aggregator or SecretOpContext
        var (strangerOut, strangerGen) = RunRoot("OpStrangerRootApp", moduleRef, ct);
        Assert.Empty(strangerOut.GetDiagnostics(ct).Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.DoesNotContain("SecretOpContext", strangerGen, StringComparison.Ordinal);
        Assert.DoesNotContain("ExecuteAsync_10", strangerGen, StringComparison.Ordinal);
        Assert.DoesNotContain("ExecuteAsync_20", strangerGen, StringComparison.Ordinal);

        // 3. Re-running OpFriendRootApp still includes both methods
        var (friendOut2, friendGen2) = RunRoot("OpFriendRootApp", moduleRef, ct);
        Assert.Empty(friendOut2.GetDiagnostics(ct).Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Contains("SecretOpContext", friendGen2, StringComparison.Ordinal);
        Assert.Contains("ExecuteAsync_20", friendGen2, StringComparison.Ordinal);
    }

    private static (string Aggregator, string Root, ImmutableArray<Diagnostic> Diagnostics) RunOperationGenerator(
        string assemblyName,
        string source)
    {
        var compilation = CreateCompilation(assemblyName, source);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new ServiceProviderOperationGenerator());
        driver = driver.RunGenerators(compilation);
        var result = driver.GetRunResult();

        var aggregator = result.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.EndsWith("ServiceProviderOperation.Aggregator.g.cs", StringComparison.Ordinal))
            ?.GetText().ToString() ?? string.Empty;
        var root = result.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.EndsWith("ServiceProviderOperation.g.cs", StringComparison.Ordinal))
            ?.GetText().ToString() ?? string.Empty;

        return (aggregator, root, result.Diagnostics);
    }

    private static CSharpCompilation CreateCompilation(
        string assemblyName,
        string source,
        IEnumerable<MetadataReference>? extraReferences = null)
    {
        var references = GetReferences().Concat(extraReferences ?? []);
        return CSharpCompilation.Create(
            assemblyName: assemblyName,
            syntaxTrees: [ParseText(source)],
            references: references,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static IEnumerable<MetadataReference> GetReferences()
    {
        var coreDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var assemblies = new[]
        {
            typeof(object).Assembly.Location,
            Path.Combine(coreDir, "System.Runtime.dll"),
            Path.Combine(coreDir, "System.Collections.dll"),
            Path.Combine(coreDir, "System.ComponentModel.dll"),
            Path.Combine(coreDir, "System.Threading.dll"),
            Path.Combine(coreDir, "netstandard.dll"),
            typeof(IServiceCollection).Assembly.Location,
            typeof(ServiceCollection).Assembly.Location,
            typeof(ServiceProviderOptions).Assembly.Location,
            typeof(ServiceProviderOperationItemAttribute).Assembly.Location,
            typeof(IServiceProviderOperation).Assembly.Location
        };

        return assemblies
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(path => MetadataReference.CreateFromFile(path));
    }
}
