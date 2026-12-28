using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Zarek.Live.Core;

namespace Zarek.Live.Desktop;

public partial class MainWindow : Window
{
    private readonly DashboardViewModel viewModel;
    private readonly VoiceViewModel? voice;
    private readonly LiveCommentReader? comments;
    private readonly DispatcherTimer tick;
    private ScrollViewer? eventScroll;
    private bool closing;
    private bool finished;

    public MainWindow(DashboardViewModel viewModel, VoiceViewModel? voice = null)
    {
        this.viewModel = viewModel;
        this.voice = voice;
        InitializeComponent();
        DataContext = viewModel;
        VoiceTab.IsEnabled = voice is not null;
        if (voice is null) LiveCommentsPanel.Visibility = Visibility.Collapsed;
        if (voice is not null)
        {
            comments = new LiveCommentReader(voice);
            LiveCommentsPanel.DataContext = comments;
            viewModel.EventsReceived += comments.Receive;
            VoiceWorkspace.DataContext = voice;
            viewModel.CurrentVoiceSettings = voice.Preferences;
            InputBindings.Add(new KeyBinding(new Command(() =>
            {
                comments.Enabled = false;
                if (voice.Stop.CanExecute(null)) voice.Stop.Execute(null);
            }), Key.Escape, ModifierKeys.None));
        }
        tick = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(60) };
        tick.Tick += (_, _) => viewModel.Update();
        viewModel.ScrollRequested += _ =>
        {
            eventScroll ??= FindScrollViewer(EventGrid);
            eventScroll?.ScrollToBottom();
        };
        viewModel.PreferencesReset += () =>
        {
            WindowState = WindowState.Normal;
            Width = 1260;
            Height = 850;
        };
        Loaded += (_, _) =>
        {
            comments?.Start();
            tick.Start();
        };
    }

    private async void WorkspaceSelected(object sender, SelectionChangedEventArgs e)
    {
        if (e.Source == Workspaces && VoiceTab is { IsSelected: true } && voice is not null)
            await voice.InitializeAsync();
    }

    private void EventSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ReadTestComment is not null)
            ReadTestComment.IsEnabled = voice is not null && EventGrid.SelectedItem is EventRow
                { Category: EventType.Comment };
    }

    private async void SpeakComment(object sender, RoutedEventArgs e)
    {
        if (voice is null || closing || EventGrid.SelectedItem is not EventRow { Category: EventType.Comment } row)
            return;
        VoiceTab.IsSelected = true;
        await voice.SpeakCommentAsync(row.Content, row.Origin == "Real" && viewModel.IsConnected && !viewModel.IsSimulation);
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is ScrollViewer scroll) return scroll;
            if (FindScrollViewer(child) is { } nested) return nested;
        }
        return null;
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (finished) return;
        e.Cancel = true;
        if (closing) return;
        closing = true;
        tick.Stop();
        try
        {
            var bounds = RestoreBounds;
            try
            {
                if (comments is not null)
                {
                    viewModel.EventsReceived -= comments.Receive;
                    await comments.StopAsync();
                }
                if (voice is not null)
                    await voice.DisposeAsync();
            }
            finally
            {
                await viewModel.CloseAsync(bounds.Width, bounds.Height);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "No se pudieron guardar las preferencias locales.", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            finished = true;
            Close();
        }
    }
}
