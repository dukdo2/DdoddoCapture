using System.Drawing;
using DdoddoCapture;
using Xunit;

namespace DdoddoCapture.Tests;

[Collection("Release101")]
public sealed class Release121MemoryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ddc-v121-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void FortyItems_ReleaseThumbnailsDropsAllBitmaps_AndNextReadReloads()
    {
        using var store = new CaptureHistoryStore(50, _dir);
        for (int i = 0; i < 40; i++)
        {
            using var image = new Bitmap(48 + i, 32);
            using (var g = Graphics.FromImage(image)) g.Clear(Color.FromArgb(255, i, 40, 90));
            store.Add(image, CaptureKind.Region, DateTime.Now);
        }

        Assert.All(store.Items, item => Assert.False(item.IsThumbnailLoaded));
        foreach (var item in store.Items) _ = item.Thumbnail.Width;
        Assert.Equal(40, store.Items.Count(item => item.IsThumbnailLoaded));

        store.ReleaseThumbnails();
        Assert.Equal(0, store.Items.Count(item => item.IsThumbnailLoaded));

        var reloaded = store.Items[17].Thumbnail;
        Assert.True(store.Items[17].IsThumbnailLoaded);
        Assert.InRange(reloaded.Width, 1, CaptureHistoryItem.ThumbWidth);
        Assert.InRange(reloaded.Height, 1, CaptureHistoryItem.ThumbHeight);
    }

    [Fact]
    public void FortyItems_RespectRamLimit_AndSpillFilesAreRemovedOnDispose()
    {
        var store = new CaptureHistoryStore(50, _dir);
        for (int i = 0; i < 40; i++)
        {
            using var image = new Bitmap(48 + i, 32);
            using (var g = Graphics.FromImage(image)) g.Clear(Color.FromArgb(255, i, 40, 90));
            store.Add(image, CaptureKind.Region, DateTime.Now);
        }

        Assert.Equal(CaptureHistoryStore.RamKeepCount, store.Items.Count(item => item.IsInMemory));
        Assert.Equal(40 - CaptureHistoryStore.RamKeepCount, Directory.GetFiles(_dir, "*.png").Length);
        store.Dispose();
        Assert.Empty(Directory.GetFiles(_dir, "*.png"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }
}
