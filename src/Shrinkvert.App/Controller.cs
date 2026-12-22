using System.Windows;
using System.Windows.Threading;
using Shrinkvert.Core;

namespace Shrinkvert.App;

sealed class Controller
{
    static readonly TimeSpan SelectionDelay = TimeSpan.FromMilliseconds(500);

    readonly App _app;
    readonly ConversionService _service = new(new FfmpegProvider(FfmpegProvider.DefaultToolsDirectory));
    readonly SemaphoreSlim _videoSlots = new(1);
    readonly SemaphoreSlim _otherSlots = new(3);
    readonly PendingSelection _formatSelection;
    readonly PendingSelection _sizeSelection;
    MainWindow? _window;

    public bool IsShuttingDown { get; private set; }

    public Controller(App app)
    {
        _app = app;
        _formatSelection = new(paths => Show(new OptionsWindow(paths, OptionsMode.Convert, Confirm(paths))));
        _sizeSelection = new(paths => Show(new OptionsWindow(paths, OptionsMode.Compress, Confirm(paths))));
    }

    Action<Format?, long?> Confirm(IReadOnlyList<string> paths) =>
        (target, maxBytes) => Handle(new Invocation.Run(target, maxBytes, paths));

    public bool Handle(Invocation invocation)
    {
        switch (invocation)
        {
            case Invocation.Run run:
                Start(run.Paths.Select(p => new ConversionRequest(p, run.Target, run.MaxBytes)));
                break;
            case Invocation.PickFormat:
                _formatSelection.Add(invocation.Paths);
                break;
            case Invocation.PickSize:
                _sizeSelection.Add(invocation.Paths);
                break;
        }
        return true;
    }

    void Start(IEnumerable<ConversionRequest> requests)
    {
        if (_window is null)
        {
            _window = new MainWindow();
            _window.Closed += (_, _) => _window = null;
            Show(_window);
        }
        foreach (var request in requests)
        {
            var slots = Formats.KindOf(request.Path) == FileKind.Video ? _videoSlots : _otherSlots;
            _window.Add(new JobItem(request, _service, slots));
        }
    }

    void Show(Window window)
    {
        window.Closed += (_, _) => _app.Dispatcher.InvokeAsync(ExitWhenIdle);
        window.Show();
        window.Activate();
    }

    void ExitWhenIdle()
    {
        if (_app.Windows.Count > 0 || _formatSelection.IsPending || _sizeSelection.IsPending) return;
        IsShuttingDown = true;
        _app.Shutdown();
    }

    sealed class PendingSelection
    {
        readonly List<string> _paths = [];
        readonly DispatcherTimer _timer = new() { Interval = SelectionDelay };

        public PendingSelection(Action<IReadOnlyList<string>> ready) => _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            string[] paths = [.. _paths];
            _paths.Clear();
            ready(paths);
        };

        public bool IsPending => _timer.IsEnabled;

        public void Add(IEnumerable<string> paths)
        {
            _paths.AddRange(paths);
            _timer.Stop();
            _timer.Start();
        }
    }
}
