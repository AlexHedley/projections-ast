using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Xunit;

namespace Projections.Ast.Tests;

public sealed class IntegrationTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "projections-ast-" + Guid.NewGuid().ToString("N"));

    public IntegrationTests() => Directory.CreateDirectory(directory);

    [Fact]
    public void CliPersistsSnapshotsAndReportAndReturnsReviewExitCode()
    {
        var source = Path.Combine(directory, "C.cs");
        var before = Path.Combine(directory, "before.json");
        var after = Path.Combine(directory, "after.json");
        var report = Path.Combine(directory, "review.md");
        File.WriteAllText(source, "public class C { public int F() => 1; }");
        Assert.Equal(0, Program.Main(["snapshot", directory, before]));
        File.WriteAllText(source, "public class C { public int F() => 2; }");
        Assert.Equal(0, Program.Main(["snapshot", directory, after]));
        Assert.Equal(1, Program.Main(["compare", before, after, "--output", report]));
        Assert.Contains("implementation-changed", File.ReadAllText(report));
        Assert.Equal(0, Program.Main(["compare", before, after, "--output", report, "--format", "json", "--fail-on", "none"]));
        Assert.NotEmpty(Json.Read<Review>(File.ReadAllText(report)).Findings);
        Assert.Equal(1, Program.Main(["compare", before, after, "--output", report, "--format", "svg"]));
        Assert.Contains("IMPLEMENTATION", File.ReadAllText(report));
        Assert.Equal(1, Program.Main(["compare", before, after, "--output", report, "--format", "html"]));
        var html = File.ReadAllText(report);
        Assert.Contains("data-mode=\"diff\"", html);
        Assert.Contains("data-mode=\"side\"", html);
        Assert.Contains("data-mode=\"animated\"", html);
        Assert.Contains("data-mode=\"swipe\"", html);
        Assert.Contains("id=\"theme-toggle\"", html);
        Assert.Contains("ast-projections-theme", html);
        Assert.Contains(":root[data-theme=\"dark\"]", html);
        Assert.Contains("implementation-changed", html);
        Assert.Equal(2, Program.Main(["compare", before, after, "--fail-on", "typo"]));
        File.WriteAllText(before, """{"version":1,"files":null,"defines":[]}""");
        Assert.Equal(2, Program.Main(["compare", before, after]));
    }

    [Theory]
    [InlineData("id")]
    [InlineData("kind")]
    [InlineData("name")]
    [InlineData("signature")]
    [InlineData("hash")]
    [InlineData("externallyVisible")]
    [InlineData("interfaceMember")]
    [InlineData("line")]
    public void CliRejectsSnapshotsMissingDeclarationFields(string field)
    {
        var source = Extractor.ExtractSource("C.cs", "public class C { public int F() => 1; }");
        var snapshot = new Snapshot(1, [], [source]);
        var json = JsonNode.Parse(Json.Write(snapshot))!;
        json["files"]![0]!["declarations"]![0]!.AsObject().Remove(field);
        var before = Path.Combine(directory, "before.json");
        var after = Path.Combine(directory, "after.json");
        File.WriteAllText(before, json.ToJsonString());
        File.WriteAllText(after, Json.Write(snapshot));
        Assert.Equal(2, Program.Main(["compare", before, after, "--format", "html", "--fail-on", "contract"]));
    }

    [Theory]
    [InlineData("version", false)]
    [InlineData("defines", false)]
    [InlineData("files", false)]
    [InlineData("path", true)]
    [InlineData("hash", true)]
    [InlineData("declarations", true)]
    public void SnapshotJsonRequiresAllConstructorParameters(string field, bool sourceFile)
    {
        var snapshot = new Snapshot(1, [], [Extractor.ExtractSource("C.cs", "public class C {}")]);
        var json = JsonNode.Parse(Json.Write(snapshot))!;
        var target = sourceFile ? json["files"]![0]! : json;
        target.AsObject().Remove(field);
        Assert.Throws<JsonException>(() => Json.Read<Snapshot>(json.ToJsonString()));
    }

    [Theory]
    [InlineData("kind")]
    [InlineData("name")]
    public void SnapshotRejectsNullOrEmptyDeclarationNames(string field)
    {
        var snapshot = new Snapshot(1, [], [Extractor.ExtractSource("C.cs", "public class C {}")]);
        var json = JsonNode.Parse(Json.Write(snapshot))!;
        var declaration = json["files"]![0]!["declarations"]![0]!;
        declaration[field] = null;
        Assert.Throws<JsonException>(() => Json.Read<Snapshot>(json.ToJsonString()));
        declaration[field] = "";
        var invalid = Json.Read<Snapshot>(json.ToJsonString());
        Assert.Throws<InvalidDataException>(() => Comparator.Compare(invalid, snapshot));
    }

    [Fact]
    public void NativeExtractorUsesExaminedRevisionAndDeclaredFileList()
    {
        var project = Path.Combine(directory, "app");
        Directory.CreateDirectory(project);
        File.WriteAllText(Path.Combine(project, "C.cs"), "#if FLAG\npublic class ExaminedRevision {}\n#else\nclass {\n#endif");
        File.WriteAllText(Path.Combine(project, "Ignored.cs"), "class {");
        var fileList = Path.Combine(directory, "files.json");
        File.WriteAllText(fileList, Json.Write(new[] { "app/C.cs", "elsewhere/C.cs" }));
        var request = Json.Write(new
        {
            protocolVersion = 0,
            projection = new { id = "csharp-ast", definition = new { inputs = new { defines = new[] { "FLAG" } } } },
            repository = new { root = directory, project = "app", mode = "materialized", files = new { file = fileList } }
        });
        using var graph = JsonDocument.Parse(Json.Write(ProjectionAdapter.Extract(request)));
        Assert.Equal("graph/v0", graph.RootElement.GetProperty("schema").GetString());
        Assert.Equal(0, graph.RootElement.GetProperty("protocolVersion").GetInt32());
        var entities = graph.RootElement.GetProperty("entities").EnumerateArray().ToArray();
        Assert.Equal(2, entities.Length);
        Assert.Contains(entities, e => e.GetProperty("label").GetString() == "ExaminedRevision");
        var ids = entities.Select(e => e.GetProperty("id").GetString()).ToHashSet();
        foreach (var edge in graph.RootElement.GetProperty("relationships").EnumerateArray())
        {
            Assert.Contains(edge.GetProperty("from").GetString(), ids);
            Assert.Contains(edge.GetProperty("to").GetString(), ids);
        }
    }

    [Fact]
    public void PartialTypeVisibilityIsSharedAcrossSnapshotFiles()
    {
        var a = Path.Combine(directory, "A.cs");
        var b = Path.Combine(directory, "B.cs");
        File.WriteAllText(a, "namespace N; public partial class C { public partial class D {} }");
        File.WriteAllText(b, "namespace N; partial class C { partial class D { public int F() => 1; } }");
        var before = Extractor.Extract(directory, ["A.cs", "B.cs"]);
        File.WriteAllText(b, "namespace N; partial class C { partial class D { public long F() => 1; } }");
        var after = Extractor.Extract(directory, ["A.cs", "B.cs"]);
        Assert.Contains(Comparator.Compare(before, after).Findings,
            f => f.Subject == "N.C.D.F()" && f.Level == "contract-risk");

        File.WriteAllText(a, "namespace Other; public partial class C { public partial class D {} }");
        before = Extractor.Extract(directory, ["A.cs", "B.cs"]);
        Assert.False(before.Files.Single(f => f.Path == "B.cs").Declarations
            .Single(d => d.Id == "N.C.D.F()").ExternallyVisible);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NativeExtractorFiltersRepositoryRelativeScopeBeforeReadingFiles(bool listed)
    {
        var project = Path.Combine(directory, "app");
        Directory.CreateDirectory(Path.Combine(project, "src"));
        Directory.CreateDirectory(Path.Combine(project, "src-other"));
        File.WriteAllText(Path.Combine(project, "src", "C.cs"), "public class C {}");
        File.WriteAllText(Path.Combine(project, "src", "D.cs"), "public class D {}");
        File.WriteAllText(Path.Combine(project, "src-other", "Broken.cs"), "class {");
        var fileList = Path.Combine(directory, "files.json");
        File.WriteAllText(fileList, Json.Write(new[] { "app/src/C.cs", "app/src/D.cs", "app/src-other/Broken.cs" }));

        string[] Extract(string[] scope)
        {
            var request = listed ? Json.Write(new {
                protocolVersion = 0,
                repository = new { root = directory, project = "app", mode = "materialized",
                    files = new { file = fileList }, scope }
            }) : Json.Write(new { protocolVersion = 0,
                    repository = new { root = directory, project = "app", mode = "materialized", scope } });
            using var graph = JsonDocument.Parse(Json.Write(ProjectionAdapter.Extract(request)));
            return graph.RootElement.GetProperty("entities").EnumerateArray()
                .Where(e => e.GetProperty("kind").GetString() == "source-file")
                .Select(e => e.GetProperty("label").GetString()!).ToArray();
        }

        Assert.Equal(new[] { "src/C.cs" }, Extract(["app/src/C.cs"]));
        Assert.Equal(new[] { "src/C.cs", "src/D.cs" }, Extract(["app/src"]));
        Assert.Empty(Extract([]));
    }

    [Fact]
    public void MaterializedDirectoryExcludesBuildOutputsAndRejectsEscapingPaths()
    {
        Directory.CreateDirectory(Path.Combine(directory, "obj"));
        File.WriteAllText(Path.Combine(directory, "obj", "Generated.cs"), "class {");
        File.WriteAllText(Path.Combine(directory, "C.cs"), "class C {}");
        Assert.Single(SourcePaths.List(directory, materialized: true));
        Assert.Throws<InvalidDataException>(() => SourcePaths.Resolve(directory, "../outside.cs"));
        Assert.Throws<InvalidDataException>(() => SourcePaths.Resolve(directory, "/outside.cs"));
    }

    [Fact]
    public void MarkdownEscapesUntrustedSourceText()
    {
        var report = Comparator.Markdown(new Review(1,
            [new Finding("review", "changed", "<script>|x.cs", "`value`\nnext", "a|b")]));
        Assert.DoesNotContain("<script>", report);
        Assert.Contains("&lt;script&gt;&#124;x.cs", report);
        Assert.Contains("&#96;value&#96; next", report);
    }

    [Fact]
    public void SvgComparisonIncludesBothSidesAndPreservesReviewExitCode()
    {
        var source = Path.Combine(directory, "C.cs");
        var before = Path.Combine(directory, "before.json");
        var after = Path.Combine(directory, "after.json");
        var report = Path.Combine(directory, "review.svg");
        File.WriteAllText(source, "public class C { public int P { get; set; } public void Removed() {} }");
        Assert.Equal(0, Program.Main(["snapshot", directory, before]));
        File.WriteAllText(source, "public class C { public long P { get; set; } public void Added() {} }");
        Assert.Equal(0, Program.Main(["snapshot", directory, after]));
        Assert.Equal(1, Program.Main(["compare", before, after, "--format", "svg", "--output", report]));
        var document = XDocument.Load(report);
        XNamespace svg = "http://www.w3.org/2000/svg";
        Assert.Equal(svg + "svg", document.Root!.Name);
        var labels = document.Descendants(svg + "text").Select(x => x.Value).ToArray();
        Assert.Contains("BEFORE", labels);
        Assert.Contains("AFTER", labels);
        Assert.Contains("CONTRACT RISK", labels);
        Assert.Contains("REMOVED / RISK", labels);
        Assert.Contains("ADDED", labels);
        Assert.Contains(labels, t => t.Contains("public int P", StringComparison.Ordinal));
        Assert.Contains(labels, t => t.Contains("public long P", StringComparison.Ordinal));
    }

    [Fact]
    public void SvgEscapesUntrustedValuesAndShowsEmptySnapshots()
    {
        var before = new Snapshot(1, [], []);
        var after = new Snapshot(1, [], [
            new SourceFile("<script>.cs", "hash", [
                new Declaration("<script>", "MethodDeclaration", "<script>", "</text><script>alert(1)</script>",
                    "hash", true, false, 1)
            ])
        ]);
        var output = SvgRenderer.Render(before, after, Comparator.Compare(before, after));
        var document = XDocument.Parse(output);
        Assert.DoesNotContain(document.Descendants(), e => e.Name.LocalName == "script");
        Assert.Contains("&lt;script&gt;", output);
        Assert.Contains("No C# files", SvgRenderer.Render(before, before, Comparator.Compare(before, before)));
    }

    [Fact]
    public void SvgTruncationPreservesUnicodeAndFileOnlyChanges()
    {
        var before = new Snapshot(1, [], [Extractor.ExtractSource("File.cs", "using A;")]);
        var after = new Snapshot(1, [], [Extractor.ExtractSource("File.cs", "using B;")]);
        var output = SvgRenderer.Render(before, after, Comparator.Compare(before, after));
        Assert.Contains("FILE CHANGED", output);
        Assert.Contains("No extracted declarations", output);
        var name = new string('a', 38) + "\U0001F600" + new string('b', 10);
        var unicode = new Snapshot(1, [], [new SourceFile(name, "hash", [])]);
        XDocument.Parse(SvgRenderer.Render(before, unicode, Comparator.Compare(before, unicode)));
    }

    [Fact]
    public void HtmlEmbedsSnapshotsWithoutAllowingScriptInjection()
    {
        var source = new SourceFile("</script><script>alert(1)</script>.cs", "hash", [
            new Declaration("C", "ClassDeclaration", "C", "</script><script>alert(1)</script>",
                "hash", true, false, 1)
        ]);
        var before = new Snapshot(1, [], []);
        var after = new Snapshot(1, [], [source]);
        var html = HtmlRenderer.Render(before, after, Comparator.Compare(before, after));
        Assert.DoesNotContain("</script><script>alert(1)</script>", html);
        const string opening = "<script id=\"comparison-data\" type=\"application/json\">";
        var start = html.IndexOf(opening, StringComparison.Ordinal) + opening.Length;
        var end = html.IndexOf("</script>", start, StringComparison.Ordinal);
        Assert.True(start >= opening.Length && end > start);
        using var document = JsonDocument.Parse(html[start..end]);
        Assert.Equal(source.Path, document.RootElement.GetProperty("after").GetProperty("files")[0].GetProperty("path").GetString());
        Assert.DoesNotContain("/* VIEWER_", html);
    }

    public void Dispose() => Directory.Delete(directory, recursive: true);
}
