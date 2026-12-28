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
        bool verifyComments = args.Length == 2 && args[1] == "--comments";
        bool verifyRvcImport = args.Length == 2 && args[1] == "--rvc-import";
        bool verifyCommentGate = args.Length == 2 && args[1] == "--comments-gate";
        var commentVoice = Environment.GetEnvironmentVariable("ZAREK_RVC_TEST_VOICE") ?? "rvc.saisho-utane";
        bool verifyNeural = args.Length == 2 && args[1] == "--neural";
        bool verifyCatalog = verifyNeural || args.Length == 2 && args[1] == "--catalog";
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
        var observed = verifyComments || verifyCommentGate || verifyRvcImport ? new CommentAudioOutput() : null;
        IAudioOutput? output = observed;
        if (output is null && verifyVoice) output = new WindowsAudioOutput();
        var library = verifyCatalog ? new CharacterVoiceLibrary(temporary.FullName) : null;
        IVoiceEngine? engine = verifyVoice || observed is not null ? new PythonVoiceEngine() : null;
        if (engine is not null && library is not null)
            engine = new CharacterVoiceEngine(engine, library);
        if ((verifyNeural || verifyComments || verifyRvcImport) && engine is not null)
            engine = VoiceEngineRouter.Create(engine);
        var voice = engine is not null && output is not null
            ? new VoiceViewModel(engine, new SpeechService(engine, output), output, new VoiceSettings(Audio: new(12),
                LiveRvcVoice: verifyComments ? commentVoice : "", LiveRvcEnabled: verifyComments), library)
            : null;
        var window = new MainWindow(viewModel, voice) { Width = 1260, Height = 850 };
        app.MainWindow = window;
        window.Loaded += async (_, _) =>
        {
            int code = 0;
            try
            {
                if (observed is not null && verifyCommentGate) await VerifyCommentGate(window, controller, viewModel, observed, evidence);
                else if (observed is not null)
                {
                    if (verifyRvcImport)
                        commentVoice = await VerifyRvcImport(window, voice!, evidence);
                    await MeasureComments(window, controller, viewModel, observed, commentVoice, evidence);
                }
                else if (voice is null) await Measure(window, controller, viewModel, evidence);
                else if (verifyNeural) await MeasureNeural(window, voice, evidence);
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

    private static async Task<string> VerifyRvcImport(MainWindow window, VoiceViewModel voice, string evidence)
    {
        var source = Environment.GetEnvironmentVariable("ZAREK_RVC_IMPORT_TEST_FILE");
        if (string.IsNullOrEmpty(source) || !File.Exists(source))
            throw new InvalidOperationException("Se requiere un ZIP autorizado de Saisho para la prueba de escritorio.");
        ((TabItem)window.FindName("VoiceTab")).IsSelected = true;
        await voice.InitializeAsync();
        var panel = (VoicePanel)window.FindName("VoiceWorkspace");
        var command = ((Button)panel.FindName("ImportRvcModel")).Command;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) =>
        {
            var dialog = Application.Current.Windows.OfType<RvcImportWindow>().SingleOrDefault();
            if (dialog is null) return;
            timer.Stop();
            ((TextBox)dialog.FindName("ModelPath")).Text = source;
            ((TextBox)dialog.FindName("VoiceName")).Text = "Saisho Utane · prueba RVC";
            ((TextBox)dialog.FindName("VoiceLicense")).Text = "CC BY 4.0";
            ((TextBox)dialog.FindName("Source")).Text = "https://huggingface.co/Saisho-Utane/Saisho-Model-RVC";
            ((TextBox)dialog.FindName("Authorization")).Text = "Voice model created by Saisho Utane, CC BY 4.0.";
            ((TextBox)dialog.FindName("IndexRate")).Text = "0.20";
            ((CheckBox)dialog.FindName("Authorized")).IsChecked = true;
            ((Button)dialog.FindName("ConfirmImport")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        timer.Start();
        if (!command.CanExecute(null))
            throw new InvalidOperationException("El comando de importación RVC está deshabilitado.");
        command.Execute(null);
        await Until(() => !voice.Busy, TimeSpan.FromMinutes(4));
        if (voice.Selected is not { Engine: "rvc", Installed: true } installed ||
            !installed.Id.StartsWith("rvc.local.", StringComparison.Ordinal) ||
            installed.Providers?.Contains("CUDA") != true || !voice.SetLiveRvc.CanExecute(null))
            throw new InvalidOperationException($"El modelo importado no aparece habilitado. {voice.Error} {voice.Detail}");
        voice.SetLiveRvc.Execute(null);
        await File.WriteAllTextAsync(Path.Combine(evidence, "importacion-desktop.json"), JsonSerializer.Serialize(new
        {
            installed.Id, installed.Name, installed.Revision, installed.Providers, installed.SampleRate,
            installed.License, installed = true
        }, new JsonSerializerOptions { WriteIndented = true }));
        ((TabControl)window.FindName("Workspaces")).SelectedIndex = 0;
        return installed.Id;
    }

    private static async Task VerifyCommentGate(MainWindow window, ConnectionController controller,
        DashboardViewModel model, CommentAudioOutput audio, string evidence)
    {
        var toggle = (CheckBox)window.FindName("ReadLiveComments");
        var status = (TextBlock)window.FindName("LiveCommentsStatus");
        model.SelectedMode = "TikTok LIVE";
        await Until(() => !toggle.IsEnabled && status.Text.Contains("Selecciona un modelo RVC", StringComparison.Ordinal));
        if (!model.Connect.CanExecute(null))
            throw new InvalidOperationException("La conexión depende del modelo de voz.");
        model.SelectedMode = "Simulación local";
        model.Connect.Execute(null);
        await Until(() => model.IsConnected);
        await controller.SimulateAsync(new("comment", 10, 0));
        await Until(() => model.VisibleRows.Cast<EventRow>().Count(row => row.Category == EventType.Comment) == 1);
        if (audio.Played != 0 || toggle.IsChecked == true || toggle.IsEnabled)
            throw new InvalidOperationException("El simulador inició la lectura sin un modelo elegido.");
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.SetResult();
        window.Close();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(8));
        await File.WriteAllTextAsync(Path.Combine(evidence, "bloqueo-lectura.json"), JsonSerializer.Serialize(new
        {
            connectorCanStartWithoutVoice = true,
            receivedSimulatedComments = 1,
            audioPlayed = 0
        }, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static async Task MeasureComments(MainWindow window, ConnectionController controller,
        DashboardViewModel model, CommentAudioOutput audio, string voiceId, string evidence)
    {
        var toggle = (CheckBox)window.FindName("ReadLiveComments");
        var status = (TextBlock)window.FindName("LiveCommentsStatus");
        var grid = (DataGrid)window.FindName("EventGrid");
        grid.IsSynchronizedWithCurrentItem = false;
        var preload = Stopwatch.StartNew();
        try
        {
            await Until(() => status.Text.Contains(" · ", StringComparison.Ordinal) &&
                !status.Text.Contains("Precargando modelo RVC", StringComparison.Ordinal), TimeSpan.FromSeconds(45));
        }
        catch (OperationCanceledException error)
        {
            throw new InvalidOperationException($"Precarga sin resultado. {status.Text}", error);
        }
        if (!status.Text.Contains("Modelo listo para conectar", StringComparison.Ordinal))
            throw new InvalidOperationException($"No se pudo precargar. {status.Text}");
        var preloadMs = preload.Elapsed.TotalMilliseconds;
        model.Connect.Execute(null);
        await Until(() => model.IsConnected);
        if (toggle.IsChecked != true)
            throw new InvalidOperationException("La lectura automática no está activada.");
        var submitted = Stopwatch.GetTimestamp();
        await controller.SimulateAsync(new("duplicates", 10, 0));
        await Until(() => controller.Events.Snapshot.Duplicate == 2);
        await controller.SimulateAsync(new("gift", 10, 0));
        await Until(() => controller.Events.Snapshot.Gifts == 1);
        await Until(() => audio.FirstPlayback.Task.IsCompleted || status.Text.Contains("disponible.", StringComparison.Ordinal),
            TimeSpan.FromMinutes(3));
        if (!audio.FirstPlayback.Task.IsCompleted)
            throw new InvalidOperationException(status.Text);
        var firstAudioMs = Stopwatch.GetElapsedTime(submitted).TotalMilliseconds;
        await Until(() => status.Text.EndsWith("· 1 leído", StringComparison.Ordinal), TimeSpan.FromSeconds(20));
        var (device, wav) = await audio.FirstPlayback.Task;
        await File.WriteAllBytesAsync(Path.Combine(evidence, "comentario-rvc.wav"), wav);
        var counters = controller.Events.Snapshot;
        if (grid.SelectedItem is not null || audio.Played != 1 ||
            counters is not { Comments: 1, Duplicate: 2, Gifts: 1 })
            throw new InvalidOperationException($"Lecturas: {audio.Played}. Comentarios: {counters.Comments}. " +
                $"Duplicados: {counters.Duplicate}. Regalos: {counters.Gifts}. Selección: {grid.SelectedItem is not null}.");
        SaveImage(window, Path.Combine(evidence, "lectura-automatica.png"));

        toggle.SetCurrentValue(CheckBox.IsCheckedProperty, false);
        await controller.SimulateAsync(new("comment", 10, 1));
        await Until(() => model.VisibleRows.Cast<EventRow>().Count(row => row.Category == EventType.Comment) == 2);
        if (status.Text != "Lectura pausada" || audio.Played != 1)
            throw new InvalidOperationException("Se reprodujo un comentario con la lectura pausada.");

        toggle.SetCurrentValue(CheckBox.IsCheckedProperty, true);
        await controller.SimulateAsync(new("comment", 10, 2));
        await Until(() => status.Text.Contains("Preparando comentario simulado", StringComparison.Ordinal));
        var stop = Stopwatch.StartNew();
        model.Disconnect.Execute(null);
        await Until(() => !model.IsConnected);
        if (audio.Played != 1 || status.Text.Contains("Leyendo comentario", StringComparison.Ordinal))
            throw new InvalidOperationException("La desconexión no canceló la lectura pendiente.");

        await File.WriteAllTextAsync(Path.Combine(evidence, "lectura-automatica.json"), JsonSerializer.Serialize(new
        {
            origin = "Simulado", voice = voiceId, device, preloadMs,
            firstPlaybackStartMs = Stopwatch.GetElapsedTime(submitted, audio.FirstStarted).TotalMilliseconds,
            firstPlaybackCompletedMs = firstAudioMs,
            firstWavBytes = wav.Length, acceptedCommentsPlayed = 1, duplicatesIgnored = 2, giftsIgnored = 1,
            selectionRequired = false, pauseVerified = true, disconnectVerified = true,
            disconnectMs = stop.Elapsed.TotalMilliseconds
        }, new JsonSerializerOptions { WriteIndented = true }));
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.SetResult();
        window.Close();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(20));
        await File.WriteAllTextAsync(Path.Combine(evidence, "cierre-ms.txt"), stop.Elapsed.TotalMilliseconds.ToString("F0"));
    }

    private sealed class CommentAudioOutput : IAudioOutput
    {
        private readonly WindowsAudioOutput output = new();
        private int played;
        private long firstStarted;
        public int Played => Volatile.Read(ref played);
        public long FirstStarted => Interlocked.Read(ref firstStarted);
        public TaskCompletionSource<(string Device, byte[] Wav)> FirstPlayback { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IReadOnlyList<AudioDevice> GetDevices() => output.GetDevices();

        public byte[] Process(byte[] wav, AudioSettings settings, CancellationToken token) =>
            output.Process(wav, settings, token);

        public async Task<AudioDevice> PlayAsync(byte[] wav, string device, CancellationToken token)
        {
            Interlocked.CompareExchange(ref firstStarted, Stopwatch.GetTimestamp(), 0);
            var actual = await output.PlayAsync(wav, device, token);
            Interlocked.Increment(ref played);
            FirstPlayback.TrySetResult((actual.Name, wav));
            return actual;
        }
    }

    private static async Task MeasureNeural(MainWindow window, VoiceViewModel voice, string evidence)
    {
        ((TabItem)window.FindName("VoiceTab")).IsSelected = true;
        await voice.InitializeAsync();
        var panel = (VoicePanel)window.FindName("VoiceWorkspace");
        var list = (ListBox)panel.FindName("VoiceList");
        var generate = (Button)panel.FindName("VoiceGenerate");
        var repeat = (Button)panel.FindName("VoiceRepeat");
        var export = (Button)panel.FindName("VoiceExport");
        var text = (TextBox)panel.FindName("SpeechText");
        const string phrase = "¡Gracias, Luna! ¿Cubrimos la torre?";

        var luma = await Play("qwen3.luma", "Luma", "Qwen3-TTS", "CUDA", "voz-luma.png");
        var saisho = await Play("rvc.saisho-utane", "Saisho Utane", "RVC", "CPU", "voz-saisho.png");
        await File.WriteAllTextAsync(Path.Combine(evidence, "neural-desktop.json"),
            JsonSerializer.Serialize(new { luma, saisho }, new JsonSerializerOptions { WriteIndented = true }));

        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.SetResult();
        window.Close();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(12));

        async Task<object> Play(string id, string name, string engine, string provider, string screenshot)
        {
            var card = voice.Library.Items.Cast<VoiceCard>().SingleOrDefault(item => item.Id == id && item.Playable)
                ?? throw new InvalidOperationException($"La voz {id} no aparece entre las instaladas.");
            list.SetCurrentValue(ListBox.SelectedItemProperty, card);
            text.SetCurrentValue(TextBox.TextProperty, phrase);
            if (!generate.IsEnabled || repeat.IsEnabled || export.IsEnabled)
                throw new InvalidOperationException($"El estado de generación no está listo para {id}.");
            generate.Command.Execute(generate.CommandParameter);
            await Until(() => !voice.Busy, TimeSpan.FromMinutes(4));
            if (voice.LastVoice != name || voice.LastEngine != engine || voice.LastProvider != provider ||
                !voice.LastModel.StartsWith(id, StringComparison.Ordinal) || !repeat.IsEnabled || !export.IsEnabled)
                throw new InvalidOperationException($"La reproducción de {id} no confirmó el modelo indicado. {voice.Error}");
            await Task.Delay(120);
            SaveImage(window, Path.Combine(evidence, screenshot));
            return new { id, name, engine, provider, voice.LastModel, voice.ActualDevice, voice.Detail };
        }
    }

    private static async Task MeasureCatalog(MainWindow window, VoiceViewModel voice, string evidence)
    {
        ((TabItem)window.FindName("VoiceTab")).IsSelected = true;
        await voice.InitializeAsync();
        var library = voice.Library;
        var panel = (VoicePanel)window.FindName("VoiceWorkspace");
        var sections = (TabControl)panel.FindName("LibrarySection");
        var search = (TextBox)panel.FindName("LibrarySearch");
        var list = (ListBox)panel.FindName("VoiceList");
        var generate = (Button)panel.FindName("VoiceGenerate");
        var repeat = (Button)panel.FindName("VoiceRepeat");
        var export = (Button)panel.FindName("VoiceExport");
        var text = (TextBox)panel.FindName("SpeechText");

        if (library.Section != "installed" || library.Items.Cast<VoiceCard>().Any(card => !card.Playable))
            throw new InvalidOperationException("La vista inicial incluye fichas de investigación.");
        Pick("kokoro.ef_dora");
        text.SetCurrentValue(TextBox.TextProperty, "Hola, Zarek. Esta es la voz de Dora.");
        Click(generate);
        await Until(() => !voice.Busy && voice.LastVoice == "Dora" && repeat.IsEnabled && export.IsEnabled);
        var firstModel = voice.LastModel;

        sections.SetCurrentValue(TabControl.SelectedValueProperty, "research");
        search.SetCurrentValue(TextBox.TextProperty, "Becky Blackbell");
        await Until(() => library.Items.Cast<VoiceCard>().Any(card => card.Name == "Becky Blackbell"));
        var becky = library.Items.Cast<VoiceCard>().Single(card => card.Name == "Becky Blackbell");
        list.SetCurrentValue(ListBox.SelectedItemProperty, becky);
        if (voice.ActiveVoice != "Becky Blackbell" || voice.Selected is not null ||
            library.Install.CanExecute(becky) || library.Test.CanExecute(becky))
            throw new InvalidOperationException("La ficha de Becky permite generar con una voz ajena.");
        EnsurePlaybackBlocked();
        await Task.Delay(120);
        SaveImage(window, Path.Combine(evidence, "catalogo-investigacion.png"));

        sections.SetCurrentValue(TabControl.SelectedValueProperty, "installed");
        search.SetCurrentValue(TextBox.TextProperty, "");
        Pick("piper.ald");
        if (repeat.IsEnabled || export.IsEnabled)
            throw new InvalidOperationException("El cambio a Ald conserva audio anterior.");
        text.SetCurrentValue(TextBox.TextProperty, "Gracias por escuchar. Esta es la voz de Ald.");
        Click(generate);
        await Until(() => !voice.Busy && voice.LastVoice == "Ald" && repeat.IsEnabled && export.IsEnabled);
        var secondModel = voice.LastModel;
        if (firstModel == secondModel || voice.LastEngine != "Piper")
            throw new InvalidOperationException("Ald no usó su propio modelo de Piper.");
        await Task.Delay(120);
        SaveImage(window, Path.Combine(evidence, "voz-seleccionada.png"));

        Click(repeat);
        await Until(() => voice.State == "Reproduciendo");
        Pick("kokoro.ef_dora");
        await Until(() => !voice.Busy);
        if (repeat.IsEnabled || export.IsEnabled || voice.LastVoice != "—" || voice.Selected?.Id != "kokoro.ef_dora")
            throw new InvalidOperationException("Cambiar de voz durante la reproducción no limpia el resultado anterior.");
        await File.WriteAllTextAsync(Path.Combine(evidence, "character-desktop.json"), JsonSerializer.Serialize(new
        {
            initialInstalledOnly = true, research = "Becky Blackbell", researchPlaybackBlocked = true,
            staleReplayAndExportBlocked = true, selectionCancelsPlayback = true,
            firstModel, secondModel
        }, new JsonSerializerOptions { WriteIndented = true }));
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.SetResult();
        window.Close();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(8));

        void Pick(string id) => list.SetCurrentValue(ListBox.SelectedItemProperty,
            library.Items.Cast<VoiceCard>().Single(card => card.Id == id));

        void EnsurePlaybackBlocked()
        {
            if (generate.IsEnabled || repeat.IsEnabled || export.IsEnabled || voice.LastVoice != "—")
                throw new InvalidOperationException("El audio anterior sigue accesible en investigación.");
        }

        static void Click(Button button)
        {
            if (!button.IsEnabled || button.Command is not { } command || !command.CanExecute(button.CommandParameter))
                throw new InvalidOperationException($"Acción WPF deshabilitada: {button.Name}");
            command.Execute(button.CommandParameter);
        }
    }

    private static async Task MeasureVoice(MainWindow window, ConnectionController controller,
        DashboardViewModel model, VoiceViewModel voice, string evidence)
    {
        ((CheckBox)window.FindName("ReadLiveComments")).SetCurrentValue(CheckBox.IsCheckedProperty, false);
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

    private static async Task Until(Func<bool> condition, TimeSpan? deadline = null)
    {
        using var timeout = new CancellationTokenSource(deadline ?? TimeSpan.FromSeconds(16));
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
