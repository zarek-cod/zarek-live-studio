using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NAudio.Wave;
using Zarek.Live.Core;
using Zarek.Live.Infrastructure;

namespace Zarek.Live.Tests;

[TestClass]
public sealed class CharacterVoiceTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private const string Preset = """
        {"version":1,"name":"Voz de prueba","character":"Voz de prueba","franchise":"Ficción original",
        "category":"custom","author":"Pruebas","license":"CC0","description":"Prueba",
        "baseVoiceId":"piper.ald","effect":"robot","exportAllowed":false}
        """;

    [TestMethod]
    public async Task ImportPreviewRemovalAndDeduplicationUseStableIdentity()
    {
        using var setup = new Fixture();
        var library = setup.Library;
        var filename = setup.Write("custom.json", Preset);
        var inspected = await library.InspectAsync(filename, CancellationToken.None);
        Assert.IsFalse(inspected.Installed);
        Assert.IsFalse(inspected.ExportAllowed);
        var preview = await library.PreviewAsync(filename, CancellationToken.None);
        await using var engine = new CharacterVoiceEngine(new StubEngine(), library);
        Assert.IsTrue((await engine.ListAsync(CancellationToken.None)).Any(voice => voice.Id == preview.Id));
        var audio = await engine.GenerateAsync(new("Hola", preview.Id, new()), CancellationToken.None);
        Assert.AreEqual(preview.Id, audio.VoiceId);
        Assert.IsFalse(audio.Wav.SequenceEqual(StubEngine.MakeWav()));
        library.ClearPreview();
        Assert.IsFalse((await engine.ListAsync(CancellationToken.None)).Any(voice => voice.Id == preview.Id));
        var imported = await library.ImportAsync(filename, CancellationToken.None);
        var repeated = await library.ImportAsync(filename, CancellationToken.None);
        Assert.AreEqual(imported.Id, repeated.Id);
        Assert.AreEqual(inspected.Id, imported.Id);
        Assert.IsTrue(imported.Playable);
        Assert.AreEqual(1, setup.Library.List().Count(voice => voice.Id == imported.Id));
        var edited = await library.ImportAsync(filename, new("Otro nombre", "", "", "custom", "Pruebas", "CC0",
            "", true), CancellationToken.None);
        Assert.AreNotEqual(imported.Id, edited.Id);
        Assert.IsFalse(edited.ExportAllowed);
        Assert.AreEqual("Otro nombre", edited.Name);
        await library.RemoveAsync(imported.Id, CancellationToken.None);
        Assert.IsFalse(setup.Library.List().Any(voice => voice.Id == imported.Id));
        await Assert.ThrowsExactlyAsync<VoiceFailure>(() => engine.GenerateAsync(
            new("Hola", imported.Id, new()), CancellationToken.None));
    }

    [TestMethod]
    [DataRow("duplicate", "manifest_invalid")]
    [DataRow("extension", "model_format_blocked")]
    [DataRow("unknownProperty", "manifest_invalid")]
    [DataRow("unknownBase", "model_not_verified")]
    [DataRow("oversize", "model_size")]
    public async Task RejectsUnexpectedPortableInput(string scenario, string expected)
    {
        using var setup = new Fixture();
        var (name, content) = scenario switch
        {
            "duplicate" => ("voice.json", Preset.Replace("\"version\":1", "\"version\":2,\"version\":1")),
            "extension" => ("voice.pth", "Inerte"),
            "unknownProperty" => ("voice.json", Preset.Replace("\"version\":1", "\"version\":1,\"model\":\"../x\"")),
            "unknownBase" => ("voice.json", Preset.Replace("piper.ald", "../../modelo")),
            "oversize" => ("voice.json", new string(' ', 17_000)),
            _ => throw new InvalidOperationException()
        };
        var failure = await Assert.ThrowsExactlyAsync<VoiceFailure>(
            () => setup.Library.ImportAsync(setup.Write(name, content), CancellationToken.None));
        Assert.AreEqual(expected, failure.Code);
    }

    [TestMethod]
    [DataRow("../voice.json", "traversal")]
    [DataRow("voice.json", "inflate")]
    public async Task RejectsArchiveTraversalAndInflatedPresets(string item, string scenario)
    {
        using var setup = new Fixture();
        var path = Path.Combine(setup.Root, "voice.zip");
        using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(archive.CreateEntry(item).Open()))
            writer.Write(scenario == "inflate" ? new string(' ', 17_000) : Preset);
        var error = await Assert.ThrowsExactlyAsync<VoiceFailure>(
            () => setup.Library.InspectAsync(path, CancellationToken.None));
        Assert.AreEqual("archive_invalid", error.Code);
        Assert.IsFalse(File.Exists(Path.Combine(setup.Root, "voice.json")));
    }

    [TestMethod]
    public async Task AcceptsOnlyAnExactPiperModelAndConfigurationPair()
    {
        using var setup = new Fixture();
        var model = setup.Write("new-copy.onnx", "verified-model");
        var config = setup.Write("new-copy.onnx.json", "verified-config");
        File.Delete(Path.Combine(setup.Root, "ald.onnx"));
        File.Delete(Path.Combine(setup.Root, "ald.onnx.json"));
        var library = setup.Library;
        var imported = await library.ImportAsync(model, CancellationToken.None);
        Assert.IsTrue(imported.Playable);
        Assert.AreEqual("verified-model", File.ReadAllText(Path.Combine(setup.Root, "ald.onnx")));
        Assert.AreEqual("verified-config", File.ReadAllText(Path.Combine(setup.Root, "ald.onnx.json")));
        Assert.IsFalse(Directory.EnumerateFiles(setup.Root, "*.part").Any());
        File.WriteAllText(config, "modified-config");
        var error = await Assert.ThrowsExactlyAsync<VoiceFailure>(
            () => library.ImportAsync(model, CancellationToken.None));
        Assert.AreEqual("model_not_verified", error.Code);
        Assert.IsTrue(library.List().Any(entry => entry.Id == imported.Id));
    }

    [TestMethod]
    public void ResearchRowsStayInertAtCatalogScale()
    {
        using var setup = new Fixture();
        File.WriteAllText(setup.Catalog, JsonSerializer.Serialize(new
        {
            version = 1, entries = Enumerable.Range(0, 420).Select(number => new
            {
                id = $"personaje-{number}", name = $"Voz {number}", franchise = $"Grupo {number % 22}",
                category = "anime", status = "available", installable = true, downloadable = true, playable = true
            })
        }));
        var rows = setup.Library.List().Where(entry => entry.Category == "anime").ToArray();
        Assert.HasCount(420, rows);
        Assert.AreEqual(22, rows.Select(row => row.Franchise).Distinct().Count());
        Assert.IsTrue(rows.All(row => !row.Downloadable && !row.Installed && !row.Playable && !row.ExportAllowed));
    }

    [TestMethod]
    public async Task StoresPersonalSettingsAndValidatesPreferenceBounds()
    {
        using var setup = new Fixture();
        var file = new SettingsStore(setup.Root);
        await file.SaveAsync(new Preferences(Voice: new(Engine: "original", Voice: "original.orbita",
            Favorites: ["original.orbita", "original.orbita"], CharacterStorage: setup.Root,
            CharacterProfiles: new() { ["original.orbita"] = new(new(120, .5, 7), VoiceMode.Gaming, "piper.ald") })));
        var (preferences, recovered) = await file.LoadAsync();
        Assert.IsFalse(recovered);
        Assert.AreEqual("original", preferences.Voice!.Engine);
        Assert.HasCount(1, preferences.Voice.Favorites!);
        Assert.AreEqual(setup.Root, preferences.Voice.CharacterStorage);
        var profile = preferences.Voice.CharacterProfiles!["original.orbita"];
        Assert.AreEqual(100, profile.Audio.Volume);
        Assert.AreEqual(.75, profile.Audio.Speed);
        Assert.AreEqual("piper.ald", profile.BaseVoiceId);
    }

    [TestMethod]
    [TestCategory("VoiceIntegration")]
    public async Task RealOfflineOriginalsGeneratePcmAndSwitchProfiles()
    {
        if (Environment.GetEnvironmentVariable("ZAREK_VOICE_TEST") != "1")
            Assert.Inconclusive("Se requiere el entorno de voz preparado.");
        using var setup = new Fixture();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(100));
        var library = new CharacterVoiceLibrary(storageRoot: setup.Root);
        await using var engine = new CharacterVoiceEngine(new PythonVoiceEngine(), library);
        var profiles = await engine.ListAsync(timeout.Token);
        Assert.IsTrue(profiles.Count(voice => voice.Installed && voice.Engine == "original") >= 4);
        var evidence = Environment.GetEnvironmentVariable("ZAREK_CHARACTER_REPORT_DIR");
        if (!string.IsNullOrEmpty(evidence))
            Directory.CreateDirectory(evidence);
        List<object> measurements = [];
        foreach (var id in new[] { "original.centella", "original.orbita", "original.faro", "original.umbral",
            "original.centella", "original.orbita", "original.faro", "original.umbral",
            "original.centella", "original.orbita", "original.faro", "original.umbral" })
        {
            var timer = Stopwatch.StartNew();
            var output = await engine.GenerateAsync(new("Hola, bienvenidos al directo de Zarek. Gracias por acompañarnos.",
                id, new(), VoiceMode.Gaming), timeout.Token);
            using var wav = new WaveFileReader(new MemoryStream(output.Wav));
            Assert.AreEqual("original", output.Engine);
            Assert.AreEqual(id, output.VoiceId);
            Assert.IsGreaterThan(0.5, wav.TotalTime.TotalSeconds);
            Assert.IsNotNull(output.ConversionMs);
            if (string.IsNullOrEmpty(evidence))
                continue;
            measurements.Add(new
            {
                id, totalMs = timer.Elapsed.TotalMilliseconds, output.LoadMs, output.SynthesisMs, output.ConversionMs,
                output.DurationSeconds, rtf = timer.Elapsed.TotalSeconds / output.DurationSeconds
            });
            await File.WriteAllBytesAsync(Path.Combine(evidence, id + ".wav"), output.Wav, timeout.Token);
        }
        if (!string.IsNullOrEmpty(evidence))
            await File.WriteAllTextAsync(Path.Combine(evidence, "original-voices.json"),
                JsonSerializer.Serialize(measurements, Json), timeout.Token);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("zarek-character-tests-");
        public string Root => directory.FullName;
        public string Catalog => Path.Combine(Root, "catalog.json");
        public CharacterVoiceLibrary Library => new(Path.Combine(Root, "library"), Catalog, Root, Path.Combine(Root, "voices.json"));

        public Fixture()
        {
            var model = Write("ald.onnx", "verified-model");
            var config = Write("ald.onnx.json", "verified-config");
            Write("voices.json", JsonSerializer.Serialize(new
            {
                version = 1, voices = new[] { new { id = "piper.ald", engine = "piper", locale = "es-MX",
                    gender = "", license = "CC0", source = "", sampleRate = 22050, model = "ald.onnx", auxiliary = "ald.onnx.json" } },
                assets = new Dictionary<string, object> { ["ald.onnx"] = Asset(model), ["ald.onnx.json"] = Asset(config) }
            }));
        }

        private static object Asset(string path) => new { url = "https://huggingface.co/",
            bytes = new FileInfo(path).Length, sha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))) };

        public string Write(string name, string content)
        {
            var path = Path.Combine(Root, name);
            File.WriteAllText(path, content);
            return path;
        }
        public void Dispose() => directory.Delete(true);
    }

    private sealed class StubEngine : IVoiceEngine
    {
        public static byte[] MakeWav()
        {
            using var buffer = new MemoryStream();
            using (var wav = new WaveFileWriter(buffer, new WaveFormat(22050, 16, 1)))
                for (var i = 0; i < 2048; i++)
                    wav.WriteSample(((i % 31) - 15) / 32f);
            return buffer.ToArray();
        }

        public Task<VoiceCapabilities> CapabilitiesAsync(CancellationToken token) =>
            Task.FromResult(new VoiceCapabilities("fixture", ["CPU"], 8000, false));
        public Task<IReadOnlyList<VoiceProfile>> ListAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyList<VoiceProfile>>([new("piper.ald", "piper", "Ald", "es-MX", "", "",
                22050, "CC0", "", "ald.onnx", 16, "", true, false)]);
        public Task<SpeechResult> GenerateAsync(SpeechRequest request, CancellationToken token) =>
            Task.FromResult(new SpeechResult(request.VoiceId, "piper", MakeWav(), 0.1, 2, 3, null));
        public Task LoadAsync(string voiceId, VoiceMode mode, CancellationToken token) => Task.CompletedTask;
        public Task UnloadAsync(CancellationToken token) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
