using System.Buffers.Binary;
using System.Diagnostics;
using Zarek.Live.Core;

namespace Zarek.Live.Infrastructure;

public sealed class CharacterVoiceEngine(IVoiceEngine natural, CharacterVoiceLibrary library) : IVoiceEngine, IVoiceModelIdentitySource
{
    public async Task<IReadOnlyList<VoiceProfile>> ListAsync(CancellationToken token)
    {
        var voices = await natural.ListAsync(token).ConfigureAwait(false);
        var profiles = voices.ToDictionary(voice => voice.Id, StringComparer.Ordinal);
        var entries = library.List().Where(entry => entry.BaseVoiceId.Length > 0);
        if (library.PreviewEntry is { } preview)
            entries = entries.Append(preview);
        return voices.Concat(entries.Select(entry =>
        {
            if (!profiles.TryGetValue(entry.BaseVoiceId, out var basis))
                return null;
            return basis with
            {
                Id = entry.Id, Name = entry.Name, Engine = entry.Engine, Description = entry.Description,
                License = entry.License, Installed = basis.Installed && entry.Installed
            };
        }).OfType<VoiceProfile>()).ToArray();
    }

    public Task<VoiceCapabilities> CapabilitiesAsync(CancellationToken token) => natural.CapabilitiesAsync(token);

    public Task<VoiceModelIdentity?> IdentifyAsync(SpeechRequest request, CancellationToken token)
    {
        if (natural is not IVoiceModelIdentitySource source)
            return Task.FromResult<VoiceModelIdentity?>(null);
        if (library.IsManaged(request.VoiceId))
            request = request with { VoiceId = library.Resolve(request.VoiceId, request.BaseVoiceId).Base.Id, BaseVoiceId = "" };
        return source.IdentifyAsync(request, token);
    }

    public Task LoadAsync(string voiceId, VoiceMode mode, CancellationToken token) =>
        natural.LoadAsync(library.IsManaged(voiceId) ? library.Resolve(voiceId).Base.Id : voiceId, mode, token);

    public Task UnloadAsync(CancellationToken token) => natural.UnloadAsync(token);
    public ValueTask DisposeAsync() => natural.DisposeAsync();

    public async Task<SpeechResult> GenerateAsync(SpeechRequest request, CancellationToken token)
    {
        if (!library.IsManaged(request.VoiceId))
            return await natural.GenerateAsync(request, token).ConfigureAwait(false);

        var (entry, basis, effect) = library.Resolve(request.VoiceId, request.BaseVoiceId);
        var speech = await natural.GenerateAsync(request with { VoiceId = basis.Id, BaseVoiceId = "" }, token).ConfigureAwait(false);
        var timer = Stopwatch.StartNew();
        var audio = CharacterEffects.Apply(speech.Wav, effect, token);
        return speech with { VoiceId = request.VoiceId, Engine = entry.Engine, Wav = audio,
            ConversionMs = timer.Elapsed.TotalMilliseconds };
    }
}

internal static class CharacterEffects
{
    public static byte[] Apply(byte[] data, string effect, CancellationToken token)
    {
        if (effect == "clean")
            return data;
        var (offset, length, rate) = ReadPcm(data);
        var copy = (byte[])data.Clone();
        var input = data.AsSpan(offset, length);
        var output = copy.AsSpan(offset, length);
        var echoOffset = rate * 62 / 1000 * 2;
        double previous = 0;
        double high = 0;
        for (var index = 0; index < input.Length; index += 2)
        {
            if ((index & 8191) == 0)
                token.ThrowIfCancellationRequested();
            var sample = BinaryPrimitives.ReadInt16LittleEndian(input[index..]);
            double value = sample;
            switch (effect)
            {
                case "cinematic":
                    value = sample * 0.85 + (index >= echoOffset
                        ? BinaryPrimitives.ReadInt16LittleEndian(input[(index - echoOffset)..]) * 0.24 : 0);
                    break;
                case "robot":
                    value = sample * (0.52 + 0.43 * Math.Cos(index * Math.PI * 64 / rate));
                    break;
                case "radio":
                    high = 0.92 * (high + sample - previous);
                    value = Math.Clamp(high * 2, -18500, 18500);
                    previous = sample;
                    break;
            }
            BinaryPrimitives.WriteInt16LittleEndian(output[index..], (short)Math.Clamp(value, short.MinValue, short.MaxValue));
        }
        return copy;
    }

    private static (int Offset, int Length, int Rate) ReadPcm(ReadOnlySpan<byte> data)
    {
        if (data.Length is < 44 or > 32 * 1024 * 1024 ||
            !data[..4].SequenceEqual("RIFF"u8) || !data.Slice(8, 4).SequenceEqual("WAVE"u8))
            throw new VoiceFailure("audio_invalid");
        var rate = 0;
        for (var position = 12; position <= data.Length - 8;)
        {
            var tag = data.Slice(position, 4);
            var length = BinaryPrimitives.ReadInt32LittleEndian(data[(position + 4)..]);
            var start = position + 8;
            if (length < 0 || length > data.Length - start)
                throw new VoiceFailure("audio_invalid");
            if (tag.SequenceEqual("fmt "u8) && length >= 16)
            {
                var format = data.Slice(start, length);
                if (BinaryPrimitives.ReadUInt16LittleEndian(format) != 1 ||
                    BinaryPrimitives.ReadUInt16LittleEndian(format[2..]) != 1 ||
                    BinaryPrimitives.ReadUInt16LittleEndian(format[14..]) != 16)
                    throw new VoiceFailure("audio_invalid");
                rate = BinaryPrimitives.ReadInt32LittleEndian(format[4..]);
            }
            if (tag.SequenceEqual("data"u8) && rate is >= 8000 and <= 96000 && length > 0 && (length & 1) == 0)
                return (start, length, rate);
            position = start + length + (length & 1);
        }
        throw new VoiceFailure("audio_invalid");
    }
}
