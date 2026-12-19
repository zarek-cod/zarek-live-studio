namespace Zarek.Live.Core;

public sealed record CharacterVoiceEntry(string Id, string Name, string Franchise, string Category, string Status,
    string Locale, string Engine, string Gender, string Description, long Size, string Quality, bool Gpu,
    bool Installed, bool Playable, bool Downloadable, bool ExportAllowed, string BaseVoiceId, string[] Aliases,
    DateTimeOffset? InstalledAt, string License, string Author, string Version, string Character, string Source = "");

public sealed record CharacterVoiceMetadata(string Name, string Character, string Franchise, string Category,
    string Author, string License, string Description, bool ExportAllowed);

public sealed record CharacterVoiceSettings(AudioSettings Audio, VoiceMode Mode = VoiceMode.Auto, string BaseVoiceId = "")
{
    public CharacterVoiceSettings Validated() => this with
    {
        Audio = (Audio ?? new()).Validated(),
        Mode = Enum.IsDefined(Mode) ? Mode : VoiceMode.Auto,
        BaseVoiceId = BaseVoiceId is { Length: <= 80 } ? BaseVoiceId : ""
    };
}
