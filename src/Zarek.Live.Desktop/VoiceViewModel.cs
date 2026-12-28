using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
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
    private VoiceProfile? selected;
    private string? selectedCardId;
    private string selectedVoiceId;
    private string liveRvcId;
    private long selectionEpoch;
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
    private bool enableLiveFallback;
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
    private string lastVoice = "—";
    private string lastModel = "";
    private string lastProvider = "—";
    private string actualDevice = "—";

    public VoiceViewModel(IVoiceEngine engine, ISpeechService service, IAudioOutput output, VoiceSettings? preferences,
        CharacterVoiceLibrary? library = null)
    {
        this.engine = engine;
        this.service = service;
        this.output = output;
        var settings = (preferences ?? new()).Validated();
        defaultVoice = settings.Voice;
        selectedVoiceId = settings.SelectedVoice;
        liveRvcId = settings.LiveRvcVoice;
        LiveRvcEnabled = settings.LiveRvcEnabled;
        defaultEngine = settings.Engine;
        defaults = settings.Audio!;
        defaultMode = settings.Mode;
        fallback = settings.Fallback;
        enableLiveFallback = settings.EnableLiveFallback;
        preload = settings.Preload;
        favorites.UnionWith(settings.Favorites!);
        profiles = settings.CharacterProfiles ?? [];
        supportedBases = library?.AvailableBaseVoices ?? [];
        Apply(new(defaults, defaultMode));

        Generate = new(() => Start(Text), () => CanGenerate);
        Stop = new(() => active?.Cancel(), () => active is { IsCancellationRequested: false });
        Repeat = new(StartRepeat, () => CanEdit && HasSelectedAudio);
        Export = new(ExportWav, CanExport);
        Refresh = new(() => initialLoad = LoadAsync(), () => CanEdit);
        RefreshDevices = new(() => _ = LoadDevices(), () => CanEdit);
        Reset = new(ResetSettings, () => CanEdit);
        SaveProfile = new(StoreProfile, () => CanEdit && Selected is not null);
        SetDefault = new(MakeDefault, () => CanEdit && Selected is not null);
        ImportRvc = new(PickRvc, () => CanEdit && engine is VoiceEngineRouter);
        SetLiveRvc = new(SelectLiveRvc, () => CanEdit && CanUseLiveRvc);
        CompareBase = new(StartBase, () => CanGenerate && CanChooseBase && ActiveBase is not null);
        Library = new(library, settings.CharacterStorage, favorites, () => !Busy && !closing, SelectVoice,
            TryVoiceAsync, PreviewImportAsync, engine.UnloadAsync, () => LoadAsync());
        Library.ActivityChanged += Changed;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    internal event Action? LiveVoiceChanged;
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
    public Command ImportRvc { get; }
    public Command SetLiveRvc { get; }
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
    private bool HasSelectedAudio => Selected is { } current && result is { } audio &&
        current.Id == audio.VoiceId && current.Engine == audio.Engine;
    private bool CanExport() => CanEdit && HasSelectedAudio && Selected is { } voice && Library.ExportAllowed(voice.Id);
    public bool CanChooseBase => Selected?.Engine is "original" or "custom" or "rvc";
    public bool CanUseLiveRvc => Selected is { Engine: "rvc", Installed: true };
    internal string LiveRvcId => liveRvcId;
    internal bool LiveRvcEnabled { get; set; }
    internal string LiveRvcLabel => voices.FirstOrDefault(item => item.Id == liveRvcId)?.Name ?? liveRvcId;
    public string State { get => state; private set => Set(ref state, value); }
    public string Detail { get => detail; private set => Set(ref detail, value); }
    public string Error { get => error; private set => Set(ref error, value); }
    public string Runtime { get => runtime; private set => Set(ref runtime, value); }
    public string ActualDevice { get => actualDevice; private set => Set(ref actualDevice, value); }
    public string LastEngine { get => lastEngine; private set => Set(ref lastEngine, value); }
    public string LastVoice { get => lastVoice; private set => Set(ref lastVoice, value); }
    public string LastModel { get => lastModel; private set => Set(ref lastModel, value); }
    public string LastProvider { get => lastProvider; private set => Set(ref lastProvider, value); }
    public string ActiveVoice => Library.Selected?.Name ?? "Selecciona una voz instalada";
    public string SelectionDetails => Selected is { } voice
        ? $"{EngineName(voice.Engine)} · {voice.Id}"
        : Library.Selected is { } card ? $"Reproducción deshabilitada · {card.State}" : "";
    public string DefaultVoiceLabel => voices.FirstOrDefault(voice => voice.Id == defaultVoice)?.Name
        ?? "Pendiente de instalación";
    public VoiceProfile? Selected => selected;
    private VoiceProfile? ActiveBase
    {
        get
        {
            if (Selected is null) return null;
            var id = BaseVoice.Length == 0 ? Library.DefaultBaseVoice(Selected.Id) : BaseVoice;
            if (id.Length == 0 && Selected.Engine == "rvc")
                id = "kokoro.ef_dora";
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
                ClearAudio();
                SetModes(Mode?.Value ?? defaultMode);
                CompareBase?.Refresh();
            }
        }
    }
    public string Fallback { get => fallback; set => Set(ref fallback, value ?? ""); }
    public bool EnableLiveFallback { get => enableLiveFallback; set => Set(ref enableLiveFallback, value); }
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
        if (Selected is not null && Selected.Id == liveRvcId)
            profiles[liveRvcId] = CurrentProfile();
        if (Selected?.Id == defaultVoice)
        {
            defaults = CurrentAudio();
            defaultMode = Mode?.Value ?? VoiceMode.Auto;
            if (profiles.ContainsKey(defaultVoice))
                profiles[defaultVoice] = CurrentProfile();
        }
        return new(defaultEngine, defaultVoice, defaults, defaultMode, Preload, Fallback,
            favorites.ToArray(), profiles, Library.StoragePreference, EnableLiveFallback, selectedVoiceId,
            liveRvcId, LiveRvcEnabled);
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
            if (voices.Count == 0)
                Library.Rebuild(voices, null, cuda);
            var resumeId = Library.Selected?.Id ?? (selectedVoiceId.Length == 0 ? defaultVoice : selectedVoiceId);
            var previousId = Selected?.Id;
            var previous = CurrentProfile();
            var caps = await engine.CapabilitiesAsync(lifetime.Token);
            var loaded = await engine.ListAsync(lifetime.Token);
            voices = loaded;
            LiveVoiceChanged?.Invoke();
            highQuality = caps.HighQuality;
            cuda = caps.Providers.Any(provider => provider is "CUDA" or "CUDAExecutionProvider");
            BaseVoiceOptions = [new("", "Voz base del perfil"), .. loaded
                .Where(voice => voice.Installed && supportedBases.Contains(voice.Id, StringComparer.Ordinal))
                .Select(voice => new Choice<string>(voice.Id, voice.Label))];
            Notify(nameof(BaseVoiceOptions));
            Library.Rebuild(loaded, resumeId, cuda);
            if (Selected?.Id == previousId && previousId is not null)
                Apply(previous);
            Notify(nameof(DefaultVoiceLabel));
            CompareBase.Refresh();
            Runtime = caps.Python.Length > 0 ? $"Python {caps.Python} · Kokoro " + (cuda ? "CPU y CUDA" : "CPU") : "";
            State = Selected is null ? "Sin voz activa" : "Listo";
            if (warm && Selected is { Engine: "kokoro" } chosen)
            {
                State = "Precargando Kokoro";
                await engine.LoadAsync(chosen.Id, Mode?.Value ?? VoiceMode.Auto, lifetime.Token);
                if (Selected?.Id == chosen.Id)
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
        var options = Selected?.Engine == "qwen3-tts"
            ? [new Choice<VoiceMode>(VoiceMode.Auto, "Automático · CUDA")]
            : new List<Choice<VoiceMode>>
        {
            new(VoiceMode.Auto, Selected is { Engine: "rvc", Providers: { } providers } &&
                providers.Contains("CUDA", StringComparer.Ordinal) ? "Automático" : "Automático · CPU"),
            new(VoiceMode.Cpu, "CPU"), new(VoiceMode.Gaming, "Gaming · CPU limitado")
        };
        var ready = SupportsFp32(Selected, BaseVoice);
        if (highQuality && ready) options.Add(new(VoiceMode.Quality, "Alta calidad · Kokoro FP32"));
        if (SupportsGpu(Selected, BaseVoice))
            options.Add(new(VoiceMode.Gpu, Selected?.Engine == "rvc" ? "GPU · CUDA · RVC" : "GPU · CUDA · Kokoro FP32"));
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

    private void SelectVoice(VoiceCard? card)
    {
        var voice = card?.Playable == true ? card.Voice : null;
        if (selectedCardId == card?.Id && selected?.Id == voice?.Id && selected?.Engine == voice?.Engine &&
            selected?.Model == voice?.Model && selected?.Revision == voice?.Revision)
        {
            if (Set(ref selected, voice, nameof(Selected)))
                SetModes(Mode?.Value ?? defaultMode);
            return;
        }

        selectedCardId = card?.Id;
        selectionEpoch++;
        active?.Cancel();
        ClearAudio();
        Error = "";
        if (selected?.Id == liveRvcId && liveRvcId.Length > 0)
            profiles[liveRvcId] = CurrentProfile();
        if (selected?.Id == defaultVoice)
        {
            defaults = CurrentAudio();
            defaultMode = Mode?.Value ?? VoiceMode.Auto;
        }
        Set(ref selected, voice, nameof(Selected));
        if (voice is not null)
        {
            selectedVoiceId = voice.Id;
            Apply(profiles.GetValueOrDefault(voice.Id) ?? new(defaults, defaultMode));
        }
        State = voice is null ? "Sin voz activa" : "Listo";
        Notify(nameof(ActiveVoice));
        Notify(nameof(SelectionDetails));
        Notify(nameof(CanChooseBase));
        Notify(nameof(CanUseLiveRvc));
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

    private void SelectLiveRvc()
    {
        if (Selected is not { Engine: "rvc", Installed: true } voice) return;
        StoreProfile();
        liveRvcId = voice.Id;
        LiveRvcEnabled = true;
        LiveVoiceChanged?.Invoke();
        State = "Modelo RVC asignado a la lectura automática";
    }

    private void PickRvc()
    {
        if (engine is not VoiceEngineRouter router) return;
        var dialog = new RvcImportWindow { Owner = Application.Current?.MainWindow };
        if (dialog.ShowDialog() != true || dialog.Options is not { } options) return;
        operation = Run(async token =>
        {
            State = "Verificando el modelo RVC y generando audio de prueba";
            var installed = await router.ImportRvcAsync(dialog.ModelFile, dialog.IndexFile, options, token);
            Library.Section = "installed";
            Library.Search = "";
            await LoadAsync();
            var card = Library.Items.Cast<VoiceCard>().FirstOrDefault(item => item.Id == installed.Id);
            if (card is not null) Library.Selected = card;
            Detail = $"Modelo importado · {installed.Name}";
        }, lifetime.Token);
    }

    public async Task SpeakCommentAsync(string comment, bool live = false)
    {
        await InitializeAsync();
        if (Selected is not { } voice || !CanEdit) return;
        Text = comment;
        var backup = live && EnableLiveFallback ? Fallback : "";
        operation = SynthesizeAsync(voice, comment, CurrentProfile(), backup, rememberAudio: true, lifetime.Token);
        await operation;
    }

    private SpeechRequest LiveRvcRequest(string text)
    {
        if (liveRvcId.Length == 0) throw new VoiceFailure("voice_unknown");
        var profile = Selected?.Id == liveRvcId ? CurrentProfile() :
            profiles.GetValueOrDefault(liveRvcId) ?? new(defaults, VoiceMode.Auto);
        var mode = profile.Mode == VoiceMode.Quality ? VoiceMode.Auto : profile.Mode;
        return new(text, liveRvcId, profile.Audio, mode, BaseVoiceId: profile.BaseVoiceId);
    }

    internal Task<SpeechResult> ReadLiveRvcAsync(string comment, IProgress<VoiceEngineStatus> progress,
        CancellationToken token) => service.SpeakAsync(LiveRvcRequest(comment), true, progress, token);

    internal Task WarmLiveRvcAsync(CancellationToken token) =>
        service.SpeakAsync(LiveRvcRequest("Hola, equipo."), false, null, token);

    private void Start(string value)
    {
        if (Selected is not { } voice || !CanGenerate) return;
        operation = SynthesizeAsync(voice, value, CurrentProfile(), "", rememberAudio: true, lifetime.Token);
    }

    private Task TryVoiceAsync(VoiceProfile voice, CancellationToken token)
    {
        var profile = ProfileFor(voice);
        if (profile.Mode == VoiceMode.Gpu && !SupportsGpu(voice, profile.BaseVoiceId) ||
            profile.Mode == VoiceMode.Quality && !SupportsFp32(voice, profile.BaseVoiceId))
            profile = profile with { Mode = VoiceMode.Auto };
        operation = SynthesizeAsync(voice, Text, profile, "", rememberAudio: true, token);
        return operation;
    }

    private bool SupportsFp32(VoiceProfile? voice, string overrideId) =>
        voice is { Engine: "kokoro", Installed: true, HighQuality: true } || (voice?.Engine is "original" or "custom") &&
        voices.Any(basis => basis.Id == overrideId && basis is { Engine: "kokoro", Installed: true, HighQuality: true });

    private bool SupportsGpu(VoiceProfile? voice, string overrideId) =>
        voice is { Engine: "rvc", Installed: true, Providers: { } providers }
            ? providers.Contains("CUDA", StringComparer.Ordinal)
            : cuda && SupportsFp32(voice, overrideId);

    private async Task PreviewImportAsync(CharacterVoiceEntry entry, CancellationToken token)
    {
        var available = await engine.ListAsync(token);
        var voice = available.FirstOrDefault(item => item.Id == entry.Id && item.Engine == entry.Engine && item.Installed)
            ?? throw new VoiceFailure("preview_requires_base");
        operation = SynthesizeAsync(voice, Text, new(CurrentAudio()), "", rememberAudio: false, token);
        await operation;
    }

    private void StartBase()
    {
        if (ActiveBase is not { } basis || !CanGenerate) return;
        var profile = CurrentProfile() with { BaseVoiceId = "" };
        if (Selected?.Engine == "rvc")
            profile = profile with { Mode = VoiceMode.Auto };
        operation = SynthesizeAsync(basis, Text, profile, "", rememberAudio: false, lifetime.Token);
    }

    private Task SynthesizeAsync(VoiceProfile voice, string value, CharacterVoiceSettings profile, string backup,
        bool rememberAudio, CancellationToken token)
    {
        ClearAudio();
        return Run(async scope =>
        {
            var total = Stopwatch.StartNew();
            var playbackStarted = false;
            var progress = new Progress<VoiceEngineStatus>(status =>
            {
                if (!playbackStarted && active?.Token == scope && !scope.IsCancellationRequested &&
                    status is VoiceEngineStatus.Queued or VoiceEngineStatus.Loading or VoiceEngineStatus.Generating)
                    State = Stage(status);
            });
            var request = new SpeechRequest(value, voice.Id, profile.Audio, profile.Mode, backup, profile.BaseVoiceId);
            var speech = await service.SpeakAsync(request, false, progress, scope);
            scope.ThrowIfCancellationRequested();
            var alternate = speech.VoiceId != voice.Id;
            var actual = alternate && backup.Length > 0
                ? voices.FirstOrDefault(candidate => candidate.Id == speech.VoiceId && candidate.Engine == backup && candidate.Installed)
                : voice;
            if (actual is null || actual.Id != speech.VoiceId || actual.Engine != speech.Engine ||
                actual.Engine == "qwen3-tts" && actual.Revision.Length > 0 && actual.Revision != speech.Revision)
                throw new VoiceFailure("voice_mismatch");

            LastVoice = alternate ? $"Respaldo · {actual.Name}" : actual.Name;
            LastEngine = EngineName(actual.Engine);
            LastModel = string.Join(" · ", new[] { actual.Id, speech.Model,
                speech.Revision.Length > 12 ? speech.Revision[..12] : speech.Revision }.Where(value => value.Length > 0));
            LastProvider = string.IsNullOrWhiteSpace(speech.Provider) ? "No informado por el motor" : speech.Provider;
            var readyMs = total.Elapsed.TotalMilliseconds;
            playbackStarted = true;
            State = "Reproduciendo";
            var device = await service.ReplayAsync(speech.Wav, profile.Audio.Device, scope);
            scope.ThrowIfCancellationRequested();
            ActualDevice = device.Name;
            if (rememberAudio && !alternate && Selected?.Id == speech.VoiceId)
                result = speech;
            var synthesis = speech.Cached ? "caché" : $"{speech.SynthesisMs:N0} ms";
            var load = speech.LoadMs is { } loaded ? $" · carga {loaded:N0} ms" : "";
            var conversion = speech.ConversionMs is { } elapsed
                ? $" · {(speech.Engine == "rvc" ? "conversión RVC" : "efecto PCM")} {elapsed:N0} ms" : "";
            Detail = $"Síntesis {synthesis}{load}{conversion} · hasta reproducción {readyMs:N0} ms · audio {speech.DurationSeconds:N2} s · total {total.Elapsed.TotalSeconds:N2} s";
            Library.Track(speech.VoiceId, speech.Cached ? null : speech.SynthesisMs);
        }, token);
    }

    private void ClearAudio()
    {
        result = null;
        Detail = "";
        LastVoice = LastEngine = LastProvider = ActualDevice = "—";
        LastModel = "";
        Repeat?.Refresh();
        Export?.Refresh();
    }

    private void StartRepeat()
    {
        if (result is not { } last || !CanEdit || !HasSelectedAudio) return;
        operation = Run(async token =>
        {
            State = "Reproduciendo";
            var device = await service.ReplayAsync(last.Wav, preferredDevice, token);
            token.ThrowIfCancellationRequested();
            ActualDevice = device.Name;
        }, lifetime.Token);
    }

    private async Task Run(Func<CancellationToken, Task> action, CancellationToken caller)
    {
        using var scope = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, caller);
        var epoch = selectionEpoch;
        active = scope;
        Error = "";
        State = "En cola";
        Changed();
        try
        {
            await action(scope.Token);
            if (epoch == selectionEpoch)
                State = "Listo";
        }
        catch (OperationCanceledException)
        {
            if (epoch == selectionEpoch) State = "Detenido";
        }
        catch (VoiceFailure fault)
        {
            if (epoch != selectionEpoch) return;
            ClearAudio();
            State = "Error";
            Error = Message(fault.Code);
            if (fault.Code == "output_lost") await LoadDevices();
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            if (epoch != selectionEpoch) return;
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
        if (result is not { } last || !CanEdit || !HasSelectedAudio || !Library.ExportAllowed(last.VoiceId)) return;
        var epoch = selectionEpoch;
        var dialog = new SaveFileDialog { FileName = "zarek-prueba.wav", DefaultExt = ".wav", Filter = "Audio WAV (*.wav)|*.wav" };
        if (dialog.ShowDialog() != true || epoch != selectionEpoch || !ReferenceEquals(result, last)) return;
        try
        {
            await File.WriteAllBytesAsync(dialog.FileName, last.Wav, lifetime.Token);
            if (epoch == selectionEpoch) State = "WAV exportado";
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
        EnableLiveFallback = false;
        liveRvcId = "";
        LiveRvcEnabled = false;
        LiveVoiceChanged?.Invoke();
        Fallback = "piper";
        profiles.Clear();
        favorites.Clear();
        Library.Selected = null;
        Library.Section = "installed";
        Library.Search = "";
        selectedVoiceId = defaultVoice;
        defaults = new();
        defaultMode = VoiceMode.Auto;
        Apply(new(defaults, defaultMode));
        Library.Rebuild(voices, defaultVoice, cuda);
        Notify(nameof(DefaultVoiceLabel));
        State = "Ajustes de voz restablecidos";
        Error = "";
    }

    private void Changed()
    {
        Notify(nameof(Busy));
        Notify(nameof(CanEdit));
        foreach (var command in new[] { Generate, Stop, Repeat, Export, Reset, Refresh, RefreshDevices, SaveProfile,
                     SetDefault, CompareBase, ImportRvc, SetLiveRvc })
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
        "kokoro" => "Kokoro ONNX", "piper" => "Piper", "rvc" => "RVC", "qwen3-tts" => "Qwen3-TTS",
        "original" or "custom" => "Perfil PCM", "" => "", _ => engine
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
        "model_missing" or "preview_requires_base" => "Comprueba que el modelo seleccionado y su voz base estén instalados.",
        "rvc_runtime_required" => "Prepara el entorno RVC con scripts/prepare-voice-rvc.ps1.",
        "rvc_rights_required" => "Indica la fuente, la licencia y la autorización de la voz.",
        "rvc_import_invalid" or "model_invalid" => "El modelo RVC, su configuración o el índice es incompatible.",
        "index_unavailable" => "El índice no está disponible. Comprueba el archivo y el entorno FAISS.",
        "index_invalid" => "El índice RVC no devolvió vecinos compatibles con el modelo.",
        "voice_missing" => "El modelo de voz seleccionado no está disponible.",
        "model_corrupt" or "model_path" or "model_integrity" => "La comprobación de integridad del modelo falló.",
        "model_not_verified" or "model_format_blocked" => "El formato o el modelo carece de verificación para importarlo.",
        "archive_invalid" => "El ZIP debe contener solo voice.json en la raíz.",
        "manifest_invalid" => "Revisa los campos y la versión del manifiesto de la voz.",
        "model_size" => "El archivo excede el tamaño permitido.",
        "model_download" => "La descarga del modelo verificado falló. Revisa la conexión y vuelve a intentar.",
        "model_probe_failed" => "El paquete se verificó, pero el motor no completó la prueba de inferencia. Comprueba el entorno y la GPU.",
        "model_not_removable" => "La biblioteca permite desinstalar los perfiles que importaste.",
        "catalog_full" => "El catálogo local alcanzó su límite de voces importadas.",
        "engine_missing" => "El motor seleccionado no está instalado.",
        "output_lost" => "No se pudo usar la salida de audio. Revisa los dispositivos de Windows.",
        "gpu_unavailable" => "La GPU solicitada no está disponible para este motor.",
        "empty_text" => "Escribe texto antes de generar audio.",
        "text_too_long" => "El texto es demasiado extenso para una solicitud. Divídelo en varias pruebas.",
        "queue_full" or "busy" => "El motor está ocupado. Espera a que termine la prueba activa.",
        "timeout" => "El motor no respondió dentro del tiempo de espera.",
        "process_exited" => "El proceso de voz se cerró. La siguiente solicitud puede reiniciarlo.",
        "voice_unknown" or "voice_unavailable" => "La voz seleccionada ya no está disponible. Actualiza la biblioteca.",
        "voice_mismatch" or "model_identity" => "El motor devolvió una voz o revisión distinta de la solicitada. Se bloqueó la reproducción.",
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
