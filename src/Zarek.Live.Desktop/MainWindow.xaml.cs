using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Zarek.Live.Desktop;

public partial class MainWindow : Window
{
    private readonly DashboardViewModel viewModel;
    private readonly DispatcherTimer tick;
    private ScrollViewer? eventScroll;
    private bool closing;
    private bool finished;

    public MainWindow(DashboardViewModel viewModel)
    {
        this.viewModel = viewModel;
        InitializeComponent();
        DataContext = viewModel;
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
        Loaded += (_, _) => tick.Start();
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
            await viewModel.CloseAsync(bounds.Width, bounds.Height);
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
