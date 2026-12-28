namespace Zarek.Live.Core;

public enum VoiceMode { Auto, Cpu, Gpu, Gaming, Quality }
public enum VoiceEngineStatus { Ready, Queued, Loading, Generating, Playing, Cancelled, Failed }

public sealed record VoiceCapabilities(string Python, string[] Providers, int MaxText, bool HighQuality);
public sealed record VoiceProfile(string Id, string Engine, string Name, string Locale, string Gender, string Description,
    int SampleRate, string License, string Source, string Model, long Size, string Sha256, bool Installed, bool HighQuality,
    string Revision = "", string[]? Providers = null)
{
    public string Label => $"{Name} · {Locale}" + (Installed ? "" : " · modelo pendiente");
}

public sealed record AudioDevice(string Id, string Name)
{
    public override string ToString() => Name;
}
public sealed record AudioSettings(int Volume = 80, double Speed = 1, int Pitch = 0,
    string Device = "", bool Normalize = true)
{
    public AudioSettings Validated() => this with
    {
        Volume = Math.Clamp(Volume, 0, 100),
        Speed = Math.Clamp(double.IsFinite(Speed) ? Speed : 1, 0.75, 2),
        Pitch = Math.Clamp(Pitch, -12, 12),
        Device = Device is { Length: <= 512 } ? Device : ""
    };
}

public sealed record VoiceSettings(string Engine = "kokoro", string Voice = "kokoro.ef_dora",
    AudioSettings? Audio = null, VoiceMode Mode = VoiceMode.Auto, bool Preload = false,
    string Fallback = "piper", string[]? Favorites = null,
    Dictionary<string, CharacterVoiceSettings>? CharacterProfiles = null, string CharacterStorage = "",
    bool EnableLiveFallback = false, string SelectedVoice = "", string LiveRvcVoice = "", bool LiveRvcEnabled = false)
{
    public VoiceSettings Validated() => this with
    {
        Engine = Engine is "kokoro" or "piper" or "original" or "custom" or "qwen3-tts" or "rvc" ? Engine : "kokoro",
        Voice = Voice is { Length: > 0 and <= 80 } ? Voice : "kokoro.ef_dora",
        Audio = (Audio ?? new()).Validated(),
        Mode = Enum.IsDefined(Mode) ? Mode : VoiceMode.Auto,
        Fallback = Fallback is "kokoro" or "piper" ? Fallback : "",
        Favorites = (Favorites ?? []).Where(value => value is { Length: > 0 and <= 80 })
            .Distinct(StringComparer.Ordinal).Take(512).ToArray(),
        CharacterProfiles = ValidateProfiles(CharacterProfiles),
        CharacterStorage = CharacterStorage is { Length: <= 512 } ? CharacterStorage : "",
        SelectedVoice = SelectedVoice is { Length: <= 80 } ? SelectedVoice : "",
        LiveRvcVoice = IsRvcId(LiveRvcVoice) ? LiveRvcVoice : "",
        LiveRvcEnabled = LiveRvcEnabled && IsRvcId(LiveRvcVoice)
    };

    private static bool IsRvcId(string? value) =>
        value is { Length: > 4 and <= 80 } && value.StartsWith("rvc.", StringComparison.Ordinal);

    private static Dictionary<string, CharacterVoiceSettings>? ValidateProfiles(Dictionary<string, CharacterVoiceSettings>? profiles)
    {
        if (profiles is null || profiles.Count == 0)
            return null;
        var valid = profiles.Where(pair => pair.Key is { Length: > 0 and <= 80 } && pair.Value is not null)
            .Take(512).ToDictionary(pair => pair.Key, pair => pair.Value.Validated(), StringComparer.Ordinal);
        return valid.Count == 0 ? null : valid;
    }
}

public sealed record SpeechRequest(string Text, string VoiceId, AudioSettings Audio, VoiceMode Mode = VoiceMode.Auto,
    string Fallback = "", string BaseVoiceId = "");
public sealed record SpeechResult(string VoiceId, string Engine, byte[] Wav, double DurationSeconds,
    double SynthesisMs, double? LoadMs, double? FirstChunkMs, bool Cached = false, AudioDevice? Device = null,
    double? ConversionMs = null, string Provider = "", string Model = "", string Revision = "");

public sealed record VoiceModelIdentity(string Model, string Revision);

public interface IVoiceModelIdentitySource
{
    Task<VoiceModelIdentity?> IdentifyAsync(SpeechRequest request, CancellationToken token);
}

public interface IVoiceCatalog
{
    Task<IReadOnlyList<VoiceProfile>> ListAsync(CancellationToken token);
    Task<VoiceCapabilities> CapabilitiesAsync(CancellationToken token);
}

public interface IVoiceEngine : IAsyncDisposable, IVoiceCatalog
{
    Task<SpeechResult> GenerateAsync(SpeechRequest request, CancellationToken token);
    Task LoadAsync(string voiceId, VoiceMode mode, CancellationToken token);
    Task UnloadAsync(CancellationToken token);
}

public interface IAudioOutput
{
    IReadOnlyList<AudioDevice> GetDevices();
    byte[] Process(byte[] wav, AudioSettings settings, CancellationToken token);
    Task<AudioDevice> PlayAsync(byte[] wav, string device, CancellationToken token);
}

public interface ISpeechService : IAsyncDisposable
{
    Task<SpeechResult> SpeakAsync(SpeechRequest request, bool play, IProgress<VoiceEngineStatus>? status,
        CancellationToken token);
    Task<AudioDevice> ReplayAsync(byte[] wav, string device, CancellationToken token);
}

public sealed class VoiceFailure(string code) : Exception(code)
{
    public string Code { get; } = code;
}
