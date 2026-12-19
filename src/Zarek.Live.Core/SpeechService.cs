using System.Threading.Channels;

namespace Zarek.Live.Core;

public sealed class SpeechService : ISpeechService
{
    private sealed record Job(Func<CancellationToken, Task> Work, CancellationToken Token);
    private sealed record CacheKey(string Text, string Voice, string BaseVoice, VoiceModelIdentity? Model,
        VoiceMode Mode, int Volume, double Speed, int Pitch, bool Normalize);
    private const int CacheBytes = 24 * 1024 * 1024;
    private readonly Channel<Job> queue = Channel.CreateBounded<Job>(new BoundedChannelOptions(8)
        { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
    private readonly CancellationTokenSource shutdown = new();
    private readonly LinkedList<(CacheKey Key, SpeechResult Result)> cache = new();
    private int bytes;
    private readonly Task worker;
    private readonly IVoiceEngine engine;
    private readonly IAudioOutput audio;

    public SpeechService(IVoiceEngine engine, IAudioOutput audio)
    {
        this.engine = engine;
        this.audio = audio;
        worker = Task.Run(Consume);
    }

    public Task<SpeechResult> SpeakAsync(SpeechRequest request, bool play, IProgress<VoiceEngineStatus>? status,
        CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(request.Text))
            throw new VoiceFailure("empty_text");
        if (request.Text.Length > 8000)
            throw new VoiceFailure("text_too_long");
        if (string.IsNullOrEmpty(request.VoiceId) || request.VoiceId.Length > 80)
            throw new VoiceFailure("voice_unknown");

        var valid = request with { Audio = request.Audio.Validated() };
        status?.Report(VoiceEngineStatus.Queued);
        return Enqueue(async active =>
        {
            SpeechResult result;
            try
            {
                status?.Report(VoiceEngineStatus.Generating);
                result = await Generate(valid, active).ConfigureAwait(false);
                if (play)
                {
                    status?.Report(VoiceEngineStatus.Playing);
                    result = result with { Device = await audio.PlayAsync(result.Wav, valid.Audio.Device, active)
                        .ConfigureAwait(false) };
                }
                status?.Report(VoiceEngineStatus.Ready);
                return result;
            }
            catch (OperationCanceledException)
            {
                status?.Report(VoiceEngineStatus.Cancelled);
                throw;
            }
            catch
            {
                status?.Report(VoiceEngineStatus.Failed);
                throw;
            }
        }, token);
    }

    public Task<AudioDevice> ReplayAsync(byte[] wav, string device, CancellationToken token) =>
        Enqueue(active => audio.PlayAsync(wav, device, active), token);

    private async Task<SpeechResult> Generate(SpeechRequest request, CancellationToken token)
    {
        var cacheable = !request.VoiceId.StartsWith("preview.", StringComparison.Ordinal) &&
            !request.VoiceId.StartsWith("custom.", StringComparison.Ordinal);
        VoiceModelIdentity? model = null;
        if (cacheable && engine is IVoiceModelIdentitySource resolver)
        {
            try { model = await resolver.IdentifyAsync(request, token).ConfigureAwait(false); }
            catch (VoiceFailure) { }
            cacheable = model is not null;
        }
        var key = new CacheKey(request.Text, request.VoiceId, request.BaseVoiceId, model,
            request.Mode, request.Audio.Volume, request.Audio.Speed,
            request.Audio.Pitch, request.Audio.Normalize);
        for (var node = cacheable ? cache.First : null; node is not null; node = node.Next)
        {
            if (node.Value.Key != key) continue;
            cache.Remove(node);
            cache.AddFirst(node);
            return node.Value.Result with
            {
                Cached = true, SynthesisMs = 0, LoadMs = null, FirstChunkMs = null, ConversionMs = null
            };
        }

        SpeechResult result;
        var expectedVoice = request.VoiceId;
        try { result = await engine.GenerateAsync(request, token).ConfigureAwait(false); }
        catch (VoiceFailure error) when (MayFallback(request, error))
        {
            var voices = await engine.ListAsync(token).ConfigureAwait(false);
            var alternate = voices.FirstOrDefault(voice => voice.Engine == request.Fallback && voice.Installed);
            if (alternate is null) throw;

            var mode = request.Mode == VoiceMode.Gpu || request.Mode == VoiceMode.Quality && !alternate.HighQuality
                ? VoiceMode.Auto : request.Mode;
            expectedVoice = alternate.Id;
            result = await engine.GenerateAsync(request with { VoiceId = alternate.Id, Mode = mode, BaseVoiceId = "" }, token)
                .ConfigureAwait(false);
        }
        if (result.VoiceId != expectedVoice || expectedVoice == request.VoiceId && model is not null &&
            (model.Model != result.Model || model.Revision != result.Revision))
            throw new VoiceFailure("voice_mismatch");
        var audioSettings = result.Engine == "rvc" ? request.Audio with { Pitch = 0 } : request.Audio;
        var data = audio.Process(result.Wav, audioSettings, token);
        result = result with { Wav = data };

        // A temporary failure should not turn the alternate voice into a cached answer for the preferred voice.
        if (cacheable && result.VoiceId == request.VoiceId && data.Length <= CacheBytes)
        {
            while (bytes + data.Length > CacheBytes || cache.Count >= 32)
            {
                bytes -= cache.Last!.Value.Result.Wav.Length;
                cache.RemoveLast();
            }
            cache.AddFirst((key, result));
            bytes += data.Length;
        }
        return result;
    }

    private static bool MayFallback(SpeechRequest request, VoiceFailure error) =>
        request.Fallback is "kokoro" or "piper" &&
        !request.VoiceId.StartsWith(request.Fallback + ".", StringComparison.Ordinal) &&
        error.Code is "model_missing" or "model_corrupt" or "engine_missing" or "engine_failed" or "piper_failed"
            or "process_exited" or "timeout";

    private Task<T> Enqueue<T>(Func<CancellationToken, Task<T>> action, CancellationToken caller)
    {
        caller.ThrowIfCancellationRequested();
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!queue.Writer.TryWrite(new Job(async token =>
            {
                try
                {
                    token.ThrowIfCancellationRequested();
                    completion.TrySetResult(await action(token).ConfigureAwait(false));
                }
                catch (OperationCanceledException error) { completion.TrySetCanceled(error.CancellationToken); }
                catch (Exception error) { completion.TrySetException(error); }
            }, caller)))
            throw new VoiceFailure("queue_full");
        return completion.Task.WaitAsync(caller);
    }

    private async Task Consume()
    {
        await foreach (var job in queue.Reader.ReadAllAsync())
        {
            using var active = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token, job.Token);
            await job.Work(active.Token).ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        queue.Writer.TryComplete();
        await shutdown.CancelAsync().ConfigureAwait(false);
        await worker.ConfigureAwait(false);
        await engine.DisposeAsync().ConfigureAwait(false);
        cache.Clear();
        shutdown.Dispose();
    }
}
