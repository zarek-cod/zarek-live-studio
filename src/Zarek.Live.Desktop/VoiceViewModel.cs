using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Data;
using Microsoft.Win32;
using Zarek.Live.Core;

namespace Zarek.Live.Desktop;

public sealed class VoiceViewModel : INotifyPropertyChanged, IAsyncDisposable
{
    private readonly IVoiceEngine engine;
    private readonly ISpeechService service;
    private readonly IAudioOutput output;
    private readonly ObservableCollection<VoiceProfile> profiles = new();
    private readonly HashSet<string> favorites = [];
    private readonly CancellationTokenSource lifetime = new();
    private readonly string savedVoice;
    private Task? initialLoad;
    private Task? operation;
    private CancellationTokenSource? active;
    private SpeechResult? result;
    private VoiceProfile? selected;
    private string engineFilter;
    private string localeFilter = "Todos";
    private string categoryFilter = "Todas";
    private string search = "";
    private AudioDevice? device;
    private string preferredDevice;
    private IReadOnlyList<AudioDevice> devices = [];
    private IReadOnlyList<Choice<VoiceMode>> modes = [];
    private Choice<VoiceMode>? mode;
    private int volume;
    private double speed;
    private int pitch;
    private bool normalize;
    private bool preload;
    private string fallback;
    private string text = "Hola, soy Zarek. Bienvenidos a todos al directo. Muchas gracias por acompañarme.";
    private string state = "Listo para cargar";
    private string detail = "";
    private string error = "";
    private string runtime = "";
    private string lastEngine = "—";
    private string actualDevice = "—";
    private bool closing;

    public VoiceViewModel(IVoiceEngine engine, ISpeechService service, IAudioOutput output, VoiceSettings? preferences)
    {
        this.engine = engine;
        this.service = service;
        this.output = output;
        var settings = (preferences ?? new()).Validated();
        var audio = settings.Audio!;
        savedVoice = settings.Voice;
        engineFilter = settings.Engine;
        fallback = settings.Fallback;
        preferredDevice = audio.Device;
        volume = audio.Volume;
        speed = audio.Speed;
        pitch = audio.Pitch;
        normalize = audio.Normalize;
        preload = settings.Preload;
        favorites.UnionWith(settings.Favorites!);
        SetModes(false, settings.Mode);
        Voices = CollectionViewSource.GetDefaultView(profiles);
        Voices.Filter = item => item is VoiceProfile voice && Matches(voice);
        Generate = new(() => Start(Text), () => CanGenerate);
        Stop = new(() => active?.Cancel(), () => active is { IsCancellationRequested: false });
        Repeat = new(() => StartRepeat(), () => !Busy && result is not null && !closing);
        Export = new(ExportWav, () => !Busy && result is not null && !closing);
        Refresh = new(() => initialLoad = LoadAsync(), () => !Busy && !closing && initialLoad?.IsCompleted != false);
        RefreshDevices = new(() => _ = LoadDevices(), () => !Busy && !closing);
        Reset = new(ResetSettings, () => !Busy && !closing);
        ToggleFavorite = new(Favorite, () => Selected is not null && !closing);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public ICollectionView Voices { get; }
    public Command Generate { get; }
    public Command Stop { get; }
    public Command Repeat { get; }
    public Command Export { get; }
    public Command Refresh { get; }
    public Command RefreshDevices { get; }
    public Command Reset { get; }
    public Command ToggleFavorite { get; }
    public Choice<string>[] Engines { get; } =
        [new("kokoro", "Kokoro ONNX"), new("piper", "Piper"), new("", "Todos los motores")];
    public Choice<string>[] BackupEngines { get; } =
        [new("", "Sin respaldo"), new("kokoro", "Kokoro ONNX"), new("piper", "Piper")];
    public string[] Locales { get; } = ["Todos", "es", "es-ES", "es-MX"];
    public string[] Categories { get; } = ["Todas", "Femenina", "Masculina", "Sin especificar", "Favoritas"];
    public IReadOnlyList<Choice<VoiceMode>> Modes => modes;
    public IReadOnlyList<AudioDevice> Devices => devices;

    public bool Busy => active is not null;
    public bool CanEdit => !Busy && !closing;
    public bool CanGenerate => !Busy && !closing && Selected is not null && !string.IsNullOrWhiteSpace(Text);
    public string State { get => state; private set => Set(ref state, value); }
    public string Detail { get => detail; private set => Set(ref detail, value); }
    public string Error { get => error; private set => Set(ref error, value); }
    public string Runtime { get => runtime; private set => Set(ref runtime, value); }
    public string ActualDevice { get => actualDevice; private set => Set(ref actualDevice, value); }
    public string LastEngine { get => lastEngine; private set => Set(ref lastEngine, value); }
    public string FavoriteLabel => Selected is { } voice && favorites.Contains(voice.Id) ? "Quitar favorita" : "Marcar favorita";
    public string VoiceDetails => Selected is { } voice ?
        $"{voice.Description}\n{EngineName(voice.Engine)} · {voice.SampleRate:N0} Hz · {voice.Size / (1024d * 1024):N1} MiB\n{voice.License}"
        : "Selecciona una voz del catálogo.";

    public VoiceProfile? Selected
    {
        get => selected;
        set
        {
            if (Set(ref selected, value))
            {
                Notify(nameof(FavoriteLabel));
                Notify(nameof(VoiceDetails));
                ToggleFavorite.Refresh();
                Generate.Refresh();
            }
        }
    }
    public string EngineFilter { get => engineFilter; set { if (Set(ref engineFilter, value ?? "")) Filter(); } }
    public string LocaleFilter { get => localeFilter; set { if (Set(ref localeFilter, value ?? "Todos")) Filter(); } }
    public string CategoryFilter { get => categoryFilter; set { if (Set(ref categoryFilter, value ?? "Todas")) Filter(); } }
    public string Search { get => search; set { if (Set(ref search, value)) Filter(); } }
    public string Fallback { get => fallback; set => Set(ref fallback, value); }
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
    public string Text { get => text; set { if (Set(ref text, value)) Generate.Refresh(); } }

    public VoiceSettings Preferences() => new(Selected?.Engine ?? (EngineFilter.Length == 0 ? "kokoro" : EngineFilter),
        Selected?.Id ?? savedVoice, CurrentAudio(), Mode?.Value ?? VoiceMode.Auto, Preload, Fallback, favorites.ToArray());

    private AudioSettings CurrentAudio() => new(Volume, Speed, Pitch, Device?.Id ?? preferredDevice, Normalize);

    public Task InitializeAsync() => initialLoad ??= LoadAsync();

    private async Task LoadAsync()
    {
        State = "Buscando voces locales";
        Error = "";
        Refresh.Refresh();
        try
        {
            var devicesTask = LoadDevices();
            var caps = await engine.CapabilitiesAsync(lifetime.Token);
            var voices = await engine.ListAsync(lifetime.Token);
            var id = Selected?.Id ?? savedVoice;
            profiles.Clear();
            foreach (var voice in voices) profiles.Add(voice);
            var chosen = voices.FirstOrDefault(voice => voice.Id == id && voice.Installed)
                ?? voices.FirstOrDefault(voice => voice.Engine == EngineFilter && voice.Installed)
                ?? voices.FirstOrDefault(voice => voice.Installed);
            if (chosen is not null && !Matches(chosen))
            {
                EngineFilter = chosen.Engine;
                LocaleFilter = "Todos";
                CategoryFilter = "Todas";
                Search = "";
            }
            Selected = chosen ?? Voices.Cast<VoiceProfile>().FirstOrDefault();
            Runtime = $"Python {caps.Python} · ONNX CPU · Kokoro ONNX 0.6.1 · Piper 1.9.2 opcional";
            SetModes(caps.HighQuality, Mode?.Value ?? VoiceMode.Auto);
            await devicesTask;
            State = chosen is null ? "Instalación de voces pendiente" : "Listo";
            if (Preload && chosen is { Engine: "kokoro" })
            {
                State = "Precargando Kokoro";
                await engine.LoadAsync(chosen.Id, Mode?.Value ?? VoiceMode.Auto, lifetime.Token);
                State = "Listo · Kokoro cargado";
            }
        }
        catch (OperationCanceledException) when (closing) { }
        catch (VoiceFailure fault) { State = "Motor sin iniciar"; Error = Message(fault.Code); }
        finally { Refresh.Refresh(); Generate.Refresh(); }
    }

    private async Task LoadDevices()
    {
        try
        {
            var wanted = preferredDevice;
            devices = await Task.Run(output.GetDevices, lifetime.Token);
            Notify(nameof(Devices));
            Device = devices.FirstOrDefault(value => value.Id == wanted) ?? devices.FirstOrDefault();
        }
        catch (OperationCanceledException) when (closing) { }
        catch (Exception error) when (error is COMException or InvalidOperationException)
        {
            Error = Message("output_lost");
        }
    }

    private void SetModes(bool quality, VoiceMode selected)
    {
        var options = new List<Choice<VoiceMode>>
        {
            new(VoiceMode.Auto, "Automático · CPU"), new(VoiceMode.Cpu, "CPU"), new(VoiceMode.Gaming, "Gaming · CPU limitado")
        };
        if (quality) options.Add(new(VoiceMode.Quality, "Alta calidad · Kokoro FP32"));
        modes = options;
        Notify(nameof(Modes));
        Mode = modes.FirstOrDefault(item => item.Value == selected) ?? modes[0];
    }

    public async Task SpeakCommentAsync(string comment)
    {
        await InitializeAsync();
        if (Selected is null || Busy || closing) return;
        Text = comment;
        Start(comment);
    }

    private void Start(string textValue)
    {
        if (Selected is not { } voice || Busy || closing) return;
        var settings = CurrentAudio();
        var performance = Mode?.Value ?? VoiceMode.Auto;
        if (performance == VoiceMode.Quality && !voice.HighQuality)
        {
            Error = "Alta calidad requiere un modelo Kokoro FP32 instalado.";
            return;
        }
        operation = Run(async token =>
        {
            var progress = new Progress<VoiceEngineStatus>(value =>
            {
                if (!token.IsCancellationRequested)
                    State = Stage(value);
            });
            result = await service.SpeakAsync(new(textValue, voice.Id, settings, performance, Fallback), true, progress, token);
            LastEngine = EngineName(result.Engine);
            ActualDevice = result.Device?.Name ?? Device?.Name ?? "Predeterminado de Windows";
            var synth = result.Cached ? "caché" : $"{result.SynthesisMs:N0} ms";
            var load = result.LoadMs is { } loaded ? $" · carga {loaded:N0} ms" : "";
            Detail = $"Síntesis {synth}{load} · audio {result.DurationSeconds:N2} s";
        });
    }

    private void StartRepeat()
    {
        if (result is not { } last || Busy || closing) return;
        operation = Run(async token =>
        {
            State = "Reproduciendo";
            ActualDevice = (await service.ReplayAsync(last.Wav, Device?.Id ?? "", token)).Name;
        });
    }

    private async Task Run(Func<CancellationToken, Task> action)
    {
        using var scope = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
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
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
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
        if (result is not { } last || Busy) return;
        var dialog = new SaveFileDialog { FileName = "zarek-prueba.wav", DefaultExt = ".wav", Filter = "Audio WAV (*.wav)|*.wav" };
        if (dialog.ShowDialog() != true) return;
        try
        {
            await File.WriteAllBytesAsync(dialog.FileName, last.Wav, lifetime.Token);
            State = "WAV exportado";
        }
        catch (OperationCanceledException) when (closing) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Error = "Windows no pudo guardar el archivo WAV seleccionado.";
        }
    }

    private void ResetSettings()
    {
        Volume = 80;
        Speed = 1;
        Pitch = 0;
        Normalize = true;
        Preload = false;
        Fallback = "piper";
        Mode = Modes[0];
        Device = Devices.FirstOrDefault();
        EngineFilter = "kokoro";
        LocaleFilter = "Todos";
        CategoryFilter = "Todas";
        Search = "";
        favorites.Clear();
        Notify(nameof(FavoriteLabel));
        Selected = profiles.FirstOrDefault(voice => voice.Id == "kokoro.ef_dora" && voice.Installed)
            ?? Voices.Cast<VoiceProfile>().FirstOrDefault();
        State = "Ajustes de voz restablecidos";
        Error = "";
    }

    private void Favorite()
    {
        if (Selected is not { } voice) return;
        if (!favorites.Remove(voice.Id)) favorites.Add(voice.Id);
        Notify(nameof(FavoriteLabel));
        Filter();
    }

    private bool Matches(VoiceProfile voice) =>
        (EngineFilter.Length == 0 || voice.Engine == EngineFilter) &&
        (LocaleFilter == "Todos" || voice.Locale == LocaleFilter) &&
        (CategoryFilter == "Todas" || voice.Gender == CategoryFilter ||
            (CategoryFilter == "Favoritas" && favorites.Contains(voice.Id))) &&
        (Search.Length == 0 || voice.Name.Contains(Search, StringComparison.CurrentCultureIgnoreCase));

    private void Filter()
    {
        if (Voices is null) return;
        Voices.Refresh();
        if (Selected is null || !Matches(Selected))
            Selected = Voices.Cast<VoiceProfile>().FirstOrDefault();
    }

    private void Changed()
    {
        Notify(nameof(Busy));
        Notify(nameof(CanEdit));
        Generate.Refresh();
        Stop.Refresh();
        Repeat.Refresh();
        Export.Refresh();
        Reset.Refresh();
        Refresh.Refresh();
        RefreshDevices.Refresh();
    }

    public async ValueTask DisposeAsync()
    {
        closing = true;
        await lifetime.CancelAsync();
        if (operation is not null) await operation;
        if (initialLoad is not null) await initialLoad;
        await service.DisposeAsync();
        lifetime.Dispose();
    }

    private static string EngineName(string engine) => engine == "piper" ? "Piper" : "Kokoro ONNX";
    private static string Stage(VoiceEngineStatus status) => status switch
    {
        VoiceEngineStatus.Queued => "En cola",
        VoiceEngineStatus.Generating => "Generando voz",
        VoiceEngineStatus.Playing => "Reproduciendo",
        VoiceEngineStatus.Cancelled => "Detenido",
        VoiceEngineStatus.Failed => "Error",
        _ => "Listo"
    };

    private static string Message(string code) => code switch
    {
        "python_missing" or "service_missing" => "Prepara el entorno y los modelos con scripts/prepare-voice.ps1.",
        "model_missing" => "Falta el modelo de la voz seleccionada.",
        "model_corrupt" or "model_path" => "La comprobación de integridad del modelo falló.",
        "engine_missing" => "El motor seleccionado no está instalado.",
        "output_lost" => "No se pudo usar la salida de audio. Revisa los dispositivos de Windows.",
        "gpu_unavailable" => "Esta instalación ofrece inferencia en CPU.",
        "empty_text" => "Escribe texto antes de generar audio.",
        "text_too_long" => "El texto es demasiado extenso para una solicitud. Divídelo en varias pruebas.",
        "queue_full" or "busy" => "El motor está ocupado. Espera a que termine la prueba activa.",
        "timeout" => "El motor no respondió dentro del tiempo de espera.",
        "process_exited" => "El proceso de voz se cerró. La siguiente solicitud puede reiniciarlo.",
        _ => "No se pudo generar el audio. Prueba otra voz o vuelve a cargar el catálogo."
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
