using System.Runtime.InteropServices;

namespace DaylightCommander.Services;

/// <summary>어떤 폴더가 있는 디스크의 남은 용량과 전체 용량 (바이트).</summary>
public sealed partial record DiskSpace(long Free, long Total)
{
    /// <summary>쓴 비율 (0~1).</summary>
    public double UsedRatio => Math.Clamp(1 - (double)Free / Total, 0, 1);

    /// <summary>남은 용량이 10% 아래다.</summary>
    public bool IsLow => Free < Total / 10.0;

    /// <summary>
    /// <paramref name="path"/>가 있는 디스크의 용량. 읽을 수 없으면 null.
    /// 디스크에 접근하므로(끊긴 네트워크 드라이브는 오래 걸릴 수 있다) 화면 스레드에서 부르지 말 것.
    /// </summary>
    public static DiskSpace? Read(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            // DriveInfo는 드라이브 문자만 받는다. 이 함수는 \\서버\공유와 폴더에 마운트한 디스크도 안다. 끝에 \가 있어야 한다.
            var folder = Path.EndsInDirectorySeparator(path) ? path : path + "\\";
            return GetDiskFreeSpaceEx(folder, out var free, out var total, out _) ? Create(free, total) : null;
        }
        try
        {
            var drive = new DriveInfo(path);
            return Create(drive.AvailableFreeSpace, drive.TotalSize);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    static DiskSpace? Create(long free, long total) => total > 0 ? new DiskSpace(free, total) : null;

    [LibraryImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetDiskFreeSpaceEx(string directory, out long freeToCaller, out long total, out long free);
}
