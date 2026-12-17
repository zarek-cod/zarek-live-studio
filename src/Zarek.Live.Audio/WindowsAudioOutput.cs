using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Zarek.Live.Core;

namespace Zarek.Live.Audio;

public sealed class WindowsAudioOutput : IAudioOutput
{
    public IReadOnlyList<AudioDevice> GetDevices()
    {
        using var enumerator = new MMDeviceEnumerator();
        var collection = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
        var list = new List<AudioDevice> { new("", "Predeterminado de Windows") };
        foreach (var device in collection)
        {
            using (device)
                list.Add(new(device.ID, device.FriendlyName));
        }
        return list;
    }

    public byte[] Process(byte[] wav, AudioSettings settings, CancellationToken token)
    {
        using var reader = new WaveFileReader(new MemoryStream(wav, writable: false));
        if (reader.WaveFormat.Channels != 1 || reader.WaveFormat.BitsPerSample != 16)
            throw new VoiceFailure("audio_invalid");

        var audio = settings.Validated();
        var samples = reader.ToSampleProvider();
        if (audio.Pitch != 0)
            samples = new SmbPitchShiftingSampleProvider(samples)
            {
                PitchFactor = (float)Math.Pow(2, audio.Pitch / 12d)
            };

        var signal = new float[checked((int)reader.SampleCount)];
        int offset = 0;
        float peak = 0;
        while (offset < signal.Length)
        {
            token.ThrowIfCancellationRequested();
            var count = samples.Read(signal, offset, Math.Min(4096, signal.Length - offset));
            if (count == 0) break;
            for (var i = offset; i < offset + count; i++)
                peak = Math.Max(peak, Math.Abs(signal[i]));
            offset += count;
        }

        var gain = audio.Volume / 100f;
        if (audio.Normalize && peak > 0.001f)
            gain *= Math.Min(4, 0.85f / peak);
        if (peak > 0 && peak * gain > 0.98f)
            gain = 0.98f / peak;

        using var output = new MemoryStream(wav.Length);
        using (var writer = new WaveFileWriter(output, reader.WaveFormat))
        {
            var pcm = new byte[8192];
            for (var i = 0; i < offset;)
            {
                token.ThrowIfCancellationRequested();
                var block = Math.Min(pcm.Length / 2, offset - i);
                for (var j = 0; j < block; j++)
                {
                    var sample = (short)Math.Round(Math.Clamp(signal[i + j] * gain, -1f, 1f) * short.MaxValue);
                    pcm[j * 2] = (byte)sample;
                    pcm[j * 2 + 1] = (byte)(sample >> 8);
                }
                writer.Write(pcm, 0, block * 2);
                i += block;
            }
        }
        return output.ToArray();
    }

    public async Task<AudioDevice> PlayAsync(byte[] wav, string device, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var endpoint = OpenEndpoint(enumerator, device);
            using var reader = new WaveFileReader(new MemoryStream(wav, writable: false));
            using var output = new WasapiOut(endpoint, AudioClientShareMode.Shared, true, 60);
            var stopped = new TaskCompletionSource<StoppedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
            output.PlaybackStopped += (_, args) => stopped.TrySetResult(args);
            output.Init(reader);
            token.ThrowIfCancellationRequested();
            output.Play();
            using var cancel = token.Register(() =>
            {
                try { output.Stop(); }
                catch (InvalidOperationException) { }
                catch (COMException) { }
            });
            var completed = await stopped.Task.WaitAsync(TimeSpan.FromSeconds(reader.TotalTime.TotalSeconds + 5), token)
                .ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (completed.Exception is not null)
                throw new VoiceFailure("output_lost");
            return new(endpoint.ID, endpoint.FriendlyName);
        }
        catch (Exception error) when (error is COMException or InvalidOperationException or TimeoutException)
        {
            throw new VoiceFailure("output_lost");
        }
    }

    private static MMDevice OpenEndpoint(MMDeviceEnumerator enumerator, string device)
    {
        if (device.Length != 0)
        {
            try
            {
                var selected = enumerator.GetDevice(device);
                if (selected.State == DeviceState.Active) return selected;
                selected.Dispose();
            }
            catch (COMException) { }
        }
        return enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
    }
}
