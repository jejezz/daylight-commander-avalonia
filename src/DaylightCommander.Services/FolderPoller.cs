using DaylightCommander.Domain;

namespace DaylightCommander.Services;

/// <summary>
/// 패널이 보는 로컬 폴더를 일정 간격으로 다시 읽어, 밖에서 바뀐 것(다른 앱이 만든·지운·고친 파일)을 목록에 반영한다.
/// <para>
/// OS의 폴더 감시(<see cref="FileSystemWatcher"/>)를 쓰지 않는다: 감시하는 동안 폴더 핸들을 쥐고 있어서, Windows에서는 보고 있는
/// 폴더의 상위 폴더 이름을 이 앱에서도 탐색기에서도 바꿀 수 없게 된다. 다시 읽기는 읽는 순간에만 폴더를 연다.
/// </para>
/// 읽기와 비교는 작업 스레드에서 하고, 달라졌을 때만 UI 스레드로 간다. 읽는 데 오래 걸리는 폴더는 그만큼 드물게 읽는다.
/// 원격(sftp 등) 폴더는 보지 않는다.
/// </summary>
public sealed class FolderPoller : IDisposable
{
    /// <summary>읽는 시간이 전체의 이 비율(1/50 = 2%)을 넘지 않게 간격을 늘린다.</summary>
    const int RestFactor = 50;

    static readonly TimeSpan MaxInterval = TimeSpan.FromSeconds(30);

    readonly PaneController _pane;
    readonly PaneController.ListDirectory _list;
    readonly Func<Func<Task>, Task> _onUi;
    readonly CancellationTokenSource _stop = new();

    public FolderPoller(PaneController pane, PaneController.ListDirectory list, Func<Func<Task>, Task> onUi)
    {
        _pane = pane;
        _list = list;
        _onUi = onUi;
    }

    /// <summary>true인 동안 읽지 않는다 (창이 최소화됐을 때).</summary>
    public volatile bool Paused;

    public void Start(TimeSpan interval) => _ = Task.Run(() => RunAsync(interval));

    async Task RunAsync(TimeSpan interval)
    {
        var wait = interval;
        try
        {
            while (true)
            {
                await Task.Delay(wait, _stop.Token);
                if (Paused) continue;
                var started = TimeProvider.System.GetTimestamp();
                await CheckAsync(_stop.Token);
                wait = NextWait(interval, TimeProvider.System.GetElapsedTime(started));
            }
        }
        catch (OperationCanceledException) { } // 창이 닫혔다
    }

    internal static TimeSpan NextWait(TimeSpan interval, TimeSpan took)
    {
        var rest = took * RestFactor;
        return rest < interval ? interval : rest > MaxInterval ? MaxInterval : rest;
    }

    /// <summary>한 번 읽어 보고 달라졌으면 반영한다.</summary>
    internal async Task CheckAsync(CancellationToken ct = default)
    {
        var seen = _pane.State;
        if (seen.Loading || Locations.IsRemote(seen.CurrentPath)) return;
        IReadOnlyList<FileEntry> entries;
        try
        {
            entries = await _list(seen.CurrentPath, ct);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // 보던 폴더가 지워졌으면 새로고침이 가까운 상위 폴더로 옮겨 준다. 드라이브째 끊긴 것이면(네트워크 끊김 등)
            // 돌아올 수 있으므로 보던 목록을 그대로 둔다.
            if (DirectoryTree.NearestExisting(seen.CurrentPath) is not { } nearest || nearest == seen.CurrentPath) return;
            await _onUi(() => ReferenceEquals(_pane.State.Entries, seen.Entries) ? _pane.RefreshAsync(ct: ct) : Task.CompletedTask);
            return;
        }
        if (entries.SequenceEqual(seen.Entries)) return;
        await _onUi(() =>
        {
            if (!ct.IsCancellationRequested) _pane.ApplyExternalChange(seen, entries);
            return Task.CompletedTask;
        });
    }

    public void Dispose() => _stop.Cancel();
}
