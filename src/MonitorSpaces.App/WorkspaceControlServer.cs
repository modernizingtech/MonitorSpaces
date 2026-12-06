using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using MonitorSpaces.Core;
using MonitorSpaces.Windows;

namespace MonitorSpaces.App;

internal sealed class WorkspaceControlServer : IDisposable
{
    private readonly string _pipeName = MonitorSpacesControlProtocol.GetPipeName(
        Process.GetCurrentProcess().SessionId);
    private readonly nint _messageWindow;
    private readonly IDesktopLogger _logger;
    private readonly ConcurrentQueue<WorkspaceSwitchCommand> _commands = new();
    private readonly CancellationTokenSource _cancellation = new();
    private readonly Task _listener;
    private bool _disposed;

    public WorkspaceControlServer(nint messageWindow, IDesktopLogger logger)
    {
        _messageWindow = messageWindow;
        _logger = logger;
        _listener = ListenAsync(_cancellation.Token);
    }

    public string PipeName => _pipeName;

    public bool TryDequeue(out WorkspaceSwitchCommand command) => _commands.TryDequeue(out command!);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cancellation.Cancel();
        try
        {
            _listener.Wait(TimeSpan.FromSeconds(1));
        }
        catch (Exception exception) when (exception is AggregateException or OperationCanceledException)
        {
        }

        _cancellation.Dispose();
    }

    private async Task ListenAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.In,
                    1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                using var reader = new StreamReader(
                    pipe,
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true),
                    detectEncodingFromByteOrderMarks: false,
                    bufferSize: 4096,
                    leaveOpen: true);
                var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (MonitorSpacesControlProtocol.TryParseSwitchCommand(line, out var command))
                {
                    _commands.Enqueue(command);
                    NativeWindowApi.PostMessage(_messageWindow, DesktopMessages.ControlCommand);
                }
                else
                {
                    _logger.Warning("Rejected an invalid Settings workspace-control command.");
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _logger.Warning($"Workspace control channel recovered from an error: {exception.Message}");
            }
        }
    }
}
