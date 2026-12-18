using System.Reflection;

namespace Projections.Ast;

public static class HtmlRenderer
{
    public static string Render(Snapshot before, Snapshot after, Review review)
    {
        var template = Resource("index.html");
        return template.Replace("/* VIEWER_CSS */", Resource("viewer.css"), StringComparison.Ordinal)
            .Replace("/* VIEWER_JS */", Resource("viewer.js"), StringComparison.Ordinal)
            .Replace("/* VIEWER_DATA */", Json.Write(new { before, after, review }), StringComparison.Ordinal);
    }

    private static string Resource(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Projections.Ast.Viewer." + name)
            ?? throw new InvalidOperationException($"Missing viewer resource: {name}");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
