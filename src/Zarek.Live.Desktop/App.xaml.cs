using System.IO;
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
        var engine = new PythonVoiceEngine();
        var voice = new VoiceViewModel(engine, new SpeechService(engine, audio), audio, preferences.Voice);
        MainWindow = new MainWindow(viewModel, voice)
        {
            Width = Math.Min(preferences.Width, SystemParameters.WorkArea.Width),
            Height = Math.Min(preferences.Height, SystemParameters.WorkArea.Height)
        };
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        MainWindow.Show();
    }
}
