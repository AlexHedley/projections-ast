using System.Text.Json;

namespace Projections.Ast;

public sealed record Declaration(
    string Id, string Kind, string Name, string Signature, string Hash,
    bool ExternallyVisible, bool InterfaceMember, int Line);

public sealed record SourceFile(string Path, string Hash, Declaration[] Declarations);

public sealed record Snapshot(int Version, string[] Defines, SourceFile[] Files)
{
    public const int CurrentVersion = 1;
}

public sealed record Finding(string Level, string Kind, string Path, string Subject, string Message);

public sealed record Review(int Version, Finding[] Findings)
{
    public bool ShouldFail(string policy) => Findings.Any(f =>
        policy == "review" && f.Level is "review" or "contract-risk" ||
        policy == "contract" && f.Level == "contract-risk");
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
    };

    public static T Read<T>(string text) =>
        JsonSerializer.Deserialize<T>(text, Options) ?? throw new InvalidDataException("JSON document is null.");

    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Options);
}
