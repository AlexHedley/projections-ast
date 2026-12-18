using System.Globalization;
using System.Text;
using System.Xml;

namespace Projections.Ast;

public static class SvgRenderer
{
    private const int Width = 1280;
    private const int Left = 32;
    private const int Right = 664;
    private const int PanelWidth = 584;
    private const int RowHeight = 94;

    public static string Render(Snapshot before, Snapshot after, Review review)
    {
        var oldFiles = before.Files.ToDictionary(f => f.Path, StringComparer.Ordinal);
        var newFiles = after.Files.ToDictionary(f => f.Path, StringComparer.Ordinal);
        var fileFindings = review.Findings.Where(f => f.Kind == "file-changed")
            .ToDictionary(f => f.Path, StringComparer.Ordinal);
        var declarationFindings = review.Findings.Where(f => f.Kind != "file-changed")
            .ToDictionary(f => (f.Path, f.Subject));
        var paths = oldFiles.Keys.Union(newFiles.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var rowCounts = paths.ToDictionary(path => path, path =>
            (oldFiles.GetValueOrDefault(path)?.Declarations ?? [])
                .Select(d => d.Id)
                .Union((newFiles.GetValueOrDefault(path)?.Declarations ?? []).Select(d => d.Id), StringComparer.Ordinal)
                .Count(), StringComparer.Ordinal);
        var height = 254 + paths.Sum(path => 58 + Math.Max(1, rowCounts[path]) * RowHeight) + 32;
        var text = new StringBuilder();
        using var writer = XmlWriter.Create(text, new XmlWriterSettings { OmitXmlDeclaration = true, Indent = true });
        writer.WriteStartElement("svg", "http://www.w3.org/2000/svg");
        writer.WriteAttributeString("viewBox", $"0 0 {Width} {height}");
        writer.WriteAttributeString("width", Width.ToString(CultureInfo.InvariantCulture));
        writer.WriteAttributeString("height", height.ToString(CultureInfo.InvariantCulture));
        writer.WriteAttributeString("role", "img");
        writer.WriteAttributeString("aria-labelledby", "title description");
        Element(writer, "title", "C# AST change projection", ("id", "title"));
        Element(writer, "desc", "Side-by-side C# declaration comparison. Colors and labels indicate contract risks, changes, additions, removals, and unchanged declarations.", ("id", "description"));
        Element(writer, "style", """
            text { font-family: system-ui, -apple-system, "Segoe UI", sans-serif; fill: #202b3d; }
            .eyebrow { font-size: 13px; font-weight: 700; letter-spacing: 1.5px; fill: #53647b; }
            .title { font-size: 30px; font-weight: 750; }
            .subtitle { font-size: 14px; fill: #53647b; }
            .heading { font-size: 17px; font-weight: 700; }
            .file { font-size: 16px; font-weight: 700; }
            .name { font-size: 14px; font-weight: 700; }
            .signature { font: 12px ui-monospace, SFMono-Regular, Consolas, monospace; fill: #405168; }
            .detail { font-size: 12px; fill: #53647b; }
            .badge { font-size: 11px; font-weight: 750; letter-spacing: .3px; }
            """);
        Rect(writer, 0, 0, Width, height, "#f5f7fb", "none", 0);
        Text(writer, 32, 38, "AST CHANGE PROJECTION", "eyebrow");
        Text(writer, 32, 76, "Review the structure, not just the diff", "title");
        Text(writer, 32, 102, "Syntax-based review signals; not proof of behavioral equivalence. Run builds and tests.", "subtitle");
        Summary(writer, 32, 123, "CONTRACT RISK", review.Findings.Count(f => f.Level == "contract-risk"), "#fde8e8", "#a32525");
        Summary(writer, 224, 123, "REVIEW", review.Findings.Count(f => f.Level == "review"), "#fff1d2", "#8a5500");
        Summary(writer, 416, 123, "INFORMATIONAL", review.Findings.Count(f => f.Level == "info"), "#e1f4eb", "#126743");
        Text(writer, Left, 213, "BEFORE", "heading");
        Text(writer, Right, 213, "AFTER", "heading");
        Text(writer, Left, 234, "Declarations matched by file and identity", "detail");
        Text(writer, Right, 234, "Color and label describe the change", "detail");

        var y = 254;
        if (paths.Length == 0)
            Text(writer, Left, y + 22, "No C# files in either snapshot.", "subtitle");
        foreach (var path in paths)
        {
            oldFiles.TryGetValue(path, out var oldFile);
            newFiles.TryGetValue(path, out var newFile);
            var oldMembers = (oldFile?.Declarations ?? []).ToDictionary(d => d.Id, StringComparer.Ordinal);
            var newMembers = (newFile?.Declarations ?? []).ToDictionary(d => d.Id, StringComparer.Ordinal);
            var ids = oldMembers.Keys.Union(newMembers.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            var fileFinding = fileFindings.GetValueOrDefault(path);
            FileHeading(writer, Left, y, oldFile, path, fileFinding);
            FileHeading(writer, Right, y, newFile, path, fileFinding);
            y += 58;
            if (ids.Length == 0)
            {
                EmptyRow(writer, Left, y, oldFile is null ? "File not present" : "No extracted declarations");
                EmptyRow(writer, Right, y, newFile is null ? "File not present" : "No extracted declarations");
                y += RowHeight;
            }
            foreach (var id in ids)
            {
                oldMembers.TryGetValue(id, out var oldMember);
                newMembers.TryGetValue(id, out var newMember);
                var finding = declarationFindings.GetValueOrDefault((path, id));
                var (label, background, accent) = Status(finding);
                DeclarationRow(writer, Left, y, oldMember, label, background, accent, oldMember is null ? "Added in after" : null);
                DeclarationRow(writer, Right, y, newMember, label, background, accent, newMember is null ? "Removed from after" : null);
                Text(writer, 633, y + 45, ">", "subtitle");
                y += RowHeight;
            }
        }
        writer.WriteEndElement();
        writer.Flush();
        return text.ToString() + Environment.NewLine;
    }

    private static (string Label, string Background, string Accent) Status(Finding? finding) => finding switch
    {
        { Level: "contract-risk", Kind: "added" } => ("ADDED / RISK", "#fde8e8", "#a32525"),
        { Level: "contract-risk", Kind: "removed" } => ("REMOVED / RISK", "#fde8e8", "#a32525"),
        { Level: "contract-risk" } => ("CONTRACT RISK", "#fde8e8", "#a32525"),
        { Kind: "removed" } => ("REMOVED", "#fff1d2", "#8a5500"),
        { Kind: "implementation-changed" } => ("IMPLEMENTATION", "#fff1d2", "#8a5500"),
        { Level: "review" } => ("CHANGED", "#fff1d2", "#8a5500"),
        { Kind: "added" } => ("ADDED", "#e1f4eb", "#126743"),
        _ => ("UNCHANGED", "#eef1f5", "#53647b")
    };

    private static void FileHeading(XmlWriter writer, int x, int y, SourceFile? file, string path, Finding? finding)
    {
        writer.WriteStartElement("g");
        if (finding is not null)
            Element(writer, "title", finding.Message);
        Rect(writer, x, y, PanelWidth, 45, "#e8eef8", "none", 8);
        Text(writer, x + 14, y + 28, Shorten(path, 42), "file", path);
        Text(writer, x + PanelWidth - 135, y + 28,
            file is null ? "NOT PRESENT" : finding is null ? "FILE UNCHANGED" : "FILE CHANGED", "detail");
        writer.WriteEndElement();
    }

    private static void DeclarationRow(XmlWriter writer, int x, int y, Declaration? declaration,
        string label, string background, string accent, string? missing)
    {
        if (declaration is null)
        {
            EmptyRow(writer, x, y, missing ?? "Not present");
            return;
        }
        Rect(writer, x, y, PanelWidth, 82, "#ffffff", "#dce3ed", 9);
        Rect(writer, x, y, 5, 82, accent, "none", 2);
        Rect(writer, x + 14, y + 11, 124, 19, background, "none", 5);
        Element(writer, "text", label, ("x", (x + 21).ToString(CultureInfo.InvariantCulture)),
            ("y", (y + 25).ToString(CultureInfo.InvariantCulture)), ("class", "badge"), ("style", "fill:" + accent));
        Text(writer, x + 149, y + 25, Shorten(declaration.Id, 53), "name", declaration.Id);
        Text(writer, x + 15, y + 51, Shorten(declaration.Signature.Replace('\n', ' '), 77), "signature", declaration.Signature);
        Text(writer, x + 15, y + 70, $"{declaration.Kind}  |  line {declaration.Line}", "detail");
    }

    private static void EmptyRow(XmlWriter writer, int x, int y, string message)
    {
        Rect(writer, x, y, PanelWidth, 82, "#f9fafc", "#dce3ed", 9, "5 4");
        Text(writer, x + 16, y + 46, message, "detail");
    }

    private static void Summary(XmlWriter writer, int x, int y, string label, int count, string background, string accent)
    {
        Rect(writer, x, y, 180, 39, background, "none", 8);
        Element(writer, "text", $"{count}  {label}", ("x", (x + 12).ToString(CultureInfo.InvariantCulture)),
            ("y", (y + 25).ToString(CultureInfo.InvariantCulture)), ("class", "badge"), ("style", "fill:" + accent));
    }

    private static void Rect(XmlWriter writer, int x, int y, int width, int height, string fill, string stroke, int radius, string? dash = null)
    {
        writer.WriteStartElement("rect");
        writer.WriteAttributeString("x", x.ToString(CultureInfo.InvariantCulture));
        writer.WriteAttributeString("y", y.ToString(CultureInfo.InvariantCulture));
        writer.WriteAttributeString("width", width.ToString(CultureInfo.InvariantCulture));
        writer.WriteAttributeString("height", height.ToString(CultureInfo.InvariantCulture));
        writer.WriteAttributeString("rx", radius.ToString(CultureInfo.InvariantCulture));
        writer.WriteAttributeString("fill", fill);
        writer.WriteAttributeString("stroke", stroke);
        if (dash is not null)
            writer.WriteAttributeString("stroke-dasharray", dash);
        writer.WriteEndElement();
    }

    private static void Text(XmlWriter writer, int x, int y, string value, string cssClass, string? full = null)
    {
        writer.WriteStartElement("text");
        writer.WriteAttributeString("x", x.ToString(CultureInfo.InvariantCulture));
        writer.WriteAttributeString("y", y.ToString(CultureInfo.InvariantCulture));
        writer.WriteAttributeString("class", cssClass);
        if (full is not null)
            Element(writer, "title", full);
        writer.WriteString(value);
        writer.WriteEndElement();
    }

    private static void Element(XmlWriter writer, string name, string value, params (string Name, string Value)[] attributes)
    {
        writer.WriteStartElement(name);
        foreach (var (attribute, content) in attributes)
            writer.WriteAttributeString(attribute, content);
        writer.WriteString(value);
        writer.WriteEndElement();
    }

    private static string Shorten(string text, int limit)
    {
        if (text.Length <= limit)
            return text;
        var length = limit - 3;
        if (char.IsHighSurrogate(text[length - 1]) && char.IsLowSurrogate(text[length]))
            length--;
        return text[..length] + "...";
    }
}
