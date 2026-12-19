using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Zarek.Live.Core;

namespace Zarek.Live.Infrastructure;

internal sealed class QwenPackageImport
{
    private const string Profile = "qwen3.luma";
    private const string Engine = "qwen3-tts";
    private string Home => VoiceEngineRouter.VoiceHome("qwen", "ZAREK_QWEN_HOME", "voice-qwen");

    public static bool Matches(string path) => Path.GetExtension(path).Equals(".safetensors", StringComparison.OrdinalIgnoreCase);

    public async Task<CharacterVoiceEntry> InspectAsync(string path, CancellationToken token)
    {
        var (_, model) = await VerifySelection(path, token).ConfigureAwait(false);
        return Entry(model, installed: false);
    }

    public async Task<CharacterVoiceEntry> PreviewAsync(string path, CancellationToken token)
    {
        var (_, model) = await VerifySelection(path, token).ConfigureAwait(false);
        if (!Ready(model))
            throw new VoiceFailure("preview_requires_base");
        return Entry(model, installed: true) with { ExportAllowed = false };
    }

    public async Task<CharacterVoiceEntry> ImportAsync(string path, CancellationToken token)
    {
        var (source, model) = await VerifySelection(path, token).ConfigureAwait(false);
        if (Ready(model) && string.Equals(Path.GetDirectoryName(source), Path.Combine(Home, "models"),
            StringComparison.OrdinalIgnoreCase))
            return Entry(model, installed: true);
        var script = Locate("scripts", "prepare-voice-qwen.ps1");
        var shell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
            "WindowsPowerShell", "v1.0", "powershell.exe");
        var start = new ProcessStartInfo(shell)
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true,
            RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(script)!
        };
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "RemoteSigned", "-File",
            script, "-LocalPackage", Path.GetDirectoryName(source)!, "-QwenHome", VoiceModelFiles.LocalPath(Home), "-Probe", Profile })
            start.ArgumentList.Add(argument);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(25));
        try
        {
            using var process = Process.Start(start) ?? throw new VoiceFailure("engine_missing");
            var stdout = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, deadline.Token);
            var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null, deadline.Token);
            try
            {
                await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
                await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) when (process.HasExited) { }
                await process.WaitForExitAsync().ConfigureAwait(false);
                try { await Task.WhenAll(stdout, stderr).ConfigureAwait(false); }
                catch (OperationCanceledException) { }
                throw;
            }
            if (process.ExitCode != 0 || !Ready(model))
                throw new VoiceFailure("model_probe_failed");
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new VoiceFailure("timeout"); }
        catch (Win32Exception) { throw new VoiceFailure("engine_missing"); }
        return Entry(model, installed: true);
    }

    private async Task<(string Path, ApprovedModel Asset)> VerifySelection(string path, CancellationToken token)
    {
        var source = VoiceModelFiles.LocalPath(path);
        if (!string.Equals(Path.GetFileName(source), "model.safetensors", StringComparison.Ordinal))
            throw new VoiceFailure("model_not_verified");
        var manifest = Locate(Path.Combine("models", "manifests"), "qwen-voices-v1.json");
        byte[] bytes;
        await using (var input = File.OpenRead(manifest))
        {
            if (input.Length is <= 0 or > 65536)
                throw new VoiceFailure("manifest_invalid");
            bytes = new byte[(int)input.Length];
            await input.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
        }
        using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8, AllowDuplicateProperties = false });
        var root = doc.RootElement;
        if (root.GetProperty("version").GetInt32() != 1 || root.GetProperty("engine").GetString() != Engine)
            throw new VoiceFailure("manifest_invalid");
        var asset = root.GetProperty("assets").GetProperty("model.safetensors");
        var expected = asset.GetProperty("bytes").GetInt64();
        var sha = asset.GetProperty("sha256").GetString();
        await using var file = File.OpenRead(source);
        if (file.Length != expected || Convert.ToHexStringLower(await SHA256.HashDataAsync(file, token).ConfigureAwait(false)) != sha)
            throw new VoiceFailure("model_not_verified");
        return (source, new(root.GetProperty("model").GetString()!, root.GetProperty("revision").GetString()!, expected,
            Convert.ToHexStringLower(SHA256.HashData(bytes))));
    }

    private bool Ready(ApprovedModel model)
    {
        try
        {
            var path = VoiceModelFiles.LocalPath(Path.Combine(Home, "models", "qwen-validated-v1.json"));
            using var input = File.OpenRead(path);
            if (input.Length > 65536)
                return false;
            using var doc = JsonDocument.Parse(input, new JsonDocumentOptions { MaxDepth = 4, AllowDuplicateProperties = false });
            var root = doc.RootElement;
            return root.GetProperty("manifestSha256").GetString() == model.ManifestSha &&
                root.GetProperty("revision").GetString() == model.Revision &&
                root.GetProperty("voices").EnumerateArray().Any(voice => voice.GetString() == Profile);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or VoiceFailure or
            JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return false;
        }
    }

    private static CharacterVoiceEntry Entry(ApprovedModel model, bool installed) =>
        new(Profile, "Luma", "Voces neuronales originales", "original", installed ? "installed" : "pendingTest",
            "es-419", Engine, "Femenina", "Paquete VoiceDesign. Se verifica la inferencia local de Luma antes de habilitar la voz.",
            model.Bytes, "Revisión auditiva pendiente", true, installed, installed, false, true, "", [],
            installed ? DateTimeOffset.UtcNow : null, "Apache-2.0", "Qwen", model.Revision, "",
            $"https://huggingface.co/{model.Id}/tree/{model.Revision}");

    private static string Locate(string folder, string filename)
    {
        for (var current = new DirectoryInfo(AppContext.BaseDirectory); current is not null; current = current.Parent)
        {
            var candidate = Path.Combine(current.FullName, folder, filename);
            if (File.Exists(candidate))
                return candidate;
        }
        throw new VoiceFailure("service_missing");
    }

    private sealed record ApprovedModel(string Id, string Revision, long Bytes, string ManifestSha);
}
