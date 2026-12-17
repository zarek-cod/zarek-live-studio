using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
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
    private readonly EventRows rows = new();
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
    private Choice<EventType?>? category;
    private Choice<string>? scenario;
    private Counters lastCounters = new();
    private TimeSpan elapsed;

    public DashboardViewModel(ConnectionController controller, SettingsStore store)
    {
        this.controller = controller;
        this.store = store;
        VisibleRows = CollectionViewSource.GetDefaultView(rows);
        VisibleRows.Filter = value => value is EventRow row && Matches(row);
        Connect = new(Start, () => CanConnect);
        Disconnect = new(Stop, () => state.Active);
        Generate = new(GenerateScenario, () => IsSimulation && IsConnected && !busy && !closing);
        Clear = new(() => { controller.Events.Take(2048); rows.Clear(); });
        Reset = new(ResetSettings, () => CanConnect);
        category = Categories[0];
        scenario = Scenarios[0];
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action<EventRow>? ScrollRequested;
    public ICollectionView VisibleRows { get; }
    public Command Connect { get; }
    public Command Disconnect { get; }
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
    public string Username { get => username; set => Set(ref username, value); }
    public string Seed { get => seed; set => Set(ref seed, value); }
    public int SelectedCount { get => selectedCount; set => Set(ref selectedCount, value); }
    public int MaxRetries { get => maxRetries; set => Set(ref maxRetries, value); }
    public bool AutoReconnect { get => autoReconnect; set => Set(ref autoReconnect, value); }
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
    public bool CanConnect => !state.Active && !closing;
    public bool IsConnected => state.State == LiveState.Connected;
    public string StopLabel => state.State is LiveState.Connecting or LiveState.Reconnecting ? "_Cancelar" : "_Desconectar";
    public string ModeLabel => IsSimulation ? "SIMULACIÓN" : "TIKTOK LIVE · REAL";
    public string StateLabel => Labels.State(state.State);
    public string ProviderLabel => IsSimulation ? "Generador local determinista" : "tiklive/core 0.6.0 · Solo lectura";
    public string Diagnostic =>
        $"Conector {StateLabel}\nProceso {(state.ProcessId is { } pid ? $"activo · PID {pid}" : "detenido")}\n" +
        $"Último error {(state.LastError is { } fault ? Labels.Fault(fault) : "—")}\n" +
        $"Reconexiones {state.Retries:N0} · recibidos {lastCounters.Received:N0}\n" +
        $"Procesados {lastCounters.Processed:N0} · descartados {lastCounters.Discarded:N0}\n" +
        $"Duplicados {lastCounters.Duplicate:N0} · inválidos {lastCounters.Invalid:N0} · cola {lastCounters.Overflow:N0}\n" +
        $"Vista previa 0.1.0 · IPC v{LiveEvent.ContractVersion}\n" +
        $"Node {state.NodeVersion ?? "—"} · .NET {Environment.Version}";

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
            Notice = "Escribe un nombre válido, @usuario o una URL de perfil o LIVE de TikTok.";
            return;
        }
        if (controller.Start(handle ?? "simulacion", mode, connection with { AutoReconnect = AutoReconnect, MaxRetries = MaxRetries }))
        {
            if (handle is not null) Username = handle;
            Notice = "";
            rows.Clear();
            Update();
        }
    }

    private async void Stop()
    {
        await controller.StopAsync();
        Update();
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
        var current = controller.Snapshot;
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

        var batch = controller.Events.Take(512).Select(Labels.Row).ToList();
        rows.Append(batch, HistoryLimit);
        if (AutoScroll && batch.TakeLast(HistoryLimit).LastOrDefault(Matches) is { } last)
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
        foreach (var name in new[] { nameof(IsSimulation), nameof(CanConnect), nameof(IsConnected), nameof(StateLabel),
            nameof(ModeLabel), nameof(ProviderLabel), nameof(StopLabel), nameof(Diagnostic) })
            Notify(name);
        Connect.Refresh();
        Disconnect.Refresh();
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

    public Preferences Preferences(double width, double height) =>
        new(Username: Username, Mode: SelectedMode == Modes[0] ? Origin.Simulated : Origin.Real,
            Connection: connection with { AutoReconnect = AutoReconnect, MaxRetries = MaxRetries },
            Search: Search, Category: SelectedCategory?.Value, AutoScroll: AutoScroll, HistoryLimit: HistoryLimit,
            Width: width, Height: height);

    public async Task CloseAsync(double width, double height)
    {
        closing = true;
        NotifySession();
        await controller.StopAsync();
        await store.SaveAsync(Preferences(width, height));
    }

    public event Action? PreferencesReset;

    private async void ResetSettings()
    {
        try
        {
            await store.ResetAsync();
            Load(new Preferences().Validated(), false);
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

internal sealed class EventRows : ObservableCollection<EventRow>
{
    public void Append(List<EventRow> rows, int limit)
    {
        if (rows.Count == 0)
            return;
        if (rows.Count < 12)
        {
            while (Count > 0 && Count + rows.Count > limit) RemoveAt(0);
            foreach (var row in rows) Add(row);
            return;
        }

        while (Items.Count > 0 && Items.Count + rows.Count > limit) Items.RemoveAt(0);
        foreach (var row in rows.TakeLast(limit)) Items.Add(row);
        OnPropertyChanged(new(nameof(Count)));
        OnPropertyChanged(new("Item[]"));
        OnCollectionChanged(new(NotifyCollectionChangedAction.Reset));
    }
}

public sealed class Command(Action action, Func<bool>? condition = null) : ICommand
{
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => condition?.Invoke() ?? true;
    public void Execute(object? parameter) { if (CanExecute(parameter)) action(); }
    public void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
