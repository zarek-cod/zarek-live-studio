using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Zarek.Live.Core;

namespace Zarek.Live.Infrastructure;

public sealed record RvcImportOptions(string Name, string Source, string License, string Authorization,
    bool Authorized, bool Cuda, string CheckpointSha256 = "", string IndexSha256 = "", int Speaker = 0,
    double? IndexRate = null, double Protect = 0.33);

public sealed record RvcImportResult(string Id, string Name, string Revision);

public sealed class VoiceEngineRouter : IVoiceEngine, IVoiceModelIdentitySource
{
    private const string DefaultRvcBase = "kokoro.ef_dora";
    private readonly IVoiceEngine natural;
    private readonly Backend[] backends;
    private readonly SemaphoreSlim switching = new(1);
    private Backend? active;
    private bool naturalActive;

    public VoiceEngineRouter(IVoiceEngine natural, PythonVoiceEngine? qwen = null, PythonVoiceEngine? rvc = null)
    {
        this.natural = natural;
        backends = [new("qwen3.", "qwen3-tts", qwen), new("rvc.", "rvc", rvc)];
    }

    public static VoiceEngineRouter Create(IVoiceEngine natural)
    {
        var qwen = VoiceHome("qwen", "ZAREK_QWEN_HOME", "voice-qwen");
        var rvc = VoiceHome("rvc", "ZAREK_RVC_HOME", "voice-rvc");
        return new(natural, FindWorker("qwen", qwen, "qwen3-tts"), FindWorker("rvc", rvc, "rvc", qwen));
    }

    public async Task<IReadOnlyList<VoiceProfile>> ListAsync(CancellationToken token)
    {
        IReadOnlyList<VoiceProfile> primary;
        try { primary = await natural.ListAsync(token).ConfigureAwait(false); }
        catch (VoiceFailure fault) when (fault.Code is "python_missing" or "service_missing" or "process_exited" or "timeout")
        {
            primary = [];
        }
        var result = new List<VoiceProfile>(primary);
        foreach (var backend in backends)
        {
            if (backend.Client is not { Prepared: true } client)
                continue;
            try
            {
                var options = await client.ListAsync(token).ConfigureAwait(false);
                result.AddRange(options.Where(voice => voice.Engine == backend.Engine &&
                    voice.Id.StartsWith(backend.Prefix, StringComparison.Ordinal) && voice.Id.Length <= 80));
            }
            catch (VoiceFailure) { }
        }
        return result;
    }

    public async Task<VoiceCapabilities> CapabilitiesAsync(CancellationToken token)
    {
        try { return await natural.CapabilitiesAsync(token).ConfigureAwait(false); }
        catch (VoiceFailure fault) when (fault.Code is "python_missing" or "service_missing" or "process_exited" or "timeout")
        {
            return new("", ["CPU"], 8000, false);
        }
    }

    public async Task<VoiceModelIdentity?> IdentifyAsync(SpeechRequest request, CancellationToken token)
    {
        var backend = Find(request.VoiceId);
        if (backend is null)
            return natural is IVoiceModelIdentitySource source
                ? await source.IdentifyAsync(request, token).ConfigureAwait(false) : null;
        var provider = Require(backend);
        var profiles = await provider.ListAsync(token).ConfigureAwait(false);
        var voice = profiles.FirstOrDefault(item => item.Id == request.VoiceId && item.Engine == backend.Engine && item.Installed);
        if (voice is null || string.IsNullOrEmpty(voice.Revision) || string.IsNullOrEmpty(voice.Model))
            return null;
        if (backend.Engine != "rvc")
            return new(voice.Model, voice.Revision);
        if (natural is not IVoiceModelIdentitySource sourceEngine ||
            await sourceEngine.IdentifyAsync(RvcBase(request), token).ConfigureAwait(false) is not { } basis)
            return null;
        return new(voice.Model, CombinedRevision(voice.Revision, basis.Revision));
    }

    public async Task LoadAsync(string voiceId, VoiceMode mode, CancellationToken token)
    {
        await switching.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var backend = Find(voiceId);
            if (backend is null)
            {
                await SwitchToNaturalAsync(token).ConfigureAwait(false);
                await natural.LoadAsync(voiceId, mode, token).ConfigureAwait(false);
                return;
            }
            var worker = Require(backend);
            await SwitchToAsync(backend, token).ConfigureAwait(false);
            await worker.LoadAsync(voiceId, mode, token).ConfigureAwait(false);
        }
        finally { switching.Release(); }
    }

    public async Task<RvcImportResult> ImportRvcAsync(string model, string? index, RvcImportOptions options,
        CancellationToken token)
    {
        if (!options.Authorized) throw new VoiceFailure("rvc_rights_required");
        var backend = Find("rvc.local.")!;
        await switching.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var worker = Require(backend);
            await SwitchToNaturalAsync(token).ConfigureAwait(false);
            await worker.ReleaseWorkerAsync(token).ConfigureAwait(false);
            var request = new SpeechRequest("Hola, ¿cómo va la partida? Gracias por acompañarnos.",
                DefaultRvcBase, new(), VoiceMode.Cpu);
            var sample = await natural.GenerateAsync(request, token).ConfigureAwait(false);
            return await worker.ImportRvcAsync(model, index, options, sample.Wav, token).ConfigureAwait(false);
        }
        finally { switching.Release(); }
    }

    public async Task<SpeechResult> GenerateAsync(SpeechRequest request, CancellationToken token)
    {
        await switching.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var backend = Find(request.VoiceId);
            if (backend is null)
            {
                await SwitchToNaturalAsync(token).ConfigureAwait(false);
                return await natural.GenerateAsync(request, token).ConfigureAwait(false);
            }
            var worker = Require(backend);
            await SwitchToAsync(backend, token).ConfigureAwait(false);
            if (backend.Engine != "rvc")
                return await worker.GenerateAsync(request, token).ConfigureAwait(false);

            var basis = await natural.GenerateAsync(RvcBase(request), token).ConfigureAwait(false);
            naturalActive = true;
            var converted = await worker.ConvertAsync(request, basis.Wav, token).ConfigureAwait(false);
            return converted with
            {
                SynthesisMs = basis.SynthesisMs,
                ConversionMs = converted.ConversionMs ?? converted.SynthesisMs,
                Revision = CombinedRevision(converted.Revision, basis.Revision)
            };
        }
        finally { switching.Release(); }
    }

    public async Task UnloadAsync(CancellationToken token)
    {
        await switching.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (active?.Client is { } worker)
                await worker.ReleaseWorkerAsync(token).ConfigureAwait(false);
            if (naturalActive)
                await natural.UnloadAsync(token).ConfigureAwait(false);
            active = null;
            naturalActive = false;
        }
        finally { switching.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        var cleanup = backends
            .Where(backend => backend.Client is not null)
            .Select(backend => backend.Client!.DisposeAsync().AsTask())
            .Append(natural.DisposeAsync().AsTask());
        await Task.WhenAll(cleanup).ConfigureAwait(false);
    }

    private async Task SwitchToNaturalAsync(CancellationToken token)
    {
        if (active?.Client is { } worker)
            await worker.ReleaseWorkerAsync(token).ConfigureAwait(false);
        active = null;
        naturalActive = true;
    }

    private async Task SwitchToAsync(Backend target, CancellationToken token)
    {
        if (active == target)
            return;
        if (active?.Client is { } previous)
            await previous.ReleaseWorkerAsync(token).ConfigureAwait(false);
        if (naturalActive)
        {
            try { await natural.UnloadAsync(token).ConfigureAwait(false); }
            catch (VoiceFailure) { }
        }
        active = target;
        naturalActive = false;
    }

    private Backend? Find(string id) =>
        backends.FirstOrDefault(backend => id.StartsWith(backend.Prefix, StringComparison.Ordinal));

    private static PythonVoiceEngine Require(Backend backend) =>
        backend.Client is { Prepared: true } worker ? worker : throw new VoiceFailure("model_missing");

    private static SpeechRequest RvcBase(SpeechRequest request) => request with
    {
        VoiceId = request.BaseVoiceId is { Length: > 0 } id &&
            (id.StartsWith("kokoro.", StringComparison.Ordinal) || id.StartsWith("piper.", StringComparison.Ordinal))
            ? id : DefaultRvcBase,
        Mode = VoiceMode.Cpu,
        Fallback = "",
        BaseVoiceId = ""
    };

    private static string CombinedRevision(string neural, string basis) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{neural}\n{basis}")));

    internal static string VoiceHome(string key, string setting, string homeDirectory)
    {
        if (Environment.GetEnvironmentVariable(setting) is { Length: > 0 } home)
            return home;
        try
        {
            var file = VoiceModelFiles.LocalPath(Path.Combine(SettingsStore.DefaultDirectory, "neural-voice-homes.json"));
            using var input = File.OpenRead(file);
            if (input.Length <= 4096)
            {
                using var document = JsonDocument.Parse(input, new JsonDocumentOptions
                    { MaxDepth = 3, AllowDuplicateProperties = false });
                var root = document.RootElement;
                if (root.TryGetProperty("version", out var version) && version.GetInt32() == 1 &&
                    root.TryGetProperty(key, out var value) && value.GetString() is { Length: > 0 and <= 512 } path &&
                    Path.IsPathFullyQualified(path))
                    return path;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or VoiceFailure or
            JsonException or InvalidOperationException or FormatException) { }
        return Path.Combine(SettingsStore.DefaultDirectory, homeDirectory);
    }

    private static PythonVoiceEngine? FindWorker(string key, string home, string engine, string? sharedHome = null)
    {
        var bundled = Path.Combine(AppContext.BaseDirectory, "voice-engine");
        var filename = key + "_service.py";
        var catalog = key + "-voices-v1.json";
        var script = Path.Combine(bundled, filename);
        if (File.Exists(script))
            return Start(home, script, Path.Combine(bundled, catalog), engine, sharedHome);
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            script = Path.Combine(directory.FullName, "services", "voice-engine", "src", filename);
            if (File.Exists(script))
                return Start(home, script, Path.Combine(directory.FullName, "models", "manifests", catalog), engine, sharedHome);
        }
        return null;
    }

    private static PythonVoiceEngine? Start(string home, string script, string manifest, string engine, string? sharedHome)
    {
        try
        {
            var localHome = VoiceModelFiles.LocalPath(home);
            var models = Path.Combine(localHome, "models");
            if (engine == "rvc")
            {
                var localCatalog = VoiceModelFiles.LocalPath(Path.Combine(localHome, "rvc-voices-v1.json"));
                if (File.Exists(localCatalog))
                    manifest = localCatalog;
                var bundle = Path.Combine(localHome, "bundle");
                if (Directory.Exists(bundle))
                    models = bundle;
            }
            var needsSharedRuntime = sharedHome is not null &&
                !File.Exists(Path.Combine(localHome, ".venv", "Scripts", "python.exe"));
            var sharedRuntime = needsSharedRuntime ? VoiceModelFiles.LocalPath(sharedHome!) : null;
            return new(localHome, script, manifest, VoiceModelFiles.LocalPath(models), expectedEngine: engine,
                workTimeout: TimeSpan.FromMinutes(4), pythonHome: sharedRuntime);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or VoiceFailure or ArgumentException)
        {
            return null;
        }
    }

    private sealed record Backend(string Prefix, string Engine, PythonVoiceEngine? Client);
}
