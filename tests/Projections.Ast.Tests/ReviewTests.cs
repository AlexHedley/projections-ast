using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Projections.Ast.Tests;

public sealed class ReviewTests
{
    private static Snapshot Snapshot(string source) =>
        new(Ast.Snapshot.CurrentVersion, [], [Extractor.ExtractSource("Example.cs", source)]);

    private static Review Compare(string before, string after) =>
        Comparator.Compare(Snapshot(before), Snapshot(after));

    [Fact]
    public void FormattingCommentsAndLineEndingsDoNotChangeAst()
    {
        var review = Compare("public class C { public int F() => 1; }",
            "// comment\r\npublic class C\r\n{\r\n public int F( ) => /* detail */ 1;\r\n}");
        Assert.Empty(review.Findings);
    }

    [Fact]
    public void MethodBodyChangeRequiresReviewWithoutChangingTypeContract()
    {
        var review = Compare("public class C { public int F(int x) => x + 1; }",
            "public class C { public int F(int x) => x - 1; }");
        Assert.Contains(review.Findings, f => f.Kind == "implementation-changed" && f.Subject.StartsWith("C.F"));
        Assert.DoesNotContain(review.Findings, f => f.Level == "contract-risk");
        Assert.True(review.ShouldFail("review"));
        Assert.False(review.ShouldFail("contract"));
        Assert.False(review.ShouldFail("none"));
    }

    [Theory]
    [InlineData("public int F(int x) => x;", "public long F(int x) => x;")]
    [InlineData("public int F(int x) => x;", "private int F(int x) => x;")]
    [InlineData("public int F(int x = 1) => x;", "public int F(int x = 2) => x;")]
    [InlineData("public int F(int x) => x;", "public int F(int value) => value;")]
    [InlineData("public int P { get; set; }", "public int P { get; private set; }")]
    [InlineData("public const int X = 1;", "public const int X = 2;")]
    public void PublicContractChangesAreRisk(string before, string after)
    {
        Assert.True(Compare($"public class C {{ {before} }}", $"public class C {{ {after} }}")
            .ShouldFail("contract"));
    }

    [Fact]
    public void OverloadsHaveSeparateIdentitiesAndRemovedOverloadIsRisk()
    {
        var review = Compare("namespace N; public class C { public void F(int x) {} public void F(string x) {} }",
            "namespace N; public class C { public void F(string x) {} }");
        Assert.Single(review.Findings, f => f.Kind == "removed" && f.Level == "contract-risk");
    }

    [Fact]
    public void AddedInterfaceMemberIsRiskButPrivateImplementationIsNotPublic()
    {
        var review = Compare("public interface I { }", "public interface I { void F(); }");
        Assert.True(review.ShouldFail("contract"));
        Assert.False(Compare("internal class C { public void F() {} }",
            "internal class C { public int F() => 1; }").ShouldFail("contract"));
        Assert.False(Compare("public class C { private class D { public int X = 1; } }",
            "public class C { private class D { public long X = 1; } }").ShouldFail("contract"));
        Assert.False(Compare("", "public interface I { void F(); }").ShouldFail("contract"));
    }

    [Theory]
    [InlineData("void F() {}", "void F();")]
    [InlineData("int P { get => 1; set {} }", "int P { get; set {} }")]
    [InlineData("int this[int i] => 1;", "int this[int i] { get; }")]
    [InlineData("event System.Action E { add {} remove {} }", "event System.Action E { add; remove {} }")]
    public void InterfaceImplementationPresenceIsContract(string before, string after)
    {
        Assert.True(Compare($"public interface I {{ {before} }}", $"public interface I {{ {after} }}")
            .ShouldFail("contract"));
        Assert.True(Compare($"public interface I {{ {after} }}", $"public interface I {{ {before} }}")
            .ShouldFail("contract"));
    }

    [Theory]
    [InlineData("int F() => 1;", "int F() { return 2; }")]
    [InlineData("int P => 1;", "int P { get { return 2; } }")]
    [InlineData("int this[int i] { get => 1; }", "int this[int i] { get { return 2; } }")]
    public void InterfaceBodyEditsRemainImplementationChanges(string before, string after)
    {
        var review = Compare($"public interface I {{ {before} }}", $"public interface I {{ {after} }}");
        Assert.Contains(review.Findings, f => f.Kind == "implementation-changed");
        Assert.False(review.ShouldFail("contract"));
    }

    [Fact]
    public void AddedPartialInterfaceMemberUsesExactInterfaceIdentityAcrossFiles()
    {
        var before = new Snapshot(1, [], [Extractor.ExtractSource("A.cs", "public partial interface I {}")]);
        var after = before with { Files = [.. before.Files,
            Extractor.ExtractSource("B.cs", "public partial interface I { void F(); }")] };
        Assert.Contains(Comparator.Compare(before, after).Findings,
            f => f.Subject == "I.F()" && f.Level == "contract-risk");

        var unrelated = before with { Files = [.. before.Files,
            Extractor.ExtractSource("B.cs", "public interface J { void F(); }")] };
        Assert.False(Comparator.Compare(before, unrelated).ShouldFail("contract"));

        var nested = before with { Files = [.. before.Files,
            Extractor.ExtractSource("B.cs", "public partial interface I { interface J { void F(); } }")] };
        Assert.DoesNotContain(Comparator.Compare(before, nested).Findings,
            f => f.Subject == "I.J.F()" && f.Level == "contract-risk");
    }

    [Fact]
    public void AccessorBodyAndFieldInitializerChangesRequireReview()
    {
        var review = Compare("public class C { public int P { get { return 1; } } private int x = 1; }",
            "public class C { public int P { get { return 2; } } private int x = 2; }");
        Assert.Equal(2, review.Findings.Count(f => f.Kind == "implementation-changed"));
        Assert.False(review.ShouldFail("contract"));
    }

    [Fact]
    public void ImportsTopLevelStatementsDirectivesAndOrderingAreNotSilentlyIgnored()
    {
        Assert.True(Compare("using A; public class C {}", "using B; public class C {}").ShouldFail("review"));
        Assert.True(Compare("System.Console.WriteLine(1);", "System.Console.WriteLine(2);").ShouldFail("review"));
        Assert.True(Compare("#if FLAG\nclass C {}\n#endif", "#if OTHER\nclass C {}\n#endif").ShouldFail("review"));
        Assert.True(Compare("class C { int x = 1; int y = 2; }",
            "class C { int y = 2; int x = 1; }").ShouldFail("review"));
    }

    [Fact]
    public void DirectivePositionRelativeToCodeAffectsFileFingerprint()
    {
        var review = Compare("public class C {}\n#nullable disable\n", "#nullable disable\npublic class C {}\n");
        Assert.Contains(review.Findings, f => f.Kind == "file-changed" && f.Level == "review");
        Assert.Empty(Compare("#nullable disable\nclass C {}", "  #nullable disable\n// comment\nclass C { }").Findings);
    }

    [Fact]
    public void ExpressionToBlockBodyIsImplementationChange()
    {
        var review = Compare("public class C { public int F() => 1; }",
            "public class C { public int F() { return 1; } }");
        Assert.Contains(review.Findings, f => f.Kind == "implementation-changed");
        Assert.False(review.ShouldFail("contract"));
    }

    [Fact]
    public void ConstructorInitializerIsImplementationNotPublicContract()
    {
        var review = Compare("public class C : B { public C() : base(1) {} }",
            "public class C : B { public C() : base(2) {} }");
        Assert.Contains(review.Findings, f => f.Kind == "implementation-changed");
        Assert.False(review.ShouldFail("contract"));
    }

    [Fact]
    public void PrimaryConstructorBaseArgumentsAreImplementationNotPublicContract()
    {
        var review = Compare("public class C() : B(1) {}", "public class C() : B(2) {}");
        Assert.Contains(review.Findings, f => f.Kind == "implementation-changed" && f.Subject == "C");
        Assert.False(review.ShouldFail("contract"));
        Assert.True(Compare("public class C() : B(1) {}", "public class C() : D(1) {}").ShouldFail("contract"));
    }

    [Theory]
    [InlineData("public int P { get; set; }", "public int P { get; set; } = 1;")]
    [InlineData("public int P { get => 1; }", "public int P { get { return 1; } }")]
    [InlineData("public int P => 1;", "public int P { get { return 1; } }")]
    [InlineData("public int this[int i] => 1;", "public int this[int i] { get { return 1; } }")]
    [InlineData("public int this[int i] { get => 1; }", "public int this[int i] { get { return 1; } }")]
    public void PropertyAndAccessorBodiesAreImplementationNotPublicContract(string before, string after)
    {
        var review = Compare($"public class C {{ {before} }}", $"public class C {{ {after} }}");
        Assert.Contains(review.Findings, f => f.Kind == "implementation-changed");
        Assert.False(review.ShouldFail("contract"));
    }

    [Fact]
    public void QualifiedNamespaceAndExplicitInterfaceFormattingDoNotChangeIdentities()
    {
        Assert.Empty(Compare("namespace A.B { public class C : I { void I.F() {} } }",
            "namespace A . B { public class C : I { void I . F() {} } }").Findings);
    }

    [Fact]
    public void PartialDeclarationsAndCSharp14SyntaxAreSupported()
    {
        var file = Extractor.ExtractSource("C.cs", """
            public partial class C { public partial void F(); }
            public partial class C { public partial void F() {} }
            public class D { public string Name { get; set => field = value.Trim(); } }
            """);
        Assert.Single(file.Declarations, d => d.Id.StartsWith("C.", StringComparison.Ordinal));
        var same = new Snapshot(1, [], [file]);
        Assert.Empty(Comparator.Compare(same, same).Findings);
    }

    [Fact]
    public void PartialTypeVisibilityIsSharedWithinAFile()
    {
        var review = Compare("public partial class C {} partial class C { public int F() => 1; }",
            "public partial class C {} partial class C { public long F() => 1; }");
        Assert.Contains(review.Findings, f => f.Subject == "C.F()" && f.Level == "contract-risk");
        Assert.False(Compare("partial class C {} partial class C { public int F() => 1; }",
            "partial class C {} partial class C { public long F() => 1; }").ShouldFail("contract"));
    }

    [Fact]
    public void SyntaxErrorsAndIncompatibleSnapshotsFailExplicitly()
    {
        Assert.Throws<InvalidDataException>(() => Extractor.ExtractSource("Broken.cs", "class {"));
        Assert.Throws<InvalidDataException>(() => Comparator.Compare(Snapshot("class C {}") with { Version = 99 },
            Snapshot("class C {}")));
        Assert.Throws<InvalidDataException>(() => Comparator.Compare(Snapshot("class C {}"),
            Snapshot("class C {}") with { Defines = ["DEBUG"] }));
        Assert.Throws<InvalidDataException>(() => Comparator.Compare(Snapshot("class C {}"),
            new Snapshot(1, [], [Extractor.ExtractSource("C.cs", "class C {}"), Extractor.ExtractSource("C.cs", "class C {}")])));
    }

    [Fact]
    public void LiteralTokenBoundariesAndSelectedPreprocessorBranchesArePreserved()
    {
        Assert.True(Compare("class C { string X = \"a b\"; }", "class C { string X = \"ab\"; }").ShouldFail("review"));
        var file = Extractor.ExtractSource("C.cs", "#if FLAG\npublic class C {}\n#else\npublic class D {}\n#endif",
            new CSharpParseOptions(LanguageVersion.CSharp14, preprocessorSymbols: ["FLAG"]));
        Assert.Contains(file.Declarations, d => d.Id == "C");
        Assert.DoesNotContain(file.Declarations, d => d.Id == "D");
    }
}
