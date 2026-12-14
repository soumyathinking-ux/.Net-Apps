using System.Text.Encodings.Web;
using System.Text.Json;
using DataProfiler.Core.Profiling;

namespace DataProfiler.Core.Export;

/// <summary>Writes the profile as JSON, for other tools or a later comparison.</summary>
public static class JsonReportExporter
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public static string ToJson(DatasetProfile profile) => JsonSerializer.Serialize(profile, Options);

    public static void Write(DatasetProfile profile, string path) => File.WriteAllText(path, ToJson(profile));
}
