using System.Collections.Immutable;
using System.Composition;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using SharpServiceCollection.Constants;
using SharpServiceCollection.Enums;

namespace SharpServiceCollection;

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(SharpServiceCollectionCodeFixProvider))]
[Shared]
public sealed class SharpServiceCollectionCodeFixProvider : CodeFixProvider
{
    private const string InjectableDependencyName = "InjectableDependency";
    private const string ServiceRegistrationItemName = "ServiceRegistrationItem";
    private const string ServiceProviderOperationItemName = "ServiceProviderOperationItem";
    private const string TryAddPropertyName = "TryAdd";
    private const string InstanceLifetimeTypeName = "InstanceLifetime";
    private const string ResolveByTypeName = "ResolveBy";
    private const string EnumsNamespaceName = "SharpServiceCollection.Enums";
    private const string ServiceRegistrationNamespaceName = "SharpServiceCollection.Interfaces";
    private const string ServiceRegistrationInterfaceName = "IServiceRegistration";
    private const string ServiceProviderOperationInterfaceName = "IServiceProviderOperation";

    private const string ServiceRegistrationInterfaceQualifiedName =
        "global::SharpServiceCollection.Interfaces.IServiceRegistration";
    private const string ServiceProviderOperationInterfaceQualifiedName =
        "global::SharpServiceCollection.Interfaces.IServiceProviderOperation";

    private const string AddServiceRegistrationInterfaceTitle = "Implement IServiceRegistration interface";
    private const string AddServiceRegistrationInterfaceEquivalenceKey = "AddServiceRegistrationInterface";
    private const string AddServiceProviderOperationInterfaceTitle = "Implement IServiceProviderOperation interface";
    private const string AddServiceProviderOperationInterfaceEquivalenceKey = "AddServiceProviderOperationInterface";
    private const string SetTryAddTitle = "Set TryAdd to true";
    private const string SetTryAddEquivalenceKey = "SetTryAddTrue";
    private const string RemoveTryAddTitle = "Remove TryAdd";
    private const string RemoveTryAddEquivalenceKey = "RemoveTryAdd";
    private const string ResolveBySelfTitle = "Resolve by implementation type";
    private const string ResolveBySelfEquivalenceKey = "ResolveBySelf";
    private const string MakeSealedTitle = "Make the registration class sealed";
    private const string MakeSealedEquivalenceKey = "MakeServiceRegistrationSealed";
    private const string MakeOperationSealedTitle = "Make the operation class sealed";
    private const string MakeOperationSealedEquivalenceKey = "MakeServiceProviderOperationSealed";
    private const string RemoveAttributeTitle = "Remove ServiceRegistrationItem attribute";
    private const string RemoveAttributeEquivalenceKey = "RemoveServiceRegistrationItem";
    private const string RemoveOperationAttributeTitle = "Remove ServiceProviderOperationItem attribute";
    private const string RemoveOperationAttributeEquivalenceKey = "RemoveServiceProviderOperationItem";
    private const string UseTitlePrefix = "Use ";
    private const string UseEquivalenceKeyPrefix = "Use";

    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(
        DiagnosticIds.EnumerableRequiresTryAdd,
        DiagnosticIds.MatchingInterfaceMissing,
        DiagnosticIds.InvalidLifetime,
        DiagnosticIds.InvalidResolveBy,
        DiagnosticIds.ServiceRegistrationMustBeSealed,
        DiagnosticIds.ServiceRegistrationMustImplementInterface,
        DiagnosticIds.ServiceProviderOperationMustBeSealed,
        DiagnosticIds.ServiceProviderOperationMustImplementInterface);

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        foreach (var diagnostic in context.Diagnostics)
        {
            switch (diagnostic.Id)
            {
                case DiagnosticIds.EnumerableRequiresTryAdd:
                    context.RegisterCodeFix(
                        CodeAction.Create(
                            SetTryAddTitle,
                            cancellationToken => SetTryAddAsync(context.Document, diagnostic, cancellationToken),
                            SetTryAddEquivalenceKey),
                        diagnostic);
                    context.RegisterCodeFix(
                        CodeAction.Create(
                            RemoveTryAddTitle,
                            cancellationToken => RemoveTryAddAsync(context.Document, diagnostic, cancellationToken),
                            RemoveTryAddEquivalenceKey),
                        diagnostic);
                    break;

                case DiagnosticIds.MatchingInterfaceMissing:
                    context.RegisterCodeFix(
                        CodeAction.Create(
                            ResolveBySelfTitle,
                            cancellationToken => ReplaceAttributeArgumentAsync(
                                context.Document,
                                diagnostic,
                                1,
                                $"{ResolveByTypeName}.{nameof(ResolveBy.Self)}",
                                cancellationToken),
                            ResolveBySelfEquivalenceKey),
                        diagnostic);
                    break;

                case DiagnosticIds.InvalidLifetime:
                    RegisterEnumFixes(
                        context,
                        diagnostic,
                        0,
                        InstanceLifetimeTypeName,
                        nameof(InstanceLifetime.Singleton),
                        nameof(InstanceLifetime.Scoped),
                        nameof(InstanceLifetime.Transient));
                    break;

                case DiagnosticIds.InvalidResolveBy:
                    RegisterEnumFixes(
                        context,
                        diagnostic,
                        1,
                        ResolveByTypeName,
                        nameof(ResolveBy.Self),
                        nameof(ResolveBy.ImplementedInterface),
                        nameof(ResolveBy.MatchingInterface));
                    break;

                case DiagnosticIds.ServiceRegistrationMustBeSealed:
                    context.RegisterCodeFix(
                        CodeAction.Create(
                            MakeSealedTitle,
                            cancellationToken => MakeSealedAsync(context.Document, diagnostic, cancellationToken),
                            MakeSealedEquivalenceKey),
                        diagnostic);
                    break;

                case DiagnosticIds.ServiceRegistrationMustImplementInterface:
                    context.RegisterCodeFix(
                        CodeAction.Create(
                            AddServiceRegistrationInterfaceTitle,
                            cancellationToken => AddInterfaceAsync(
                                context.Document,
                                diagnostic,
                                ServiceRegistrationInterfaceName,
                                ServiceRegistrationInterfaceQualifiedName,
                                cancellationToken),
                            AddServiceRegistrationInterfaceEquivalenceKey),
                        diagnostic);
                    context.RegisterCodeFix(
                        CodeAction.Create(
                            RemoveAttributeTitle,
                            cancellationToken => RemoveAttributeAsync(
                                context.Document,
                                diagnostic,
                                ServiceRegistrationItemName,
                                cancellationToken),
                            RemoveAttributeEquivalenceKey),
                        diagnostic);
                    break;

                case DiagnosticIds.ServiceProviderOperationMustBeSealed:
                    context.RegisterCodeFix(
                        CodeAction.Create(
                            MakeOperationSealedTitle,
                            cancellationToken => MakeSealedAsync(context.Document, diagnostic, cancellationToken),
                            MakeOperationSealedEquivalenceKey),
                        diagnostic);
                    break;

                case DiagnosticIds.ServiceProviderOperationMustImplementInterface:
                    context.RegisterCodeFix(
                        CodeAction.Create(
                            AddServiceProviderOperationInterfaceTitle,
                            cancellationToken => AddInterfaceAsync(
                                context.Document,
                                diagnostic,
                                ServiceProviderOperationInterfaceName,
                                ServiceProviderOperationInterfaceQualifiedName,
                                cancellationToken),
                            AddServiceProviderOperationInterfaceEquivalenceKey),
                        diagnostic);
                    context.RegisterCodeFix(
                        CodeAction.Create(
                            RemoveOperationAttributeTitle,
                            cancellationToken => RemoveAttributeAsync(
                                context.Document,
                                diagnostic,
                                ServiceProviderOperationItemName,
                                cancellationToken),
                            RemoveOperationAttributeEquivalenceKey),
                        diagnostic);
                    break;
            }
        }

        return Task.CompletedTask;
    }

    private static void RegisterEnumFixes(
        CodeFixContext context,
        Diagnostic diagnostic,
        int argumentIndex,
        string enumTypeName,
        params string[] values)
    {
        foreach (var value in values)
        {
            context.RegisterCodeFix(
                CodeAction.Create(
                    $"{UseTitlePrefix}{value}",
                    cancellationToken => ReplaceAttributeArgumentAsync(
                        context.Document,
                        diagnostic,
                        argumentIndex,
                        $"{enumTypeName}.{value}",
                        cancellationToken),
                    $"{UseEquivalenceKeyPrefix}{value}"),
                diagnostic);
        }
    }

    private static async Task<Document> SetTryAddAsync(
        Document document,
        Diagnostic diagnostic,
        CancellationToken cancellationToken)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var attribute = FindInjectableAttribute(root, diagnostic);
        if (root is null || attribute is null)
        {
            return document;
        }

        var arguments = attribute.ArgumentList?.Arguments ?? default;
        var existing = arguments.FirstOrDefault(argument =>
            argument.NameEquals?.Name.Identifier.ValueText == TryAddPropertyName);
        var replacement = SyntaxFactory.AttributeArgument(
                SyntaxFactory.LiteralExpression(SyntaxKind.TrueLiteralExpression))
            .WithNameEquals(SyntaxFactory.NameEquals(SyntaxFactory.IdentifierName(TryAddPropertyName)));

        var updated = existing is not null
            ? attribute.ReplaceNode(existing, replacement.WithTriviaFrom(existing))
            : attribute.WithArgumentList(
                (attribute.ArgumentList ?? SyntaxFactory.AttributeArgumentList())
                .WithArguments(arguments.Add(replacement)));

        return document.WithSyntaxRoot(root.ReplaceNode(attribute, updated));
    }

    private static async Task<Document> RemoveTryAddAsync(
        Document document,
        Diagnostic diagnostic,
        CancellationToken cancellationToken)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var attribute = FindInjectableAttribute(root, diagnostic);
        if (root is null || attribute?.ArgumentList is null)
        {
            return document;
        }

        var arguments = attribute.ArgumentList.Arguments;
        var existing = arguments.FirstOrDefault(argument =>
            argument.NameEquals?.Name.Identifier.ValueText == TryAddPropertyName);
        if (existing is null)
        {
            return document;
        }

        var updated = attribute.WithArgumentList(
            attribute.ArgumentList.WithArguments(arguments.Remove(existing)));
        return document.WithSyntaxRoot(root.ReplaceNode(attribute, updated));
    }

    private static async Task<Document> ReplaceAttributeArgumentAsync(
        Document document,
        Diagnostic diagnostic,
        int argumentIndex,
        string replacementText,
        CancellationToken cancellationToken)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var attribute = FindInjectableAttribute(root, diagnostic);
        var arguments = attribute?.ArgumentList?.Arguments;
        if (root is null || attribute is null || arguments is null)
        {
            return document;
        }

        var expectedParamName = argumentIndex == 0 ? "lifetime" : "resolveBy";
        var oldArgument = arguments.Value.FirstOrDefault(arg =>
            arg.NameColon?.Name.Identifier.ValueText == expectedParamName);

        if (oldArgument is null)
        {
            if (arguments.Value.Count <= argumentIndex)
            {
                return document;
            }

            var positional = arguments.Value[argumentIndex];
            if (positional.NameEquals is not null || positional.NameColon is not null)
            {
                return document;
            }

            oldArgument = positional;
        }

        var replacement = SyntaxFactory.AttributeArgument(SyntaxFactory.ParseExpression(replacementText))
            .WithNameColon(oldArgument.NameColon)
            .WithTriviaFrom(oldArgument);
        var updatedRoot = root.ReplaceNode(attribute, attribute.ReplaceNode(oldArgument, replacement));
        updatedRoot = EnsureUsing(updatedRoot, EnumsNamespaceName);

        return document.WithSyntaxRoot(updatedRoot);
    }

    private static async Task<Document> MakeSealedAsync(
        Document document,
        Diagnostic diagnostic,
        CancellationToken cancellationToken)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var classDeclaration = FindClass(root, diagnostic);
        if (root is null || classDeclaration is null || classDeclaration.Modifiers.Any(modifier =>
                modifier.IsKind(SyntaxKind.AbstractKeyword) || modifier.IsKind(SyntaxKind.SealedKeyword)))
        {
            return document;
        }

        var sealedToken = SyntaxFactory.Token(SyntaxKind.SealedKeyword);
        var partialIndex = classDeclaration.Modifiers.IndexOf(SyntaxKind.PartialKeyword);
        var updatedModifiers = partialIndex >= 0
            ? classDeclaration.Modifiers.Insert(partialIndex, sealedToken)
            : classDeclaration.Modifiers.Add(sealedToken);

        return document.WithSyntaxRoot(root.ReplaceNode(
            classDeclaration,
            classDeclaration.WithModifiers(updatedModifiers)));
    }

    private static async Task<Document> AddInterfaceAsync(
        Document document,
        Diagnostic diagnostic,
        string interfaceName,
        string qualifiedInterfaceName,
        CancellationToken cancellationToken)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var classDeclaration = FindClass(root, diagnostic);
        if (root is null || classDeclaration is null)
        {
            return document;
        }

        var interfaceType = SyntaxFactory.IdentifierName(interfaceName);
        if (classDeclaration.BaseList?.Types.Any(type =>
            {
                var text = type.Type.ToString();
                return text == interfaceName
                    || text == qualifiedInterfaceName
                    || text == $"{ServiceRegistrationNamespaceName}.{interfaceName}";
            }) == true)
        {
            return document;
        }

        var interfaceBaseType = SyntaxFactory.SimpleBaseType(interfaceType);
        var updated = classDeclaration.BaseList is null
            ? classDeclaration.WithBaseList(SyntaxFactory.BaseList(
                SyntaxFactory.SingletonSeparatedList<BaseTypeSyntax>(interfaceBaseType)))
            : classDeclaration.WithBaseList(classDeclaration.BaseList.AddTypes(interfaceBaseType));

        if (!updated.SemicolonToken.IsKind(SyntaxKind.None))
        {
            updated = updated
                .WithSemicolonToken(default)
                .WithOpenBraceToken(SyntaxFactory.Token(SyntaxKind.OpenBraceToken))
                .WithCloseBraceToken(SyntaxFactory.Token(SyntaxKind.CloseBraceToken));
        }

        var methodStub = interfaceName == ServiceProviderOperationInterfaceName
            ? SyntaxFactory.ParseMemberDeclaration(
                "public global::System.Threading.Tasks.Task ExecuteAsync(global::System.IServiceProvider serviceProvider, global::System.Threading.CancellationToken cancellationToken = default) => throw new global::System.NotImplementedException();")
            : SyntaxFactory.ParseMemberDeclaration(
                "public global::System.Threading.Tasks.Task RegisterAsync(global::Microsoft.Extensions.DependencyInjection.IServiceCollection services) => throw new global::System.NotImplementedException();");

        var expectedMethodName = interfaceName == ServiceProviderOperationInterfaceName
            ? "ExecuteAsync"
            : "RegisterAsync";

        if (methodStub is not null &&
            !updated.Members.OfType<MethodDeclarationSyntax>().Any(m => m.Identifier.ValueText == expectedMethodName))
        {
            updated = updated.AddMembers(methodStub);
        }

        var updatedRoot = root.ReplaceNode(classDeclaration, updated);
        updatedRoot = EnsureUsing(updatedRoot, ServiceRegistrationNamespaceName);

        return document.WithSyntaxRoot(updatedRoot);
    }

    private static async Task<Document> RemoveAttributeAsync(
        Document document,
        Diagnostic diagnostic,
        string attributeShortName,
        CancellationToken cancellationToken)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var classDeclaration = FindClass(root, diagnostic);
        if (root is null || classDeclaration is null)
        {
            return document;
        }

        foreach (var attributeList in classDeclaration.AttributeLists)
        {
            var attribute = attributeList.Attributes.FirstOrDefault(attr => IsMatchingAttribute(attr, attributeShortName));
            if (attribute is null)
            {
                continue;
            }

            var remaining = attributeList.Attributes.Remove(attribute);
            if (remaining.Count == 0)
            {
                var updatedClass = classDeclaration.RemoveNode(
                    attributeList,
                    SyntaxRemoveOptions.KeepLeadingTrivia | SyntaxRemoveOptions.KeepDirectives);
                return updatedClass is null
                    ? document
                    : document.WithSyntaxRoot(root.ReplaceNode(classDeclaration, updatedClass));
            }

            return document.WithSyntaxRoot(root.ReplaceNode(
                classDeclaration,
                classDeclaration.ReplaceNode(attributeList, attributeList.WithAttributes(remaining))));
        }

        return document;
    }

    private static SyntaxNode EnsureUsing(SyntaxNode root, string namespaceName)
    {
        if (root is CompilationUnitSyntax compilationUnit &&
            compilationUnit.Usings.All(u =>
                u.Alias is not null ||
                !u.StaticKeyword.IsKind(SyntaxKind.None) ||
                u.Name?.ToString() != namespaceName))
        {
            return compilationUnit.AddUsings(
                SyntaxFactory.UsingDirective(SyntaxFactory.ParseName(namespaceName)));
        }

        return root;
    }

    private static AttributeSyntax? FindInjectableAttribute(SyntaxNode? root, Diagnostic diagnostic)
    {
        var node = root?.FindNode(diagnostic.Location.SourceSpan);
        if (node is null)
        {
            return null;
        }

        return node.AncestorsAndSelf()
                   .OfType<AttributeSyntax>()
                   .FirstOrDefault(IsInjectableDependencyAttribute)
               ?? node.AncestorsAndSelf()
                   .OfType<AttributeListSyntax>()
                   .SelectMany(attributeList => attributeList.Attributes)
                   .FirstOrDefault(IsInjectableDependencyAttribute);
    }

    private static ClassDeclarationSyntax? FindClass(SyntaxNode? root, Diagnostic diagnostic)
    {
        return root?.FindNode(diagnostic.Location.SourceSpan)
            .AncestorsAndSelf()
            .OfType<ClassDeclarationSyntax>()
            .FirstOrDefault();
    }

    private static bool IsInjectableDependencyAttribute(AttributeSyntax attribute) =>
        IsMatchingAttribute(attribute, InjectableDependencyName);

    private static bool IsMatchingAttribute(AttributeSyntax attribute, string attributeShortName)
    {
        var simpleName = GetAttributeSimpleName(attribute.Name);
        return string.Equals(simpleName, attributeShortName, StringComparison.Ordinal) ||
               string.Equals(simpleName, attributeShortName + "Attribute", StringComparison.Ordinal);
    }

    private static string? GetAttributeSimpleName(NameSyntax name) =>
        name switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText,
            GenericNameSyntax generic => generic.Identifier.ValueText,
            QualifiedNameSyntax qualified => GetAttributeSimpleName(qualified.Right),
            AliasQualifiedNameSyntax aliasQualified => GetAttributeSimpleName(aliasQualified.Name),
            _ => null
        };
}