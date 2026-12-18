using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using Microsoft.Win32;
using Zarek.Live.Core;
using Zarek.Live.Infrastructure;

namespace Zarek.Live.Desktop;

public sealed class VoiceCard(VoiceProfile? voice, CharacterVoiceEntry? entry, bool favorite, bool cuda) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public VoiceProfile? Voice { get; } = voice;
    public CharacterVoiceEntry? Entry { get; } = entry;
    public string Id => Entry?.Id ?? Voice!.Id;
    public string Name => Entry?.Name ?? Voice!.Name;
    public string Character => Entry?.Character ?? "";
    public string Franchise => Entry?.Franchise ?? "";
    public string Category => Entry?.Category ?? "natural";
    public string Locale => Entry?.Locale ?? Voice?.Locale ?? "";
    public string Engine => Entry?.Engine ?? Voice?.Engine ?? "";
    public string Gender => Entry?.Gender ?? Voice?.Gender ?? "";
    public string Quality => Entry?.Quality ?? "";
    public bool Gpu => Entry?.Gpu == true || cuda && Voice is { Engine: "kokoro", Installed: true, HighQuality: true };
    public long Size => Entry?.Size ?? Voice?.Size ?? 0;
    public bool Installed => Entry?.Installed ?? Voice?.Installed == true;
    public bool Playable => Voice?.Installed == true && (Entry?.Playable ?? true);
    public bool Downloadable => Entry?.Downloadable == true && !Installed;
    public bool CanRemove => Entry?.InstalledAt is not null && Id.StartsWith("custom.", StringComparison.Ordinal);
    public string Collection => string.IsNullOrWhiteSpace(Franchise) ? VoiceLibraryViewModel.CategoryName(Category) : Franchise;
    public string State => Playable ? "Funcional" : Installed ? "Instalada" : VoiceLibraryViewModel.StatusName(Entry?.Status);
    public string AccessibleName => $"{Name}, {State}" + (IsFavorite ? ", favorita" : "");
    public string Subtitle => string.Join(" · ", new[] { VoiceViewModel.EngineName(Engine),
        Entry is { BaseVoiceId.Length: 0 } && Locale.Length > 0 ? $"Entrenamiento {Locale}" : Locale,
        Size > 0 ? $"{Size / (1024d * 1024):N1} MiB" : "" }
        .Where(value => !string.IsNullOrWhiteSpace(value)));
    public string QualityLabel => string.IsNullOrWhiteSpace(Quality) ? "Calidad sin evaluar" : Quality;
    public string Details => string.Join("\n", new[] { Entry?.Description ?? Voice?.Description,
        QualityLabel,
        Entry?.License ?? Voice?.License, Entry?.Author, Entry?.Version }.Where(value => !string.IsNullOrWhiteSpace(value)));
    public string FavoriteLabel => IsFavorite ? "Quitar favorita" : "Marcar favorita";
    public bool IsFavorite { get; private set; } = favorite;

    internal void SetFavorite(bool value)
    {
        if (IsFavorite == value) return;
        IsFavorite = value;
        PropertyChanged?.Invoke(this, new(nameof(IsFavorite)));
        PropertyChanged?.Invoke(this, new(nameof(FavoriteLabel)));
        PropertyChanged?.Invoke(this, new(nameof(AccessibleName)));
    }
}

public sealed class VoiceLibraryViewModel : INotifyPropertyChanged
{
    private readonly CharacterVoiceLibrary? library;
    private readonly Func<bool> canManage;
    private readonly Action<VoiceProfile> selectVoice;
    private readonly Func<VoiceProfile, CancellationToken, Task> tryVoice;
    private readonly Func<CharacterVoiceEntry, CancellationToken, Task> tryImport;
    private readonly Func<Task> reload;
    private readonly List<VoiceCard> cards = [];
    private readonly HashSet<string> favorites;
    private readonly Dictionary<string, (int Count, double? Latency)> usage = new(StringComparer.Ordinal);
    private readonly ListCollectionView view;
    private VoiceCard? selected;
    private string search = "", category = "", franchise = "", locale = "", gender = "", engine = "";
    private string install = "", size = "", gpu = "", quality = "", order = "";
    private string feedback = "", importPath = "", storagePreference;
    private CharacterVoiceEntry? importCandidate;
    private CancellationTokenSource? request;
    private Task? pending;
    private double progress;
    private bool closing;
    private bool refreshing;

    public VoiceLibraryViewModel(CharacterVoiceLibrary? library, string storagePreference, HashSet<string> favorites,
        Func<bool> canManage, Action<VoiceProfile> selectVoice, Func<VoiceProfile, CancellationToken, Task> tryVoice,
        Func<CharacterVoiceEntry, CancellationToken, Task> tryImport, Func<Task> reload)
    {
        this.library = library;
        this.storagePreference = storagePreference;
        this.favorites = favorites;
        this.canManage = canManage;
        this.selectVoice = selectVoice;
        this.tryVoice = tryVoice;
        this.tryImport = tryImport;
        this.reload = reload;
        view = new(cards);
        view.Filter = item => item is VoiceCard card && Matches(card);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(VoiceCard.Collection)));
        view.CustomSort = Comparer<VoiceCard>.Create(Compare);
        Choose = new(card => selectVoice(card.Voice!), card => Ready && card.Playable);
        Test = new(card => Run(token => tryVoice(card.Voice!, token)), card => Ready && card.Playable);
        Install = new(card => Download([card]), card => Ready && library is not null && card.Downloadable);
        Favorite = new(ToggleFavorite, _ => !closing);
        Remove = new(RemoveSelected, () => Ready && library is not null && Selected?.CanRemove == true);
        DownloadFavorites = new(() => Download(cards.Where(card => card.IsFavorite && card.Downloadable).ToArray()),
            () => Ready && library is not null && cards.Any(card => card.IsFavorite && card.Downloadable));
        DownloadCollection = new(() => Download(cards.Where(card => card.Franchise == Franchise && card.Downloadable).ToArray()),
            () => Ready && library is not null && Franchise.Length > 0 && cards.Any(card => card.Franchise == Franchise && card.Downloadable));
        Import = new(PickImport, () => Ready && library is not null);
        PreviewImport = new(Preview, () => Ready && HasImport);
        ConfirmImport = new(CommitImport, () => Ready && HasImport);
        DismissImport = new(ClearImport, () => Ready && HasImport);
        Cancel = new(() => request?.Cancel(), () => request is { IsCancellationRequested: false });
        ChangeStorage = new(PickStorage, () => Ready && library is not null);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? ActivityChanged;
    public ICollectionView Items => view;
    public VoiceCardCommand Choose { get; }
    public VoiceCardCommand Test { get; }
    public VoiceCardCommand Install { get; }
    public VoiceCardCommand Favorite { get; }
    public Command Remove { get; }
    public Command DownloadFavorites { get; }
    public Command DownloadCollection { get; }
    public Command Import { get; }
    public Command PreviewImport { get; }
    public Command ConfirmImport { get; }
    public Command DismissImport { get; }
    public Command Cancel { get; }
    public Command ChangeStorage { get; }

    public Choice<string>[] Categories { get; } =
    [
        new("", "Todas las voces"), new("installed", "Instaladas"), new("favorite", "Favoritas"),
        new("anime", "Anime"), new("videogames", "Videojuegos"), new("animation", "Personajes animados"),
        new("movies", "Películas"), new("narrators", "Narradores"), new("natural", "Voces naturales"),
        new("original", "Voces originales"), new("custom", "Personalizadas"), new("other", "Otras voces")
    ];
    public Choice<string>[] InstallationFilters { get; } =
        [new("", "Cualquier estado"), new("playable", "Funcionales"), new("installed", "Instaladas"),
         new("downloadable", "Descargables"), new("research", "En investigación")];
    public Choice<string>[] SizeFilters { get; } =
        [new("", "Cualquier tamaño"), new("small", "Hasta 64 MiB"), new("medium", "64–256 MiB"), new("large", "Más de 256 MiB")];
    public Choice<string>[] QualityFilters { get; } =
        [new("", "Cualquier evaluación"), new("evaluated", "Evaluación disponible"), new("pending", "Evaluación pendiente")];
    public Choice<string>[] GpuFilters { get; } =
        [new("", "Cualquier ejecución"), new("gpu", "GPU verificada"), new("cpu", "CPU disponible")];
    public Choice<string>[] Orders { get; } =
        [new("", "Alfabético"), new("usage", "Más utilizadas"), new("recent", "Instalación reciente"),
         new("size", "Menor tamaño"), new("latency", "Menor latencia"), new("favorite", "Favoritas primero")];
    public IReadOnlyList<Choice<string>> Franchises { get; private set; } = [new("", "Todas las franquicias")];
    public IReadOnlyList<Choice<string>> Locales { get; private set; } = [new("", "Todos los idiomas")];
    public IReadOnlyList<Choice<string>> Genders { get; private set; } = [new("", "Cualquier género vocal")];
    public IReadOnlyList<Choice<string>> Engines { get; private set; } = [new("", "Todos los motores")];
    public bool Busy => request is not null;
    public bool HasImport => importCandidate is not null;
    private bool Ready => !Busy && !refreshing && !closing && canManage();
    public string Summary => $"{view.Count:N0} de {cards.Count:N0} voces · {cards.Count(card => card.Installed):N0} instaladas · {cards.Count(card => card.Playable):N0} funcionales";
    public string StoragePreference => storagePreference;
    public string StorageLocation => library?.StorageRoot ?? "";
    public VoiceImportDraft? ImportDraft { get; private set; }
    public IReadOnlyList<Choice<string>> ImportCategories => Categories.Skip(3).Where(item => item.Value != "natural").ToArray();
    public bool HasFeedback => !string.IsNullOrEmpty(Feedback);
    public string ImportDetails => importCandidate is { } candidate
        ? string.Join(" · ", new[] { candidate.Locale, $"Voz base {candidate.BaseVoiceId}",
            candidate.ExportAllowed ? "Exportación WAV permitida" : "Exportación WAV restringida" }
            .Where(value => !string.IsNullOrWhiteSpace(value)))
        : "";
    public double Progress { get => progress; private set => Set(ref progress, value); }
    public string Feedback
    {
        get => feedback;
        private set
        {
            if (Set(ref feedback, value))
                Notify(nameof(HasFeedback));
        }
    }
    public VoiceCard? Selected { get => selected; set { if (Set(ref selected, value)) Remove.Refresh(); } }
    public string Search { get => search; set => Filter(ref search, value); }
    public string Category { get => category; set => Filter(ref category, value); }
    public string Franchise { get => franchise; set => Filter(ref franchise, value); }
    public string Locale { get => locale; set => Filter(ref locale, value); }
    public string Gender { get => gender; set => Filter(ref gender, value); }
    public string Engine { get => engine; set => Filter(ref engine, value); }
    public string Installation { get => install; set => Filter(ref install, value); }
    public string SizeFilter { get => size; set => Filter(ref size, value); }
    public string GpuFilter { get => gpu; set => Filter(ref gpu, value); }
    public string QualityFilter { get => quality; set => Filter(ref quality, value); }
    public string Order { get => order; set => Filter(ref order, value); }

    public void Rebuild(IReadOnlyList<VoiceProfile> voices, string? activeId, bool cuda)
    {
        var retainedId = Selected?.Id ?? activeId;
        var profiles = voices.ToDictionary(voice => voice.Id, StringComparer.Ordinal);
        IReadOnlyList<CharacterVoiceEntry> managed = [];
        try { managed = library?.List() ?? []; }
        catch (Exception error) when (error is VoiceFailure or JsonException or IOException or UnauthorizedAccessException)
        {
            Feedback = "No se pudo cargar el catálogo de personajes.";
        }
        cards.Clear();
        foreach (var entry in managed)
        {
            profiles.Remove(entry.Id, out var voice);
            cards.Add(new(voice, entry, favorites.Contains(entry.Id), cuda));
        }
        foreach (var voice in profiles.Values)
            cards.Add(new(voice, null, favorites.Contains(voice.Id), cuda));

        Choice<string>[] collections = [new("", "Todas las franquicias"), .. cards.Where(card => !string.IsNullOrWhiteSpace(card.Franchise))
            .GroupBy(card => card.Franchise).OrderBy(group => group.Key, StringComparer.CurrentCultureIgnoreCase)
            .Select(group =>
            {
                var characters = group.Select(card => string.IsNullOrWhiteSpace(card.Character) ? card.Name : card.Character)
                    .Distinct(StringComparer.CurrentCultureIgnoreCase).Count();
                return new Choice<string>(group.Key, $"{group.Key} · {characters} personajes · {group.Count(card => card.Installed)} instaladas");
            })];
        var languages = Choices(cards.Select(card => card.Locale), "Todos los idiomas");
        var genders = Choices(cards.Select(card => card.Gender), "Cualquier género vocal");
        var engines = Choices(cards.Select(card => card.Engine), "Todos los motores", VoiceViewModel.EngineName);
        if (!Franchises.SequenceEqual(collections))
        {
            Franchises = collections;
            if (!Franchises.Any(choice => choice.Value == franchise)) franchise = "";
            Notify(nameof(Franchises));
            Notify(nameof(Franchise));
        }
        if (!Locales.SequenceEqual(languages))
        {
            Locales = languages;
            if (!Locales.Any(choice => choice.Value == locale)) locale = "";
            Notify(nameof(Locales));
            Notify(nameof(Locale));
        }
        if (!Genders.SequenceEqual(genders))
        {
            Genders = genders;
            if (!Genders.Any(choice => choice.Value == gender)) gender = "";
            Notify(nameof(Genders));
            Notify(nameof(Gender));
        }
        if (!Engines.SequenceEqual(engines))
        {
            Engines = engines;
            if (!Engines.Any(choice => choice.Value == engine)) engine = "";
            Notify(nameof(Engines));
            Notify(nameof(Engine));
        }
        view.Refresh();
        Notify(nameof(Summary));
        Selected = view.Cast<VoiceCard>().FirstOrDefault(card => card.Id == retainedId) ?? view.Cast<VoiceCard>().FirstOrDefault();
        RefreshActions();
    }

    public void SetRefreshing(bool value)
    {
        refreshing = value;
        RefreshActions();
    }

    public void Track(string voiceId, double? latency)
    {
        usage.TryGetValue(voiceId, out var previous);
        usage[voiceId] = (previous.Count + 1, latency ?? previous.Latency);
        if (Order is "usage" or "latency") RefreshItems();
    }

    public bool ExportAllowed(string voiceId) =>
        cards.FirstOrDefault(card => card.Id == voiceId)?.Entry?.ExportAllowed ?? true;

    public string DefaultBaseVoice(string voiceId) =>
        cards.FirstOrDefault(card => card.Id == voiceId)?.Entry?.BaseVoiceId ?? "";

    public async Task CloseAsync()
    {
        closing = true;
        request?.Cancel();
        if (pending is { } task) await task;
        library?.ClearPreview();
    }

    public void RefreshActions()
    {
        foreach (var command in new[] { Choose, Test, Install, Favorite }) command.Refresh();
        foreach (var command in new[] { Remove, DownloadFavorites, DownloadCollection, Import,
            PreviewImport, ConfirmImport, DismissImport, Cancel, ChangeStorage }) command.Refresh();
    }

    internal static string CategoryName(string value) => value.ToLowerInvariant() switch
    {
        "anime" => "Anime",
        "videogames" => "Videojuegos",
        "animation" => "Personajes animados",
        "movies" => "Películas",
        "narrators" => "Narradores",
        "original" => "Voces originales",
        "custom" => "Personalizadas",
        "natural" => "Voces naturales",
        _ => "Otras voces"
    };

    internal static string StatusName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "Instalación pendiente";
        return value.ToLowerInvariant() switch
        {
            "verified" or "available" => "Modelo base verificado",
            "installed" => "Instalada",
            "pendingtest" => "Prueba pendiente",
            "permissionsunverified" or "rightsunverified" => "Permisos sin verificar",
            "nofound" => "Modelo sin localizar",
            "sourceunavailable" => "Fuente no disponible",
            "discardedsecurity" => "Bloqueada por seguridad",
            "discardedlicense" => "Descartada por licencia",
            "incompatible" => "Incompatible",
            _ => value
        };
    }

    private static IReadOnlyList<Choice<string>> Choices(IEnumerable<string> values, string all, Func<string, string>? label = null) =>
        [new("", all), .. values.Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.Ordinal)
            .OrderBy(value => value, StringComparer.CurrentCultureIgnoreCase).Select(value => new Choice<string>(value, label?.Invoke(value) ?? value))];

    private void PickImport()
    {
        var choose = new OpenFileDialog
        {
            Title = "Importar voz",
            Filter = "Perfiles y modelos aprobados (*.json;*.zip;*.onnx)|*.json;*.zip;*.onnx|Todos los archivos (*.*)|*.*",
            CheckFileExists = true
        };
        if (choose.ShowDialog() != true) return;
        ClearImport();
        Run(async token =>
        {
            importCandidate = await library!.InspectAsync(choose.FileName, token);
            importPath = choose.FileName;
            ImportDraft = new(importCandidate, Path.GetFileName(importPath));
            NotifyImport();
            Feedback = "Importación revisada. Comprueba los datos antes de instalar.";
        });
    }

    private void Preview()
    {
        Run(async token =>
        {
            var preview = await library!.PreviewAsync(importPath, token);
            try { await tryImport(preview, token); }
            finally { library.ClearPreview(); }
        });
    }

    private void CommitImport()
    {
        if (ImportDraft is not { } draft) return;
        var metadata = draft.Metadata();
        Run(async token =>
        {
            var voice = await library!.ImportAsync(importPath, metadata, token);
            ClearImport();
            await reload();
            Selected = view.Cast<VoiceCard>().FirstOrDefault(card => card.Id == voice.Id) ?? Selected;
            Feedback = $"Voz instalada · {voice.Name}";
        });
    }

    private void ClearImport()
    {
        importCandidate = null;
        importPath = "";
        ImportDraft = null;
        library?.ClearPreview();
        NotifyImport();
    }

    private void NotifyImport()
    {
        Notify(nameof(HasImport));
        Notify(nameof(ImportDetails));
        Notify(nameof(ImportDraft));
        RefreshActions();
    }

    private void PickStorage()
    {
        var choose = new OpenFolderDialog { Title = "Cambiar carpeta de almacenamiento", InitialDirectory = StorageLocation };
        if (choose.ShowDialog() != true) return;
        storagePreference = choose.FolderName;
        Feedback = "La carpeta seleccionada se aplicará al volver a abrir ZAREK LIVE STUDIO.";
        Notify(nameof(StoragePreference));
    }

    private void RemoveSelected()
    {
        if (Selected is not { } card) return;
        var answer = MessageBox.Show($"Quitar «{card.Name}» del almacenamiento local.", "Desinstalar voz",
            MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
        if (answer != MessageBoxResult.OK) return;
        Run(async token =>
        {
            await library!.RemoveAsync(card.Id, token);
            await reload();
            Feedback = $"Voz desinstalada · {card.Name}";
        });
    }

    private void Download(IReadOnlyList<VoiceCard> candidates)
    {
        Run(async token =>
        {
            var count = 0;
            try
            {
                foreach (var card in candidates)
                {
                    token.ThrowIfCancellationRequested();
                    Feedback = $"Instalando {card.Name} · {count + 1} de {candidates.Count}";
                    var completed = count;
                    var report = new Progress<double>(value =>
                    {
                        if (Busy && !token.IsCancellationRequested)
                            Progress = (completed * 100 + Math.Clamp(value, 0, 100)) / candidates.Count;
                    });
                    await library!.InstallAsync(card.Id, report, token);
                    count++;
                }
                Feedback = $"Voces instaladas · {count}";
            }
            finally
            {
                if (count > 0 && !closing) await reload();
            }
        });
    }

    private void ToggleFavorite(VoiceCard card)
    {
        var enabled = favorites.Add(card.Id);
        if (!enabled) favorites.Remove(card.Id);
        card.SetFavorite(enabled);
        RefreshItems();
    }

    private void Run(Func<CancellationToken, Task> action) => pending = RunAsync(action);

    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        using var scope = new CancellationTokenSource();
        request = scope;
        Progress = 0;
        Feedback = "";
        Changed();
        try { await action(scope.Token); }
        catch (OperationCanceledException) { Feedback = "Operación cancelada."; }
        catch (VoiceFailure failure) { Feedback = VoiceViewModel.Message(failure.Code); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Feedback = "Revisa que el archivo o la carpeta seleccionada esté disponible.";
        }
        finally
        {
            request = null;
            Changed();
        }
    }

    private void Changed()
    {
        Notify(nameof(Busy));
        RefreshActions();
        ActivityChanged?.Invoke();
    }

    private void Filter(ref string field, string? value, [CallerMemberName] string? property = null)
    {
        if (value is not null && Set(ref field, value, property))
            RefreshItems();
    }

    private void RefreshItems()
    {
        var previous = Selected;
        view.Refresh();
        Selected = previous is not null && view.Contains(previous) ? previous : view.Cast<VoiceCard>().FirstOrDefault();
        Notify(nameof(Summary));
        RefreshActions();
    }

    private bool Matches(VoiceCard card)
    {
        if (Category == "installed" && !card.Installed || Category == "favorite" && !card.IsFavorite ||
            Category.Length > 0 && Category is not ("installed" or "favorite") &&
            !string.Equals(Category, card.Category, StringComparison.OrdinalIgnoreCase))
            return false;
        if (Franchise.Length > 0 && card.Franchise != Franchise ||
            Locale.Length > 0 && card.Locale != Locale || Gender.Length > 0 && card.Gender != Gender ||
            Engine.Length > 0 && card.Engine != Engine)
            return false;
        if (Installation switch
            {
                "playable" => !card.Playable, "installed" => !card.Installed, "downloadable" => !card.Downloadable,
                "research" => card.Installed || card.Downloadable || card.Entry is null, _ => false
            }) return false;
        if (SizeFilter switch
            {
                "small" => card.Size <= 0 || card.Size > 64L * 1024 * 1024,
                "medium" => card.Size <= 64L * 1024 * 1024 || card.Size > 256L * 1024 * 1024,
                "large" => card.Size <= 256L * 1024 * 1024, _ => false
            }) return false;
        if (GpuFilter == "gpu" && !card.Gpu ||
            GpuFilter == "cpu" && !card.Playable)
            return false;
        var evaluated = !string.IsNullOrWhiteSpace(card.Quality) &&
            !card.Quality.StartsWith("Sin evaluación", StringComparison.OrdinalIgnoreCase) &&
            !card.Quality.Contains("pendiente", StringComparison.OrdinalIgnoreCase) &&
            !card.Quality.Equals("pending", StringComparison.OrdinalIgnoreCase);
        if (QualityFilter == "evaluated" && !evaluated || QualityFilter == "pending" && evaluated)
            return false;
        return string.IsNullOrWhiteSpace(Search) ||
            new[] { card.Name, card.Character, card.Franchise }.Concat(card.Entry?.Aliases ?? []).Any(value =>
                CultureInfo.CurrentCulture.CompareInfo.IndexOf(value, Search.Trim(), CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0);
    }

    private int Compare(VoiceCard? first, VoiceCard? second)
    {
        if (first is null || second is null) return first is null ? second is null ? 0 : -1 : 1;
        usage.TryGetValue(first.Id, out var firstUse);
        usage.TryGetValue(second.Id, out var secondUse);
        var comparison = Order switch
        {
            "usage" => secondUse.Count.CompareTo(firstUse.Count),
            "recent" => Nullable.Compare(second.Entry?.InstalledAt, first.Entry?.InstalledAt),
            "size" => (first.Size > 0 ? first.Size : long.MaxValue).CompareTo(second.Size > 0 ? second.Size : long.MaxValue),
            "latency" => (firstUse.Latency ?? double.MaxValue).CompareTo(secondUse.Latency ?? double.MaxValue),
            "favorite" => second.IsFavorite.CompareTo(first.IsFavorite),
            _ => 0
        };
        return comparison != 0 ? comparison : StringComparer.CurrentCultureIgnoreCase.Compare(first.Name, second.Name);
    }

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? property = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Notify(property);
        return true;
    }

    private void Notify(string? property) => PropertyChanged?.Invoke(this, new(property));
}

public sealed class VoiceImportDraft(CharacterVoiceEntry entry, string sourceName)
{
    public string SourceName { get; } = sourceName;
    public string Name { get; set; } = entry.Name;
    public string Character { get; set; } = entry.Character;
    public string Franchise { get; set; } = entry.Franchise;
    public string Category { get; set; } = entry.Category;
    public string Author { get; set; } = entry.Author;
    public string License { get; set; } = entry.License;
    public string Description { get; set; } = entry.Description;
    public bool CanAllowExport { get; } = entry.ExportAllowed;
    public bool ExportAllowed { get; set; } = entry.ExportAllowed;

    public CharacterVoiceMetadata Metadata() =>
        new(Name, Character, Franchise, Category, Author, License, Description, ExportAllowed);
}

public sealed class VoiceCardCommand(Action<VoiceCard> run, Func<VoiceCard, bool> canRun) : ICommand
{
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => parameter is VoiceCard card && canRun(card);
    public void Execute(object? parameter)
    {
        if (parameter is VoiceCard card && canRun(card)) run(card);
    }
    public void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
