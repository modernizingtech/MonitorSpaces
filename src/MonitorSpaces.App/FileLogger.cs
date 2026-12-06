using System.Text;
using MonitorSpaces.Windows;

namespace MonitorSpaces.App;

internal sealed class FileLogger : IDesktopLogger, IDisposable
{
    private readonly StreamWriter _writer;
    private readonly object _gate = new();
    private bool _available = true;

    public FileLogger(string path, bool debug)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite, 16 * 1024,
            FileOptions.SequentialScan);
        _writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), 16 * 1024)
        {
            AutoFlush = false,
        };
        IsDebugEnabled = debug;
    }

    public bool IsDebugEnabled { get; }

    public void Debug(string message)
    {
        if (IsDebugEnabled)
        {
            Write("DBG", message, flush: false);
        }
    }

    public void Info(string message) => Write("INF", message, flush: false);
    public void Warning(string message) => Write("WRN", message, flush: true);

    public void Error(string message, Exception? exception = null) =>
        Write("ERR", exception is null ? message : $"{message}{Environment.NewLine}{exception}", flush: true);

    public void Flush()
    {
        lock (_gate)
        {
            if (!_available)
            {
                return;
            }

            try
            {
                _writer.Flush();
            }
            catch (Exception exception) when (IsLoggingFailure(exception))
            {
                _available = false;
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            try
            {
                _writer.Dispose();
            }
            catch (Exception exception) when (IsLoggingFailure(exception))
            {
                _available = false;
            }
        }
    }

    private void Write(string level, string message, bool flush)
    {
        lock (_gate)
        {
            if (!_available)
            {
                return;
            }

            try
            {
                _writer.Write(DateTimeOffset.Now.ToString("O"));
                _writer.Write(" [");
                _writer.Write(level);
                _writer.Write("] ");
                _writer.WriteLine(message);
                if (flush)
                {
                    _writer.Flush();
                }
            }
            catch (Exception exception) when (IsLoggingFailure(exception))
            {
                // Logging is observational. A full disk or removed profile path
                // must never interrupt a visibility/recovery transaction.
                _available = false;
            }
        }
    }

    private static bool IsLoggingFailure(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or ObjectDisposedException;
}
