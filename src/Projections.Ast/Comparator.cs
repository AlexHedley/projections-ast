using System.Text;

namespace Projections.Ast;

public static class Comparator
{
    public static Review Compare(Snapshot before, Snapshot after)
    {
        Validate(before);
        Validate(after);
        if (!before.Defines.SequenceEqual(after.Defines, StringComparer.Ordinal))
            throw new InvalidDataException("Snapshots use different preprocessor symbols; extract both with the same --define options.");
        var findings = new List<Finding>();
        var oldFiles = before.Files.ToDictionary(f => f.Path, StringComparer.Ordinal);
        var newFiles = after.Files.ToDictionary(f => f.Path, StringComparer.Ordinal);
        var oldInterfaces = before.Files.SelectMany(f => f.Declarations)
            .Where(d => d.Kind == "InterfaceDeclaration")
            .Select(d => d.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var path in oldFiles.Keys.Union(newFiles.Keys).Order(StringComparer.Ordinal))
        {
            oldFiles.TryGetValue(path, out var oldFile);
            newFiles.TryGetValue(path, out var newFile);
            var oldMembers = (oldFile?.Declarations ?? []).ToDictionary(d => d.Id, StringComparer.Ordinal);
            var newMembers = (newFile?.Declarations ?? []).ToDictionary(d => d.Id, StringComparer.Ordinal);
            var count = findings.Count;
            foreach (var id in oldMembers.Keys.Union(newMembers.Keys).Order(StringComparer.Ordinal))
            {
                oldMembers.TryGetValue(id, out var oldMember);
                newMembers.TryGetValue(id, out var newMember);
                if (oldMember is null)
                {
                    var existingInterface = newMember!.InterfaceMember && newMember.ExternallyVisible &&
                        oldInterfaces.Any(interfaceId => id == interfaceId + "." + newMember.Name);
                    findings.Add(new(existingInterface ? "contract-risk" : "info",
                        "added", path, id, existingInterface
                            ? "Interface member added; existing implementers may break."
                            : "Declaration added; check overload resolution and new behavior."));
                }
                else if (newMember is null)
                    findings.Add(new(oldMember.ExternallyVisible ? "contract-risk" : "review", "removed", path, id,
                        "Declaration removed or moved; callers and behavior need review."));
                else if (oldMember.Signature != newMember.Signature)
                    findings.Add(new(oldMember.ExternallyVisible || newMember.ExternallyVisible ? "contract-risk" : "review",
                        "signature-changed", path, id, "Declaration contract changed (types, modifiers, attributes, defaults, or accessors)."));
                else if (oldMember.Hash != newMember.Hash)
                    findings.Add(new("review", "implementation-changed", path, id,
                        "Implementation AST changed; run relevant tests and review behavior."));
            }
            if (oldFile?.Hash != newFile?.Hash)
            {
                // Imports, directives, assembly attributes and top-level code also affect behavior.
                findings.Add(new(oldFile is null ? "info" : "review", "file-changed", path, path,
                    count == findings.Count
                        ? "File AST changed outside extracted declarations (or declarations were reordered)."
                        : "File AST changed; also check imports, directives, top-level code and declaration order."));
            }
        }
        return new(Snapshot.CurrentVersion, findings.ToArray());
    }

    public static string Markdown(Review review)
    {
        var text = new StringBuilder("# C# AST change review\n\n");
        text.AppendLine("Structural risk report, not a proof of behavioral equivalence. Build and tests remain required.\n");
        text.AppendLine($"Contract risks: {review.Findings.Count(f => f.Level == "contract-risk")}; " +
            $"review findings: {review.Findings.Count(f => f.Level == "review")}; " +
            $"informational: {review.Findings.Count(f => f.Level == "info")}.\n");
        if (review.Findings.Length == 0)
            text.AppendLine("No AST changes detected in the analyzed sources and preprocessor configuration.");
        else
        {
            text.AppendLine("| Level | Change | Source | Declaration | Reason |");
            text.AppendLine("| --- | --- | --- | --- | --- |");
            foreach (var f in review.Findings)
                text.AppendLine($"| {Escape(f.Level)} | {Escape(f.Kind)} | {Escape(f.Path)} | {Escape(f.Subject)} | {Escape(f.Message)} |");
        }
        return text.ToString();
    }

    private static string Escape(string value) => value.Replace("&", "&amp;").Replace("<", "&lt;")
        .Replace(">", "&gt;").Replace("|", "&#124;").Replace("`", "&#96;").Replace("\r", " ").Replace("\n", " ");

    private static void Validate(Snapshot snapshot)
    {
        if (snapshot.Version != Snapshot.CurrentVersion || snapshot.Files is null || snapshot.Defines is null)
            throw new InvalidDataException("Unsupported or incomplete AST snapshot.");
        if (snapshot.Defines.Any(d => string.IsNullOrWhiteSpace(d)) ||
            snapshot.Defines.Distinct(StringComparer.Ordinal).Count() != snapshot.Defines.Length)
            throw new InvalidDataException("Invalid snapshot preprocessor symbols.");
        var paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in snapshot.Files)
        {
            if (file is null || string.IsNullOrWhiteSpace(file.Path) || string.IsNullOrWhiteSpace(file.Hash) ||
                file.Declarations is null || !paths.Add(file.Path))
                throw new InvalidDataException("Invalid or duplicate snapshot source file.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var member in file.Declarations)
                if (member is null || string.IsNullOrWhiteSpace(member.Id) || member.Signature is null ||
                    string.IsNullOrWhiteSpace(member.Kind) || string.IsNullOrWhiteSpace(member.Name) ||
                    string.IsNullOrWhiteSpace(member.Hash) || !ids.Add(member.Id))
                    throw new InvalidDataException($"Invalid or duplicate declaration in {file.Path}.");
        }
    }
}
