using System.Text.Json;
using MonitorSpaces.Core;

namespace MonitorSpaces.App;

internal sealed class RecoveryJournal
{
    private readonly string _path;
    private RecoverySnapshot? _current;

    public RecoveryJournal(string path)
    {
        _path = path;
    }

    public RecoverySnapshot? TryLoad()
    {
        if (!File.Exists(_path))
        {
            return null;
        }

        var primary = TryReadValidSnapshot(_path);
        if (primary is not null)
        {
            return primary;
        }

        var backupPath = _path + ".bak";
        if (File.Exists(backupPath))
        {
            var backup = TryReadValidSnapshot(backupPath);
            if (backup is not null)
            {
                return backup;
            }
        }

        throw new InvalidDataException(
            $"Recovery journal '{_path}' is unreadable or has an unsupported schema. " +
            "It was not overwritten because it may contain hidden-window recovery evidence.");
    }

    public IReadOnlyList<RecoveryWindowEntry> Entries => _current?.HiddenWindows ?? [];

    public RecoveryWindowEntry? Find(WindowId id) =>
        _current?.HiddenWindows.FirstOrDefault(entry => entry.WindowId == id);

    public void BeginSession(IEnumerable<RecoveryWindowEntry>? carryForward = null)
    {
        _current = RecoverySnapshot.Create(Environment.ProcessId) with
        {
            HiddenWindows = carryForward?.ToArray() ?? [],
        };
        SaveRequired();
    }

    /// <summary>Durably records intent before ShowWindow(SW_HIDE) is called.</summary>
    public bool TryAddBeforeHide(RecoveryWindowEntry entry, out string? error)
    {
        RecoverySnapshot? previous = null;
        try
        {
            EnsureCurrent();
            previous = _current;
            _current = _current! with
            {
                HiddenWindows = _current.HiddenWindows
                    .Where(candidate => candidate.WindowId != entry.WindowId)
                    .Append(entry)
                    .ToArray(),
            };
            SaveRequired();
            error = null;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _current = previous;
            error = exception.Message;
            return false;
        }
    }

    public void Remove(WindowId id)
    {
        if (_current is null || !_current.HiddenWindows.Any(entry => entry.WindowId == id))
        {
            return;
        }

        var previous = _current;
        try
        {
            _current = _current with
            {
                HiddenWindows = _current.HiddenWindows.Where(entry => entry.WindowId != id).ToArray(),
            };
            SaveRequired();
        }
        catch
        {
            _current = previous;
            throw;
        }
    }

    public void FinishCleanlyIfEmpty()
    {
        EnsureCurrent();
        if (_current!.HiddenWindows.Count != 0)
        {
            // Failed native restores remain recoverable at the next startup.
            SaveRequired();
            return;
        }

        _current = _current with { CleanShutdown = true };
        SaveRequired();
        File.Delete(_path);
        File.Delete(_path + ".bak");
    }

    private void EnsureCurrent()
    {
        if (_current is null)
        {
            throw new InvalidOperationException("Recovery session has not been initialized.");
        }
    }

    private void SaveRequired()
    {
        EnsureCurrent();
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + ".tmp";
        var bytes = JsonSerializer.SerializeToUtf8Bytes(_current, RecoveryJsonContext.Default.RecoverySnapshot);
        using (var stream = new FileStream(
                   temporary,
                   FileMode.Create,
                   FileAccess.Write,
                   FileShare.None,
                   4096,
                   FileOptions.WriteThrough))
        {
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }

        if (File.Exists(_path))
        {
            File.Replace(temporary, _path, _path + ".bak", ignoreMetadataErrors: true);
        }
        else
        {
            File.Move(temporary, _path);
        }
    }

    private static RecoverySnapshot? TryReadValidSnapshot(string path)
    {
        try
        {
            var json = File.ReadAllText(path);
            var snapshot = JsonSerializer.Deserialize(json, RecoveryJsonContext.Default.RecoverySnapshot);
            return snapshot?.SchemaVersion == RecoverySnapshot.CurrentSchemaVersion ? snapshot : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
