namespace DaylightCommander.Services.Tests;

public class SystemIconPolicyTests
{
    [Theory]
    [InlineData(1, IconSizeClass.Small)]
    [InlineData(16, IconSizeClass.Small)]
    [InlineData(17, IconSizeClass.Large)]
    [InlineData(33, IconSizeClass.ExtraLarge)]   // 목록 22 DIP × 150%
    [InlineData(48, IconSizeClass.ExtraLarge)]
    [InlineData(49, IconSizeClass.Jumbo)]
    [InlineData(168, IconSizeClass.Jumbo)]        // 큰 격자 112 DIP × 150%
    public void 화면_픽셀에_맞는_크기_단계(int pixels, IconSizeClass expected) =>
        Assert.Equal(expected, SystemIconPolicy.ClassFor(pixels));

    [Theory]
    [InlineData(@"C:\p\a.txt", false, false)]
    [InlineData(@"C:\p\setup.exe", false, true)]
    [InlineData(@"C:\p\App.LNK", false, true)]
    [InlineData(@"C:\p\favicon.ico", false, true)]
    [InlineData(@"C:\Users\me\Downloads", true, true)]   // 특수 폴더·사용자 지정 폴더 아이콘
    [InlineData(@"C:\", true, true)]                      // 드라이브
    [InlineData(@"\\server\share\setup.exe", false, false)] // UNC는 느려서 확장자로만
    [InlineData("sftp://host/home/setup.exe", false, false)]
    [InlineData("sftp://host/home", true, false)]
    public void 윈도에서_실제_경로로_받는_항목(string path, bool isDirectory, bool expected) =>
        Assert.Equal(expected, SystemIconPolicy.UsesOwnIcon(path, isDirectory, mac: false));

    [Fact]
    public void 맥에서는_폴더와_아이콘_파일만_실제_경로로_받는다()
    {
        // 경로 형식은 OS마다 다르므로 이 PC에서 절대 경로인 것을 쓴다.
        var root = Path.GetPathRoot(Environment.CurrentDirectory)!;
        Assert.True(SystemIconPolicy.UsesOwnIcon(Path.Combine(root, "Applications", "Safari.app"), true, mac: true));
        Assert.True(SystemIconPolicy.UsesOwnIcon(Path.Combine(root, "x", "a.icns"), false, mac: true));
        Assert.False(SystemIconPolicy.UsesOwnIcon(Path.Combine(root, "x", "setup.exe"), false, mac: true));
    }

    [Fact]
    public void 같은_확장자는_같은_키_대소문자도_무시한다()
    {
        var a = SystemIconPolicy.CacheKey(@"C:\p\a.txt", false, IconSizeClass.Large, mac: false);
        var b = SystemIconPolicy.CacheKey(@"D:\q\B.TXT", false, IconSizeClass.Large, mac: false);
        Assert.Equal(a, b);
        Assert.NotEqual(a, SystemIconPolicy.CacheKey(@"C:\p\a.md", false, IconSizeClass.Large, mac: false));
        Assert.NotEqual(a, SystemIconPolicy.CacheKey(@"C:\p\a.txt", false, IconSizeClass.Jumbo, mac: false));
    }

    [Fact]
    public void 원격_폴더는_모두_같은_키_로컬_폴더는_경로마다()
    {
        Assert.Equal(
            SystemIconPolicy.CacheKey("sftp://h/a", true, IconSizeClass.Small, mac: false),
            SystemIconPolicy.CacheKey("ftp://h/b", true, IconSizeClass.Small, mac: false));
        Assert.NotEqual(
            SystemIconPolicy.CacheKey(@"C:\a", true, IconSizeClass.Small, mac: false),
            SystemIconPolicy.CacheKey(@"C:\b", true, IconSizeClass.Small, mac: false));
        Assert.NotEqual(
            SystemIconPolicy.CacheKey(@"C:\p\a.exe", false, IconSizeClass.Small, mac: false),
            SystemIconPolicy.CacheKey(@"C:\p\b.exe", false, IconSizeClass.Small, mac: false));
    }

    static byte[] Canvas(int size, params (int X, int Y)[] opaque)
    {
        var pixels = new byte[size * size * 4];
        foreach (var (x, y) in opaque) pixels[(y * size + x) * 4 + 3] = 255;
        return pixels;
    }

    [Fact]
    public void 큰_캔버스_왼쪽_위의_작은_그림을_알아본다()
    {
        Assert.True(SystemIconPolicy.IsSmallInLargeCanvas(Canvas(256, (0, 0), (31, 31), (47, 10)), 256, 256));
        Assert.False(SystemIconPolicy.IsSmallInLargeCanvas(Canvas(256, (0, 0), (200, 200)), 256, 256));
        Assert.False(SystemIconPolicy.IsSmallInLargeCanvas(Canvas(256, (48, 0)), 256, 256));
        Assert.False(SystemIconPolicy.IsSmallInLargeCanvas(Canvas(256), 256, 256)); // 빈 그림은 아니다
    }
}
