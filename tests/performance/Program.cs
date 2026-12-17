using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Zarek.Live.Core;
using Zarek.Live.Desktop;
using Zarek.Live.Infrastructure;

namespace Zarek.Live.Performance;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length != 1) return 2;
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
        var window = new MainWindow(viewModel) { Width = 1260, Height = 850 };
        app.MainWindow = window;
        window.Loaded += async (_, _) =>
        {
            int code = 0;
            try { await Measure(window, controller, viewModel, evidence); }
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
