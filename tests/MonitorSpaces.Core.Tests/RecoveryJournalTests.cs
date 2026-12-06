using MonitorSpaces.App;
using MonitorSpaces.Core;
using Xunit;

namespace MonitorSpaces.Core.Tests;

public sealed class RecoveryJournalTests
{
    [Fact]
    public void FailedDurableRemovalKeepsInMemoryRecoveryEvidence()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"MonitorSpaces.Tests.{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "recovery.json");
        try
        {
            var journal = new RecoveryJournal(path);
            journal.BeginSession();
            var entry = Entry(new WindowId(55));
            Assert.True(journal.TryAddBeforeHide(entry, out var error), error);

            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.ThrowsAny<IOException>(() => journal.Remove(entry.WindowId));
                Assert.Equal(entry, Assert.Single(journal.Entries));
            }

            journal.Remove(entry.WindowId);
            Assert.Empty(journal.Entries);
            journal.FinishCleanlyIfEmpty();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private static RecoveryWindowEntry Entry(WindowId id) => new(
        id,
        ProcessId: 123,
        new MonitorId("monitor-a"),
        WorkspaceNumber: 2,
        DateTimeOffset.UtcNow,
        new(0, 1, 0, 0, 0, 0, 10, 20, 500, 600));
}
