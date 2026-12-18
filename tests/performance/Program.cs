using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Zarek.Live.Audio;
using Zarek.Live.Core;
using Zarek.Live.Desktop;
using Zarek.Live.Infrastructure;

namespace Zarek.Live.Performance;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length is < 1 or > 2) return 2;
        bool verifyCatalog = args.Length == 2 && args[1] == "--catalog";
        bool verifyVoice = verifyCatalog || args.Length == 2 && args[1] == "--voice";
        var evidence = Path.GetFullPath(args[0]);
        Directory.CreateDirectory(evidence);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/Zarek.Live.Desktop;component/Theme.xaml")
        });

        var temporary = Directory.CreateTempSubdirectory("zarek-measure-");
        var controller = new ConnectionController(new NodeConnector(NodeConnector.LocateScript()));
        var viewModel = new DashboardViewModel(controller, new SettingsStore(temporary.FullName));
        viewModel.Load(new Preferences().Validated(), false);
        var output = verifyVoice ? new WindowsAudioOutput() : null;
        var library = verifyCatalog ? new CharacterVoiceLibrary(temporary.FullName) : null;
        IVoiceEngine? engine = verifyVoice ? new PythonVoiceEngine() : null;
        if (engine is not null && library is not null)
            engine = new CharacterVoiceEngine(engine, library);
        var voice = engine is not null && output is not null
            ? new VoiceViewModel(engine, new SpeechService(engine, output), output, new VoiceSettings(Audio: new(12)), library)
            : null;
        var window = new MainWindow(viewModel, voice) { Width = 1260, Height = 850 };
        app.MainWindow = window;
        window.Loaded += async (_, _) =>
        {
            int code = 0;
            try
            {
                if (voice is null) await Measure(window, controller, viewModel, evidence);
                else if (verifyCatalog) await MeasureCatalog(window, voice, evidence);
                else await MeasureVoice(window, controller, viewModel, voice, evidence);
            }
            catch (Exception error)
            {
                await File.WriteAllTextAsync(Path.Combine(evidence, "error.txt"), error.ToString());
                code = 1;
            }
            finally
            {
                await controller.StopAsync();
                app.Shutdown(code);
            }
        };
        try { return app.Run(window); }
        finally { temporary.Delete(true); }
    }

    private static async Task MeasureCatalog(MainWindow window, VoiceViewModel voice, string evidence)
    {
        ((TabItem)window.FindName("VoiceTab")).IsSelected = true;
        await voice.InitializeAsync();
        var library = voice.Library;
        library.Category = "anime";
        library.Search = "Anya";
        await Until(() => library.Items.Cast<VoiceCard>().Any(card => card.Name == "Anya Forger"));
        var anya = library.Items.Cast<VoiceCard>().Single(card => card.Name == "Anya Forger");
        library.Selected = anya;
        if (library.Install.CanExecute(anya) || library.Test.CanExecute(anya))
            throw new InvalidOperationException("La ficha investigada expuso acciones de modelo.");
        library.Favorite.Execute(anya);
        if (!anya.IsFavorite)
            throw new InvalidOperationException("La ficha no se pudo marcar como favorita.");
        await Task.Delay(120);
        SaveImage(window, Path.Combine(evidence, "catalogo-anime.png"));

        library.Search = "Órbita";
        library.Category = "original";
        var target = library.Items.Cast<VoiceCard>().Single(card => card.Id == "original.orbita");
        library.Selected = target;
        if (!library.Choose.CanExecute(target))
            throw new InvalidOperationException("La voz original no está disponible.");
        library.Choose.Execute(target);
        voice.Text = "Hola, soy una voz original. Gracias por acompañarnos.";
        voice.Generate.Execute(null);
        await Until(() => voice.Detail.Contains("audio") && !voice.Busy);
        if (voice.LastEngine != "Original")
            throw new InvalidOperationException("La síntesis no utilizó la voz original.");
        await Task.Delay(120);
        SaveImage(window, Path.Combine(evidence, "voz-original.png"));
        await File.WriteAllTextAsync(Path.Combine(evidence, "character-desktop.json"), JsonSerializer.Serialize(new
        {
            search = true, restrictedResearch = true, favorites = true, originalPlayed = true,
            engine = voice.LastEngine, audio = voice.Detail
        }, new JsonSerializerOptions { WriteIndented = true }));
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.SetResult();
        window.Close();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(8));
    }

    private static async Task MeasureVoice(MainWindow window, ConnectionController controller,
        DashboardViewModel model, VoiceViewModel voice, string evidence)
    {
        model.Connect.Execute(null);
        await Until(() => model.IsConnected);
        using var node = Process.GetProcessById(controller.Snapshot.ProcessId!.Value);
        await controller.SimulateAsync(new("comment", 10, 42));
        await Until(() => model.VisibleRows.Cast<EventRow>().Any(row => row.Category == EventType.Comment));
        var selected = model.VisibleRows.Cast<EventRow>().First(row => row.Category == EventType.Comment);
        ((DataGrid)window.FindName("EventGrid")).SelectedItem = selected;
        var button = (Button)window.FindName("ReadTestComment");
        if (!button.IsEnabled) throw new InvalidOperationException("El comentario simulado no quedó habilitado para lectura.");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => voice.Text == selected.Content && voice.Detail.Contains("audio") && !voice.Busy);

        voice.Text = "Hola, bienvenidos al directo de Zarek. Espero que estén disfrutando la transmisión.";
        voice.Generate.Execute(null);
        await Until(() => voice.Busy && voice.State == "Reproduciendo");
        var stop = Stopwatch.StartNew();
        voice.Stop.Execute(null);
        await Until(() => !voice.Busy && voice.State == "Detenido");
        var stopMs = stop.Elapsed.TotalMilliseconds;

        voice.Text = "Gracias por seguir el directo.";
        voice.Generate.Execute(null);
        await Until(() => !voice.Busy && voice.State == "Listo");
        await Task.Delay(150);
        SaveImage(window, Path.Combine(evidence, "biblioteca-voces.png"));
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.SetResult();
        window.Close();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(8));
        if (!node.HasExited) throw new InvalidOperationException("El proceso del conector permaneció activo.");
        await File.WriteAllTextAsync(Path.Combine(evidence, "voice-desktop.json"), JsonSerializer.Serialize(new
        {
            simulatedCommentPlayed = true,
            stopMs,
            playbackRecovered = true,
            device = voice.ActualDevice,
            connectorExited = true
        }, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static async Task Measure(MainWindow window, ConnectionController controller, DashboardViewModel model, string evidence)
    {
        model.Connect.Execute(null);
        await Until(() => model.IsConnected);
        using var desktop = Process.GetCurrentProcess();
        using var child = Process.GetProcessById(controller.Snapshot.ProcessId!.Value);
        await Task.Delay(1200);

        var idleStart = Sample(desktop, child);
        var timer = Stopwatch.StartNew();
        await Task.Delay(6000);
        var idleSeconds = timer.Elapsed.TotalSeconds;
        var idle = Sample(desktop, child);

        model.Generate.Execute(null);
        await Until(() => controller.Events.Snapshot.Processed == 10);
        await Task.Delay(250);
        if (model.VisibleRows.Cast<EventRow>().Count(row => row.Category != EventType.Connection) != 10)
            throw new InvalidOperationException("Faltan filas del lote inicial.");
        SaveImage(window, Path.Combine(evidence, "panel-simulacion.png"));

        var gaps = new List<double>();
        var pulse = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) };
        long previous = Stopwatch.GetTimestamp();
        pulse.Tick += (_, _) =>
        {
            var now = Stopwatch.GetTimestamp();
            gaps.Add(Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds);
            previous = now;
        };

        model.SelectedCount = 10000;
        model.SelectedScenario = model.Scenarios.Single(scene => scene.Value == "burst");
        var loads = new List<object>();
        for (var run = 0; run < 2; run++)
        {
            int initial = 10 + run * 10000;
            gaps.Clear();
            previous = Stopwatch.GetTimestamp();
            pulse.Start();
            timer.Restart();
            model.Generate.Execute(null);
            await Until(() => controller.Events.Snapshot.Processed > initial);
            var first = timer.Elapsed.TotalMilliseconds;
            await Until(() => controller.Events.Snapshot.Processed == initial + 10000);
            var processing = timer.Elapsed.TotalMilliseconds;
            await Task.Delay(300);
            pulse.Stop();
            gaps.Sort();
            var stats = controller.Events.Snapshot;
            var rows = model.VisibleRows.Cast<EventRow>().Count();
            if (rows == 0 || rows > model.HistoryLimit || stats.Invalid != 0)
                throw new InvalidOperationException("La interfaz excedió el historial o descartó eventos inválidos.");
            loads.Add(new
            {
                processed = stats.Processed - 10,
                received = stats.Received - 10,
                discarded = stats.Discarded,
                overflow = stats.Overflow,
                firstEventMs = first,
                processingMs = processing,
                dispatcherP95Ms = gaps[(int)Math.Ceiling(gaps.Count * 0.95) - 1],
                dispatcherMaxMs = gaps[^1],
                rows,
                memory = Sample(desktop, child)
            });
        }

        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.SetResult();
        window.Close();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(8));
        if (!child.HasExited)
            throw new InvalidOperationException("La ventana cerró sin detener el conector.");

        var report = new
        {
            idleSeconds,
            cores = Environment.ProcessorCount,
            desktopIdleCpuPercent = (idle.DesktopCpuMs - idleStart.DesktopCpuMs) / (idleSeconds * Environment.ProcessorCount * 10),
            nodeIdleCpuPercent = (idle.NodeCpuMs - idleStart.NodeCpuMs) / (idleSeconds * Environment.ProcessorCount * 10),
            idle,
            loads,
            windowClosed = true,
            childExited = true
        };
        await File.WriteAllTextAsync(Path.Combine(evidence, "phase-01-measurement.json"),
            JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
    }

    private record SampleData(double DesktopCpuMs, double NodeCpuMs, double DesktopWorkingMiB, double NodeWorkingMiB,
        double DesktopPrivateMiB, double NodePrivateMiB);

    private static SampleData Sample(Process desktop, Process node)
    {
        desktop.Refresh();
        node.Refresh();
        const double mib = 1024 * 1024;
        return new(desktop.TotalProcessorTime.TotalMilliseconds, node.TotalProcessorTime.TotalMilliseconds,
            desktop.WorkingSet64 / mib, node.WorkingSet64 / mib, desktop.PrivateMemorySize64 / mib, node.PrivateMemorySize64 / mib);
    }

    private static async Task Until(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(16));
        while (!condition())
            await Task.Delay(10, timeout.Token);
    }

    private static void SaveImage(Window window, string path)
    {
        var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(window);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(path);
        encoder.Save(output);
    }
}
