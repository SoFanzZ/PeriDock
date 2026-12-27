using System.IO;
using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Windows.Tests;

public sealed partial class HistoryViewTests
{
    [Fact]
    public async Task LockedArchiveSurvivesFailedClearAndCanBeRetriedAfterRelease()
    {
        var folder = Directory.CreateTempSubdirectory("PeriDock-history-lock-");
        try
        {
            var store = new JsonHistory(folder.FullName);
            Assert.False(store.MayHaveArchive);
            var card = Card(Now, 71);
            var original = new BatteryHistory(null, Now);
            Assert.True(original.Observe([card], Now));
            store.Save(original.Snapshot());
            Assert.True(store.MayHaveArchive);
            var previous = File.ReadAllBytes(store.FilePath);
            var cleared = original.CopyForEdit();
            Assert.Equal(1, cleared.ClearDevice(card, new(), Now));
            await using var worker = new LatestWriter<HistorySnapshot?>(store.Save);
            using (File.Open(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.False(await worker.PublishConfirmedAsync(cleared.Snapshot()));
                Assert.False(await worker.PublishConfirmedAsync(null));
                Assert.Equal(previous, File.ReadAllBytes(store.FilePath));
                Assert.Single(original.Snapshot().Series);
                Assert.Single(Directory.EnumerateFiles(folder.FullName));
            }
            Assert.True(await worker.PublishConfirmedAsync(cleared.Snapshot()));
            Assert.Empty(store.Load(Now).Snapshot().Series);
            Assert.True(await worker.PublishConfirmedAsync(null));
            Assert.False(store.MayHaveArchive);
            Assert.True(await worker.PublishConfirmedAsync(null));
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public async Task ADirectoryAtTheArchivePathMustNotReportSuccessfulErasure()
    {
        var folder = Directory.CreateTempSubdirectory("PeriDock-history-blocked-");
        try
        {
            var store = new JsonHistory(folder.FullName);
            Directory.CreateDirectory(store.FilePath);
            await using var worker = new LatestWriter<HistorySnapshot?>(store.Save);
            Assert.False(await worker.PublishConfirmedAsync(null));
            Assert.True(store.MayHaveArchive);
            Assert.True(Directory.Exists(store.FilePath));
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void PendingRemovalDoesNotEnableHistoryOrAcceptAnotherChange()
    {
        var vm = new PanelViewModel { HistoryFilePending = true };
        int changes = 0;
        vm.Requested += (name, _) => { if (name == "history") changes++; };
        Assert.Contains("清空", vm.HistoryOffer);
        vm.HistoryToggle = true;
        vm.HistoryBusy = true;
        vm.HistoryFilePending = false;
        vm.HistoryToggle = true;
        Assert.False(vm.HistoryIdle || vm.CanToggleHistory);
        Assert.Equal(0, changes);
        vm.HistoryBusy = false;
        Assert.True(vm.CanToggleHistory);
        vm.HistoryToggle = true;
        Assert.Equal(1, changes);
    }
}
