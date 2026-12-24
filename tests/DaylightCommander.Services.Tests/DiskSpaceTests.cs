using DaylightCommander.Services;

namespace DaylightCommander.Services.Tests;

public class DiskSpaceTests
{
    [Fact]
    public void 폴더가_있는_디스크의_용량을_읽는다()
    {
        var disk = DiskSpace.Read(Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar));
        Assert.NotNull(disk);
        Assert.InRange(disk.Free, 0, disk.Total);
    }

    [Fact]
    public void 없는_곳은_null() =>
        Assert.Null(DiskSpace.Read(Path.Combine(Path.GetTempPath(), "dc-no-such-folder", "x")));

    [Theory]
    [InlineData(50, 0.5, false)]
    [InlineData(10, 0.9, false)]
    [InlineData(9, 0.91, true)]
    public void 쓴_비율과_부족_여부(long free, double used, bool low)
    {
        var disk = new DiskSpace(free, 100);
        Assert.Equal(used, disk.UsedRatio, 3);
        Assert.Equal(low, disk.IsLow);
    }
}
