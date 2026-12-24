using DaylightCommander.Domain;
using DaylightCommander.Domain.Settings;
using DaylightCommander.Services.Interop;

namespace DaylightCommander.Services;

public enum PaneSide { Left, Right }

public enum NameMode { Rename, NewFolder, NewFile, Compress }

/// <summary>동기화 충돌 대화상자의 선택.</summary>
public enum SyncChoice { Cancel, Skip, UseLeft, UseRight }

/// <summary>앱 안의 클립보드: 복사(Ctrl+C)·잘라내기(Ctrl+X)한 항목. 파일 패널과 디렉터리 트리가 함께 쓴다.</summary>
public sealed record FileClipboard(IReadOnlyList<string> Paths, bool Cut);

/// <summary>홈 화면 위에 뜨는 대화상자. 이름 충돌 대화상자는 <see cref="OperationQueue.Conflict"/>가 따로 가진다.</summary>
public abstract record HomeDialog
{
    private HomeDialog() { }

    /// <summary>복사/이동 확인. 대상 폴더는 직접 고칠 수 있다.</summary>
    public sealed record Transfer(FileOperationKind Kind, IReadOnlyList<string> Sources, string Target, FileError? Error = null) : HomeDialog;

    /// <summary>끌어다 놓기로 이동하기 전의 확인.</summary>
    public sealed record ConfirmDropMove(IReadOnlyList<string> Sources, string Destination) : HomeDialog;

    public sealed record Delete(IReadOnlyList<string> Paths, bool ToTrash) : HomeDialog;

    /// <summary>서버에 연결하는 대화상자. <paramref name="Profile"/>은 미리 채울 값(저장해 둔 서버), <paramref name="Busy"/>는 연결하는 중.</summary>
    public sealed record Connect(PaneSide Side, NetworkProfile? Profile = null, FileError? Error = null, bool Busy = false, string Scheme = "sftp") : HomeDialog;

    /// <summary>패턴으로 선택 (F-바): 패턴 입력 대화상자.</summary>
    public sealed record PatternSelect : HomeDialog;

    /// <summary>양방향 동기화 중 양쪽에 있지만 내용이 다른 파일: 어느 쪽을 쓸지 묻는다.</summary>
    public sealed record SyncConflict(FileEntry Left, FileEntry Right) : HomeDialog;

    /// <summary>이름변경(원본 경로 있음) / 새 폴더 / 새 파일.</summary>
    public sealed record NameInput(NameMode Mode, string Parent, string? OriginalPath = null, string InitialText = "", FileError? Error = null) : HomeDialog;
}

/// <summary>
/// 홈 화면(좌우 패널)의 앱 수준 상태. 활성 패널(원본 <c>activePaneProvider</c>), 파일 작업 큐, 열린 대화상자를 가진다.
/// 파일 작업의 대상은 선택한 항목, 선택이 없으면 커서 항목이고, 복사·이동의 기본 대상은 반대편 패널의 폴더다.
/// UI 스레드에서만 부른다고 가정한다 (큐의 이벤트는 작업 스레드에서 올 수 있다).
/// </summary>
public sealed class HomeState : IDisposable
{
    readonly FileOperations _ops;
    readonly ArchiveService _archive = new();
    readonly SettingsController? _settings;
    readonly ExternalEditorLauncher _editor;
    readonly IFileOpener _opener;
    readonly IFileRevealer _revealer;
    readonly ITerminalLauncher _terminal;
    readonly Func<DoveZipBridge?> _findDoveZip;
    readonly Func<Func<Task>, Task> _onUi;
    HomeDialog? _dialog;

    /// <param name="runOnUi">
    /// 작업 스레드에서 끝난 작업이 패널을 새로 읽을 때, 패널 상태를 바꾸는 코드를 UI 스레드에서 돌리게 하는 함수.
    /// 패널 상태는 UI 스레드에서만 바꾼다는 약속을 지키려는 것이다. 기본은 그 자리에서 실행 (테스트).
    /// </param>
    /// <param name="pollInterval">패널이 보는 폴더를 이 간격으로 다시 읽어 밖에서 바뀐 것을 반영한다. null이면 하지 않는다 (테스트).</param>
    public HomeState(string leftPath, string rightPath, PaneController.ListDirectory list,
        FileOperations? ops = null, Func<Func<Task>, Task>? runOnUi = null,
        SettingsController? settings = null, ExternalEditorLauncher? editor = null, IFileOpener? opener = null, IFileRevealer? revealer = null, ITerminalLauncher? terminal = null,
        RemoteSessions? remote = null, Func<DoveZipBridge?>? findDoveZip = null, TimeSpan? pollInterval = null)
    {
        _opener = opener ?? new OpenWithDefaultApp();
        _revealer = revealer ?? new FileReveal();
        _terminal = terminal ?? new TerminalLauncher(registry: new AppRegistry());
        _findDoveZip = findDoveZip ?? (() => DoveZipBridge.Find());
        Remote = remote ?? new RemoteSessions();
        _ops = ops ?? new FileOperations(remote: Remote);
        _settings = settings;
        _editor = editor ?? new ExternalEditorLauncher();
        var onUi = _onUi = runOnUi ?? (work => work());
        // 패널은 이동할 때마다 최근 경로에 기록한다 (시작 경로는 기록하지 않는다).
        void Visit(string path) => settings?.RecordVisit(path);
        // 폴더 목록은 경로를 보고 고른다: sftp://… 는 연결된 서버에서, 나머지는 로컬 디스크에서.
        PaneController.ListDirectory routed = (path, ct) =>
            Locations.IsRemote(path) ? Remote.FileSystemFor(path).ListAsync(path, ct) : list(path, ct);
        Left = new PaneController(leftPath, routed, onVisit: Visit);
        Right = new PaneController(rightPath, routed, onVisit: Visit);
        // 작업이 끝나면 두 패널을 새로 읽는다.
        Queue = new OperationQueue(_ops, () => onUi(async () =>
        {
            await Left.RefreshAsync();
            await Right.RefreshAsync();
        }));
        Queue.ConflictChanged += () => ModalChanged?.Invoke();
        if (pollInterval is { } interval)
        {
            _pollers = [new FolderPoller(Left, list, onUi), new FolderPoller(Right, list, onUi)];
            foreach (var poller in _pollers) poller.Start(interval);
        }
    }

    readonly FolderPoller[] _pollers = [];

    /// <summary>창이 최소화된 동안 폴더를 다시 읽지 않게 한다.</summary>
    public void PausePolling(bool paused)
    {
        foreach (var poller in _pollers) poller.Paused = paused;
    }

    /// <summary>연결된 원격 서버들 (여러 창이 나눠 쓸 수 있게 밖에서 주입할 수 있다).</summary>
    public RemoteSessions Remote { get; }

    public PaneController Left { get; }
    public PaneController Right { get; }
    public OperationQueue Queue { get; }

    public PaneSide Active { get; private set; } = PaneSide.Left;
    public event Action<PaneSide>? ActiveChanged;

    public HomeDialog? Dialog => _dialog;

    /// <summary>대화상자가 열리거나 닫힐 때.</summary>
    public event Action<HomeDialog?>? DialogChanged;

    /// <summary>대화상자나 충돌 질문이 떠 있으면 true. 이때 목록 단축키는 꺼진다.</summary>
    public bool ModalOpen => _dialog is not null || Queue.Conflict is not null;

    public event Action? ModalChanged;

    public PaneController Controller(PaneSide side) => side == PaneSide.Left ? Left : Right;
    public PaneController ActiveController => Controller(Active);
    PaneController OtherController => Controller(Active == PaneSide.Left ? PaneSide.Right : PaneSide.Left);

    public void Activate(PaneSide side)
    {
        if (Active == side) return;
        Active = side;
        ActiveChanged?.Invoke(side);
    }

    public void SwitchActive() => Activate(Active == PaneSide.Left ? PaneSide.Right : PaneSide.Left);

    void SetDialog(HomeDialog? dialog)
    {
        _dialog = dialog;
        DialogChanged?.Invoke(dialog);
        ModalChanged?.Invoke();
    }

    public void CloseDialog()
    {
        if (_dialog is HomeDialog.SyncConflict) _syncPairs.Clear();
        SetDialog(null);
    }

    // --- 대화상자 열기 ---

    /// <summary>복사(F5) / 이동(F6).</summary>
    public void RequestTransfer(FileOperationKind kind)
    {
        if (kind == FileOperationKind.Delete) throw new ArgumentException("전송 종류가 아니다", nameof(kind));
        var sources = ActiveController.TargetEntries();
        if (sources.Count == 0) return;
        SetDialog(new HomeDialog.Transfer(kind, sources.Select(e => e.Path).ToList(), OtherController.State.CurrentPath));
    }

    /// <summary>삭제(F8/Delete). <paramref name="permanent"/>면 휴지통을 거치지 않는다 (Shift+Delete).</summary>
    public void RequestDelete(bool permanent = false)
    {
        var targets = ActiveController.TargetEntries();
        if (targets.Count == 0) return;
        var targetPaths = targets.Select(e => e.Path).ToList();
        SetDialog(new HomeDialog.Delete(targetPaths, ToTrash: !permanent && _ops.CanTrash && !RemoteOperations.Involves(targetPaths)));
    }

    /// <summary>이름변경(F2, 커서 항목) / 새 폴더(F7) / 새 파일.</summary>
    public void RequestName(NameMode mode)
    {
        var parent = ActiveController.State.CurrentPath;
        if (mode == NameMode.Rename)
        {
            if (ActiveController.State.CursorEntry is not { } entry) return;
            SetDialog(new HomeDialog.NameInput(mode, parent, entry.Path, entry.Name));
        }
        else
        {
            SetDialog(new HomeDialog.NameInput(mode, parent));
        }
    }

    /// <summary>압축: 선택(없으면 커서) 항목을 현재 폴더에 zip으로 묶는다. 이름을 먼저 묻는다.</summary>
    public void RequestCompress()
    {
        var targets = ActiveController.TargetEntries();
        if (targets.Count == 0) return;
        var parent = ActiveController.State.CurrentPath;
        if (Locations.IsRemote(parent)) { ActiveController.ReportError(new FileError.RemoteUnsupported()); return; }
        SetDialog(new HomeDialog.NameInput(NameMode.Compress, parent, InitialText: ArchiveService.DefaultZipName(targets.Select(e => e.Path).ToList())));
    }

    /// <summary>압축 풀기: 커서의 zip을 현재 폴더 아래 "zip 이름" 폴더로 푼다.</summary>
    public async Task ExtractAsync()
    {
        var controller = ActiveController;
        if (controller.State.CursorEntry is not { IsDirectory: false } entry || !ArchiveService.IsZip(entry.Name)) return;
        if (Locations.IsRemote(entry.Path)) { controller.ReportError(new FileError.RemoteUnsupported()); return; }
        FileError? error = null;
        try
        {
            var dest = Path.Combine(controller.State.CurrentPath, ArchiveService.ExtractFolderName(entry.Name));
            await _archive.ExtractAsync(entry.Path, dest);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            error = e is InvalidDataException ? new FileError.Other(e.Message) : FileErrors.From(e, entry.Path);
        }
        await OtherController.RefreshAsync();
        await controller.RefreshAsync();
        if (error is not null) controller.ReportError(error); // 새로고침이 오류를 지우므로 그 뒤에 알린다
    }

    /// <summary>Dove Zip이 등록돼 있는가 (우클릭 메뉴에 "Dove Zip으로 압축"을 보일지). 등록 파일은 메뉴를 열 때마다 다시 읽는다.</summary>
    public bool DoveZipAvailable => _findDoveZip() is not null;

    /// <summary>Dove Zip으로 풀 수 있는 커서 항목(로컬 압축 파일)인가.</summary>
    public bool CanExtractWithDoveZip =>
        ActiveController.State.CursorEntry is { IsDirectory: false } e && DoveZipBridge.IsArchiveName(e.Name) && !Locations.IsRemote(e.Path);

    /// <summary>Dove Zip으로 압축: 선택(없으면 커서) 항목을 Dove Zip에 맡긴다. 끝나면 두 패널을 새로 읽는다. Dove Zip을 못 부르면 조용히 둔다 — 내장 압축 메뉴가 그대로 있다.</summary>
    public Task CompressWithDoveZipAsync() => RunDoveZipAsync(extract: false);

    /// <summary>Dove Zip으로 풀기: 커서의 압축 파일을 Dove Zip에 맡긴다 (압축 파일 이름의 새 폴더로 풀린다).</summary>
    public Task ExtractWithDoveZipAsync() => RunDoveZipAsync(extract: true);

    async Task RunDoveZipAsync(bool extract)
    {
        var bridge = _findDoveZip();
        if (bridge is null) return;
        var controller = ActiveController;
        IReadOnlyList<string> paths = extract
            ? controller.State.CursorEntry is { IsDirectory: false } cursor && DoveZipBridge.IsArchiveName(cursor.Name) ? [cursor.Path] : []
            : controller.TargetEntries().Select(t => t.Path).ToList();
        if (paths.Count == 0) return;
        if (paths.Any(Locations.IsRemote)) { controller.ReportError(new FileError.RemoteUnsupported()); return; }
        try { await (extract ? bridge.ExtractAsync(paths) : bridge.CompressAsync(paths)); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { return; }
        await OtherController.RefreshAsync();
        await controller.RefreshAsync();
    }

    /// <summary>패턴 선택 대화상자를 연다.</summary>
    public void RequestPatternSelect() => SetDialog(new HomeDialog.PatternSelect());

    /// <summary>패턴 선택을 실행한다 (활성 패널): <paramref name="add"/>는 선택 추가, 아니면 선택 해제. 대화상자는 닫힌다.</summary>
    public void ConfirmPatternSelect(string pattern, bool add)
    {
        if (_dialog is not HomeDialog.PatternSelect) return;
        SetDialog(null);
        ActiveController.SelectByPattern(pattern, add);
    }

    /// <summary>보기(F3) 요청. 화면(창)이 이 이벤트를 받아 뷰어 창을 연다. 인자는 파일 경로.</summary>
    public event Action<string>? ViewRequested;

    /// <summary>F3: 커서가 파일 위면 뷰어를 열어 달라고 알린다. 폴더 위에서는 아무것도 하지 않는다.</summary>
    public void RequestView()
    {
        if (ActiveController.State.CursorEntry is not { IsDirectory: false } entry) return;
        if (Locations.IsRemote(entry.Path))
            _ = OpenRemoteAsync(entry.Path, Active, local => ViewRequested?.Invoke(local));
        else
            ViewRequested?.Invoke(entry.Path);
    }

    /// <summary>
    /// 원격 파일을 고치는 에디터를 열어 달라는 요청. 인자는 내려받은 임시 사본의 경로와, 저장할 때 서버에 올리는 연결
    /// (<see cref="IRemoteEditLink"/>). 창이 이 이벤트를 받아 에디터 창을 연다.
    /// </summary>
    public event Action<string, IRemoteEditLink>? RemoteEditRequested;

    async Task EditRemoteAsync(FileEntry entry, PaneSide side)
    {
        try
        {
            var fs = Remote.FileSystemFor(entry.Path);
            var stamp = await fs.StatAsync(entry.Path);
            var local = await RemoteFiles.DownloadToTempAsync(fs, entry.Path);
            var link = new RemoteEditLink(fs, entry.Path, stamp);
            await _onUi(() =>
            {
                RemoteEditRequested?.Invoke(local, link);
                return Task.CompletedTask;
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await _onUi(() =>
            {
                Controller(side).ReportError(FileErrors.From(e, entry.Path));
                return Task.CompletedTask;
            });
        }
    }

    /// <summary>원격 파일을 임시 폴더로 내려받아 그 사본으로 <paramref name="open"/>을 부른다. 실패하면 그 패널의 상태줄에 오류를 띄운다.</summary>
    async Task OpenRemoteAsync(string url, PaneSide side, Action<string> open)
    {
        try
        {
            var local = await RemoteFiles.DownloadToTempAsync(Remote.FileSystemFor(url), url);
            await _onUi(() =>
            {
                try { open(local); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Controller(side).ReportError(FileErrors.From(e, url)); }
                return Task.CompletedTask;
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await _onUi(() =>
            {
                Controller(side).ReportError(FileErrors.From(e, url));
                return Task.CompletedTask;
            });
        }
    }

    /// <summary>
    /// 파일을 OS 기본 앱으로 연다 (Enter·더블클릭, 원본과 같다). 실패하면 해당 패널의 상태줄에 오류를 띄운다.
    /// 원격 파일은 임시 폴더로 내려받아 그 사본을 연다.
    /// OS가 연결된 앱을 찾아 띄우는 동안 창이 멈추지 않게 작업 스레드에서 부르고, 오류만 UI 스레드에서 알린다.
    /// </summary>
    public async Task OpenFile(string path, PaneSide side)
    {
        try
        {
            var local = Locations.IsRemote(path)
                ? await RemoteFiles.DownloadToTempAsync(Remote.FileSystemFor(path), path)
                : path;
            await Task.Run(() => _opener.Open(local));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await _onUi(() =>
            {
                Controller(side).ReportError(FileErrors.From(e, path));
                return Task.CompletedTask;
            });
        }
    }

    /// <summary>터미널 열기: <paramref name="side"/> 패널의 현재 폴더에서. 실패하면 그 패널의 상태줄에 오류를 띄운다.</summary>
    public void OpenTerminal(PaneSide side)
    {
        var path = Controller(side).State.CurrentPath;
        if (Locations.IsRemote(path)) { Controller(side).ReportError(new FileError.RemoteUnsupported()); return; }
        try
        {
            _terminal.Open(path);
        }
        catch (FileOperationException e)
        {
            Controller(side).ReportError(e.Error);
        }
    }

    // --- 원격 서버 연결 ---

    /// <summary>서버 연결 대화상자를 연다. 연결에 성공하면 지금 활성 패널이 그 서버의 홈 폴더로 간다.</summary>
    public void RequestConnect(NetworkProfile? profile = null, string scheme = "sftp") =>
        SetDialog(new HomeDialog.Connect(Active, profile, Scheme: profile?.Scheme ?? scheme));

    /// <summary>
    /// 연결을 시도한다. 성공하면 대화상자를 닫고 (<paramref name="save"/>면 서버를 저장해 두고) 패널을 홈 폴더로 옮긴다. 실패하면
    /// 대화상자를 열어 둔 채 오류를 보여 준다 (입력한 값은 그대로). 비밀번호는 저장하지 않는다.
    /// </summary>
    public async Task ConfirmConnectAsync(string host, int port, string user, string password, bool save, string scheme = "sftp", string path = "")
    {
        if (_dialog is not HomeDialog.Connect d || d.Busy) return;
        host = host.Trim();
        user = user.Trim();
        path = path.Trim();
        var profile = new NetworkProfile { Scheme = scheme, Host = host, Port = port, User = user, Path = path };
        // SFTP는 계정이 꼭 있어야 하고 (FTP 익명은 "anonymous"), WebDAV는 계정 없이도 열린 서버가 있다.
        if (host.Length == 0 || (scheme is "sftp" or "ftp" && user.Length == 0))
        {
            SetDialog(d with { Profile = profile, Scheme = scheme, Error = new FileError.RemoteConnectFailed(null) });
            return;
        }
        SetDialog(d with { Profile = profile, Scheme = scheme, Error = null, Busy = true });
        try
        {
            var home = await Remote.ConnectAsync(new RemoteConnectRequest(scheme, host, port, user, password, path.Length == 0 ? "/" : path));
            if (_dialog is not HomeDialog.Connect) return; // 연결하는 동안 사용자가 대화상자를 닫았다 (연결은 남는다)
            if (save) _settings?.Update(s => s.WithNetworkProfile(profile));
            SetDialog(null);
            await Controller(d.Side).NavigateToAsync(home);
        }
        catch (FileOperationException e)
        {
            if (_dialog is HomeDialog.Connect) SetDialog(d with { Profile = profile, Scheme = scheme, Error = e.Error, Busy = false });
        }
    }

    /// <summary>서버 연결을 끊는다. 그 서버를 보던 패널은 홈 폴더(로컬)로 돌아간다.</summary>
    public async Task DisconnectAsync(string pathOrAuthority)
    {
        var authority = Locations.TryParse(pathOrAuthority)?.Authority;
        if (authority is null) return;
        Remote.Disconnect(authority);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var side in new[] { PaneSide.Left, PaneSide.Right })
        {
            var c = Controller(side);
            if (Locations.TryParse(c.State.CurrentPath)?.Authority == authority) await c.NavigateToAsync(home);
        }
    }

    // --- 패널 배치 (좌우 교환·경로 맞추기) ---

    /// <summary>좌우 패널의 화면 위치를 맞바꿨는가. 패널 자체(경로·선택·기록)는 그대로고 놓이는 자리만 바뀐다.</summary>
    public bool Swapped { get; private set; }

    /// <summary>화면에서 왼쪽에 놓인 패널.</summary>
    public PaneSide Leftmost => Swapped ? PaneSide.Right : PaneSide.Left;

    public PaneSide Rightmost => Swapped ? PaneSide.Left : PaneSide.Right;

    public event Action? LayoutChanged;

    public void SetSwapped(bool swapped)
    {
        if (Swapped == swapped) return;
        Swapped = swapped;
        LayoutChanged?.Invoke();
    }

    public void ToggleSwap() => SetSwapped(!Swapped);

    /// <summary>1패널 모드: 활성 패널 하나만 펼치고 다른 패널은 가장자리의 좁은 막대로 접는다 (패널의 상태는 그대로).</summary>
    public bool SinglePane { get; private set; }

    public void SetSinglePane(bool single)
    {
        if (SinglePane == single) return;
        SinglePane = single;
        LayoutChanged?.Invoke();
    }

    public void ToggleSinglePane() => SetSinglePane(!SinglePane);

    /// <summary><paramref name="from"/> 패널의 현재 경로로 반대쪽 패널을 옮긴다 (두 패널 사이의 → ← 단추, Ctrl+Shift+←/→).</summary>
    public Task SyncPanePathAsync(PaneSide from)
    {
        var to = from == PaneSide.Left ? PaneSide.Right : PaneSide.Left;
        return Controller(to).NavigateToAsync(Controller(from).State.CurrentPath);
    }

    /// <summary>화면의 왼쪽 패널 경로를 오른쪽으로.</summary>
    public Task SyncPathRightAsync() => SyncPanePathAsync(Leftmost);

    /// <summary>화면의 오른쪽 패널 경로를 왼쪽으로.</summary>
    public Task SyncPathLeftAsync() => SyncPanePathAsync(Rightmost);

    // --- 폴더 비교·동기화 ---

    FolderComparison? _comparison;
    IReadOnlyList<FileEntry>? _comparedLeft, _comparedRight;
    Queue<(FileEntry Left, FileEntry Right)> _syncPairs = [];
    string _syncLeftDir = "", _syncRightDir = "";

    /// <summary>폴더 비교 모드. 켜면 두 패널의 현재 폴더를 이름으로 비교해 색으로 보여 준다.</summary>
    public bool CompareMode { get; private set; }

    public event Action? CompareChanged;

    public void SetCompare(bool on)
    {
        if (CompareMode == on) return;
        CompareMode = on;
        CompareChanged?.Invoke();
    }

    /// <summary>비교 모드가 꺼져 있으면 null. 두 패널의 목록이 바뀌지 않았으면 이전 결과를 다시 쓴다.</summary>
    public FolderComparison? Comparison
    {
        get
        {
            if (!CompareMode) return null;
            var left = Left.State.Entries;
            var right = Right.State.Entries;
            if (_comparison is null || !ReferenceEquals(left, _comparedLeft) || !ReferenceEquals(right, _comparedRight))
            {
                _comparison = FolderComparison.Compare(left, right);
                _comparedLeft = left;
                _comparedRight = right;
            }
            return _comparison;
        }
    }

    /// <summary>"차이 N개 복사": <paramref name="from"/> 패널의 다른 항목(한쪽에만 있거나 내용이 다른 것)을 반대쪽 현재 폴더로 복사한다.</summary>
    public void SyncFolders(PaneSide from)
    {
        if (Comparison is not { } comparison) return;
        var diff = from == PaneSide.Left ? comparison.Left : comparison.Right;
        var paths = Controller(from).State.Entries.Where(e => diff.ContainsKey(e.Path)).Select(e => e.Path).ToList();
        if (paths.Count == 0) return;
        Queue.EnqueueCopy(paths, Controller(from == PaneSide.Left ? PaneSide.Right : PaneSide.Left).State.CurrentPath);
    }

    /// <summary>
    /// 양방향 동기화 (원본): 한쪽에만 있는 항목은 반대쪽으로 자동 복사하고, 양쪽에 있지만 내용이 다른 파일은 하나씩
    /// <see cref="HomeDialog.SyncConflict"/>로 어느 쪽을 쓸지 묻는다 ("최신 우선" 같은 자동 병합은 하지 않는다).
    /// </summary>
    public void SyncBidirectional()
    {
        var left = Left.State.Entries;
        var right = Right.State.Entries;
        var comparison = FolderComparison.Compare(left, right);
        _syncLeftDir = Left.State.CurrentPath;
        _syncRightDir = Right.State.CurrentPath;

        var leftOnly = left.Where(e => comparison.Left.TryGetValue(e.Path, out var st) && st == FileDiffStatus.OnlyHere).Select(e => e.Path).ToList();
        var rightOnly = right.Where(e => comparison.Right.TryGetValue(e.Path, out var st) && st == FileDiffStatus.OnlyHere).Select(e => e.Path).ToList();
        if (leftOnly.Count > 0) Queue.EnqueueCopy(leftOnly, _syncRightDir);
        if (rightOnly.Count > 0) Queue.EnqueueCopy(rightOnly, _syncLeftDir);

        _syncPairs = new Queue<(FileEntry, FileEntry)>(FolderComparison.DiffPairs(left, right));
        ShowNextSyncConflict();
    }

    void ShowNextSyncConflict()
    {
        if (_syncPairs.Count == 0) { SetDialog(null); return; }
        var (l, r) = _syncPairs.Peek();
        SetDialog(new HomeDialog.SyncConflict(l, r));
    }

    /// <summary>동기화 충돌 대화상자의 선택을 처리하고 다음 파일로 넘어간다. 취소하면 남은 파일도 그만둔다.</summary>
    public void ResolveSyncConflict(SyncChoice choice)
    {
        if (_dialog is not HomeDialog.SyncConflict || _syncPairs.Count == 0) return;
        if (choice == SyncChoice.Cancel)
        {
            _syncPairs.Clear();
            SetDialog(null);
            return;
        }
        var (left, right) = _syncPairs.Dequeue();
        if (choice == SyncChoice.UseLeft) Queue.EnqueueCopy([left.Path], _syncRightDir, overwrite: true);
        else if (choice == SyncChoice.UseRight) Queue.EnqueueCopy([right.Path], _syncLeftDir, overwrite: true);
        ShowNextSyncConflict();
    }

    // --- 디렉터리 트리 (폴더 경로를 대상으로 하는 동작) ---

    /// <summary>복사/잘라내기한 항목 (패널·트리 공용). 붙여넣기가 쓴다. 시스템 클립보드와 맞추는 일은 화면 쪽이 한다.</summary>
    public FileClipboard? Clipboard { get; private set; }

    public void CopyToClipboard(IReadOnlyList<string> paths, bool cut)
    {
        if (paths.Count > 0) Clipboard = new FileClipboard(paths.ToList(), cut);
    }

    /// <summary>활성 패널의 선택(없으면 커서) 항목을 클립보드에 담고 그 경로를 돌려준다. 담을 것이 없으면 빈 목록이고 클립보드는 그대로다.</summary>
    public IReadOnlyList<string> CopySelectionToClipboard(bool cut)
    {
        var paths = ActiveController.TargetEntries().Select(e => e.Path).ToList();
        CopyToClipboard(paths, cut);
        return paths;
    }

    /// <summary>
    /// 클립보드의 항목을 <paramref name="targetDir"/> 안에 붙인다 (잘라내기는 이동, 복사는 복사 — 같은 폴더면 "이름 (1)"로 복제).
    /// 잘라낸 것은 한 번만 붙는다.
    /// </summary>
    public void PasteClipboard(string targetDir)
    {
        if (Clipboard is not { } clip) return;
        Drop(clip.Paths, targetDir, clip.Cut ? DropMode.ForceMove : DropMode.ForceCopy, confirmMove: false); // 잘라내기·붙여넣기는 이미 의도가 분명하다
        if (clip.Cut) Clipboard = null;
    }

    /// <summary>다른 프로그램(탐색기 등)이 시스템 클립보드에 담은 파일을 <paramref name="targetDir"/>에 복사한다.</summary>
    public void PasteExternal(IReadOnlyList<string> paths, string targetDir)
    {
        if (paths.Count > 0) Drop(paths, targetDir, DropMode.ForceCopy, confirmMove: false);
    }

    /// <summary>트리의 "새 폴더": <paramref name="parent"/> 안에 만든다.</summary>
    public void RequestNewFolderIn(string parent) => SetDialog(new HomeDialog.NameInput(NameMode.NewFolder, parent));

    /// <summary>트리의 "이름 바꾸기": 패널의 커서가 아니라 <paramref name="path"/> 항목을 바꾼다.</summary>
    public void RequestRenamePath(string path) =>
        SetDialog(new HomeDialog.NameInput(NameMode.Rename, Locations.Parent(path) ?? "", path, Locations.NameOf(path)));

    /// <summary>트리의 "삭제": 패널의 선택이 아니라 <paramref name="paths"/>를 지울지 묻는다.</summary>
    public void RequestDeletePaths(IReadOnlyList<string> paths)
    {
        if (paths.Count > 0) SetDialog(new HomeDialog.Delete(paths, ToTrash: _ops.CanTrash && !RemoteOperations.Involves(paths)));
    }

    /// <summary>트리의 "속성": 해당 경로의 속성 창을 열어 달라고 알린다.</summary>
    public void RequestPropertiesOf(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;
        if (RemoteOperations.Involves(paths)) { ActiveController.ReportError(new FileError.RemoteUnsupported()); return; }
        PropertiesRequested?.Invoke(paths);
    }

    // --- 끌어다 놓기·복제·파일 관리자에서 보기 ---

    /// <summary>
    /// 끌어다 놓기: <paramref name="sources"/>를 <paramref name="destinationDir"/>에 놓는다. 기본은 같은 드라이브면 이동, 다르면 복사이고
    /// Ctrl(복사)·Shift(이동)로 바꿀 수 있다 (<see cref="DropPlanner"/>). 확인 대화상자 없이 바로 작업 큐에 넣는다.
    /// 폴더를 자기 자신 안에 놓는 것 같은 오류는 <paramref name="errorSide"/> 패널의 상태줄에 띄운다.
    /// </summary>
    public void Drop(IReadOnlyList<string> sources, string destinationDir, DropMode mode = DropMode.Auto, PaneSide? errorSide = null, bool confirmMove = true)
    {
        var plan = DropPlanner.Plan(sources, destinationDir, new ListDrives().Invoke(), mode);
        switch (plan.Action)
        {
            case DropAction.Error:
                Controller(errorSide ?? Active).ReportError(plan.Error!);
                return;
            case DropAction.Copy:
                Queue.EnqueueCopy(sources, destinationDir);
                break;
            case DropAction.Move:
                if (confirmMove) { SetDialog(new HomeDialog.ConfirmDropMove(sources, destinationDir)); return; } // 실수로 옮기지 않도록 먼저 묻는다
                Queue.EnqueueMove(sources, destinationDir);
                break;
            default:
                return;
        }
        // 끌어 온 항목이 선택돼 있었다면 선택을 푼다.
        foreach (var controller in new[] { Left, Right })
            if (controller.State.Selected.Overlaps(sources)) controller.ClearSelection();
    }

    /// <summary>여기에 복제(Ctrl+D): 대상 항목을 같은 폴더에 "이름 (1)"로 복사한다 (충돌 질문 없이).</summary>
    public void DuplicateInPlace()
    {
        var targets = ActiveController.TargetEntries();
        if (targets.Count == 0) return;
        Queue.EnqueueCopy(targets.Select(e => e.Path).ToList(), ActiveController.State.CurrentPath);
        ActiveController.ClearSelection();
    }

    /// <summary>파일 관리자(탐색기 등)에서 항목을 보여 준다. 실패하면 해당 패널의 상태줄에 오류를 띄운다.</summary>
    public void RevealInFileManager(string path, PaneSide side)
    {
        if (Locations.IsRemote(path)) { Controller(side).ReportError(new FileError.RemoteUnsupported()); return; }
        try
        {
            _revealer.Reveal(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Controller(side).ReportError(FileErrors.From(e, path));
        }
    }

    /// <summary>속성 창을 열어 달라는 요청. 인자는 대상 경로들(선택한 항목, 없으면 커서 항목).</summary>
    public event Action<IReadOnlyList<string>>? PropertiesRequested;

    /// <summary>속성(F-바): 활성 패널의 대상 항목들의 속성 창을 열어 달라고 알린다. 대상이 없으면 아무 일도 없다.</summary>
    public void RequestProperties()
    {
        var targets = ActiveController.TargetEntries();
        if (targets.Count == 0) return;
        var paths = targets.Select(e => e.Path).ToList();
        if (RemoteOperations.Involves(paths)) { ActiveController.ReportError(new FileError.RemoteUnsupported()); return; }
        PropertiesRequested?.Invoke(paths);
    }

    /// <summary>내장 에디터로 열어 달라는 요청. 화면(창)이 이 이벤트를 받아 에디터 창을 연다. 인자는 파일 경로.</summary>
    public event Action<string>? EditRequested;

    /// <summary>
    /// 편집(F4): 커서가 파일 위일 때만 동작한다. 설정에서 외부 편집기를 골랐으면 그 프로그램으로 열고(실패하면 활성 패널의
    /// 상태줄에 오류), 아니면 내장 에디터를 열어 달라고 알린다(<see cref="EditRequested"/>). 5MB를 넘는 파일은
    /// 내장 에디터로 열지 않고 이유를 상태줄에 띄운다 — F3 보기로 열 수 있다.
    /// </summary>
    public void RequestEdit()
    {
        var controller = ActiveController;
        if (controller.State.CursorEntry is not { IsDirectory: false } entry) return;
        if (Locations.IsRemote(entry.Path))
        {
            // 원격 파일은 내려받은 임시 사본을 내장 에디터로 고치고, 저장할 때마다 서버에 올린다 (외부 편집기 설정과 상관없이).
            if (entry.SizeBytes > TextFiles.EditorMaxBytes) { controller.ReportError(new FileError.EditorTooLarge(entry.Name)); return; }
            _ = EditRemoteAsync(entry, Active);
            return;
        }

        if (_settings?.Value.ExternalEditor is { } executable)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    _editor.Open(executable, entry.Path);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    await _onUi(() =>
                    {
                        controller.ReportError(FileErrors.From(e));
                        return Task.CompletedTask;
                    });
                }
            });
            return;
        }

        if (entry.SizeBytes > TextFiles.EditorMaxBytes)
        {
            controller.ReportError(new FileError.EditorTooLarge(entry.Name));
            return;
        }
        EditRequested?.Invoke(entry.Path);
    }

    // --- 대화상자 확정 ---

    /// <summary>복사/이동을 큐에 넣는다. 대상이 폴더가 아니면 대화상자에 오류를 띄우고 남겨 둔다.</summary>
    public void ConfirmTransfer(string targetText)
    {
        if (_dialog is not HomeDialog.Transfer d) return;
        string target;
        try
        {
            target = PaneController.Normalize(targetText);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            SetDialog(d with { Target = targetText, Error = FileErrors.From(e, targetText) });
            return;
        }
        if (Locations.IsRemote(target))
        {
            // 원격 폴더가 있는지는 여기서 (동기로) 알 수 없다 — 연결만 확인하고, 없으면 작업이 실패로 알려 준다.
            if (!Remote.IsConnected(target))
            {
                SetDialog(d with { Target = targetText, Error = new FileError.RemoteNotConnected(Locations.TryParse(target)?.Authority ?? target) });
                return;
            }
        }
        else if (!Directory.Exists(target))
        {
            SetDialog(d with { Target = targetText, Error = new FileError.TargetFolderMissing() });
            return;
        }
        if (d.Kind == FileOperationKind.Copy) Queue.EnqueueCopy(d.Sources, target);
        else Queue.EnqueueMove(d.Sources, target);
        SetDialog(null);
        ActiveController.ClearSelection();
    }

    public void ConfirmDropMove()
    {
        if (_dialog is not HomeDialog.ConfirmDropMove d) return;
        Queue.EnqueueMove(d.Sources, d.Destination);
        SetDialog(null);
        foreach (var controller in new[] { Left, Right })
            if (controller.State.Selected.Overlaps(d.Sources)) controller.ClearSelection();
    }

    public void ConfirmDelete()
    {
        if (_dialog is not HomeDialog.Delete d) return;
        Queue.EnqueueDelete(d.Paths, d.ToTrash);
        SetDialog(null);
        ActiveController.ClearSelection();
    }

    /// <summary>이름변경/새 폴더/새 파일을 실행한다. 실패하면 대화상자에 오류를 띄우고 남겨 둔다.</summary>
    public async Task ConfirmNameAsync(string text)
    {
        if (_dialog is not HomeDialog.NameInput d) return;
        try
        {
            var created = d.Mode switch
            {
                NameMode.Compress => await CompressAsync(d.Parent, text),
                NameMode.Rename => await _ops.RenameAsync(d.OriginalPath!, text),
                NameMode.NewFolder => await _ops.CreateDirectoryAsync(d.Parent, text),
                _ => await _ops.CreateFileAsync(d.Parent, text),
            };
            SetDialog(null);
            await OtherController.RefreshAsync();
            await ActiveController.RefreshAsync(focus: created);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (_dialog is HomeDialog.NameInput current)
                SetDialog(current with { Error = FileErrors.From(e, d.Parent) });
        }
    }

    async Task<string> CompressAsync(string parent, string text)
    {
        var name = ArchiveService.IsZip(text) ? text : text + ".zip";
        var zipPath = Path.Combine(parent, name);
        var sources = ActiveController.TargetEntries().Select(e => e.Path).ToList();
        await _archive.CompressAsync(sources, zipPath);
        ActiveController.ClearSelection();
        return zipPath;
    }

    public void Dispose()
    {
        foreach (var poller in _pollers) poller.Dispose();
        Queue.Dispose();
    }
}
