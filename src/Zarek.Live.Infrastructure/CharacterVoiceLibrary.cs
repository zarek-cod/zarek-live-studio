using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Zarek.Live.Core;

namespace Zarek.Live.Infrastructure;

public sealed class CharacterVoiceLibrary
{
    private const int PresetLimit = 16 * 1024;
    private const int CatalogLimit = 2 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 8, PropertyNameCaseInsensitive = false };
    private static readonly Dictionary<string, VoicePreset> Originals = new(StringComparer.Ordinal)
    {
        ["original.centella"] = Original("Centella", "cinematic", "Voz de guerrero original con resonancia breve."),
        ["original.orbita"] = Original("Órbita", "robot", "Voz robótica original con modulación audible."),
        ["original.faro"] = Original("Faro", "radio", "Narrador original con sonido de radio.", "narrators"),
        ["original.umbral"] = Original("Umbral", "cinematic", "Voz original de narración dramática.", "original", "piper.sharvard_m")
    };
    private readonly SemaphoreSlim write = new(1);
    private readonly VerifiedVoiceAssets assets;
    private readonly QwenPackageImport qwen = new();
    private readonly IReadOnlyList<CharacterVoiceEntry> research;
    private readonly DiagnosticLog log;
    private (CharacterVoiceEntry Entry, VoicePreset Preset)? preview;
    private readonly object previewGate = new();

    public CharacterVoiceLibrary(string? storageRoot = null, string? catalogPath = null, string? baseModels = null,
        string? baseManifest = null)
    {
        StorageRoot = VoiceModelFiles.LocalPath(string.IsNullOrWhiteSpace(storageRoot)
            ? Path.Combine(SettingsStore.DefaultDirectory, "models") : storageRoot);
        assets = new(VoiceModelFiles.LocalPath(baseModels ?? Path.Combine(PythonVoiceEngine.DefaultHome, "models")),
            baseManifest ?? Locate("voices-v1.json"));
        research = ReadCatalog(catalogPath ?? Locate("anime-catalog-v1.json"));
        log = new DiagnosticLog(SettingsStore.DefaultDirectory, "character-voice.log");
    }

    public string StorageRoot { get; }
    public string[] AvailableBaseVoices => assets.Voices.Select(voice => voice.Id).ToArray();

    public IReadOnlyList<CharacterVoiceEntry> List()
    {
        var entries = new List<CharacterVoiceEntry>(research);
        foreach (var (id, preset) in Originals)
            if (assets.Find(preset.BaseVoiceId) is { } original)
                entries.Add(Describe(preset, id, original, installed: assets.IsPresent(original)));
        var folder = PresetFolder();
        if (!Directory.Exists(folder))
            return entries;
        foreach (var file in Directory.EnumerateFiles(folder, "custom.*.json").Take(512))
        {
            try
            {
                using var content = File.OpenRead(VoiceModelFiles.LocalPath(file));
                var preset = ReadPreset(ReadBytes(content, PresetLimit));
                var id = Identity(preset);
                if (Path.GetFileNameWithoutExtension(file) == id && assets.Find(preset.BaseVoiceId) is { } basis)
                    entries.Add(Describe(preset, id, basis, assets.IsPresent(basis), File.GetCreationTimeUtc(file)));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or VoiceFailure)
            { }
        }
        return entries;
    }

    public async Task<CharacterVoiceEntry> InspectAsync(string path, CancellationToken token)
    {
        if (QwenPackageImport.Matches(path))
            return await qwen.InspectAsync(path, token).ConfigureAwait(false);
        var (preset, basis) = await ReadSourceAsync(path, token).ConfigureAwait(false);
        return Describe(preset, Identity(preset), basis, installed: false) with { Status = "pendingTest" };
    }

    public async Task<CharacterVoiceEntry> PreviewAsync(string path, CancellationToken token)
    {
        if (QwenPackageImport.Matches(path))
            return await qwen.PreviewAsync(path, token).ConfigureAwait(false);
        var (preset, basis) = await ReadSourceAsync(path, token).ConfigureAwait(false);
        if (!assets.IsPresent(basis))
            throw new VoiceFailure("preview_requires_base");
        var entry = Describe(preset, "preview." + Guid.NewGuid().ToString("N"), basis, installed: true)
            with { ExportAllowed = false, Status = "pendingTest" };
        lock (previewGate)
            preview = (entry, preset);
        return entry;
    }

    public void ClearPreview()
    {
        lock (previewGate)
            preview = null;
    }

    internal CharacterVoiceEntry? PreviewEntry
    {
        get { lock (previewGate) return preview?.Entry; }
    }

    public Task<CharacterVoiceEntry> ImportAsync(string path, CancellationToken token) => ImportAsync(path, null, token);

    public async Task<CharacterVoiceEntry> ImportAsync(string path, CharacterVoiceMetadata? metadata, CancellationToken token)
    {
        if (QwenPackageImport.Matches(path))
        {
            await write.WaitAsync(token).ConfigureAwait(false);
            try
            {
                var installed = await qwen.ImportAsync(path, token).ConfigureAwait(false);
                log.Write("neural_package_imported");
                return installed;
            }
            finally { write.Release(); }
        }
        var (preset, basis) = await ReadSourceAsync(path, token).ConfigureAwait(false);
        if (metadata is not null)
        {
            var updated = preset with
            {
                Name = metadata.Name, Character = metadata.Character, Franchise = metadata.Franchise,
                Category = metadata.Category, Author = metadata.Author, License = metadata.License,
                Description = metadata.Description, ExportAllowed = preset.ExportAllowed && metadata.ExportAllowed
            };
            preset = ReadPreset(JsonSerializer.SerializeToUtf8Bytes(updated, Json));
        }
        var id = Identity(preset);
        await write.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (Path.GetExtension(path).Equals(".onnx", StringComparison.OrdinalIgnoreCase))
                await assets.InstallAsync(basis, path, null, token).ConfigureAwait(false);
            var folder = PresetFolder();
            Directory.CreateDirectory(folder);
            var file = VoiceModelFiles.LocalPath(Path.Combine(folder, id + ".json"));
            if (!File.Exists(file) && Directory.EnumerateFiles(folder, "custom.*.json").Take(512).Count() >= 512)
                throw new VoiceFailure("catalog_full");
            var temporary = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".part");
            try
            {
                await File.WriteAllBytesAsync(temporary, JsonSerializer.SerializeToUtf8Bytes(preset, Json), token)
                    .ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                File.Move(temporary, file, overwrite: true);
            }
            finally { File.Delete(temporary); }
            log.Write("preset_imported");
            return Describe(preset, id, basis, assets.IsPresent(basis), File.GetCreationTimeUtc(file));
        }
        finally { write.Release(); }
    }

    public async Task<CharacterVoiceEntry> InstallAsync(string id, IProgress<double>? progress, CancellationToken token)
    {
        var preset = FindPreset(id) ?? throw new VoiceFailure("model_not_verified");
        var basis = assets.Find(preset.BaseVoiceId);
        if (basis is null || basis.Engine != "piper")
            throw new VoiceFailure("model_not_verified");
        await write.WaitAsync(token).ConfigureAwait(false);
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromMinutes(4));
            try { await assets.InstallAsync(basis, null, progress, deadline.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new VoiceFailure("timeout"); }
            catch (HttpRequestException) { throw new VoiceFailure("model_download"); }
            log.Write("verified_assets_installed");
            return Describe(preset, id, basis, installed: true);
        }
        finally { write.Release(); }
    }

    public async Task RemoveAsync(string id, CancellationToken token)
    {
        if (!IsImportedId(id))
            throw new VoiceFailure("model_not_removable");
        await write.WaitAsync(token).ConfigureAwait(false);
        try
        {
            File.Delete(VoiceModelFiles.LocalPath(Path.Combine(PresetFolder(), id + ".json")));
            log.Write("preset_removed");
        }
        finally { write.Release(); }
    }

    internal bool IsManaged(string id) => id.StartsWith("original.", StringComparison.Ordinal) ||
        id.StartsWith("custom.", StringComparison.Ordinal) || id.StartsWith("preview.", StringComparison.Ordinal);

    internal (CharacterVoiceEntry Entry, BaseVoice Base, string Effect) Resolve(string id, string overrideId = "")
    {
        var preset = FindPreset(id) ?? throw new VoiceFailure("voice_unknown");
        var basis = assets.Find(string.IsNullOrEmpty(overrideId) ? preset.BaseVoiceId : overrideId)
            ?? throw new VoiceFailure("voice_unknown");
        return (Describe(preset, id, basis, assets.IsPresent(basis)), basis, preset.Effect);
    }

    private VoicePreset? FindPreset(string id)
    {
        if (Originals.TryGetValue(id, out var original))
            return original;
        lock (previewGate)
            if (preview is { } current && current.Entry.Id == id)
                return current.Preset;
        if (!IsImportedId(id))
            return null;
        try
        {
            using var file = File.OpenRead(VoiceModelFiles.LocalPath(Path.Combine(PresetFolder(), id + ".json")));
            var preset = ReadPreset(ReadBytes(file, PresetLimit));
            return Identity(preset) == id ? preset : null;
        }
        catch (IOException) { return null; }
    }

    private async Task<(VoicePreset Preset, BaseVoice Base)> ReadSourceAsync(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var file = VoiceModelFiles.LocalPath(path);
        switch (Path.GetExtension(file).ToLowerInvariant())
        {
            case ".onnx":
                var known = await assets.IdentifyPiperAsync(file, token).ConfigureAwait(false);
                var modelName = known.Model.Name[..^5];
                return (new(1, modelName, modelName, "", "custom", "Piper Voices", known.License,
                    "Copia local verificada de la voz de Piper.", known.Id, "clean", true), known);
            case ".json":
            case ".zip":
                var preset = await Task.Run(() => ReadPreset(ReadLocalPreset(file)), token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                var basis = assets.Find(preset.BaseVoiceId) ?? throw new VoiceFailure("model_not_verified");
                return (preset, basis);
            default:
                throw new VoiceFailure("model_format_blocked");
        }
    }

    private static byte[] ReadLocalPreset(string filename)
    {
        using var file = File.OpenRead(filename);
        if (!filename.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            return ReadBytes(file, PresetLimit);
        if (file.Length > 96 * 1024)
            throw new VoiceFailure("model_size");
        try
        {
            using var archive = new ZipArchive(file, ZipArchiveMode.Read);
            if (archive.Entries.Count != 1 || archive.Entries[0].FullName != "voice.json")
                throw new VoiceFailure("archive_invalid");
            var entry = archive.Entries[0];
            if (entry.Length <= 0 || entry.Length > PresetLimit ||
                (entry.ExternalAttributes >> 16 & 0xf000) == 0xa000)
                throw new VoiceFailure("archive_invalid");
            using var stream = entry.Open();
            return ReadBytes(stream, PresetLimit);
        }
        catch (InvalidDataException) { throw new VoiceFailure("archive_invalid"); }
    }

    private static byte[] ReadBytes(Stream source, int limit)
    {
        using var output = new MemoryStream();
        var buffer = new byte[4096];
        int read;
        while ((read = source.Read(buffer)) != 0)
        {
            if (output.Length + read > limit)
                throw new VoiceFailure("model_size");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    private static VoicePreset ReadPreset(byte[] bytes)
    {
        try
        {
            var utf8 = bytes.AsSpan();
            if (utf8.StartsWith(new byte[] { 0xef, 0xbb, 0xbf }))
                bytes = bytes[3..];
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4, AllowDuplicateProperties = false });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("exportAllowed", out _))
                throw new VoiceFailure("manifest_invalid");
            var preset = root.Deserialize<VoicePreset>(Json);
            if (preset is not { Version: 1 } || !GoodText(preset.Name, 100) || !GoodText(preset.Author, 100) ||
                !GoodText(preset.License, 120) || !GoodText(preset.BaseVoiceId, 80) ||
                !GoodText(preset.Character ?? "", 100, optional: true) ||
                !GoodText(preset.Franchise ?? "", 100, optional: true) ||
                !GoodText(preset.Description ?? "", 360, optional: true) ||
                preset.Category is not (null or "custom" or "anime" or "videogames" or "animation" or "movies" or
                    "narrators" or "original" or "other") ||
                preset.Effect is not (null or "clean" or "cinematic" or "radio" or "robot"))
                throw new VoiceFailure("manifest_invalid");
            return preset with
            {
                Name = preset.Name.Trim(), Author = preset.Author.Trim(), License = preset.License.Trim(),
                Category = preset.Category ?? "custom", Effect = preset.Effect ?? "clean",
                Character = preset.Character?.Trim() ?? "", Franchise = preset.Franchise?.Trim() ?? "",
                Description = preset.Description?.Trim() ?? ""
            };
        }
        catch (JsonException) { throw new VoiceFailure("manifest_invalid"); }
    }

    private static bool GoodText(string? value, int maximum, bool optional = false) =>
        value is not null && value.Length <= maximum && value.All(ch => !char.IsControl(ch)) &&
        (optional || !string.IsNullOrWhiteSpace(value));

    private static string Identity(VoicePreset preset) =>
        "custom." + Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(preset, Json)));
    private static bool IsImportedId(string id) => Regex.IsMatch(id, @"\Acustom\.[a-f0-9]{64}\z", RegexOptions.CultureInvariant);
    private string PresetFolder() => VoiceModelFiles.LocalPath(Path.Combine(StorageRoot, "presets"));

    private static VoicePreset Original(string name, string effect, string description, string category = "original",
        string baseVoice = "piper.ald") =>
        new(1, name, name, "Voces originales de Zarek", category, "Zarek Live Studio",
            "Preserva la licencia y atribución de la voz base", description, baseVoice, effect, true);

    private static CharacterVoiceEntry Describe(VoicePreset preset, string id, BaseVoice basis, bool installed,
        DateTimeOffset? date = null) => new(id, preset.Name, preset.Franchise, preset.Category, installed ? "installed" : "available",
        basis.Locale, id.StartsWith("original.", StringComparison.Ordinal) ? "original" : "custom", basis.Gender,
        preset.Description, basis.Model.Bytes + basis.Auxiliary.Bytes, "Sin evaluación auditiva", false, installed, installed,
        !installed && basis.Engine == "piper", preset.ExportAllowed, preset.BaseVoiceId, [], date,
        preset.License == basis.License ? basis.License : $"{preset.License} · Base: {basis.License}",
        preset.Author, "1", preset.Character, basis.Source);

    private static IReadOnlyList<CharacterVoiceEntry> ReadCatalog(string path)
    {
        if (!File.Exists(path))
            return [];
        using var file = File.OpenRead(VoiceModelFiles.LocalPath(path));
        if (file.Length > CatalogLimit)
            throw new VoiceFailure("manifest_invalid");
        using var doc = JsonDocument.Parse(file, new JsonDocumentOptions { MaxDepth = 12, AllowDuplicateProperties = false });
        var root = doc.RootElement;
        if (root.GetProperty("version").GetInt32() != 1 || root.GetProperty("entries").GetArrayLength() > 1500)
            throw new VoiceFailure("manifest_invalid");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var entries = new List<CharacterVoiceEntry>();
        foreach (var item in root.GetProperty("entries").EnumerateArray())
        {
            var id = Field(item, "id");
            var name = Field(item, "name");
            var franchise = Field(item, "franchise");
            if (!Regex.IsMatch(id, @"\A[a-z0-9][a-z0-9-]{0,79}\z", RegexOptions.CultureInvariant) ||
                !GoodText(name, 100) || !GoodText(franchise, 100) || !ids.Add(id))
                throw new VoiceFailure("manifest_invalid");
            var aliases = item.TryGetProperty("aliases", out var names) && names.ValueKind == JsonValueKind.Array
                ? names.EnumerateArray().Where(value => value.ValueKind == JsonValueKind.String)
                    .Select(value => value.GetString()!).Where(value => GoodText(value, 100)).Take(12).ToArray()
                : Array.Empty<string>();
            var note = Field(item, "notes");
            var status = Field(item, "status") switch
            {
                "permissionsUnverified" => "permissionsUnverified",
                "sourceUnavailable" => "sourceUnavailable",
                "incompatible" => "incompatible",
                "discardedSecurity" => "discardedSecurity",
                "discardedLicense" => "discardedLicense",
                "pendingTest" => "pendingTest",
                _ => "noFound"
            };
            var candidate = item.TryGetProperty("models", out var models) && models.ValueKind == JsonValueKind.Array &&
                models.GetArrayLength() > 0 ? models[0] : default;
            var caption = string.IsNullOrEmpty(note) ? Field(candidate, "notes") : note;
            var locale = Field(candidate, "trainingLanguage");
            var sizeReported = Field(candidate, "sizeReported");
            if (sizeReported.Length > 0)
                caption = string.Join(" · ", new[] { caption, $"Tamaño publicado: {sizeReported}" }.Where(part => part.Length > 0));
            entries.Add(new(id, name, franchise, "anime", status, locale,
                Field(candidate, "engine"), "", caption.Length <= 720 ? caption : caption[..720], 0,
                "Sin evaluación auditiva", false, false, false, false, false, "", aliases, null,
                Field(candidate, "license"), Field(candidate, "author"), Field(candidate, "engineVersion"), name,
                Field(candidate, "sourceUrl")));
        }
        return entries;
    }

    private static string Field(JsonElement element, string key) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    private static string Locate(string filename)
    {
        for (var path = new DirectoryInfo(AppContext.BaseDirectory); path is not null; path = path.Parent)
        {
            var candidate = Path.Combine(path.FullName, "models", "manifests", filename);
            if (File.Exists(candidate))
                return candidate;
        }
        return Path.Combine(AppContext.BaseDirectory, "models", "manifests", filename);
    }

    private sealed record VoicePreset(int Version, string Name, string Character, string Franchise, string Category,
        string Author, string License, string Description, string BaseVoiceId, string Effect, bool ExportAllowed);
}
