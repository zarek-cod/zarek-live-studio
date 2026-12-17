using System.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NAudio.Wave;
using Zarek.Live.Audio;
using Zarek.Live.Core;
using Zarek.Live.Infrastructure;

namespace Zarek.Live.Tests;

[TestClass]
[DoNotParallelize]
public sealed class VoiceTests
{
    private static CancellationTokenSource Deadline() => new(TimeSpan.FromSeconds(100));
    private static SpeechRequest Sample(string voice = "kokoro.ef_dora", string text = "¡Hola! ¿Cómo estás, señor Muñoz? 👋") =>
        new(text, voice, new(75, 1, 0, "", true));

    [TestMethod]
    public void ClampsParametersAndKeepsNaturalDefaults()
    {
        var audio = new AudioSettings(999, double.NaN, -100, new string('x', 513)).Validated();
        Assert.AreEqual(new AudioSettings(100, 1, -12, "", true), audio);
        Assert.AreEqual(.75, new AudioSettings(Speed: .15).Validated().Speed);
    }

    [TestMethod]
    public async Task MigratesV1ConnectionAndSavesVoicePreferences()
    {
        var folder = Directory.CreateTempSubdirectory("zarek-migration-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "preferences.json"),
                """{"version":1,"username":"canal","mode":"real","connection":{"autoReconnect":false,"maxRetries":2}}""");
            var store = new SettingsStore(folder.FullName);
            var (old, recovered) = await store.LoadAsync();
            Assert.IsFalse(recovered);
            Assert.AreEqual(2, old.Version);
            Assert.AreEqual("canal", old.Username);
            Assert.AreEqual(Origin.Real, old.Mode);
            Assert.IsFalse(old.Connection!.AutoReconnect);
            await store.SaveAsync(old with { Voice = new("piper", "piper.ald", new(35, 1.3, 4, "device", false),
                VoiceMode.Gaming, true, "kokoro", ["piper.ald"]) });
            var (saved, _) = await store.LoadAsync();
            Assert.AreEqual(old.Connection, saved.Connection);
            Assert.AreEqual("piper.ald", saved.Voice!.Voice);
            Assert.AreEqual(new AudioSettings(35, 1.3, 4, "device", false), saved.Voice.Audio);
            CollectionAssert.AreEqual(new[] { "piper.ald" }, saved.Voice.Favorites);
        }
        finally { folder.Delete(true); }
    }

    [TestMethod]
    public async Task CachesExactParametersAndInvalidatesOnChange()
    {
        var engine = new FakeEngine();
        var device = new FakeAudio();
        await using var service = new SpeechService(engine, device);
        using var deadline = Deadline();
        var request = Sample();
        Assert.IsFalse((await service.SpeakAsync(request, false, null, deadline.Token)).Cached);
        Assert.IsTrue((await service.SpeakAsync(request, false, null, deadline.Token)).Cached);
        Assert.IsFalse((await service.SpeakAsync(request with { Audio = new(Speed: 1.2, Pitch: 4) },
            false, null, deadline.Token)).Cached);
        Assert.AreEqual(2, engine.Calls);
        Assert.ThrowsExactly<VoiceFailure>(() => service.SpeakAsync(request with { Text = " " }, false, null, deadline.Token));
        Assert.ThrowsExactly<VoiceFailure>(() => service.SpeakAsync(request with { Text = new string('a', 8001) },
            false, null, deadline.Token));
    }

    [TestMethod]
    public async Task FallsBackToInstalledVoiceAndDoesNotCacheFailure()
    {
        var engine = new FakeEngine { FailPreferred = true };
        await using var service = new SpeechService(engine, new FakeAudio());
        using var deadline = Deadline();
        var request = Sample() with { Fallback = "piper" };
        Assert.AreEqual("piper.ald", (await service.SpeakAsync(request, false, null, deadline.Token)).VoiceId);
        engine.FailPreferred = false;
        Assert.AreEqual("kokoro.ef_dora", (await service.SpeakAsync(request, false, null, deadline.Token)).VoiceId);
    }

    [TestMethod]
    public async Task QueueRejectsOverflowAndStopsPendingWork()
    {
        var block = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var engine = new FakeEngine { BeforeReturn = async token => { started.TrySetResult(); await block.Task.WaitAsync(token); } };
        await using var service = new SpeechService(engine, new FakeAudio());
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var first = service.SpeakAsync(Sample(), false, null, timeout.Token);
        await started.Task.WaitAsync(timeout.Token);
        var queued = Enumerable.Range(0, 8).Select(i => service.SpeakAsync(Sample(text: $"Prueba {i}."), false, null, timeout.Token)).ToArray();
        var error = Assert.ThrowsExactly<VoiceFailure>(() => service.SpeakAsync(Sample(), false, null, timeout.Token));
        Assert.AreEqual("queue_full", error.Code);
        await timeout.CancelAsync();
        try { await Task.WhenAll(queued.Append(first)); Assert.Fail("Las solicitudes debían cancelarse."); }
        catch (OperationCanceledException) { }
    }

    [TestMethod]
    public void AudioProcessingChangesPitchWithoutChangingLengthAndSupportsMute()
    {
        var data = Tone();
        var audio = new WindowsAudioOutput();
        using var original = new WaveFileReader(new MemoryStream(data));
        byte[] shifted = audio.Process(data, new(100, 1, 7, "", false), CancellationToken.None);
        using var processed = new WaveFileReader(new MemoryStream(shifted));
        Assert.AreEqual(original.SampleCount, processed.SampleCount);
        Assert.IsFalse(data.SequenceEqual(shifted));
        using var muted = new WaveFileReader(new MemoryStream(audio.Process(data, new(0), CancellationToken.None)));
        var payload = new byte[(int)muted.Length];
        muted.ReadExactly(payload);
        Assert.IsTrue(payload.All(b => b == 0));
    }

    [TestMethod]
    [TestCategory("VoiceIntegration")]
    public async Task VoiceCatalogAndRealSpanishWavAcrossEngines()
    {
        Enabled();
        await using var engine = new PythonVoiceEngine();
        using var deadline = Deadline();
        var high = await engine.CapabilitiesAsync(deadline.Token);
        CollectionAssert.Contains(high.Providers, "CPU");
        var voices = await engine.ListAsync(deadline.Token);
        Assert.IsTrue(voices.Count(voice => voice.Installed) >= 6);
        Assert.IsTrue(voices.Any(v => v.Locale == "es-MX" && v.Installed));
        foreach (var voice in new[] { "kokoro.ef_dora", "kokoro.em_alex", "piper.ald", "piper.sharvard_f" })
        {
            var result = await engine.GenerateAsync(Sample(voice), deadline.Token);
            Assert.AreEqual(voice.Split('.')[0], result.Engine);
            using var wav = new WaveFileReader(new MemoryStream(result.Wav));
            Assert.AreEqual(1, wav.WaveFormat.Channels);
            Assert.AreEqual(16, wav.WaveFormat.BitsPerSample);
            Assert.IsGreaterThan(0.25, result.DurationSeconds);
            Assert.AreEqual(wav.TotalTime.TotalSeconds, result.DurationSeconds, 0.002);
            var payload = new byte[(int)wav.Length];
            wav.ReadExactly(payload);
            Assert.IsTrue(payload.Any(value => value != 0));
        }
    }

    [TestMethod]
    [TestCategory("VoiceIntegration")]
    public async Task CancelsSynthesisThenRecoversAndUnloadsVoice()
    {
        Enabled();
        await using var engine = new PythonVoiceEngine();
        using var deadline = Deadline();
        await engine.LoadAsync("kokoro.ef_dora", VoiceMode.Auto, deadline.Token);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
        Task<SpeechResult> active = engine.GenerateAsync(
            Sample(text: string.Concat(Enumerable.Repeat("Una prueba larga de cancelación. ", 170))), stop.Token);
        await Task.Delay(80, deadline.Token);
        await stop.CancelAsync();
        try { await active; Assert.Fail("Faltó cancelar la síntesis."); }
        catch (OperationCanceledException) { }
        await engine.UnloadAsync(deadline.Token);
        var restored = await engine.GenerateAsync(Sample(text: "Hola."), deadline.Token);
        Assert.IsGreaterThan(0d, restored.LoadMs ?? 0);
    }

    [TestMethod]
    [TestCategory("VoiceIntegration")]
    public async Task MissingModelsReportErrorWithoutBreakingCatalog()
    {
        Enabled();
        var folder = Directory.CreateTempSubdirectory("zarek-missing-");
        try
        {
            await using var engine = new PythonVoiceEngine(modelsPath: folder.FullName);
            using var deadline = Deadline();
            Assert.IsTrue((await engine.ListAsync(deadline.Token)).All(voice => !voice.Installed));
            var fault = await Assert.ThrowsExactlyAsync<VoiceFailure>(
                () => engine.GenerateAsync(Sample(), deadline.Token));
            Assert.AreEqual("model_missing", fault.Code);
        }
        finally { folder.Delete(true); }
    }

    [TestMethod]
    [TestCategory("VoiceIntegration")]
    public async Task DetectsWorkerExitAndRestartsOnTheNextRequest()
    {
        Enabled();
        var folder = Directory.CreateTempSubdirectory("zarek-voice-crash-");
        try
        {
            var entry = Path.Combine(folder.FullName, "voice.py");
            var marker = Path.Combine(folder.FullName, "first");
            var manifest = Path.Combine(folder.FullName, "empty.json");
            await File.WriteAllTextAsync(manifest, "{}");
            await File.WriteAllTextAsync(entry, """
                import json, sys
                from pathlib import Path
                marker=Path(sys.argv[0]).with_name("first")
                if not marker.exists():
                    marker.touch()
                    raise SystemExit(44)
                for line in sys.stdin:
                    p=json.loads(line)
                    result={"python":"3.12","providers":["CPU"],"maxText":8000,"highQuality":False}
                    print(json.dumps({"v":1,"id":p["id"],"ok":True,"result":result}),flush=True)
                    if p["op"] == "shutdown": break
                """);
            Assert.IsFalse(File.Exists(marker));
            await using var engine = new PythonVoiceEngine(servicePath: entry, manifestPath: manifest);
            using var deadline = Deadline();
            var fault = await Assert.ThrowsExactlyAsync<VoiceFailure>(() => engine.CapabilitiesAsync(deadline.Token));
            Assert.AreEqual("process_exited", fault.Code);
            Assert.AreEqual("3.12", (await engine.CapabilitiesAsync(deadline.Token)).Python);
        }
        finally { folder.Delete(true); }
    }

    [TestMethod]
    [TestCategory("VoiceIntegration")]
    public async Task EnumeratesWindowsAudioAndStopsActivePlayback()
    {
        Enabled();
        var output = new WindowsAudioOutput();
        var devices = output.GetDevices();
        Assert.AreEqual("", devices[0].Id);
        if (devices.Count < 2) Assert.Inconclusive("Windows no tiene dispositivos de reproducción activos.");
        using var cancellation = new CancellationTokenSource();
        var task = Task.Run(() => output.PlayAsync(output.Process(Tone(), new(8), cancellation.Token),
            devices[1].Id, cancellation.Token));
        await Task.Delay(300);
        await cancellation.CancelAsync();
        try { await task; Assert.Fail("La reproducción terminó antes de la parada."); }
        catch (OperationCanceledException) { }
    }

    private static void Enabled()
    {
        if (Environment.GetEnvironmentVariable("ZAREK_VOICE_TEST") != "1")
            Assert.Inconclusive("Ejecuta scripts/test-voice.ps1 con los modelos preparados.");
    }

    private static byte[] Tone()
    {
        using var memory = new MemoryStream();
        using (var writer = new WaveFileWriter(memory, new WaveFormat(24000, 16, 1)))
            for (var i = 0; i < 48000; i++)
                writer.WriteSample((float)(0.125 * Math.Sin(2 * Math.PI * 440 * i / 24000)));
        return memory.ToArray();
    }

    private sealed class FakeEngine : IVoiceEngine
    {
        public int Calls;
        public bool FailPreferred;
        public Func<CancellationToken, Task>? BeforeReturn;
        public async Task<SpeechResult> GenerateAsync(SpeechRequest request, CancellationToken token)
        {
            Calls++;
            if (BeforeReturn is not null) await BeforeReturn(token);
            if (FailPreferred && request.VoiceId.StartsWith("kokoro", StringComparison.Ordinal))
                throw new VoiceFailure("model_missing");
            return new(request.VoiceId, request.VoiceId.Split('.')[0], [1, 2, 3], 1, 15, null, null);
        }
        public Task<IReadOnlyList<VoiceProfile>> ListAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyList<VoiceProfile>>([new("piper.ald", "piper", "Ald", "es-MX", "", "",
                22050, "", "", "", 1, "", true, false)]);
        public Task<VoiceCapabilities> CapabilitiesAsync(CancellationToken token) =>
            Task.FromResult(new VoiceCapabilities("3.12", ["CPU"], 8000, false));
        public Task LoadAsync(string voiceId, VoiceMode mode, CancellationToken token) => Task.CompletedTask;
        public Task UnloadAsync(CancellationToken token) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeAudio : IAudioOutput
    {
        public IReadOnlyList<AudioDevice> GetDevices() => [new("", "Default")];
        public byte[] Process(byte[] wav, AudioSettings settings, CancellationToken token) => wav;
        public Task<AudioDevice> PlayAsync(byte[] wav, string device, CancellationToken token) =>
            Task.FromResult(new AudioDevice(device, "Default"));
    }
}
