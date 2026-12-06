namespace MonitorSpaces.Windows;

public interface IDesktopLogger
{
    bool IsDebugEnabled { get; }
    void Debug(string message);
    void Info(string message);
    void Warning(string message);
    void Error(string message, Exception? exception = null);
}

public sealed class NullDesktopLogger : IDesktopLogger
{
    public static NullDesktopLogger Instance { get; } = new();
    public bool IsDebugEnabled => false;
    public void Debug(string message) { }
    public void Info(string message) { }
    public void Warning(string message) { }
    public void Error(string message, Exception? exception = null) { }
}

