using Microsoft.VisualStudio.TestTools.UnitTesting;
using NAudio.Wave;
using Zarek.Live.Core;
using Zarek.Live.Infrastructure;

namespace Zarek.Live.Tests;

[TestClass]
public sealed class NeuralHotfixTests
{
    internal const string Sample = "¡Hola, Luna_27! ¿Listos para la partida? Gracias por las cinco rosas. Vamos dos a uno, equipo. Si se abre el camino por la derecha, nos reunimos en la torre y esperamos a Sofía antes de avanzar.";

    [TestMethod]
    public async Task CacheRequiresCurrentModelRevisionAndVoice()
    {
        var worker = new RevisionEngine();
        await using var speech = new SpeechService(worker, new PlaybackRecorder());
        var first = new SpeechRequest("Hola", "qwen3.luma", new());
        var one = await Generate(first);
        var cached = await Generate(first);
        Assert.IsTrue(cached.Cached);
        CollectionAssert.AreEqual(one.Wav, cached.Wav);
        worker.Revision = "generation-two";
        Assert.IsFalse((await Generate(first)).Cached);
        Assert.IsFalse((await Generate(first with { VoiceId = "qwen3.astra" })).Cached);
        Assert.AreEqual(3, worker.Calls);

        worker.Model = "different.safetensors";
        Assert.IsFalse((await Generate(first with { VoiceId = "qwen3.astra" })).Cached);
        Assert.AreEqual(4, worker.Calls);
        worker.Available = false;
        var fault = await Assert.ThrowsExactlyAsync<VoiceFailure>(() => Generate(first));
        Assert.AreEqual("model_missing", fault.Code);

        Task<SpeechResult> Generate(SpeechRequest request) => speech.SpeakAsync(request, false, null, CancellationToken.None);
    }

    [TestMethod]
    [DataRow("kokoro.ef_dora", null)]
    [DataRow(null, "old-model-revision")]
    public async Task StaleOrMismatchedWorkerResultCannotPlay(string? returnedVoice, string? returnedRevision)
    {
        var worker = new RevisionEngine { ReturnedVoice = returnedVoice, ReturnedRevision = returnedRevision };
        var output = new PlaybackRecorder();
        await using var service = new SpeechService(worker, output);
        var error = await Assert.ThrowsExactlyAsync<VoiceFailure>(() =>
            service.SpeakAsync(new("Hola", "qwen3.luma", new()), true, null, CancellationToken.None));
        Assert.AreEqual("voice_mismatch", error.Code);
        Assert.AreEqual(0, output.Played);
    }

    [TestMethod]
    public async Task MissingNeuralProviderDoesNotUseNaturalEngine()
    {
        var source = new RevisionEngine();
        await using var engine = new VoiceEngineRouter(source);
        var error = await Assert.ThrowsExactlyAsync<VoiceFailure>(() =>
            engine.GenerateAsync(new("Hola", "rvc.saisho-utane", new()), CancellationToken.None));
        Assert.AreEqual("model_missing", error.Code);
        Assert.AreEqual(0, source.Calls);
    }

    [TestMethod]
    [TestCategory("NeuralInference")]
    public async Task QwenLocalIpcGeneratesTwoDistinctProfilesAndReportsEngine()
    {
        RequireNeuralTests();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        await using var engine = VoiceEngineRouter.Create(new PythonVoiceEngine());
        var profiles = await engine.ListAsync(timeout.Token);
        Assert.IsTrue(profiles.Any(voice => voice.Id == "qwen3.luma" && voice.Installed));
        Assert.IsTrue(profiles.Any(voice => voice.Id == "qwen3.astra" && voice.Installed));
        const string novel = "¿Quién cubre la torre? Ahora contamos tres puntos. ¡Vamos, Luna!";
        var first = await engine.GenerateAsync(new(novel, "qwen3.luma", new()), timeout.Token);
        var second = await engine.GenerateAsync(new(novel, "qwen3.astra", new()), timeout.Token);
        CheckNeural(first, "qwen3.luma", "qwen3-tts", 24000);
        CheckNeural(second, "qwen3.astra", "qwen3-tts", 24000);
        CollectionAssert.AreNotEqual(first.Wav, second.Wav);
    }

    [TestMethod]
    [TestCategory("NeuralInference")]
    public async Task RvcConvertsFreshTtsThenHandsOffARealWav()
    {
        RequireNeuralTests();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        await using var engine = VoiceEngineRouter.Create(new PythonVoiceEngine());
        var profiles = await engine.ListAsync(timeout.Token);
        Assert.IsTrue(profiles.Any(voice => voice.Id == "rvc.saisho-utane" && voice.Installed));
        var audio = await engine.GenerateAsync(new(Sample, "rvc.saisho-utane", new(), VoiceMode.Auto), timeout.Token);
        CheckNeural(audio, "rvc.saisho-utane", "rvc", 48000);
        Assert.IsGreaterThan(0d, audio.ConversionMs ?? 0d);
        var destination = Environment.GetEnvironmentVariable("ZAREK_HOTFIX_AUDIO_REPORT");
        if (destination is { Length: > 0 })
        {
            Directory.CreateDirectory(destination);
            await File.WriteAllBytesAsync(Path.Combine(destination, "saisho-kokoro.wav"), audio.Wav, timeout.Token);
        }
    }

    private static void RequireNeuralTests()
    {
        if (Environment.GetEnvironmentVariable("ZAREK_HOTFIX_NEURAL_TEST") != "1")
            Assert.Inconclusive("Prepara los paquetes de voz neuronal y habilita la comprobación de integración.");
    }

    private static void CheckNeural(SpeechResult audio, string id, string engine, int rate)
    {
        Assert.AreEqual(id, audio.VoiceId);
        Assert.AreEqual(engine, audio.Engine);
        Assert.IsFalse(string.IsNullOrWhiteSpace(audio.Revision));
        Assert.IsTrue(audio.Provider is "CPU" or "CUDA");
        using var wav = new WaveFileReader(new MemoryStream(audio.Wav));
        Assert.AreEqual(rate, wav.WaveFormat.SampleRate);
        Assert.AreEqual(16, wav.WaveFormat.BitsPerSample);
        Assert.AreEqual(1, wav.WaveFormat.Channels);
        Assert.IsGreaterThan(.5d, wav.TotalTime.TotalSeconds);
        var data = new byte[(int)wav.Length];
        wav.ReadExactly(data);
        Assert.IsTrue(data.Any(sample => sample != 0));
    }

    private sealed class RevisionEngine : IVoiceEngine, IVoiceModelIdentitySource
    {
        public string Model { get; set; } = "engine.safetensors";
        public string Revision { get; set; } = "generation-one";
        public string? ReturnedVoice { get; init; }
        public string? ReturnedRevision { get; init; }
        public bool Available { get; set; } = true;
        public int Calls { get; private set; }

        public Task<VoiceModelIdentity?> IdentifyAsync(SpeechRequest request, CancellationToken token) =>
            Task.FromResult(Available ? new VoiceModelIdentity(Model, Revision) : null);
        public Task<SpeechResult> GenerateAsync(SpeechRequest request, CancellationToken token)
        {
            if (!Available)
                throw new VoiceFailure("model_missing");
            return Task.FromResult(new SpeechResult(ReturnedVoice ?? request.VoiceId, "qwen3-tts", [(byte)++Calls],
                1, 1, null, null, Model: Model, Revision: ReturnedRevision ?? Revision));
        }
        public Task<IReadOnlyList<VoiceProfile>> ListAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyList<VoiceProfile>>([]);
        public Task<VoiceCapabilities> CapabilitiesAsync(CancellationToken token) =>
            Task.FromResult(new VoiceCapabilities("test", ["CPU"], 8000, false));
        public Task LoadAsync(string voiceId, VoiceMode mode, CancellationToken token) => Task.CompletedTask;
        public Task UnloadAsync(CancellationToken token) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class PlaybackRecorder : IAudioOutput
    {
        public int Played { get; private set; }
        public IReadOnlyList<AudioDevice> GetDevices() => [];
        public byte[] Process(byte[] wav, AudioSettings settings, CancellationToken token) => wav;
        public Task<AudioDevice> PlayAsync(byte[] wav, string device, CancellationToken token)
        {
            Played++;
            return Task.FromResult(new AudioDevice(device, "Test"));
        }
    }
}
