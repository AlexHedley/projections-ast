using System.Text.Json;

namespace Projections.Ast;

public static class ProjectionAdapter
{
    public static object Extract(string requestText)
    {
        using var document = JsonDocument.Parse(requestText);
        var request = document.RootElement;
        if (request.GetProperty("protocolVersion").GetInt32() != 0)
            throw new InvalidDataException("Only Projections protocolVersion 0 is supported.");
        var repository = request.GetProperty("repository");
        var root = repository.GetProperty("root").GetString()
            ?? throw new InvalidDataException("repository.root is required.");
        var mode = repository.GetProperty("mode").GetString();
        if (mode is not ("in-place" or "materialized" or "workspace"))
            throw new InvalidDataException($"Unsupported repository mode: {mode}");
        var project = repository.TryGetProperty("project", out var projectElement)
            ? projectElement.GetString() ?? "" : "";
        var projectRoot = project.Length == 0 ? root : SourcePaths.Resolve(root, project);
        string[] paths;
        if (repository.TryGetProperty("files", out var files))
        {
            var listPath = files.GetProperty("file").GetString()
                ?? throw new InvalidDataException("repository.files.file is required.");
            var listed = Json.Read<string[]>(File.ReadAllText(listPath));
            if (listed.Any(p => string.IsNullOrWhiteSpace(p)))
                throw new InvalidDataException("The revision file list must contain nonempty paths.");
            var prefix = project.Length == 0 ? "" : project.TrimEnd('/') + "/";
            paths = listed.Where(p => p.StartsWith(prefix, StringComparison.Ordinal))
                .Select(p => p[prefix.Length..]).ToArray();
        }
        else
            paths = SourcePaths.List(projectRoot, materialized: mode == "materialized");

        if (repository.TryGetProperty("scope", out var scopeElement) && scopeElement.ValueKind != JsonValueKind.Null)
        {
            var scope = scopeElement.EnumerateArray().Select(s => s.GetString()
                ?? throw new InvalidDataException("repository.scope must contain strings.")).ToArray();
            var prefix = project.Length == 0 ? "" : project.TrimEnd('/') + "/";
            paths = paths.Where(path => scope.Any(entry => prefix + path == entry ||
                (prefix + path).StartsWith(entry + "/", StringComparison.Ordinal))).ToArray();
        }

        string[] defines = [];
        if (request.TryGetProperty("projection", out var projection) &&
            projection.GetProperty("definition").TryGetProperty("inputs", out var inputs) &&
            inputs.TryGetProperty("defines", out var symbols))
            defines = symbols.EnumerateArray().Select(s => s.GetString()
                ?? throw new InvalidDataException("inputs.defines must contain strings.")).ToArray();
        return ToGraph(Extractor.Extract(projectRoot, paths, defines));
    }

    public static object ToGraph(Snapshot snapshot)
    {
        var entities = new List<object>();
        var relationships = new List<object>();
        foreach (var file in snapshot.Files)
        {
            var fileId = "file:" + file.Path;
            entities.Add(new
            {
                id = fileId,
                kind = "source-file",
                label = file.Path,
                data = new { hash = file.Hash },
                confidence = "derived",
                evidence = new[] { new { kind = "file", source = file.Path } }
            });
            foreach (var declaration in file.Declarations)
            {
                var id = "declaration:" + file.Path + ":" + declaration.Id;
                entities.Add(new
                {
                    id,
                    kind = declaration.Kind,
                    label = declaration.Id,
                    data = new { declaration.Signature, declaration.Hash, declaration.ExternallyVisible },
                    confidence = "derived",
                    evidence = new[] { new { kind = "file", source = file.Path, location = new { line = declaration.Line } } }
                });
                relationships.Add(new { id = "contains:" + id, kind = "contains", from = fileId, to = id });
            }
        }
        return new
        {
            protocolVersion = 0,
            schema = "graph/v0",
            entities,
            relationships,
            presence = "present",
            metadata = new
            {
                defines = snapshot.Defines,
                limitations = new[]
                {
                    "Syntax-only C# 14 analysis; no compilation, symbol binding, project evaluation or source generators.",
                    "Structural differences are review risks, not proof of behavioral equivalence."
                }
            }
        };
    }
}
