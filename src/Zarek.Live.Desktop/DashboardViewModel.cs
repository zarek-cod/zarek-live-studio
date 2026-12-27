using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using Zarek.Live.Core;
using Zarek.Live.Infrastructure;

namespace Zarek.Live.Desktop;

public sealed record Choice<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

public sealed class Metric(string name, string value = "0") : INotifyPropertyChanged
{
    public string Name { get; } = name;
    public string Value { get; private set; } = value;
    public event PropertyChangedEventHandler? PropertyChanged;

    public void Update(string display)
    {
        if (Value == display) return;
        Value = display;
        PropertyChanged?.Invoke(this, new(nameof(Value)));
    }
}
public sealed record EventRow(string Time, string Type, string User, string Content, string State, string Origin, EventType Category);

public sealed class DashboardViewModel : INotifyPropertyChanged
{
    private readonly ConnectionController controller;
    private readonly SettingsStore store;
    private readonly IConnectorProvider? checkProvider;
    private readonly ObservableCollection<EventRow> rows = new();
    private static readonly string AppVersion = typeof(DashboardViewModel).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "—";
    private ConnectionSnapshot state = new();
    private ConnectionOptions connection = new();
    private string selectedMode = "Simulación local";
    private string username = "";
    private string search = "";
    private string seed = "42";
    private string notice = "";
    private bool autoScroll = true;
    private int historyLimit = 1000;
    private int maxRetries = 4;
    private int selectedCount = 10;
    private bool autoReconnect = true;
    private bool busy;
    private bool closing;
    private bool disconnecting;
    private bool invalidInput;
    private bool showErrorDetails;
    private CancellationTokenSource? checkCancellation;
    private Task? checkTask;
    private string checkResult = "";
    private string diagnosticFeedback = "";
    private Choice<EventType?>? category;
    private Choice<string>? scenario;
    private Counters lastCounters = new();
    private TimeSpan elapsed;

    public DashboardViewModel(ConnectionController controller, SettingsStore store, IConnectorProvider? checkProvider = null)
    {
        this.controller = controller;
        this.store = store;
        this.checkProvider = checkProvider;
        VisibleRows = CollectionViewSource.GetDefaultView(rows);
        VisibleRows.Filter = value => value is EventRow row && Matches(row);
        Connect = new(Start, () => CanConnect);
        Disconnect = new(Stop, () => state.Active || checkCancellation is not null);
        CheckConnection = new(StartCheck, () => checkProvider is not null && CanConnect);
        ViewError = new(() => ShowErrorDetails = !ShowErrorDetails, () => DiagnosticFault is not null);
        CopyDiagnostic = new(CopyDiagnosticText);
        OpenLogs = new(OpenLogDirectory);
        Generate = new(GenerateScenario, () => IsSimulation && IsConnected && !busy && !closing);
        Clear = new(() => { controller.Events.Take(2048); rows.Clear(); });
        Reset = new(ResetSettings, () => CanConnect);
        category = Categories[0];
        scenario = Scenarios[0];
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action<EventRow>? ScrollRequested;
    internal event Action<ConnectionSnapshot?, IReadOnlyList<LiveEvent>>? EventsReceived;
    public ICollectionView VisibleRows { get; }
    public Command Connect { get; }
    public Command Disconnect { get; }
    public Command CheckConnection { get; }
    public Command ViewError { get; }
    public Command CopyDiagnostic { get; }
    public Command OpenLogs { get; }
    public Command Generate { get; }
    public Command Clear { get; }
    public Command Reset { get; }

    public string[] Modes { get; } = ["Simulación local", "TikTok LIVE"];
    public int[] RetryLimits { get; } = Enumerable.Range(0, 9).ToArray();
    public int[] Counts { get; } = [10, 100, 1000, 10000];
    public int[] HistoryLimits { get; } = [100, 500, 1000, 2000, 5000];
    public Choice<EventType?>[] Categories { get; } = [new(null, "Todas las categorías"),
        .. Enum.GetValues<EventType>().Select(t => new Choice<EventType?>(t, Labels.Type(t)))];

    public Choice<string>[] Scenarios { get; } =
    [
        new("normal", "Lote de eventos"), new("burst", "Ráfagas"), new("comment", "Comentario"),
        new("gift", "Regalo"), new("streak", "Racha acumulativa"), new("join", "Entrada"),
        new("follow", "Seguidor"), new("share", "Compartido"), new("like", "Likes"),
        new("viewers", "Espectadores"), new("error", "Error recuperable"),
        new("disconnect", "Desconexión"), new("reconnect", "Pérdida y reconexión"),
        new("end", "Fin de sesión"), new("duplicates", "Eventos duplicados"),
        new("outOfOrder", "Fuera de orden"), new("unicode", "Español y emojis"),
        new("long", "Comentario largo"), new("invalid", "Payloads inválidos"), new("crash", "Cierre inesperado")
    ];

    public string SelectedMode
    {
        get => selectedMode;
        set
        {
            if (Set(ref selectedMode, value))
                NotifySession();
        }
    }
    public string Username
    {
        get => username;
        set
        {
            if (Set(ref username, value) && invalidInput)
            {
                invalidInput = false;
                Notice = "";
                NotifySession();
            }
        }
    }
    public string Seed { get => seed; set => Set(ref seed, value); }
    public int SelectedCount { get => selectedCount; set => Set(ref selectedCount, value); }
    public int MaxRetries
    {
        get => maxRetries;
        set { if (Set(ref maxRetries, value)) Notify(nameof(Diagnostic)); }
    }
    public bool AutoReconnect
    {
        get => autoReconnect;
        set { if (Set(ref autoReconnect, value)) Notify(nameof(Diagnostic)); }
    }
    public bool AutoScroll { get => autoScroll; set => Set(ref autoScroll, value); }
    public string Notice { get => notice; private set => Set(ref notice, value); }

    public int HistoryLimit
    {
        get => historyLimit;
        set { if (Set(ref historyLimit, value)) TrimHistory(); }
    }
    public string Search
    {
        get => search;
        set { if (Set(ref search, value)) VisibleRows.Refresh(); }
    }
    public Choice<EventType?>? SelectedCategory
    {
        get => category;
        set { if (Set(ref category, value)) VisibleRows.Refresh(); }
    }
    public Choice<string>? SelectedScenario
    {
        get => scenario;
        set { if (Set(ref scenario, value)) Notify(nameof(UsesCount)); }
    }

    public bool UsesCount => SelectedScenario?.Value is "normal" or "burst";
    public bool IsSimulation => (state.Active ? state.Origin == Origin.Simulated : SelectedMode == Modes[0]);
    public bool CanConnect => !state.Active && checkCancellation is null && !closing;
    public bool IsConnected => state.State == LiveState.Connected;
    public string StopLabel => checkCancellation is not null || state.State is LiveState.Connecting or LiveState.Reconnecting
        ? "_Cancelar" : "_Desconectar";
    public string ModeLabel => IsSimulation ? "SIMULACIÓN" : "TIKTOK LIVE · REAL";
    public string StateLabel => Labels.State(state.State);
    public string ProviderLabel => IsSimulation ? "Generador local determinista" : "tiklive/core · Solo lectura";
    public string CheckResult { get => checkResult; private set => Set(ref checkResult, value); }
    public string DiagnosticFeedback { get => diagnosticFeedback; private set => Set(ref diagnosticFeedback, value); }
    public bool ShowErrorDetails
    {
        get => showErrorDetails;
        private set
        {
            if (Set(ref showErrorDetails, value))
                Notify(nameof(ViewErrorLabel));
        }
    }
    public string ViewErrorLabel => ShowErrorDetails ? "Ocultar detalles del error" : "Ver detalles del error";
    private FaultCode? DiagnosticFault => invalidInput ? FaultCode.InvalidAccount : state.LastError;
    private string DiagnosticStage => Labels.Stage(invalidInput ? ConnectionStage.ValidateUser : state.Stage);
    private string DiagnosticReason => (invalidInput, DiagnosticFault, state.LastDiagnostic?.Cause) switch
    {
        (true, _, _) => "El usuario o enlace no tiene un formato válido",
        (_, FaultCode.Incompatible, "sessionUnavailable") => "TikTok no habilitó la sesión anónima necesaria",
        (_, { } fault, _) => Labels.Fault(fault),
        _ => "—"
    };
    private int AttemptLimit => state.Attempt > 0 ? state.MaxAttempts : AutoReconnect ? MaxRetries + 1 : 1;
    private string Reconnection => state.State switch
    {
        LiveState.Reconnecting => "en curso",
        _ when AttemptLimit <= 1 => "desactivada",
        LiveState.Error when state.Attempt >= AttemptLimit => "límite alcanzado",
        LiveState.Error or LiveState.Offline or LiveState.Ended => "detenida",
        _ => "automática"
    };

    public string Diagnostic =>
        $"Conector {StateLabel}\nProceso {(state.ProcessId is { } pid ? $"activo · PID {pid}" : "detenido")}\n" +
        $"Etapa · {DiagnosticStage}\nÚltimo error · {DiagnosticReason}\n" +
        $"Intento {(state.Attempt > 0 ? state.Attempt.ToString(CultureInfo.CurrentCulture) : "—")} de {AttemptLimit}\n" +
        $"Reconexión {Reconnection}\n" +
        $"Reconexiones {state.Retries:N0} · recibidos {lastCounters.Received:N0}\n" +
        $"Procesados {lastCounters.Processed:N0} · descartados {lastCounters.Discarded:N0}\n" +
        $"Duplicados {lastCounters.Duplicate:N0} · inválidos {lastCounters.Invalid:N0} · cola {lastCounters.Overflow:N0}\n" +
        $"Versión del conector · {state.ConnectorVersion ?? "—"}\n" +
        $"ZAREK {AppVersion} · IPC v{LiveEvent.ContractVersion}\n" +
        $"Node {state.NodeVersion ?? "—"} · .NET {Environment.Version}";

    public string ErrorDetails
    {
        get
        {
            if (invalidInput || state.LastDiagnostic is not { } detail)
                return $"{DiagnosticReason}\nEtapa · {DiagnosticStage}";
            var lines = new List<string>
            {
                DiagnosticReason,
                $"ID · {detail.Id:D}",
                $"Fecha UTC · {detail.At.UtcDateTime:yyyy-MM-dd HH:mm:ss.fff}",
                $"Etapa del fallo · {Labels.Stage(detail.Stage)}",
                $"Código · {detail.Fault ?? DiagnosticFault}",
                $"Intento · {detail.Attempt}",
                $"Duración · {detail.ElapsedMs:N0} ms",
                $"Conector · {detail.ConnectorVersion}",
                $"Node · {detail.NodeVersion}"
            };
            if (detail.ExceptionType is { Length: > 0 } type) lines.Add($"Excepción · {type}");
            if (detail.Cause is { Length: > 0 } cause) lines.Add($"Causa · {cause}");
            if (detail.Cause == "sessionUnavailable")
                lines.Add("El servidor respondió sin habilitar el acceso anónimo. El intento se detuvo antes de abrir el chat.");
            if (detail.HttpStatus is { } http) lines.Add($"HTTP · {http}");
            if (detail.WebSocketCode is { } ws) lines.Add($"WebSocket · {ws}");
            if (detail.RetryAfterSeconds is { } wait) lines.Add($"Espera indicada · {wait} s");
            return string.Join("\n", lines);
        }
    }

    public Metric[] Statistics { get; } =
    [
        new("Comentarios"), new("Regalos"), new("Entradas detectadas"), new("Seguidores"),
        new("Compartidos"), new("Likes"), new("Espectadores", "—"), new("Duración", "00:00:00")
    ];

    private void Start()
    {
        var mode = SelectedMode == Modes[0] ? Origin.Simulated : Origin.Real;
        var handle = TikTokUsername.Normalize(Username);
        if (handle is null && (mode == Origin.Real || !string.IsNullOrWhiteSpace(Username)))
        {
            invalidInput = true;
            Notice = "Escribe un nombre válido, @usuario o una URL de perfil o LIVE de TikTok.";
            NotifySession();
            return;
        }
        if (controller.Start(handle ?? "simulacion", mode, connection with { AutoReconnect = AutoReconnect, MaxRetries = MaxRetries }))
        {
            invalidInput = false;
            ShowErrorDetails = false;
            DiagnosticFeedback = "";
            if (handle is not null) Username = handle;
            Notice = "";
            rows.Clear();
            Update();
        }
    }

    private async void Stop()
    {
        if (checkCancellation is { } check)
        {
            check.Cancel();
            return;
        }
        disconnecting = true;
        EventsReceived?.Invoke(null, []);
        try { await controller.StopAsync(); }
        finally
        {
            disconnecting = false;
            Update();
        }
    }

    private void StartCheck()
    {
        if (checkProvider is null) return;
        var cancellation = new CancellationTokenSource();
        checkCancellation = cancellation;
        CheckResult = "Comprobando el conector…";
        DiagnosticFeedback = "";
        NotifySession();
        checkTask = RunCheckAsync(checkProvider, !IsSimulation, cancellation);
    }

    private async Task RunCheckAsync(IConnectorProvider connector, bool checkNetwork, CancellationTokenSource cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            CheckResult = await ConnectionCheck.RunAsync(connector, checkNetwork, timeout.Token);
        }
        catch (OperationCanceledException)
        {
            CheckResult = cancellation.IsCancellationRequested
                ? "Comprobación cancelada." : "Se agotó el tiempo de la comprobación.";
        }
        catch (ConnectorException error)
        {
            CheckResult = $"Falló la comprobación local · {Labels.Fault(error.Code)}.";
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or
            Win32Exception or UnauthorizedAccessException)
        {
            CheckResult = "No se pudo iniciar la comprobación local.";
        }
        finally
        {
            checkCancellation = null;
            cancellation.Dispose();
            NotifySession();
        }
    }

    private void CopyDiagnosticText()
    {
        var mode = state.Attempt > 0
            ? state.Origin == Origin.Simulated ? "SIMULACIÓN" : "TIKTOK LIVE · REAL"
            : ModeLabel;
        var text = $"ZAREK LIVE STUDIO · {mode}\nFecha UTC · {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss}\n{Diagnostic}";
        if (DiagnosticFault is not null) text += $"\n\n{ErrorDetails}";
        if (CheckResult.Length > 0) text += $"\n\nComprobación · {CheckResult}";
        try
        {
            Clipboard.SetText(text);
            DiagnosticFeedback = "Diagnóstico copiado.";
        }
        catch (ExternalException)
        {
            DiagnosticFeedback = "El portapapeles está ocupado. Intenta copiar de nuevo.";
        }
    }

    private void OpenLogDirectory()
    {
        try
        {
            var directory = Directory.CreateDirectory(SettingsStore.DefaultDirectory);
            using var shell = Process.Start(new ProcessStartInfo(directory.FullName) { UseShellExecute = true });
            DiagnosticFeedback = "";
        }
        catch (Exception error) when (error is IOException or Win32Exception or UnauthorizedAccessException)
        {
            DiagnosticFeedback = "No se pudo abrir la carpeta de registros.";
        }
    }

    private async void GenerateScenario()
    {
        if (!uint.TryParse(Seed, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
        {
            Notice = "Usa una semilla entera entre 0 y 4 294 967 295.";
            return;
        }
        await GenerateAsync(new(SelectedScenario?.Value ?? "normal", SelectedCount, parsed));
    }

    internal async Task GenerateAsync(SimulationRequest request)
    {
        busy = true;
        Generate.Refresh();
        try
        {
            await controller.SimulateAsync(request);
            Notice = "";
        }
        catch (InvalidOperationException error) { Notice = error.Message; }
        catch (ConnectorException error) { Notice = Labels.Fault(error.Code); }
        finally { busy = false; Generate.Refresh(); }
    }

    public void Update()
    {
        var events = controller.TakeEvents(320, out var current);
        if (state != current)
        {
            state = current;
            NotifySession();
        }

        var counters = controller.Events.Snapshot;
        elapsed = state.Started is { } start ? (state.Finished ?? DateTimeOffset.UtcNow) - start : TimeSpan.Zero;
        if (counters != lastCounters)
        {
            lastCounters = counters;
            Statistics[0].Update($"{counters.Comments:N0}");
            Statistics[1].Update($"{counters.Gifts:N0}");
            Statistics[2].Update($"{counters.Joins:N0}");
            Statistics[3].Update($"{counters.Follows:N0}");
            Statistics[4].Update($"{counters.Shares:N0}");
            Statistics[5].Update($"{counters.Likes:N0}");
            Statistics[6].Update(counters.Viewers?.ToString("N0") ?? "—");
            Notify(nameof(Diagnostic));
        }
        Statistics[7].Update($"{(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}");

        EventsReceived?.Invoke(disconnecting || state.State != LiveState.Connected ? null : state, events);
        var batch = events.Select(Labels.Row).TakeLast(HistoryLimit).ToList();
        while (rows.Count + batch.Count > HistoryLimit)
            rows.RemoveAt(0);
        foreach (var row in batch)
            rows.Add(row);
        if (AutoScroll && batch.LastOrDefault(Matches) is { } last)
            ScrollRequested?.Invoke(last);
    }

    private bool Matches(EventRow row) =>
        (SelectedCategory?.Value is null || SelectedCategory.Value == row.Category) &&
        (Search.Length == 0 || row.User.Contains(Search, StringComparison.CurrentCultureIgnoreCase) ||
            row.Content.Contains(Search, StringComparison.CurrentCultureIgnoreCase));

    private void TrimHistory()
    {
        while (rows.Count > HistoryLimit)
            rows.RemoveAt(0);
    }

    private void NotifySession()
    {
        if (DiagnosticFault is null)
            ShowErrorDetails = false;
        foreach (var name in new[] { nameof(IsSimulation), nameof(CanConnect), nameof(IsConnected), nameof(StateLabel),
            nameof(ModeLabel), nameof(ProviderLabel), nameof(StopLabel), nameof(Diagnostic), nameof(ErrorDetails) })
            Notify(name);
        Connect.Refresh();
        Disconnect.Refresh();
        CheckConnection.Refresh();
        ViewError.Refresh();
        Generate.Refresh();
        Reset.Refresh();
    }

    public void Load(Preferences preferences, bool recovered)
    {
        Username = preferences.Username;
        SelectedMode = preferences.Mode == Origin.Simulated ? Modes[0] : Modes[1];
        connection = preferences.Connection ?? new();
        AutoReconnect = connection.AutoReconnect;
        MaxRetries = connection.MaxRetries;
        Search = preferences.Search;
        SelectedCategory = Categories.First(choice => choice.Value == preferences.Category);
        AutoScroll = preferences.AutoScroll;
        HistoryLimit = HistoryLimits.LastOrDefault(n => n <= preferences.HistoryLimit, 1000);
        Notice = recovered ? "Se recuperaron los ajustes predeterminados." : "";
    }

    public Func<VoiceSettings?>? CurrentVoiceSettings { get; set; }

    public Preferences Preferences(double width, double height) =>
        new(Username: Username, Mode: SelectedMode == Modes[0] ? Origin.Simulated : Origin.Real,
            Connection: connection with { AutoReconnect = AutoReconnect, MaxRetries = MaxRetries },
            Search: Search, Category: SelectedCategory?.Value, AutoScroll: AutoScroll, HistoryLimit: HistoryLimit,
            Width: width, Height: height, Voice: CurrentVoiceSettings?.Invoke());

    public async Task CloseAsync(double width, double height)
    {
        closing = true;
        checkCancellation?.Cancel();
        NotifySession();
        await controller.StopAsync();
        if (checkTask is { } pending)
            await pending;
        await store.SaveAsync(Preferences(width, height));
    }

    public event Action? PreferencesReset;

    private async void ResetSettings()
    {
        try
        {
            var reset = new Preferences(Voice: CurrentVoiceSettings?.Invoke()).Validated();
            await store.SaveAsync(reset);
            Load(reset, false);
            PreferencesReset?.Invoke();
            Notice = "Preferencias restablecidas.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Notice = "No se pudieron guardar las preferencias.";
        }
    }

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Notify(name);
        return true;
    }

    private void Notify(string? name) => PropertyChanged?.Invoke(this, new(name));
}

public sealed class Command(Action action, Func<bool>? condition = null) : ICommand
{
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => condition?.Invoke() ?? true;
    public void Execute(object? parameter) { if (CanExecute(parameter)) action(); }
    public void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
