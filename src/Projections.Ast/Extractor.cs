using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Projections.Ast;

public static class Extractor
{
    public static Snapshot Extract(string root, IEnumerable<string> paths, IEnumerable<string>? defines = null)
    {
        var symbols = (defines ?? []).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var options = new CSharpParseOptions(LanguageVersion.CSharp14, preprocessorSymbols: symbols);
        var roots = paths.Where(p => p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Select(path => (Path: path.Replace('\\', '/'), Root: Parse(path, File.ReadAllText(SourcePaths.Resolve(root, path)), options)))
            .ToArray();
        var visibility = TypeVisibility(roots.Select(item => item.Root));
        var files = roots.Select(item => ExtractSource(item.Path, item.Root, visibility)).ToArray();
        return new(Snapshot.CurrentVersion, symbols, files);
    }

    public static SourceFile ExtractSource(string path, string source, CSharpParseOptions? options = null)
    {
        var root = Parse(path, source, options ?? new(LanguageVersion.CSharp14));
        return ExtractSource(path, root, TypeVisibility([root]));
    }

    private static SyntaxNode Parse(string path, string source, CSharpParseOptions options)
    {
        var tree = CSharpSyntaxTree.ParseText(source, options, path);
        var errors = tree.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        if (errors.Length > 0)
            throw new InvalidDataException(string.Join(Environment.NewLine, errors.Select(e => e.ToString())));
        return tree.GetRoot();
    }

    private static SourceFile ExtractSource(string path, SyntaxNode root, Dictionary<string, bool> visibility)
    {
        var parts = root.DescendantNodes().OfType<MemberDeclarationSyntax>()
            .Where(m => m is not BaseNamespaceDeclarationSyntax && m.Parent is
                CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or BaseTypeDeclarationSyntax)
            .Select(m => Describe(m, visibility)).ToArray();

        // Partial declarations can share an identity. Compare all parts, not just the first.
        var declarations = parts.GroupBy(d => d.Id, StringComparer.Ordinal).Select(group =>
        {
            var ordered = group.OrderBy(d => d.Signature, StringComparer.Ordinal)
                .ThenBy(d => d.Hash, StringComparer.Ordinal).ToArray();
            return ordered[0] with
            {
                Signature = string.Join("\n", ordered.Select(d => d.Signature)),
                Hash = Hash(string.Join("\n", ordered.Select(d => d.Hash))),
                ExternallyVisible = ordered.Any(d => d.ExternallyVisible),
                Line = ordered.Min(d => d.Line)
            };
        }).OrderBy(d => d.Id, StringComparer.Ordinal).ToArray();
        return new(path, Hash(FileTokens(root)), declarations);
    }

    private static Declaration Describe(MemberDeclarationSyntax member, Dictionary<string, bool> visibility)
    {
        var containers = member.Ancestors().Reverse().Select(n => n switch
        {
            BaseNamespaceDeclarationSyntax ns => NameText(ns.Name),
            BaseTypeDeclarationSyntax type => TypeName(type),
            _ => null
        }).Where(n => n is not null);
        var name = MemberName(member);
        var id = string.Join(".", containers.Append(name));
        var declaration = member;
        if (member is TypeDeclarationSyntax type)
            declaration = type.WithMembers([]);
        else if (member is EnumDeclarationSyntax enumeration)
            declaration = enumeration.WithMembers([]);

        var signatureDeclaration = declaration.ReplaceNodes(declaration.DescendantNodes().OfType<PrimaryConstructorBaseTypeSyntax>(),
            (original, _) => SyntaxFactory.SimpleBaseType(original.Type));
        var executable = signatureDeclaration.DescendantNodes().Where(n =>
            n is BlockSyntax or ArrowExpressionClauseSyntax or ConstructorInitializerSyntax ||
            n is EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax or PropertyDeclarationSyntax } &&
            member is not EnumMemberDeclarationSyntax &&
            !member.Modifiers.Any(SyntaxKind.ConstKeyword))
            .Where(n => !n.Ancestors().TakeWhile(a => a != signatureDeclaration)
                .Any(a => a is BlockSyntax or ArrowExpressionClauseSyntax or ConstructorInitializerSyntax or EqualsValueClauseSyntax)).ToArray();
        var header = signatureDeclaration.RemoveNodes(executable, SyntaxRemoveOptions.KeepNoTrivia)
            ?? throw new InvalidDataException($"Cannot extract declaration {id}.");
        if (header is BaseMethodDeclarationSyntax method)
            header = method.WithSemicolonToken(default);
        if (header is PropertyDeclarationSyntax property)
            header = property.WithSemicolonToken(default).WithAccessorList(
                property.AccessorList ?? (member is PropertyDeclarationSyntax { ExpressionBody: not null } ? Getter() : null));
        else if (header is IndexerDeclarationSyntax indexer)
            header = indexer.WithSemicolonToken(default).WithAccessorList(
                indexer.AccessorList ?? (member is IndexerDeclarationSyntax { ExpressionBody: not null } ? Getter() : null));
        header = header.ReplaceNodes(header.DescendantNodes().OfType<AccessorDeclarationSyntax>(),
            (original, _) => original.WithSemicolonToken(default));
        var interfaceMember = member.Parent is InterfaceDeclarationSyntax;
        var implementations = interfaceMember ? InterfaceImplementations(member) : "";
        return new(id, member.Kind().ToString(), name, Text(header) + implementations, Hash(Tokens(declaration)),
            Visible(member, visibility), interfaceMember, member.GetLocation().GetLineSpan().StartLinePosition.Line + 1);
    }

    private static string InterfaceImplementations(MemberDeclarationSyntax member)
    {
        var implementations = member.DescendantNodes().OfType<AccessorDeclarationSyntax>()
            .Where(a => a.Body is not null || a.ExpressionBody is not null)
            .Select(a => a.Keyword.Text).ToList();
        if (member is BaseMethodDeclarationSyntax { Body: not null } or BaseMethodDeclarationSyntax { ExpressionBody: not null })
            implementations.Add("method");
        if (member is PropertyDeclarationSyntax { ExpressionBody: not null } or IndexerDeclarationSyntax { ExpressionBody: not null })
            implementations.Add("get");
        return implementations.Count == 0 ? "" : "\nimplementation: " + string.Join(", ", implementations);
    }

    private static AccessorListSyntax Getter() => SyntaxFactory.AccessorList(
        SyntaxFactory.SingletonList(SyntaxFactory.AccessorDeclaration(SyntaxKind.GetAccessorDeclaration)));

    private static string TypeName(BaseTypeDeclarationSyntax type) =>
        type.Identifier.ValueText + (type is TypeDeclarationSyntax { TypeParameterList: { } parameters }
            ? $"`{parameters.Parameters.Count}" : "");

    private static string MemberName(MemberDeclarationSyntax member) => member switch
    {
        BaseTypeDeclarationSyntax type => TypeName(type),
        DelegateDeclarationSyntax d => d.Identifier.ValueText + Arity(d.TypeParameterList) + Parameters(d.ParameterList),
        MethodDeclarationSyntax m => $"{InterfaceName(m.ExplicitInterfaceSpecifier)}{m.Identifier.ValueText}" +
            Arity(m.TypeParameterList) + Parameters(m.ParameterList),
        ConstructorDeclarationSyntax c => ".ctor" + (c.Modifiers.Any(SyntaxKind.StaticKeyword) ? ":static" : "") + Parameters(c.ParameterList),
        DestructorDeclarationSyntax d => ".dtor" + Parameters(d.ParameterList),
        PropertyDeclarationSyntax p => $"{InterfaceName(p.ExplicitInterfaceSpecifier)}{p.Identifier.ValueText}",
        IndexerDeclarationSyntax i => $"{InterfaceName(i.ExplicitInterfaceSpecifier)}this" + Parameters(i.ParameterList),
        OperatorDeclarationSyntax o => "operator:" + o.OperatorToken.Text +
            (o.CheckedKeyword.IsKind(SyntaxKind.CheckedKeyword) ? ":checked" : "") + Parameters(o.ParameterList),
        ConversionOperatorDeclarationSyntax c => "conversion:" + c.ImplicitOrExplicitKeyword.Text +
            (c.CheckedKeyword.IsKind(SyntaxKind.CheckedKeyword) ? ":checked" : "") + Text(c.Type) + Parameters(c.ParameterList),
        BaseFieldDeclarationSyntax f => string.Join(",", f.Declaration.Variables.Select(v => v.Identifier.ValueText)),
        EventDeclarationSyntax e => $"{InterfaceName(e.ExplicitInterfaceSpecifier)}{e.Identifier.ValueText}",
        EnumMemberDeclarationSyntax e => e.Identifier.ValueText,
        _ => member.Kind().ToString()
    };

    private static string Arity(TypeParameterListSyntax? list) => list is null ? "" : $"`{list.Parameters.Count}";

    private static string NameText(NameSyntax name) => string.Concat(name.DescendantTokens().Select(t => t.Text));

    private static string InterfaceName(ExplicitInterfaceSpecifierSyntax? specifier) =>
        specifier is null ? "" : NameText(specifier.Name) + ".";

    private static string Parameters(BaseParameterListSyntax list) =>
        "(" + string.Join(",", list.Parameters.Select(p =>
            string.Join(" ", p.Modifiers.Select(t => t.Text)) + ":" + (p.Type is null ? "" : Text(p.Type)))) + ")";

    private static Dictionary<string, bool> TypeVisibility(IEnumerable<SyntaxNode> roots) =>
        roots.SelectMany(root => root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
            .GroupBy(TypeKey, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Any(OwnVisibility), StringComparer.Ordinal);

    private static string TypeKey(BaseTypeDeclarationSyntax type)
    {
        var namespaces = type.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(n => NameText(n.Name));
        var types = type.Ancestors().OfType<BaseTypeDeclarationSyntax>().Reverse().Append(type).Select(TypeName);
        return string.Join(".", namespaces) + "|" + string.Join("/", types);
    }

    private static bool Visible(MemberDeclarationSyntax member, Dictionary<string, bool> visibility)
    {
        if (member.Ancestors().OfType<BaseTypeDeclarationSyntax>().Any(t => !visibility[TypeKey(t)]))
            return false;
        return member is BaseTypeDeclarationSyntax type ? visibility[TypeKey(type)] : OwnVisibility(member);
    }

    private static bool OwnVisibility(MemberDeclarationSyntax member) =>
        member.Modifiers.Any(SyntaxKind.PublicKeyword) || member.Modifiers.Any(SyntaxKind.ProtectedKeyword) ||
        (member.Parent is InterfaceDeclarationSyntax or EnumDeclarationSyntax &&
            !member.Modifiers.Any(SyntaxKind.PrivateKeyword) && !member.Modifiers.Any(SyntaxKind.InternalKeyword)) ||
        member is MethodDeclarationSyntax { ExplicitInterfaceSpecifier: not null } or
            PropertyDeclarationSyntax { ExplicitInterfaceSpecifier: not null } or
            IndexerDeclarationSyntax { ExplicitInterfaceSpecifier: not null } or
            EventDeclarationSyntax { ExplicitInterfaceSpecifier: not null };

    // Length prefixes preserve token boundaries and literal spelling; trivia is intentionally absent.
    private static string Tokens(SyntaxNode node) => string.Concat(node.DescendantTokens().Select(t =>
        t.RawKind.ToString(CultureInfo.InvariantCulture) + ":" +
        t.Text.Length.ToString(CultureInfo.InvariantCulture) + ":" + t.Text + ";"));

    private static string Text(SyntaxNode node) => string.Join(" ", node.DescendantTokens().Select(t => t.Text));

    private static string FileTokens(SyntaxNode node)
    {
        var text = new StringBuilder();
        foreach (var token in node.DescendantTokens())
        {
            AppendTrivia(token.LeadingTrivia);
            text.Append('T').Append(token.RawKind).Append(':').Append(token.Text.Length).Append(':').Append(token.Text).Append(';');
            AppendTrivia(token.TrailingTrivia);
        }
        return text.ToString();

        void AppendTrivia(SyntaxTriviaList trivia)
        {
            foreach (var item in trivia.Where(t => t.IsDirective || t.IsKind(SyntaxKind.DisabledTextTrivia)))
            {
                var value = item.HasStructure ? Tokens(item.GetStructure()!) : item.ToFullString();
                text.Append('D').Append(item.RawKind).Append(':').Append(value.Length).Append(':').Append(value).Append(';');
            }
        }
    }

    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
