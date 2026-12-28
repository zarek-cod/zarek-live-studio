using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Zarek.Live.Core;

namespace Zarek.Live.Infrastructure;

public sealed class PythonVoiceEngine : IVoiceEngine, IVoiceModelIdentitySource
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        { UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Skip };
    private const int MaxLine = 65_536;
    private const int MaxWav = 32 * 1024 * 1024;
    private readonly string home;
    private readonly string entry;
    private readonly string manifest;
    private readonly string python;
    private readonly string models;
    private readonly DiagnosticLog diagnostic;
    private readonly string expectedEngine;
    private readonly TimeSpan workTimeout;
    private readonly SemaphoreSlim gate = new(1);
    private VoiceProcess? process;
    private readonly string work;
    private bool disposed;

    public PythonVoiceEngine(string? home = null, string? servicePath = null, string? manifestPath = null,
        string? modelsPath = null, string expectedEngine = "", TimeSpan? workTimeout = null, string? pythonHome = null)
    {
        this.home = Path.GetFullPath(home ?? DefaultHome);
        (entry, manifest) = servicePath is null || manifestPath is null
            ? Locate() : (Path.GetFullPath(servicePath), Path.GetFullPath(manifestPath));
        models = modelsPath is null ? Path.Combine(this.home, "models") : Path.GetFullPath(modelsPath);
        python = Path.Combine(pythonHome is null ? this.home : Path.GetFullPath(pythonHome), ".venv", "Scripts", "python.exe");
        this.expectedEngine = expectedEngine;
        this.workTimeout = workTimeout ?? TimeSpan.FromSeconds(90);
        diagnostic = new DiagnosticLog(this.home, "voice.log");
        work = Path.Combine(this.home, "temp", Guid.NewGuid().ToString("N"));
    }

    public static string DefaultHome => Environment.GetEnvironmentVariable("ZAREK_VOICE_HOME")
        is { Length: > 0 } path ? Path.GetFullPath(path) : Path.Combine(SettingsStore.DefaultDirectory, "voice");

    internal bool Prepared => File.Exists(python) && File.Exists(entry) && File.Exists(manifest);

    internal async Task<RvcImportResult> ImportRvcAsync(string model, string? index, RvcImportOptions options,
        byte[] validationWav, CancellationToken token)
    {
        var importer = Path.Combine(Path.GetDirectoryName(entry)!, "rvc_import.py");
        if (!Prepared || !File.Exists(importer) || !File.Exists(Path.Combine(models, "bundle.json")))
            throw new VoiceFailure("rvc_runtime_required");
        var key = Guid.NewGuid().ToString("N");
        var stage = Directory.CreateDirectory(Path.Combine(home, "temp", "import-" + key));
        try
        {
            var metadata = Path.Combine(stage.FullName, "metadata.json");
            var validation = Path.Combine(stage.FullName, "validation.wav");
            await File.WriteAllBytesAsync(metadata, JsonSerializer.SerializeToUtf8Bytes(options,
                new JsonSerializerOptions(JsonSerializerDefaults.Web)), token).ConfigureAwait(false);
            await File.WriteAllBytesAsync(validation, validationWav, token).ConfigureAwait(false);
            var start = new ProcessStartInfo
            {
                FileName = python, WorkingDirectory = stage.FullName, CreateNoWindow = true, UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            foreach (var argument in new[] { "-E", "-s", "-B", "-u", importer, "--models", models,
                         "--manifest", manifest, "--model", VoiceModelFiles.LocalPath(model), "--metadata", metadata,
                         "--validation", validation, "--stage-key", key })
                start.ArgumentList.Add(argument);
            if (!string.IsNullOrWhiteSpace(index))
            {
                start.ArgumentList.Add("--index");
                start.ArgumentList.Add(VoiceModelFiles.LocalPath(index));
            }
            if (options.Cuda) start.ArgumentList.Add("--cuda");
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromMinutes(4));
            using var worker = Process.Start(start) ?? throw new VoiceFailure("process_exited");
            var report = worker.StandardOutput.ReadToEndAsync();
            var stderr = worker.StandardError.BaseStream.CopyToAsync(Stream.Null);
            try
            {
                await worker.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
                await stderr.ConfigureAwait(false);
                using var result = JsonDocument.Parse(await report.ConfigureAwait(false));
                var root = result.RootElement;
                if (!root.GetProperty("ok").GetBoolean())
                    throw new VoiceFailure(StringField(root, "error"));
                if (worker.ExitCode != 0)
                    throw new VoiceFailure("rvc_import_invalid");
                return Decode<RvcImportResult>(root);
            }
            catch (OperationCanceledException)
            {
                if (!worker.HasExited)
                {
                    try { worker.Kill(entireProcessTree: true); }
                    catch (InvalidOperationException) when (worker.HasExited) { }
                }
                await worker.WaitForExitAsync().ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                throw new VoiceFailure("timeout");
            }
            catch (JsonException) { throw new VoiceFailure("rvc_import_invalid"); }
        }
        finally
        {
            foreach (var name in new[] { "metadata.json", "validation.wav" })
                File.Delete(Path.Combine(stage.FullName, name));
            Directory.Delete(stage.FullName);
            var interrupted = Path.Combine(models, "imports", "staging-" + key);
            if (Directory.Exists(interrupted))
            {
                VoiceModelFiles.LocalPath(interrupted);
                foreach (var name in new[] { "input.pth", "input.index", "input.json", "model.safetensors",
                             "config.json", "retrieval.safetensors", "probe.wav", "voice.json" })
                    File.Delete(Path.Combine(interrupted, name));
                Directory.Delete(interrupted);
            }
        }
    }

    public async Task<IReadOnlyList<VoiceProfile>> ListAsync(CancellationToken token) =>
        Decode<VoiceProfile[]>(await Call("listVoices", new { }, token).ConfigureAwait(false));

    public async Task<VoiceCapabilities> CapabilitiesAsync(CancellationToken token) =>
        Decode<VoiceCapabilities>(await Call("getCapabilities", new { }, token).ConfigureAwait(false));

    public async Task LoadAsync(string voiceId, VoiceMode mode, CancellationToken token) =>
        _ = await Call("loadVoice", new { voiceId, mode = ModeName(mode) }, token).ConfigureAwait(false);

    public async Task UnloadAsync(CancellationToken token) =>
        _ = await Call("unloadVoice", new { }, token).ConfigureAwait(false);

    public async Task<VoiceModelIdentity?> IdentifyAsync(SpeechRequest request, CancellationToken token)
    {
        var response = await Call("voiceIdentity", new { voiceId = request.VoiceId, mode = ModeName(request.Mode) }, token)
            .ConfigureAwait(false);
        return Decode<VoiceModelIdentity>(response);
    }

    public Task<SpeechResult> GenerateAsync(SpeechRequest request, CancellationToken token) =>
        RenderAsync("synthesize", request, new { voiceId = request.VoiceId, mode = ModeName(request.Mode),
            text = request.Text, speed = request.Audio.Speed }, null, token);

    internal Task<SpeechResult> ConvertAsync(SpeechRequest request, byte[] input, CancellationToken token) =>
        RenderAsync("convert", request, new { voiceId = request.VoiceId, mode = ModeName(request.Mode),
            pitch = request.Audio.Pitch }, input, token);

    private async Task<SpeechResult> RenderAsync(string operation, SpeechRequest request, object args, byte[]? input,
        CancellationToken token)
    {
        var id = Guid.NewGuid().ToString("N");
        var wav = Path.Combine(work, id + ".wav");
        var source = Path.Combine(work, id + ".input.wav");
        try
        {
            if (input is not null)
            {
                if (input.Length is < 44 or > MaxWav)
                    throw new VoiceFailure("audio_invalid");
                Directory.CreateDirectory(work);
                await File.WriteAllBytesAsync(source, input, token).ConfigureAwait(false);
            }
            var response = await Call(operation, args, token, id).ConfigureAwait(false);
            var engine = StringField(response, "engine");
            var suppliedVoice = StringField(response, "voiceId");
            var revision = StringField(response, "revision");
            var model = StringField(response, "model");
            if (suppliedVoice.Length > 0 && suppliedVoice != request.VoiceId ||
                expectedEngine.Length > 0 && (engine != expectedEngine || suppliedVoice != request.VoiceId ||
                    string.IsNullOrWhiteSpace(revision)))
                throw new VoiceFailure("voice_mismatch");
            var expected = response.GetProperty("bytes").GetInt32();
            if (expected is < 44 or > MaxWav || !File.Exists(wav) || File.GetAttributes(wav).HasFlag(FileAttributes.ReparsePoint))
                throw new VoiceFailure("audio_invalid");

            await using var file = new FileStream(wav, FileMode.Open, FileAccess.Read, FileShare.Read,
                16_384, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (file.Length != expected)
                throw new VoiceFailure("audio_invalid");
            var data = new byte[expected];
            await file.ReadExactlyAsync(data, token).ConfigureAwait(false);
            if (!data.AsSpan(0, 4).SequenceEqual("RIFF"u8) || !data.AsSpan(8, 4).SequenceEqual("WAVE"u8))
                throw new VoiceFailure("audio_invalid");

            var seconds = response.GetProperty("seconds").GetDouble();
            var generation = response.GetProperty("synthesisMs").GetDouble();
            if (!double.IsFinite(seconds) || seconds <= 0 || !double.IsFinite(generation) || generation < 0)
                throw new VoiceFailure("audio_invalid");
            var provider = response.TryGetProperty("provider", out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() : null;
            return new(request.VoiceId, engine, data, seconds, generation,
                OptionalNumber(response, "loadMs"), OptionalNumber(response, "firstChunkMs"),
                ConversionMs: OptionalNumber(response, "conversionMs"),
                Provider: provider is "CPU" or "CUDA" ? provider : "", Model: model, Revision: revision);
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new VoiceFailure("protocol");
        }
        finally
        {
            TryDelete(wav);
            TryDelete(source);
            TryDelete(Path.ChangeExtension(wav, ".part"));
            TryDelete(Path.ChangeExtension(wav, ".txt"));
        }
    }

    private async Task<JsonElement> Call(string op, object args, CancellationToken token, string? id = null)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (process is null || process.HasExited)
            {
                await DropProcess().ConfigureAwait(false);
                process = Start();
                try
                {
                    await process.Send("initialize", new { }, Guid.NewGuid().ToString("N"), TimeSpan.FromSeconds(20), token)
                        .ConfigureAwait(false);
                }
                catch
                {
                    await DropProcess().ConfigureAwait(false);
                    throw;
                }
            }
            var requestId = id ?? Guid.NewGuid().ToString("N");
            try
            {
                return await process.Send(op, args, requestId, workTimeout, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // Retain a healthy worker if it acknowledges cancellation and finishes promptly.
                if (!await process.Cancel(requestId).ConfigureAwait(false))
                    await DropProcess().ConfigureAwait(false);
                throw;
            }
            catch (VoiceFailure error) when (error.Code is "process_exited" or "protocol" or "timeout")
            {
                await DropProcess().ConfigureAwait(false);
                throw;
            }
        }
        catch (VoiceFailure fault)
        {
            if (fault.Code.Length <= 32 && fault.Code.All(value => char.IsAsciiLetterOrDigit(value) || value == '_'))
                diagnostic.Write(fault.Code);
            throw;
        }
        finally { gate.Release(); }
    }

    private VoiceProcess Start()
    {
        if (!File.Exists(python))
            throw new VoiceFailure("python_missing");
        if (!File.Exists(entry) || !File.Exists(manifest))
            throw new VoiceFailure("service_missing");
        Directory.CreateDirectory(work);
        var start = new ProcessStartInfo
        {
            FileName = python, WorkingDirectory = work, CreateNoWindow = true, UseShellExecute = false,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var arg in new[] { "-E", "-s", "-B", "-u", entry, "--manifest", manifest,
            "--models", models, "--output", work })
            start.ArgumentList.Add(arg);
        start.Environment.Remove("PHONEMIZER_ESPEAK_LIBRARY");
        start.Environment.Remove("ESPEAK_DATA_PATH");
        try
        {
            return new VoiceProcess(Process.Start(start) ?? throw new VoiceFailure("process_exited"));
        }
        catch (Win32Exception) { throw new VoiceFailure("python_missing"); }
    }

    private async Task DropProcess()
    {
        if (process is not { } running) return;
        process = null;
        await running.DisposeAsync().ConfigureAwait(false);
    }

    internal async Task ReleaseWorkerAsync(CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try { await DropProcess().ConfigureAwait(false); }
        finally { gate.Release(); }
    }

    private static (string, string) Locate()
    {
        var bundled = Path.Combine(AppContext.BaseDirectory, "voice-engine");
        var script = Path.Combine(bundled, "service.py");
        if (File.Exists(script))
            return (script, Path.Combine(bundled, "voices-v1.json"));
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "services", "voice-engine", "src", "service.py");
            if (File.Exists(candidate))
                return (candidate, Path.Combine(dir.FullName, "models", "manifests", "voices-v1.json"));
        }
        return (script, Path.Combine(bundled, "voices-v1.json"));
    }

    private static double? OptionalNumber(JsonElement value, string name) =>
        value.TryGetProperty(name, out var number) && number.ValueKind == JsonValueKind.Number ? number.GetDouble() : null;
    private static string StringField(JsonElement value, string name) =>
        value.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.String &&
        item.GetString() is { Length: <= 256 } text ? text : "";
    private static string ModeName(VoiceMode mode) => mode.ToString().ToLowerInvariant();

    private static T Decode<T>(JsonElement result) where T : class
    {
        try { return result.Deserialize<T>(Json) ?? throw new VoiceFailure("protocol"); }
        catch (JsonException) { throw new VoiceFailure("protocol"); }
    }

    private static void TryDelete(string filename)
    {
        try { File.Delete(filename); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    public async ValueTask DisposeAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (disposed) return;
            disposed = true;
            await DropProcess().ConfigureAwait(false);
            if (Directory.Exists(work))
            {
                foreach (var file in Directory.EnumerateFiles(work))
                    TryDelete(file);
                Directory.Delete(work, recursive: false);
            }
        }
        finally { gate.Release(); }
    }

    private sealed class VoiceProcess : IAsyncDisposable
    {
        private readonly Process child;
        private readonly CancellationTokenSource lifetime = new();
        private readonly object gate = new();
        private readonly Dictionary<string, TaskCompletionSource<JsonElement>> requests = new();
        private readonly Task stdout;
        private readonly Task stderr;

        public VoiceProcess(Process process)
        {
            child = process;
            stdout = Read();
            stderr = DrainErrors();
        }

        public bool HasExited => child.HasExited;

        public async Task<JsonElement> Send(string op, object args, string id, TimeSpan timeout, CancellationToken caller)
        {
            using var timer = CancellationTokenSource.CreateLinkedTokenSource(caller, lifetime.Token);
            timer.CancelAfter(timeout);
            try
            {
                var data = JsonSerializer.SerializeToUtf8Bytes(new { v = 1, id, op, args }, Json);
                if (data.Length >= MaxLine)
                    throw new VoiceFailure("text_too_long");
                Array.Resize(ref data, data.Length + 1);
                data[^1] = (byte)'\n';
                var reply = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
                lock (gate)
                {
                    if (child.HasExited || stdout.IsCompleted)
                        throw new VoiceFailure("process_exited");
                    requests.Add(id, reply);
                }
                await child.StandardInput.BaseStream.WriteAsync(data, timer.Token).ConfigureAwait(false);
                await child.StandardInput.BaseStream.FlushAsync(timer.Token).ConfigureAwait(false);
                var envelope = await reply.Task.WaitAsync(timer.Token).ConfigureAwait(false);
                if (!envelope.GetProperty("ok").GetBoolean())
                    throw new VoiceFailure(envelope.GetProperty("error").GetString() ?? "protocol");
                return envelope.GetProperty("result");
            }
            catch (IOException) { throw new VoiceFailure("process_exited"); }
            catch (Exception error) when (error is InvalidOperationException or JsonException or KeyNotFoundException)
            {
                throw new VoiceFailure("protocol");
            }
            catch (OperationCanceledException) when (!caller.IsCancellationRequested)
            {
                throw new VoiceFailure("timeout");
            }
            finally
            {
                if (!caller.IsCancellationRequested)
                    lock (gate) requests.Remove(id);
            }
        }

        public async Task<bool> Cancel(string target)
        {
            Task<JsonElement>? pending;
            lock (gate) pending = requests.GetValueOrDefault(target)?.Task;
            if (pending is null) return true;
            try
            {
                await Send("cancel", new { target }, Guid.NewGuid().ToString("N"), TimeSpan.FromMilliseconds(400),
                    CancellationToken.None).ConfigureAwait(false);
                await pending.WaitAsync(TimeSpan.FromMilliseconds(800)).ConfigureAwait(false);
                return true;
            }
            catch (Exception error) when (error is VoiceFailure or TimeoutException) { return false; }
            finally { lock (gate) requests.Remove(target); }
        }

        private async Task Read()
        {
            try
            {
                await foreach (var line in BoundedLines.Read(child.StandardOutput.BaseStream, MaxLine, lifetime.Token))
                {
                    if (line is null) throw new VoiceFailure("protocol");
                    using var json = JsonDocument.Parse(line, new JsonDocumentOptions
                        { MaxDepth = 12, AllowDuplicateProperties = false });
                    var envelope = json.RootElement;
                    if (envelope.GetProperty("v").GetInt32() != 1 ||
                        !Guid.TryParseExact(envelope.GetProperty("id").GetString(), "N", out var id))
                        throw new VoiceFailure("protocol");
                    lock (gate)
                        requests.GetValueOrDefault(id.ToString("N"))?.TrySetResult(envelope.Clone());
                }
            }
            catch (Exception error) when (error is IOException or JsonException or KeyNotFoundException or
                InvalidOperationException or OperationCanceledException or VoiceFailure) { }
            finally
            {
                lock (gate)
                    foreach (var reply in requests.Values)
                        reply.TrySetException(new VoiceFailure("process_exited"));
            }
        }

        private async Task DrainErrors()
        {
            try { await child.StandardError.BaseStream.CopyToAsync(Stream.Null, lifetime.Token).ConfigureAwait(false); }
            catch (Exception error) when (error is IOException or OperationCanceledException or ObjectDisposedException) { }
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (!child.HasExited)
                {
                    try
                    {
                        await Send("shutdown", new { }, Guid.NewGuid().ToString("N"), TimeSpan.FromMilliseconds(350),
                            CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (VoiceFailure) { }
                    try { await child.WaitForExitAsync().WaitAsync(TimeSpan.FromMilliseconds(900)).ConfigureAwait(false); }
                    catch (TimeoutException)
                    {
                        try { child.Kill(entireProcessTree: true); }
                        catch (InvalidOperationException) when (child.HasExited) { }
                        try { await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
                        catch (TimeoutException) { }
                    }
                }
            }
            finally
            {
                await lifetime.CancelAsync().ConfigureAwait(false);
                child.StandardInput.Dispose();
                child.StandardOutput.Dispose();
                child.StandardError.Dispose();
                try { await Task.WhenAll(stdout, stderr).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
                catch (TimeoutException) { }
                child.Dispose();
                lifetime.Dispose();
            }
        }
    }
}
