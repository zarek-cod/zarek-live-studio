using System.Text.Json;
using System.Text.Json.Serialization;
using Zarek.Live.Core;

namespace Zarek.Live.Infrastructure;

public record Preferences(int Version = 1, string Username = "", Origin Mode = Origin.Simulated,
    ConnectionOptions? Connection = null, string Search = "", EventType? Category = null,
    bool AutoScroll = true, int HistoryLimit = 1000, double Width = 1260, double Height = 850, VoiceSettings? Voice = null)
{
    public Preferences Validated() => this with
    {
        Version = 2, Username = TikTokUsername.Normalize(Username) ?? "",
        Connection = (Connection ?? new()).Validated(),
        Voice = (Voice ?? new()).Validated(),
        Search = Search is { Length: <= 120 } ? Search : "",
        HistoryLimit = Math.Clamp(HistoryLimit, 100, 5000),
        Width = Math.Clamp(double.IsFinite(Width) ? Width : 1260, 850, 3200),
        Height = Math.Clamp(double.IsFinite(Height) ? Height : 850, 560, 2000)
    };
}

public sealed class SettingsStore(string directory)
{
    public static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Zarek", "LiveStudio");
    private string Pathname => Path.Combine(directory, "preferences.json");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    public async Task<(Preferences Value, bool Recovered)> LoadAsync()
    {
        if (!File.Exists(Pathname)) return (new Preferences().Validated(), false);
        try
        {
            await using var file = File.OpenRead(Pathname);
            if (file.Length > 1_048_576)
                throw new JsonException();
            var value = await JsonSerializer.DeserializeAsync<Preferences>(file, Json);
            if (value?.Version is not (1 or 2))
                throw new JsonException();
            return (value.Validated(), false);
        }
        catch (JsonException)
        {
            File.Move(Pathname, Path.Combine(directory, "preferences.invalid.json"), overwrite: true);
            return (new Preferences().Validated(), true);
        }
    }

    public async Task SaveAsync(Preferences preferences)
    {
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream, preferences.Validated(), Json);
                await stream.FlushAsync();
            }
            File.Move(temp, Pathname, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    public Task ResetAsync() => SaveAsync(new Preferences());
}

public sealed class DiagnosticLog(string directory, string filename = "connector.log")
{
    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions DiagnosticJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public void Write(string code) => Append(JsonSerializer.Serialize(new { at = DateTimeOffset.UtcNow, code }));

    internal void Write(ConnectorDiagnostic diagnostic) => Append(JsonSerializer.Serialize(diagnostic, DiagnosticJson));

    private void Append(string line)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, filename);
                if (new FileInfo(path) is { Exists: true, Length: >= 131072 })
                    File.Move(path, path + ".1", overwrite: true);
                File.AppendAllText(path, line + "\n");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }
}
