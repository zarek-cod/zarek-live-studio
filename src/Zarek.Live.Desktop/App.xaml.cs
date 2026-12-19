using System.IO;
using System.Text.Json;
using System.Windows;
using Zarek.Live.Audio;
using Zarek.Live.Core;
using Zarek.Live.Infrastructure;

namespace Zarek.Live.Desktop;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var directory = SettingsStore.DefaultDirectory;
        var store = new SettingsStore(directory);
        var connector = new NodeConnector(NodeConnector.LocateScript(), new DiagnosticLog(directory));
        var controller = new ConnectionController(connector);
        var viewModel = new DashboardViewModel(controller, store, connector);

        Preferences preferences;
        try
        {
            var loaded = await store.LoadAsync();
            preferences = loaded.Value;
            viewModel.Load(preferences, loaded.Recovered);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            preferences = new Preferences().Validated();
            MessageBox.Show("No se pudieron leer las preferencias locales.", "ZAREK LIVE STUDIO",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        var audio = new WindowsAudioOutput();
        var settings = (preferences.Voice ?? new()).Validated();
        var library = OpenLibrary(settings.CharacterStorage);
        if (library?.StorageRoot is { } actualRoot && !string.IsNullOrEmpty(settings.CharacterStorage) &&
            !string.Equals(actualRoot, settings.CharacterStorage, StringComparison.OrdinalIgnoreCase))
            settings = settings with { CharacterStorage = "" };
        IVoiceEngine engine = new PythonVoiceEngine();
        if (library is not null)
            engine = new CharacterVoiceEngine(engine, library);
        engine = VoiceEngineRouter.Create(engine);
        var voice = new VoiceViewModel(engine, new SpeechService(engine, audio), audio, settings, library);
        MainWindow = new MainWindow(viewModel, voice)
        {
            Width = Math.Min(preferences.Width, SystemParameters.WorkArea.Width),
            Height = Math.Min(preferences.Height, SystemParameters.WorkArea.Height)
        };
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        MainWindow.Show();
    }

    private static CharacterVoiceLibrary? OpenLibrary(string storage)
    {
        try { return Build(storage); }
        catch (Exception failure) when (LibraryUnavailable(failure))
        {
            if (!string.IsNullOrWhiteSpace(storage))
            {
                try
                {
                    var fallback = Build("");
                    MessageBox.Show("La carpeta de voces no está disponible. Se abrirá la biblioteca en la carpeta predeterminada.",
                        "ZAREK LIVE STUDIO", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return fallback;
                }
                catch (Exception fallbackFailure) when (LibraryUnavailable(fallbackFailure)) { }
            }
            MessageBox.Show("No se pudo abrir el catálogo de personajes. Las voces naturales siguen disponibles.",
                "ZAREK LIVE STUDIO", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }

        static CharacterVoiceLibrary Build(string location)
        {
            var library = new CharacterVoiceLibrary(location);
            var root = library.StorageRoot;
            if (File.Exists(root)) throw new IOException();
            if (Directory.Exists(root))
            {
                using var entries = Directory.EnumerateFileSystemEntries(root).GetEnumerator();
                entries.MoveNext();
            }
            return library;
        }

        static bool LibraryUnavailable(Exception failure) =>
            failure is VoiceFailure or IOException or UnauthorizedAccessException or ArgumentException or
                InvalidOperationException or JsonException or KeyNotFoundException or NotSupportedException;
    }
}
