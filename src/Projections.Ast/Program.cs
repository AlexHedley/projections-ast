using System.Text.Json;

namespace Projections.Ast;

public static class Program
{
    public static int Main(string[] args)
    {
        try
        {
            return Run(args);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or
            JsonException or ArgumentException or KeyNotFoundException or InvalidOperationException)
        {
            Console.Error.WriteLine($"projections-ast: {exception.Message}");
            return 2;
        }
    }

    private static int Run(string[] args)
    {
        if (args.Length == 0 || args is ["--help"] or ["-h"])
        {
            Console.WriteLine("""
                projections-ast (.NET 10 / C# 14)
                  snapshot ROOT OUTPUT [--define SYMBOL ...]
                  compare BEFORE AFTER [--format markdown|json|svg|html] [--output FILE] [--fail-on review|contract|none]
                  extract   Read a GitHub Next Projections protocol v0 request from stdin; emit graph/v0.

                Exit codes: 0 = policy passed; 1 = structural review required; 2 = invalid input or extraction failure.
                Default compare policy: review. AST checks cannot prove that behavior is unchanged.
                """);
            return 0;
        }
        if (args is ["extract"])
        {
            Console.WriteLine(Json.Write(ProjectionAdapter.Extract(Console.In.ReadToEnd())));
            return 0;
        }
        if (args.Length < 3)
            throw new ArgumentException("Expected a command and two paths. Run with --help.");
        if (args[0] == "snapshot")
        {
            var defines = new List<string>();
            for (var index = 3; index < args.Length; index += 2)
            {
                if (args[index] != "--define" || index + 1 >= args.Length)
                    throw new ArgumentException("snapshot accepts only --define SYMBOL options.");
                defines.Add(args[index + 1]);
            }
            var snapshot = Extractor.Extract(args[1], SourcePaths.List(args[1]), defines);
            File.WriteAllText(args[2], Json.Write(snapshot) + Environment.NewLine);
            return 0;
        }
        if (args[0] != "compare")
            throw new ArgumentException($"Unknown command: {args[0]}");
        var format = "markdown";
        var policy = "review";
        string? output = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 3; index < args.Length; index += 2)
        {
            if (index + 1 >= args.Length || !seen.Add(args[index]))
                throw new ArgumentException("Options must be unique and have a value.");
            switch (args[index])
            {
                case "--format": format = args[index + 1]; break;
                case "--fail-on": policy = args[index + 1]; break;
                case "--output": output = args[index + 1]; break;
                default: throw new ArgumentException($"Unknown option: {args[index]}");
            }
        }
        if (format is not ("markdown" or "json" or "svg" or "html") || policy is not ("review" or "contract" or "none"))
            throw new ArgumentException("Invalid format or failure policy. Run with --help.");
        var before = Json.Read<Snapshot>(File.ReadAllText(args[1]));
        var after = Json.Read<Snapshot>(File.ReadAllText(args[2]));
        var review = Comparator.Compare(before, after);
        var report = format switch
        {
            "json" => Json.Write(review) + Environment.NewLine,
            "svg" => SvgRenderer.Render(before, after, review),
            "html" => HtmlRenderer.Render(before, after, review),
            _ => Comparator.Markdown(review)
        };
        if (output is null)
            Console.Write(report);
        else
            File.WriteAllText(output, report);
        return review.ShouldFail(policy) ? 1 : 0;
    }
}
