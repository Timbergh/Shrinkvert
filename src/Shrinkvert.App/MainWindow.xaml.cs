using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Shrinkvert.App;

internal partial class MainWindow : Window
{
    readonly ObservableCollection<JobItem> _jobs = [];
    readonly DispatcherTimer _autoClose = new() { Interval = TimeSpan.FromSeconds(5) };
    bool _closing;

    public MainWindow()
    {
        InitializeComponent();
        Jobs.ItemsSource = _jobs;
        _autoClose.Tick += (_, _) =>
        {
            if (!IsMouseOver) Close();
        };
    }

    public async void Add(JobItem job)
    {
        _autoClose.Stop();
        _jobs.Add(job);
        job.PropertyChanged += (_, _) => UpdateTaskbar();
        if (_closing) job.Cancel();
        await job.Completion;
        UpdateTaskbar();
        if (_jobs.All(j => j.State == JobState.Done)) _autoClose.Start();
    }

    void UpdateTaskbar()
    {
        Taskbar.ProgressValue = _jobs.Average(j => j.IsActive ? j.Fraction : 1);
        Taskbar.ProgressState =
            _jobs.Any(j => j.IsActive) ? TaskbarItemProgressState.Normal
            : _jobs.Any(j => j.IsFailed) ? TaskbarItemProgressState.Error
            : TaskbarItemProgressState.None;
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        var active = _jobs.Where(j => j.IsActive).ToList();
        if (active.Count == 0)
        {
            _autoClose.Stop();
            return;
        }

        e.Cancel = true;
        if (_closing) return;
        var message = active.Count == 1 ? "Stop this conversion?" : $"Stop {active.Count} conversions?";
        if (MessageBox.Show(this, message, Title, MessageBoxButton.YesNo, MessageBoxImage.None, MessageBoxResult.No)
            != MessageBoxResult.Yes) return;

        _closing = true;
        while (_jobs.Where(j => j.IsActive).ToList() is { Count: > 0 } remaining)
        {
            remaining.ForEach(j => j.Cancel());
            await Task.WhenAll(remaining.Select(j => j.Completion));
        }
        _ = Dispatcher.InvokeAsync(Close);
    }

    void OnCancel(object sender, RoutedEventArgs e) => ((JobItem)((FrameworkElement)sender).DataContext).Cancel();

    void OnShowInFolder(object sender, RoutedEventArgs e)
    {
        var job = (JobItem)((FrameworkElement)sender).DataContext;
        Process.Start("explorer.exe", $"/select,\"{job.OutputPath}\"");
    }
}
