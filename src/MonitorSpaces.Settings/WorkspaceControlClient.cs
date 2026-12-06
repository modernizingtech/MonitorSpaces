using System.IO.Pipes;
using System.IO;
using System.Text;
using MonitorSpaces.Core;

namespace MonitorSpaces.Settings;

internal static class WorkspaceControlClient
{
    public static async Task SwitchWorkspaceAsync(
        string pipeName,
        string monitorId,
        int workspace,
        CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        await using var pipe = new NamedPipeClientStream(
            ".",
            pipeName,
            PipeDirection.Out,
            PipeOptions.Asynchronous);
        await pipe.ConnectAsync(timeout.Token);
        await using var writer = new StreamWriter(
            pipe,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            bufferSize: 4096,
            leaveOpen: true)
        {
            AutoFlush = true,
        };
        await writer.WriteLineAsync(
            MonitorSpacesControlProtocol.FormatSwitchCommand(monitorId, workspace)
                .AsMemory(),
            timeout.Token);
    }
}
