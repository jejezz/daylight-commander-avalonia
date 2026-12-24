using CommunityToolkit.Mvvm.ComponentModel;
using DaylightCommander.Domain;
using DaylightCommander.Services;

namespace DaylightCommander.App.ViewModels;

/// <summary>상태 표시줄 오른쪽의 디스크 용량. 폴더를 옮겼거나 목록이 바뀌었을 때만, 화면 스레드 밖에서 읽는다.</summary>
public partial class PaneViewModel
{
    /// <summary>용량 막대의 전체 폭.</summary>
    public const double DiskBarWidth = 48;

    /// <summary>같은 폴더에서 목록이 계속 바뀔 때(큰 복사 등) 다시 읽는 최소 간격.</summary>
    static readonly TimeSpan DiskMinGap = TimeSpan.FromSeconds(2);

    DiskSpace? _disk;
    string? _diskPath;
    IReadOnlyList<FileEntry>? _diskEntries;
    int _diskVersion; // 폴더를 옮기면 올라간다: 먼저 부탁한 읽기가 늦게 끝나도 버린다
    bool _diskPending;
    long _diskReadAt;

    [ObservableProperty] public partial bool HasDiskSpace { get; set; }
    [ObservableProperty] public partial bool IsDiskLow { get; set; }
    [ObservableProperty] public partial double DiskUsedWidth { get; set; }
    [ObservableProperty] public partial string DiskText { get; set; } = "";
    [ObservableProperty] public partial string DiskTooltip { get; set; } = "";

    void RefreshDiskSpace(PaneState s)
    {
        var remote = Locations.IsRemote(s.CurrentPath);
        var moved = s.CurrentPath != _diskPath;
        if (moved)
        {
            // 같은 드라이브 안에서 옮기면 새로 읽을 때까지 보이던 값을 둔다 (깜빡이지 않게).
            if (remote || _diskPath is null || Path.GetPathRoot(s.CurrentPath) != Path.GetPathRoot(_diskPath)) _disk = null;
            _diskPath = s.CurrentPath;
            _diskVersion++;
            _diskPending = false;
        }
        ShowDiskSpace();

        var changed = moved || !ReferenceEquals(s.Entries, _diskEntries);
        _diskEntries = s.Entries;
        if (remote || !changed || _diskPending) return;
        _diskPending = true;
        var gap = DiskMinGap - TimeProvider.System.GetElapsedTime(_diskReadAt);
        _ = ReadDiskSpaceAsync(s.CurrentPath, _diskVersion, moved || gap < TimeSpan.Zero ? TimeSpan.Zero : gap);
    }

    async Task ReadDiskSpaceAsync(string path, int version, TimeSpan wait)
    {
        if (wait > TimeSpan.Zero) await Task.Delay(wait);
        if (version != _diskVersion) return;
        var read = await Task.Run(() => DiskSpace.Read(path)); // 이어지는 코드는 UI 스레드
        if (version != _diskVersion) return;
        _diskPending = false;
        _diskReadAt = TimeProvider.System.GetTimestamp();
        _disk = read;
        ShowDiskSpace();
    }

    void ShowDiskSpace()
    {
        HasDiskSpace = _disk is not null && !HasError; // 오류 문구가 자리를 쓰게 한다
        if (_disk is not { } disk) return;
        IsDiskLow = disk.IsLow;
        DiskUsedWidth = Math.Round(DiskBarWidth * disk.UsedRatio);
        var free = BytesFormat.Format(disk.Free);
        DiskText = Strings.Current.PaneDiskFree(free);
        DiskTooltip = Strings.Current.PaneDiskTooltip(free, BytesFormat.Format(disk.Total), (int)Math.Round(disk.UsedRatio * 100));
    }
}
