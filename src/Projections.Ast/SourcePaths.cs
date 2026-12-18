using System.Diagnostics;

namespace Projections.Ast;

public static class SourcePaths
{
    private static readonly HashSet<string> Excluded = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "bin", "obj", "node_modules", "artifacts", "TestResults"
    };

    public static string Resolve(string root, string relative)
    {
        var fullRoot = Path.GetFullPath(root);
        if (Path.IsPathRooted(relative))
            throw new InvalidDataException($"Source path must be relative: {relative}");
        var fullPath = Path.GetFullPath(Path.Combine(fullRoot, relative));
        if (!fullPath.StartsWith(Path.TrimEndingDirectorySeparator(fullRoot) + Path.DirectorySeparatorChar,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new InvalidDataException($"Source path escapes root: {relative}");
        var current = fullRoot;
        foreach (var segment in Path.GetRelativePath(fullRoot, fullPath).Split(Path.DirectorySeparatorChar))
        {
            current = Path.Combine(current, segment);
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException($"Symbolic links are not supported: {relative}");
        }
        return fullPath;
    }

    public static string[] List(string root, bool materialized = false)
    {
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException($"Source directory does not exist: {root}");
        if (!materialized && IsGitDirectory(root))
            return Git(root, "ls-files", "--cached", "--others", "--exclude-standard", "-z")
                .Split('\0', StringSplitOptions.RemoveEmptyEntries)
                .Where(p => p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)).ToArray();
        return Walk(root, root).Order(StringComparer.Ordinal).ToArray();
    }

    private static IEnumerable<string> Walk(string root, string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory))
            if (file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) &&
                (File.GetAttributes(file) & FileAttributes.ReparsePoint) == 0)
                yield return Path.GetRelativePath(root, file).Replace('\\', '/');
        foreach (var child in Directory.EnumerateDirectories(directory))
            if (!Excluded.Contains(Path.GetFileName(child)) &&
                (File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0)
                foreach (var file in Walk(root, child))
                    yield return file;
    }

    private static bool IsGitDirectory(string root)
    {
        var start = Start(root, "rev-parse", "--is-inside-work-tree");
        using var process = Process.Start(start) ?? throw new IOException("Cannot start git.");
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode == 0)
            return output.Trim() == "true";
        if (error.Contains("not a git repository", StringComparison.Ordinal))
            return false;
        throw new IOException($"git failed: {error.Trim()}");
    }

    private static string Git(string root, params string[] arguments)
    {
        using var process = Process.Start(Start(root, arguments)) ?? throw new IOException("Cannot start git.");
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new IOException($"git failed: {error.Trim()}");
        return output;
    }

    private static ProcessStartInfo Start(string root, params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in new[] { "-C", Path.GetFullPath(root) }.Concat(arguments))
            start.ArgumentList.Add(arg);
        return start;
    }
}
