using System.ComponentModel;
using System.IO;
using Shrinkvert.Core;

namespace Shrinkvert.App;

enum JobState { Waiting, Running, Done, Skipped, Failed, Cancelled }

sealed class JobItem : INotifyPropertyChanged
{
    readonly ConversionRequest _request;
    readonly CancellationTokenSource _cancellation = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    public JobItem(ConversionRequest request, ConversionService service, SemaphoreSlim slots)
    {
        _request = request;
        FileName = Path.GetFileName(request.Path);
        Action = request switch
        {
            { Target: { } target, MaxBytes: { } max } => $"Convert to {target.Name}, max {FileSize.Format(max)}",
            { Target: { } target } => $"Convert to {target.Name}",
            { MaxBytes: { } max } => $"Compress to {FileSize.Format(max)}",
            _ => "",
        };
        Completion = RunAsync(service, slots);
    }

    public string FileName { get; }
    public string Action { get; }
    public Task Completion { get; }
    public JobState State { get; private set; } = JobState.Waiting;
    public string Status { get; private set; } = "Waiting";
    public double Fraction { get; private set; }
    public bool IsIndeterminate { get; private set; }
    public string? OutputPath { get; private set; }

    public bool IsActive => State is JobState.Waiting or JobState.Running;
    public bool IsFailed => State == JobState.Failed;
    public bool HasOutput => OutputPath is not null;

    public void Cancel() => _cancellation.Cancel();

    async Task RunAsync(ConversionService service, SemaphoreSlim slots)
    {
        var ct = _cancellation.Token;
        try
        {
            await slots.WaitAsync(ct);
            try
            {
                Update(JobState.Running, "Starting", null);
                var progress = new Progress<ConversionProgress>(p =>
                {
                    if (State != JobState.Running) return;
                    Update(JobState.Running, p.Fraction is { } f ? $"{p.Status} · {f:P0}" : p.Status, p.Fraction);
                });
                var result = await service.RunAsync(_request, progress, ct);
                OutputPath = result.OutputPath;
                if (result.OutputPath is null)
                    Update(JobState.Skipped, $"Already {FileSize.Format(result.OriginalBytes)}", 1);
                else
                    Update(JobState.Done, $"{FileSize.Format(result.OriginalBytes)} → {FileSize.Format(result.OutputBytes)}", 1);
            }
            finally
            {
                slots.Release();
            }
        }
        catch (OperationCanceledException)
        {
            Update(JobState.Cancelled, "Cancelled", 0);
        }
        catch (ConversionException e)
        {
            Update(JobState.Failed, e.Message, 0);
        }
        catch (Exception)
        {
            Update(JobState.Failed, "Something went wrong", 0);
        }
    }

    void Update(JobState state, string status, double? fraction)
    {
        State = state;
        Status = status;
        Fraction = fraction ?? 0;
        IsIndeterminate = fraction is null;
        PropertyChanged?.Invoke(this, new(null));
    }
}
