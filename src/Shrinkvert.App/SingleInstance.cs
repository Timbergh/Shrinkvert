using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;

namespace Shrinkvert.App;

sealed class SingleInstance : IDisposable
{
    const int Listeners = 4;
    const string Accepted = "ok";

    static readonly string PipeName = $"Shrinkvert-{Process.GetCurrentProcess().SessionId}";

    readonly Mutex _mutex;
    readonly CancellationTokenSource _stop = new();

    SingleInstance(Mutex mutex) => _mutex = mutex;

    /// <returns>Null when a running instance took over the work.</returns>
    public static SingleInstance? AcquireOrForward(string[] args)
    {
        // A forwarded relative path would resolve against the other process's working directory.
        var message = JsonSerializer.Serialize(args.Select(a => File.Exists(a) ? Path.GetFullPath(a) : a));
        var mutex = new Mutex(false, $@"Local\{PipeName}");
        while (true)
        {
            try
            {
                if (mutex.WaitOne(0)) return new(mutex);
            }
            catch (AbandonedMutexException)
            {
                return new(mutex);
            }

            if (TryForward(message))
            {
                mutex.Dispose();
                return null;
            }
            Thread.Sleep(Random.Shared.Next(50, 150));
        }
    }

    static bool TryForward(string message)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            pipe.Connect(1000);
            using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(pipe, leaveOpen: true);
            writer.WriteLine(message);
            return reader.ReadLine() == Accepted;
        }
        catch (Exception e) when (e is IOException or TimeoutException)
        {
            return false;
        }
    }

    public void Listen(Func<string[], bool> handle)
    {
        for (var i = 0; i < Listeners; i++) _ = Task.Run(() => ListenAsync(handle));
    }

    async Task ListenAsync(Func<string[], bool> handle)
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(_stop.Token);
                using var reader = new StreamReader(pipe, leaveOpen: true);
                await using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
                var line = await reader.ReadLineAsync(_stop.Token);
                var accepted = line is not null && handle(JsonSerializer.Deserialize<string[]>(line)!);
                await writer.WriteLineAsync(accepted ? Accepted : "busy");
            }
            catch (Exception e) when (e is IOException or JsonException or OperationCanceledException) { }
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _mutex.ReleaseMutex();
        _mutex.Dispose();
    }
}
