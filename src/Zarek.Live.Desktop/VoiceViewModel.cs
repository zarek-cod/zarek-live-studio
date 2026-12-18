using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Zarek.Live.Core;
using Zarek.Live.Infrastructure;

namespace Zarek.Live.Desktop;

public sealed class VoiceViewModel : INotifyPropertyChanged, IAsyncDisposable
{
    private readonly IVoiceEngine engine;
    private readonly ISpeechService service;
    private readonly IAudioOutput output;
    private readonly HashSet<string> favorites = [];
    private readonly Dictionary<string, CharacterVoiceSettings> profiles;
    private readonly string[] supportedBases;
    private readonly CancellationTokenSource lifetime = new();
    private IReadOnlyList<VoiceProfile> voices = [];
    private Task? initialLoad;
    private Task? operation;
    private CancellationTokenSource? active;
    private SpeechResult? result;
    private bool canExport;
    private VoiceProfile? selected;
    private string defaultVoice;
    private string defaultEngine;
    private AudioSettings defaults;
    private VoiceMode defaultMode;
    private string baseVoice = "";
    private AudioDevice? device;
    private string preferredDevice = "";
    private IReadOnlyList<AudioDevice> devices = [];
    private IReadOnlyList<Choice<VoiceMode>> modes = [];
    private Choice<VoiceMode>? mode;
    private int volume;
    private double speed;
    private int pitch;
    private bool normalize;
    private bool preload;
    private bool highQuality;
    private bool cuda;
    private bool loading;
    private bool closing;
    private string fallback;
    private string? sample;
    private string text = "Hola, soy Zarek. Bienvenidos a todos al directo. Muchas gracias por acompañarme.";
    private string state = "Listo para cargar";
    private string detail = "";
    private string error = "";
    private string runtime = "";
    private string lastEngine = "—";
    private string actualDevice = "—";

    public VoiceViewModel(IVoiceEngine engine, ISpeechService service, IAudioOutput output, VoiceSettings? preferences,
        CharacterVoiceLibrary? library = null)
    {
        this.engine = engine;
        this.service = service;
        this.output = output;
        var settings = (preferences ?? new()).Validated();
        defaultVoice = settings.Voice;
        defaultEngine = settings.Engine;
        defaults = settings.Audio!;
        defaultMode = settings.Mode;
        fallback = settings.Fallback;
        preload = settings.Preload;
        favorites.UnionWith(settings.Favorites!);
        profiles = settings.CharacterProfiles ?? [];
        supportedBases = library?.AvailableBaseVoices ?? [];
        Apply(new(defaults, defaultMode));

        Generate = new(() => Start(Text), () => CanGenerate);
        Stop = new(() => active?.Cancel(), () => active is { IsCancellationRequested: false });
        Repeat = new(StartRepeat, () => CanEdit && result is not null);
        Export = new(ExportWav, () => CanEdit && result is not null && canExport);
        Refresh = new(() => initialLoad = LoadAsync(), () => CanEdit);
        RefreshDevices = new(() => _ = LoadDevices(), () => CanEdit);
        Reset = new(ResetSettings, () => CanEdit);
        SaveProfile = new(StoreProfile, () => CanEdit && Selected is not null);
        SetDefault = new(MakeDefault, () => CanEdit && Selected is not null);
        CompareBase = new(StartBase, () => CanGenerate && CanChooseBase && ActiveBase is not null);
        Library = new(library, settings.CharacterStorage, favorites, () => !Busy && !closing, SelectVoice,
            TryVoiceAsync, PreviewImportAsync, () => LoadAsync());
        Library.ActivityChanged += Changed;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public VoiceLibraryViewModel Library { get; }
    public Command Generate { get; }
    public Command Stop { get; }
    public Command Repeat { get; }
    public Command Export { get; }
    public Command Refresh { get; }
    public Command RefreshDevices { get; }
    public Command Reset { get; }
    public Command SaveProfile { get; }
    public Command SetDefault { get; }
    public Command CompareBase { get; }
    public Choice<string>[] BackupEngines { get; } =
        [new("", "Sin respaldo"), new("kokoro", "Kokoro ONNX"), new("piper", "Piper")];
    public string[] SampleTexts { get; } =
    [
        "Hola, bienvenidos al directo de Zarek.",
        "Muchas gracias por acompañarme.",
        "Gracias por enviar cinco rosas.",
        "Bienvenido al directo, Carlos.",
        "Excelente partida, sigamos jugando.",
        "Muchas gracias a todos por sus comentarios."
    ];
    public IReadOnlyList<Choice<VoiceMode>> Modes => modes;
    public IReadOnlyList<AudioDevice> Devices => devices;
    public IReadOnlyList<Choice<string>> BaseVoiceOptions { get; private set; } = [new("", "Voz base del perfil")];

    public bool Busy => active is not null;
    public bool CanEdit => !Busy && !loading && !closing && !Library.Busy;
    public bool CanGenerate => CanEdit && Selected is not null && !string.IsNullOrWhiteSpace(Text);
    public bool CanChooseBase => Selected?.Engine is "original" or "custom";
    public string State { get => state; private set => Set(ref state, value); }
    public string Detail { get => detail; private set => Set(ref detail, value); }
    public string Error { get => error; private set => Set(ref error, value); }
    public string Runtime { get => runtime; private set => Set(ref runtime, value); }
    public string ActualDevice { get => actualDevice; private set => Set(ref actualDevice, value); }
    public string LastEngine { get => lastEngine; private set => Set(ref lastEngine, value); }
    public string ActiveVoice => Selected?.Label ?? "Elige una voz funcional en la biblioteca";
    public string DefaultVoiceLabel => voices.FirstOrDefault(voice => voice.Id == defaultVoice)?.Name
        ?? "Pendiente de instalación";
    public VoiceProfile? Selected => selected;
    private VoiceProfile? ActiveBase
    {
        get
        {
            if (Selected is null) return null;
            var id = BaseVoice.Length == 0 ? Library.DefaultBaseVoice(Selected.Id) : BaseVoice;
            return voices.FirstOrDefault(voice => voice.Id == id && voice.Installed);
        }
    }
    public string BaseVoice
    {
        get => baseVoice;
        set
        {
            if (Set(ref baseVoice, value ?? ""))
            {
                SetModes(Mode?.Value ?? defaultMode);
                CompareBase?.Refresh();
            }
        }
    }
    public string Fallback { get => fallback; set => Set(ref fallback, value ?? ""); }
    public Choice<VoiceMode>? Mode { get => mode; set => Set(ref mode, value); }
    public AudioDevice? Device
    {
        get => device;
        set
        {
            if (Set(ref device, value) && value is not null)
                preferredDevice = value.Id;
        }
    }
    public int Volume { get => volume; set => Set(ref volume, value); }
    public double Speed { get => speed; set => Set(ref speed, value); }
    public int Pitch { get => pitch; set => Set(ref pitch, value); }
    public bool Normalize { get => normalize; set => Set(ref normalize, value); }
    public bool Preload { get => preload; set => Set(ref preload, value); }
    public string Text
    {
        get => text;
        set
        {
            if (!Set(ref text, value)) return;
            Generate.Refresh();
            CompareBase.Refresh();
        }
    }
    public string? Sample
    {
        get => sample;
        set { if (Set(ref sample, value) && !string.IsNullOrWhiteSpace(value)) Text = value; }
    }

    public VoiceSettings Preferences()
    {
        if (Selected?.Id == defaultVoice)
        {
            defaults = CurrentAudio();
            defaultMode = Mode?.Value ?? VoiceMode.Auto;
            if (profiles.ContainsKey(defaultVoice))
                profiles[defaultVoice] = CurrentProfile();
        }
        return new(defaultEngine, defaultVoice, defaults, defaultMode, Preload, Fallback,
            favorites.ToArray(), profiles, Library.StoragePreference);
    }

    private AudioSettings CurrentAudio() => new(Volume, Speed, Pitch, preferredDevice, Normalize);
    private CharacterVoiceSettings CurrentProfile() => new(CurrentAudio(), Mode?.Value ?? VoiceMode.Auto, BaseVoice);
    private CharacterVoiceSettings ProfileFor(VoiceProfile voice) =>
        voice.Id == Selected?.Id ? CurrentProfile() : profiles.GetValueOrDefault(voice.Id) ?? new(defaults, defaultMode);

    public Task InitializeAsync() => initialLoad ??= LoadAsync(preload);

    private async Task LoadAsync(bool warm = false)
    {
        loading = true;
        Library.SetRefreshing(true);
        Changed();
        State = "Buscando voces locales";
        Error = "";
        var devicesTask = LoadDevices();
        try
        {
            Library.Rebuild(voices, Selected?.Id, cuda);
            var previousId = Selected?.Id;
            var previous = CurrentProfile();
            var caps = await engine.CapabilitiesAsync(lifetime.Token);
            var loaded = await engine.ListAsync(lifetime.Token);
            voices = loaded;
            highQuality = caps.HighQuality;
            cuda = caps.Providers.Any(provider => provider is "CUDA" or "CUDAExecutionProvider");
            var chosen = loaded.FirstOrDefault(voice => voice.Id == (Selected?.Id ?? defaultVoice) && voice.Installed)
                ?? loaded.FirstOrDefault(voice => voice.Engine == defaultEngine && voice.Installed)
                ?? loaded.FirstOrDefault(voice => voice.Installed);
            BaseVoiceOptions = [new("", "Voz base del perfil"), .. loaded
                .Where(voice => voice.Installed && supportedBases.Contains(voice.Id, StringComparer.Ordinal))
                .Select(voice => new Choice<string>(voice.Id, voice.Label))];
            Notify(nameof(BaseVoiceOptions));
            SelectVoice(chosen);
            if (chosen?.Id == previousId && previousId is not null)
                Apply(previous);
            Notify(nameof(DefaultVoiceLabel));
            Library.Rebuild(loaded, chosen?.Id, cuda);
            CompareBase.Refresh();
            Runtime = $"Python {caps.Python} · " + (cuda ? "ONNX CPU y CUDA" : "ONNX CPU");
            State = chosen is null ? "Instalación de voces pendiente" : "Listo";
            if (warm && chosen is { Engine: "kokoro" })
            {
                State = "Precargando Kokoro";
                await engine.LoadAsync(chosen.Id, Mode?.Value ?? VoiceMode.Auto, lifetime.Token);
                State = "Listo · Kokoro cargado";
            }
        }
        catch (OperationCanceledException) when (closing) { }
        catch (VoiceFailure fault) { State = "Motor sin iniciar"; Error = Message(fault.Code); }
        finally
        {
            await devicesTask;
            loading = false;
            Library.SetRefreshing(false);
            Changed();
        }
    }

    private async Task LoadDevices()
    {
        try
        {
            devices = await Task.Run(output.GetDevices, lifetime.Token);
            Notify(nameof(Devices));
            Device = devices.FirstOrDefault(value => value.Id == preferredDevice) ?? devices.FirstOrDefault();
        }
        catch (OperationCanceledException) when (closing) { }
        catch (Exception failure) when (failure is COMException or InvalidOperationException)
        {
            Error = Message("output_lost");
        }
    }

    private void SetModes(VoiceMode selectedMode)
    {
        var options = new List<Choice<VoiceMode>>
        {
            new(VoiceMode.Auto, "Automático · CPU"), new(VoiceMode.Cpu, "CPU"), new(VoiceMode.Gaming, "Gaming · CPU limitado")
        };
        var ready = SupportsFp32(Selected, BaseVoice);
        if (highQuality && ready) options.Add(new(VoiceMode.Quality, "Alta calidad · Kokoro FP32"));
        if (cuda && ready) options.Add(new(VoiceMode.Gpu, "GPU · CUDA · Kokoro FP32"));
        modes = options;
        Notify(nameof(Modes));
        Mode = modes.FirstOrDefault(item => item.Value == selectedMode) ?? modes[0];
    }

    private void Apply(CharacterVoiceSettings profile)
    {
        Volume = profile.Audio.Volume;
        Speed = profile.Audio.Speed;
        Pitch = profile.Audio.Pitch;
        Normalize = profile.Audio.Normalize;
        preferredDevice = profile.Audio.Device;
        Device = Devices.FirstOrDefault(item => item.Id == preferredDevice) ?? Devices.FirstOrDefault();
        BaseVoice = profile.BaseVoiceId;
        SetModes(profile.Mode);
    }

    private void SelectVoice(VoiceProfile? voice)
    {
        if (selected?.Id == voice?.Id)
        {
            if (Set(ref selected, voice, nameof(Selected)))
                SetModes(Mode?.Value ?? defaultMode);
            return;
        }

        if (selected?.Id == defaultVoice)
        {
            defaults = CurrentAudio();
            defaultMode = Mode?.Value ?? VoiceMode.Auto;
        }
        Set(ref selected, voice, nameof(Selected));
        if (voice is not null)
            Apply(profiles.GetValueOrDefault(voice.Id) ?? new(defaults, defaultMode));
        Notify(nameof(ActiveVoice));
        Notify(nameof(CanChooseBase));
        Changed();
    }

    private void StoreProfile()
    {
        if (Selected is not { } voice) return;
        profiles[voice.Id] = CurrentProfile();
        State = "Perfil de voz guardado";
    }

    private void MakeDefault()
    {
        if (Selected is not { } voice) return;
        StoreProfile();
        defaultVoice = voice.Id;
        defaultEngine = voice.Engine;
        defaults = CurrentAudio();
        defaultMode = Mode?.Value ?? VoiceMode.Auto;
        Notify(nameof(DefaultVoiceLabel));
        State = "Voz predeterminada guardada";
    }

    public async Task SpeakCommentAsync(string comment)
    {
        await InitializeAsync();
        if (Selected is null || !CanEdit) return;
        Text = comment;
        Start(comment);
    }

    private void Start(string value)
    {
        if (Selected is not { } voice || !CanGenerate) return;
        operation = SynthesizeAsync(voice.Id, value, CurrentProfile(), Fallback, Library.ExportAllowed(voice.Id), lifetime.Token);
    }

    private Task TryVoiceAsync(VoiceProfile voice, CancellationToken token)
    {
        var profile = ProfileFor(voice);
        if (profile.Mode == VoiceMode.Gpu && !cuda ||
            (profile.Mode is VoiceMode.Quality or VoiceMode.Gpu) && !SupportsFp32(voice, profile.BaseVoiceId))
            profile = profile with { Mode = VoiceMode.Auto };
        operation = SynthesizeAsync(voice.Id, Text, profile, "", Library.ExportAllowed(voice.Id), token);
        return operation;
    }

    private bool SupportsFp32(VoiceProfile? voice, string overrideId) =>
        voice is { Engine: "kokoro", Installed: true, HighQuality: true } || (voice?.Engine is "original" or "custom") &&
        voices.Any(basis => basis.Id == overrideId && basis is { Engine: "kokoro", Installed: true, HighQuality: true });

    private Task PreviewImportAsync(CharacterVoiceEntry entry, CancellationToken token)
    {
        operation = SynthesizeAsync(entry.Id, Text, new(CurrentAudio()), "", false, token);
        return operation;
    }

    private void StartBase()
    {
        if (Selected is not { } current || ActiveBase is not { } basis || !CanGenerate) return;
        var profile = CurrentProfile() with { BaseVoiceId = "" };
        operation = SynthesizeAsync(basis.Id, Text, profile, "", Library.ExportAllowed(current.Id), lifetime.Token);
    }

    private Task SynthesizeAsync(string id, string value, CharacterVoiceSettings profile, string backup,
        bool allowExport, CancellationToken token) => Run(async scope =>
    {
        var total = Stopwatch.StartNew();
        double? readyMs = null;
        var progress = new Progress<VoiceEngineStatus>(status =>
        {
            if (active?.Token == scope && !scope.IsCancellationRequested)
            {
                if (status == VoiceEngineStatus.Playing)
                    readyMs = total.Elapsed.TotalMilliseconds;
                State = Stage(status);
            }
        });
        var speech = await service.SpeakAsync(new(value, id, profile.Audio, profile.Mode, backup, profile.BaseVoiceId),
            true, progress, scope);
        result = speech;
        canExport = allowExport;
        LastEngine = speech.VoiceId == id ? EngineName(speech.Engine) : $"Respaldo · {EngineName(speech.Engine)} · {speech.VoiceId}";
        ActualDevice = speech.Device?.Name ?? Device?.Name ?? "Predeterminado de Windows";
        var synthesis = speech.Cached ? "caché" : $"{speech.SynthesisMs:N0} ms";
        var load = speech.LoadMs is { } loaded ? $" · carga {loaded:N0} ms" : "";
        var conversion = speech.ConversionMs is { } elapsed ? $" · efecto {elapsed:N0} ms" : "";
        var ready = readyMs is { } valueMs ? $" · hasta reproducción {valueMs:N0} ms" : "";
        var provider = string.IsNullOrWhiteSpace(speech.Provider) ? "" : $" · {speech.Provider}";
        Detail = $"Síntesis {synthesis}{load}{conversion}{ready} · audio {speech.DurationSeconds:N2} s · total {total.Elapsed.TotalSeconds:N2} s{provider}";
        Library.Track(speech.VoiceId, speech.Cached ? null : speech.SynthesisMs);
    }, token);

    private void StartRepeat()
    {
        if (result is not { } last || !CanEdit) return;
        operation = Run(async token =>
        {
            State = "Reproduciendo";
            ActualDevice = (await service.ReplayAsync(last.Wav, preferredDevice, token)).Name;
        }, lifetime.Token);
    }

    private async Task Run(Func<CancellationToken, Task> action, CancellationToken caller)
    {
        using var scope = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, caller);
        active = scope;
        Error = "";
        State = "En cola";
        Changed();
        try
        {
            await action(scope.Token);
            State = "Listo";
        }
        catch (OperationCanceledException) { State = "Detenido"; }
        catch (VoiceFailure fault)
        {
            State = "Error";
            Error = Message(fault.Code);
            if (fault.Code == "output_lost") await LoadDevices();
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            State = "Error";
            Error = "No se pudo leer o escribir el audio temporal.";
        }
        finally
        {
            active = null;
            Changed();
        }
    }

    private async void ExportWav()
    {
        if (result is not { } last || !CanEdit || !canExport) return;
        var dialog = new SaveFileDialog { FileName = "zarek-prueba.wav", DefaultExt = ".wav", Filter = "Audio WAV (*.wav)|*.wav" };
        if (dialog.ShowDialog() != true) return;
        try
        {
            await File.WriteAllBytesAsync(dialog.FileName, last.Wav, lifetime.Token);
            State = "WAV exportado";
        }
        catch (OperationCanceledException) when (closing) { }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            Error = "Windows no pudo guardar el archivo WAV seleccionado.";
        }
    }

    private void ResetSettings()
    {
        defaultVoice = "kokoro.ef_dora";
        defaultEngine = "kokoro";
        Preload = false;
        Fallback = "piper";
        profiles.Clear();
        favorites.Clear();
        SelectVoice(voices.FirstOrDefault(voice => voice.Id == defaultVoice && voice.Installed)
            ?? voices.FirstOrDefault(voice => voice.Installed));
        defaults = new();
        defaultMode = VoiceMode.Auto;
        Apply(new(defaults, defaultMode));
        Library.Rebuild(voices, Selected?.Id, cuda);
        Notify(nameof(DefaultVoiceLabel));
        State = "Ajustes de voz restablecidos";
        Error = "";
    }

    private void Changed()
    {
        Notify(nameof(Busy));
        Notify(nameof(CanEdit));
        foreach (var command in new[] { Generate, Stop, Repeat, Export, Reset, Refresh, RefreshDevices, SaveProfile, SetDefault, CompareBase })
            command.Refresh();
        Library.RefreshActions();
    }

    public async ValueTask DisposeAsync()
    {
        closing = true;
        await lifetime.CancelAsync();
        await Library.CloseAsync();
        if (operation is not null) await operation;
        if (initialLoad is not null) await initialLoad;
        await service.DisposeAsync();
        lifetime.Dispose();
    }

    internal static string EngineName(string engine) => engine.ToLowerInvariant() switch
    {
        "kokoro" => "Kokoro ONNX", "piper" => "Piper", "rvc" => "RVC", "original" => "Original",
        "custom" => "Personalizada", "" => "", _ => engine
    };

    private static string Stage(VoiceEngineStatus status) => status switch
    {
        VoiceEngineStatus.Queued => "En cola",
        VoiceEngineStatus.Loading => "Cargando voz",
        VoiceEngineStatus.Generating => "Generando voz",
        VoiceEngineStatus.Playing => "Reproduciendo",
        VoiceEngineStatus.Cancelled => "Detenido",
        VoiceEngineStatus.Failed => "Error",
        _ => "Listo"
    };

    internal static string Message(string code) => code switch
    {
        "python_missing" or "service_missing" => "Prepara el entorno y los modelos con scripts/prepare-voice.ps1.",
        "model_missing" or "preview_requires_base" => "Instala primero el modelo de la voz base para escuchar la prueba.",
        "model_corrupt" or "model_path" or "model_integrity" => "La comprobación de integridad del modelo falló.",
        "model_not_verified" or "model_format_blocked" => "El formato o el modelo carece de verificación para importarlo.",
        "archive_invalid" => "El ZIP debe contener solo voice.json en la raíz.",
        "manifest_invalid" => "Revisa los campos y la versión del manifiesto de la voz.",
        "model_size" => "El archivo excede el tamaño permitido.",
        "model_download" => "La descarga del modelo verificado falló. Revisa la conexión y vuelve a intentar.",
        "model_not_removable" => "La biblioteca permite desinstalar los perfiles que importaste.",
        "catalog_full" => "El catálogo local alcanzó su límite de voces importadas.",
        "engine_missing" => "El motor seleccionado no está instalado.",
        "output_lost" => "No se pudo usar la salida de audio. Revisa los dispositivos de Windows.",
        "gpu_unavailable" => "Esta instalación ofrece inferencia en CPU.",
        "empty_text" => "Escribe texto antes de generar audio.",
        "text_too_long" => "El texto es demasiado extenso para una solicitud. Divídelo en varias pruebas.",
        "queue_full" or "busy" => "El motor está ocupado. Espera a que termine la prueba activa.",
        "timeout" => "El motor no respondió dentro del tiempo de espera.",
        "process_exited" => "El proceso de voz se cerró. La siguiente solicitud puede reiniciarlo.",
        "voice_unknown" => "La voz seleccionada ya no está disponible. Actualiza la biblioteca.",
        _ => "No se pudo completar la operación de voz. Revisa el archivo o vuelve a cargar el catálogo."
    };

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? property = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Notify(property);
        return true;
    }

    private void Notify(string? property) => PropertyChanged?.Invoke(this, new(property));
}
