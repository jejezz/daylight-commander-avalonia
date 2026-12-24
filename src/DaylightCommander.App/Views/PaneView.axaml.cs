using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Avalonia;
using Avalonia.Layout;
using Avalonia.Media;
using DaylightCommander.App.ViewModels;
using DaylightCommander.Domain;
using DaylightCommander.Domain.Settings;
using DaylightCommander.Services;
using DaylightCommander.Services.Interop;

namespace DaylightCommander.App.Views;

public partial class PaneView : UserControl
{
    PaneViewModel? Vm => DataContext as PaneViewModel;

    public PaneView()
    {
        InitializeComponent();

        // 패널 어디를 눌러도 이 패널이 활성 패널이 된다 (버튼이 이벤트를 먹어도 받도록 tunnel + handledEventsToo).
        // 글 입력 칸에 있던 초점도 이때 목록으로 옮긴다.
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            Vm?.RequestActivate();
            LeaveTextBox(e.Source as Avalonia.Visual);
        }, RoutingStrategies.Tunnel, handledEventsToo: true);

        // 행 클릭: 목록 컨트롤의 기본 선택 동작 대신 컨트롤러가 커서·선택을 정한다 (Ctrl 토글, Shift 범위).
        // 더블클릭은 Tapped 이벤트에 기대지 않고 ClickCount로 직접 판단한다.
        foreach (var list in new[] { Entries, Tiles })
        {
            list.AddHandler(PointerPressedEvent, OnEntryPressed, RoutingStrategies.Tunnel);
            list.AddHandler(PointerMovedEvent, OnEntryMoved, RoutingStrategies.Tunnel);
            list.AddHandler(PointerReleasedEvent, OnEntryReleased, RoutingStrategies.Tunnel);
        }

        // 격자 보기: 폭에 맞춰 열 수를 정하고, 화면에 나타난 타일만 썸네일을 만든다 (사라지면 대기 취소).
        Tiles.SizeChanged += (_, e) => Vm?.SetGridWidth(e.NewSize.Width - 20); // 세로 스크롤바 몫
        Tiles.ContainerPrepared += (_, e) =>
        {
            if (e.Container.DataContext is TileRow row)
                foreach (var item in row.Items) item.RequestThumbnail((int)item.IconSize);
        };
        Tiles.ContainerClearing += (_, e) =>
        {
            if (e.Container.DataContext is TileRow row)
                foreach (var item in row.Items) item.CancelThumbnail();
        };
        DataContextChanged += (_, _) => HookViewModel();

        // Ctrl+휠: 보기 방식을 한 단계씩 (위로 = 더 크게). 목록 위든 격자 위든 이 패널 어디서나.
        AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (!Mods.Primary(e.KeyModifiers) || Vm is not { } vm || e.Delta.Y == 0) return;
            vm.StepViewMode(e.Delta.Y > 0 ? 1 : -1);
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        // 툴바 폭이나 단추 크기(글자 크기 배율)가 바뀌면 한 줄에 들어가는지 다시 본다.
        ToolBar.SizeChanged += (_, _) => FitToolBar();
        ToolButtons.SizeChanged += (_, _) => FitToolBar();
        StatusBar.SizeChanged += (_, e) => DiskHost.IsVisible = e.NewSize.Width >= UiScale.Scaled(320);
        ViewButton.Click += (_, _) => { FillView(); ViewPopup.IsOpen = true; };

        // 끌어다 놓기: 이 패널 어디든 목적지가 된다.
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => ClearDropHighlight());
        AddHandler(DragDrop.DropEvent, OnDrop);

        BookmarkButton.Click += (_, _) => { FillBookmarks(); BookmarkPopup.IsOpen = true; };
        DriveButton.Click += (_, _) => { FillDrives(); DrivePopup.IsOpen = true; };
        RecentButton.Click += (_, _) => { FillRecent(); RecentPopup.IsOpen = true; };
        NetworkButton.Click += (_, _) => { FillNetwork(); NetworkPopup.IsOpen = true; };

        StatusBar.PointerPressed += (_, _) => Vm?.ClearErrorCommand.Execute(null);

        PathBox.KeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Enter:
                    Vm?.GoToPathCommand.Execute(null);
                    e.Handled = true;
                    break;
                case Key.Escape:
                    Vm?.ResetPathTextCommand.Execute(null);
                    ActiveList.Focus();
                    e.Handled = true;
                    break;
            }
        };
    }

    const double PathMinWidth = 100;

    /// <summary>경로 칸이 너무 좁아져 단추와 겹치기 전에, 경로와 그 뒤의 단추 두 개를 툴바 둘째 줄로 내린다.</summary>
    void FitToolBar()
    {
        var rest = PathMinWidth + PathBox.Margin.Left + PathBox.Margin.Right
            + 2 * (UiScale.Scaled(30) + ToolBarRest.ColumnSpacing);
        var wrap = ToolBar.Bounds.Width < ToolButtons.DesiredSize.Width + ToolBar.ColumnSpacing + rest;
        if (wrap == (Grid.GetRow(ToolBarRest) == 1)) return;
        Grid.SetRow(ToolBarRest, wrap ? 1 : 0);
        Grid.SetColumn(ToolBarRest, wrap ? 0 : 1);
        Grid.SetColumnSpan(ToolBarRest, wrap ? 2 : 1);
        ToolBarRest.Margin = new Thickness(0, wrap ? 4 : 0, 0, 0);
    }

    // --- 행 클릭·끌기·우클릭 ---

    /// <summary>지금 보이는 목록 컨트롤 (목록 보기는 <c>Entries</c>, 격자 보기는 <c>Tiles</c>).</summary>
    ListBox ActiveList => Vm?.IsGrid == true ? Tiles : Entries;

    /// <summary>
    /// 글 입력 칸(경로 표시줄 등)에 키보드 초점이 있는데 그 칸 밖을 눌렀으면 초점을 이 패널의 목록으로 옮긴다.
    /// 빈 곳·헤더·상태 표시줄처럼 스스로 초점을 받지 않는 곳을 눌러도 입력 칸에서 빠져나와 단축키가 듣게 한다.
    /// 경로 표시줄이었다면 확정하지 않은 글은 그 패널의 현재 경로로 되돌린다 (Esc와 같음).
    /// </summary>
    void LeaveTextBox(Avalonia.Visual? source)
    {
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not TextBox box) return;
        if (source is not null && (ReferenceEquals(source, box) || box.IsVisualAncestorOf(source))) return;
        if (box.Name == nameof(PathBox) && box.DataContext is PaneViewModel owner) owner.ResetPathTextCommand.Execute(null);
        ActiveList.Focus();
    }

    /// <summary>
    /// 눌린 곳의 항목 칸: 목록 보기는 <see cref="ListBoxItem"/>, 격자 보기는 타일(<c>Border.tile</c>).
    /// 둘 다 데이터는 <see cref="EntryItem"/>이다 (격자의 행 <see cref="ListBoxItem"/>은 <see cref="TileRow"/>라서 제외된다).
    /// </summary>
    static Control? EntryCell(Avalonia.Visual? from)
    {
        for (var v = from; v is not null; v = v.GetVisualParent())
            if (v is Control c && c.DataContext is EntryItem && (c is ListBoxItem || c.Classes.Contains("tile"))) return c;
        return null;
    }

    PaneViewModel? _hooked;

    void HookViewModel()
    {
        if (_hooked is not null) _hooked.PropertyChanged -= OnVmChanged;
        _hooked = Vm;
        if (_hooked is not null) _hooked.PropertyChanged += OnVmChanged;
    }

    /// <summary>커서가 옮겨 갔거나 보기 방식이 바뀌면 커서가 보이도록 스크롤한다.</summary>
    void OnVmChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(PaneViewModel.Cursor) or nameof(PaneViewModel.Rows) or nameof(PaneViewModel.ViewMode)) || Vm is not { } vm) return;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (!vm.IsGrid) { if (vm.Cursor is { } cursor) Entries.ScrollIntoView(cursor); }
            else if (vm.CursorRow is >= 0 and var row) Tiles.ScrollIntoView(row);
        }, Avalonia.Threading.DispatcherPriority.Background);
    }

    PointerPressedEventArgs? _pressArgs;
    Point _pressPoint;
    EntryItem? _pressItem;
    bool _clickDeferred; // 여러 개 선택한 행을 눌렀다: 끌기인지 클릭인지 알 때까지 선택을 건드리지 않는다
    bool _dragging;
    bool _menuPending;
    bool _menuOnBackground; // 항목이 아닌 빈 곳을 우클릭했다
    bool _menuNative;       // Shift+우클릭: 앱 메뉴 대신 OS 기본(탐색기) 메뉴

    void OnEntryPressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(ActiveList);
        var row = EntryCell(e.Source as Avalonia.Visual);
        if (row is null && point.Properties.IsRightButtonPressed && Vm is not null)
        {
            // 빈 곳 우클릭: 이 폴더에 하는 메뉴 (붙여넣기·새 폴더).
            _menuPending = true;
            _menuOnBackground = true;
            _menuNative = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            ActiveList.Focus();
            e.Handled = true;
            return;
        }
        if (row?.DataContext is not EntryItem item || Vm is not { } vm) return;

        if (point.Properties.IsRightButtonPressed)
        {
            // 여러 개를 고른 상태에서 그 안의 행을 우클릭하면 선택을 유지하고, 아니면 그 행만 고른다.
            if (!item.IsSelected) vm.Click(item, ctrl: false, shift: false);
            _menuNative = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            _menuPending = true; // 선택이 바뀌면 줄이 다시 그려지므로, 놓을 때의 이벤트 대상 대신 이 표시로 메뉴를 연다
            ActiveList.Focus();
            e.Handled = true;
            return;
        }
        if (!point.Properties.IsLeftButtonPressed) return;

        var ctrl = Mods.Primary(e.KeyModifiers);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        _pressArgs = e;
        _pressPoint = point.Position;
        _pressItem = item;
        _clickDeferred = !ctrl && !shift && item.IsSelected && e.ClickCount == 1 && vm.Items.Count(x => x.IsSelected) > 1;
        if (!_clickDeferred) vm.Click(item, ctrl, shift);
        ActiveList.Focus(); // 경로 표시줄에 있던 키보드 초점을 목록으로 돌려 단축키가 듣게 한다
        if (e.ClickCount == 2) vm.OpenCursorCommand.Execute(null);
        e.Handled = true;
    }

    async void OnEntryMoved(object? sender, PointerEventArgs e)
    {
        if (_pressArgs is not { } pressed || _pressItem is not { } item || _dragging || Vm is not { } vm) return;
        var point = e.GetCurrentPoint(ActiveList);
        if (!point.Properties.IsLeftButtonPressed) { _pressArgs = null; return; }
        var delta = point.Position - _pressPoint;
        if (Math.Abs(delta.X) < 6 && Math.Abs(delta.Y) < 6) return;

        _dragging = true;
        _pressArgs = null;
        _clickDeferred = false;
        DragGhost? ghost = null;
        try
        {
            var picked = vm.Items.Where(x => x.IsSelected).Select(x => x.Path).ToList();
            IReadOnlyList<string> paths = item.IsSelected && picked.Count > 0 ? picked : [item.Path];
            DragSession.Paths = paths;
            DragSession.Drives = new ListDrives().Invoke();

            var data = await DragSession.BuildDataAsync(this, paths);
            ghost = DragGhost.Show(paths);
            await DragDrop.DoDragDropAsync(pressed, data, DragDropEffects.Copy | DragDropEffects.Move);
        }
        finally
        {
            ghost?.Dispose();
            DragSession.Paths = null;
            DragSession.Drives = null;
            _dragging = false;
            ClearDropHighlight();
        }
    }

    void OnEntryReleased(object? sender, PointerReleasedEventArgs e)
    {
        var wasDeferred = _clickDeferred;
        var item = _pressItem;
        _pressArgs = null;
        _clickDeferred = false;
        if (e.InitialPressMouseButton == MouseButton.Left && wasDeferred && item is not null && Vm is { } vm)
            vm.Click(item, ctrl: false, shift: false); // 끌지 않고 뗐다 → 보통 클릭으로 처리

        if (e.InitialPressMouseButton == MouseButton.Right)
        {
            if (_menuPending) OpenContextMenu(_menuOnBackground, _menuNative);
            _menuNative = false;
            _menuPending = false;
            _menuOnBackground = false;
            e.Handled = true;
        }
    }

    // --- 우클릭 메뉴 ---

    void OpenContextMenu(bool background, bool native)
    {
        if (native && OperatingSystem.IsWindows() && Vm is { } vm)
        {
            var current = vm.CurrentPath;
            var picked = vm.Items.Where(x => x.IsSelected).Select(x => x.Path).ToList();
            if (picked.Count == 0 && vm.Cursor is { } cursor) picked = [cursor.Path];
            var local = !Locations.IsRemote(current) && !picked.Any(Locations.IsRemote);
            if (local && (background || picked.Count > 0))
            {
                // 누른 채 놓는 이벤트 안에서 메뉴의 반복 처리를 돌리지 않도록 한 박자 뒤에 연다.
                Avalonia.Threading.Dispatcher.UIThread.Post(() => ShowNativeMenu(background, current, picked));
                return;
            }
        }
        ShowContextMenu(background);
    }

    void ShowNativeMenu(bool background, string current, IReadOnlyList<string> picked)
    {
        var result = background ? WindowsShellMenu.ShowForBackground(current) : WindowsShellMenu.ShowForItems(picked);
        if (result == WindowsShellMenu.Result.NotShown) ShowContextMenu(background);
        else if (result == WindowsShellMenu.Result.Invoked) Vm?.Actions?.RefreshPanes();
    }

    async void ShowContextMenu(bool background)
    {
        if (Vm is not { Actions: { } act } vm) return;
        var s = Strings.Current;
        var canPaste = await act.CanPaste(this);
        var popup = ContextPopup;
        ContextItems.Children.Clear();
        void Add(string text, Action action, bool enabled = true) => ContextItems.Children.Add(MenuRow(text, action, popup, enabled));
        void AddPaste() => Add(s.ContextClipboardPaste, () => _ = act.ClipboardPaste(this), enabled: canPaste);

        if (background)
        {
            AddPaste();
            ContextItems.Children.Add(MenuSeparator());
            Add(s.CmdNewFolder + " (F7)", act.NewFolder);
            Add(s.CmdNewFile + " (Ctrl+N)", act.NewFile);
            popup.IsOpen = true;
            return;
        }

        var picked = vm.Items.Where(x => x.IsSelected).ToList();
        if (picked.Count == 0 && vm.Cursor is { } cursor) picked = [cursor];
        if (picked.Count == 0) return;

        var single = picked.Count == 1 ? picked[0] : null;
        var remote = picked.Any(x => Locations.IsRemote(x.Path)); // 네트워크 항목: 편집·압축·속성·파일 관리자는 아직 없다

        if (single is { IsDirectory: true }) Add(s.ContextOpen, () => vm.OpenCursorCommand.Execute(null));
        if (single is { IsFile: true })
        {
            Add(s.ContextOpenWithDefault, () => act.OpenWithDefaultApp(single.Path));
            Add(s.ContextView, act.View);
            Add(s.ContextEdit, act.Edit);
        }
        if (ContextItems.Children.Count > 0) ContextItems.Children.Add(MenuSeparator());

        if (single is not null) Add(s.ContextRename, act.Rename);
        Add(s.ContextClipboardCut, () => _ = act.ClipboardCopy(this, true));
        Add(s.ContextClipboardCopy, () => _ = act.ClipboardCopy(this, false));
        AddPaste();
        ContextItems.Children.Add(MenuSeparator());

        Add(s.ContextCopy, act.Copy);
        Add(s.ContextDuplicate, act.Duplicate);
        Add(s.ContextMove, act.Move);
        Add(s.ContextDelete, act.Delete);
        if (!remote)
        {
            Add(s.CmdCompress, act.Compress);
            if (single is { IsFile: true } zip && ArchiveService.IsZip(zip.Name)) Add(s.CmdExtract, act.Extract);
            // Dove Zip이 등록돼 있을 때만 (없으면 내장 zip 압축·풀기만 보인다).
            if (act.DoveZipAvailable())
            {
                Add(s.ContextCompressWithDoveZip, act.CompressWithDoveZip);
                if (single is { IsFile: true } archive && DoveZipBridge.IsArchiveName(archive.Name)) Add(s.ContextExtractWithDoveZip, act.ExtractWithDoveZip);
            }
        }
        ContextItems.Children.Add(MenuSeparator());

        if (!remote) Add(s.ContextProperties, act.Properties);
        if (single is { IsDirectory: true }) Add(s.ContextBookmark, () => act.ToggleBookmark(single.Path));
        if (!remote) Add(s.ContextReveal, () => act.Reveal(picked[0].Path));
        Add(s.ContextCopyPath, () => _ = FileClipboardBridge.CopyTextAsync(this, string.Join(Environment.NewLine, picked.Select(x => x.Path))));
        popup.IsOpen = true;
    }

    // --- 끌어다 놓기 (목적지) ---

    Control? _dropRow;

    static DropMode ModeOf(KeyModifiers keys) =>
        Mods.Copy(keys) ? DropMode.ForceCopy
        : keys.HasFlag(KeyModifiers.Shift) ? DropMode.ForceMove
        : DropMode.Auto;

    /// <summary>놓을 폴더: 포인터 아래가 (끌고 있지 않은) 폴더 행이면 그 폴더, 아니면 이 패널의 현재 폴더.</summary>
    (string Destination, Control? Row) TargetAt(DragEventArgs e, IReadOnlyList<string> sources)
    {
        var hit = ActiveList.InputHitTest(e.GetPosition(ActiveList)) as Avalonia.Visual;
        var row = EntryCell(hit);
        if (row?.DataContext is EntryItem { IsDirectory: true } dir && !sources.Contains(dir.Path))
            return (dir.Path, row);
        return (Vm?.CurrentPath ?? "", null);
    }

    IReadOnlyList<string> SourcesOf(DragEventArgs e)
    {
        if (DragSession.Paths is { } own) return own;
        var files = e.DataTransfer.TryGetFiles(); // 다른 프로그램(탐색기 등)에서 끌어온 파일
        return files?.Select(f => f.TryGetLocalPath()).OfType<string>().ToList() ?? [];
    }

    void OnDragOver(object? sender, DragEventArgs e)
    {
        var sources = SourcesOf(e);
        if (sources.Count == 0 || Vm is null) { e.DragEffects = DragDropEffects.None; ClearDropHighlight(); return; }

        var (destination, row) = TargetAt(e, sources);
        var drives = DragSession.Drives ??= new ListDrives().Invoke();
        // 앱 밖에서 온 파일은 기본으로 복사한다 (Shift로 요청하면 이동).
        var mode = ModeOf(e.KeyModifiers);
        if (DragSession.Paths is null && mode == DropMode.Auto) mode = DropMode.ForceCopy;
        var plan = DropPlanner.Plan(sources, destination, drives, mode);
        var accepted = plan.Action is DropAction.Copy or DropAction.Move;
        e.DragEffects = plan.Action switch
        {
            DropAction.Copy => DragDropEffects.Copy,
            DropAction.Move => DragDropEffects.Move,
            _ => DragDropEffects.None,
        };
        SetDropHighlight(accepted ? row : null, frame: accepted && row is null);
        e.Handled = true;
    }

    void OnDrop(object? sender, DragEventArgs e)
    {
        var sources = SourcesOf(e);
        ClearDropHighlight();
        if (sources.Count == 0 || Vm is not { Actions: { } act }) return;

        var (destination, _) = TargetAt(e, sources);
        var mode = ModeOf(e.KeyModifiers);
        if (DragSession.Paths is null && mode == DropMode.Auto) mode = DropMode.ForceCopy;
        act.Drop(sources, destination, mode);
        e.Handled = true;
    }

    void SetDropHighlight(Control? row, bool frame)
    {
        if (!ReferenceEquals(_dropRow, row))
        {
            _dropRow?.Classes.Set("drop", false);
            _dropRow = row;
            _dropRow?.Classes.Set("drop", true);
        }
        DropFrame.IsVisible = frame;
    }

    void ClearDropHighlight() => SetDropHighlight(null, frame: false);

    // --- 즐겨찾기·최근 방문 메뉴 ---
    // 메뉴는 Popup 안의 단순한 버튼 목록이다. 열 때마다 내용을 새로 채워서 설정의 최신 값을 읽는다.

    static TextBlock PathText(string path) => new()
    {
        Text = path,
        MaxWidth = 480,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
    };

    static Button MenuRow(object content, Action onClick, Popup popup, bool enabled = true) =>
        PopupMenus.Row(content, onClick, popup, enabled);

    static Border MenuSeparator() => PopupMenus.Separator();

    /// <summary>드라이브(볼륨) 목록. 지금 폴더가 있는 드라이브는 굵게 보인다. 눌러서 그 드라이브의 루트로 이동한다.</summary>
    void FillDrives()
    {
        DriveItems.Children.Clear();
        if (Vm is not { } vm) return;
        var drives = new ListDrives().Invoke();
        var current = ListDrives.DriveOf(vm.CurrentPath, drives);
        foreach (var drive in drives)
        {
            var label = drive.Name == drive.Path ? drive.Path : $"{drive.Name}   {drive.Path}";
            var text = new TextBlock { Text = label, MaxWidth = 420, TextTrimming = TextTrimming.CharacterEllipsis };
            if (drive == current) text.FontWeight = FontWeight.Bold;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(new Icons.DuoIcon { Icon = Icons.FileIcons.ForDrive(drive.Kind), Width = 18, Height = 18, ColorKey = "AppPrimary" });
            row.Children.Add(text);
            DriveItems.Children.Add(MenuRow(row, () => _ = vm.Controller.NavigateToAsync(drive.Path), DrivePopup));
        }
    }

    /// <summary>보기 방식 메뉴: 현재 방식은 굵게 보인다.</summary>
    void FillView()
    {
        ViewItems.Children.Clear();
        if (Vm is not { } vm) return;
        var s = Strings.Current;
        void Add(string text, PaneViewMode mode)
        {
            var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
            if (vm.ViewMode == mode) label.FontWeight = FontWeight.Bold;
            ViewItems.Children.Add(MenuRow(label, () => vm.SetViewMode(mode), ViewPopup));
        }
        Add(s.PaneViewList, PaneViewMode.List);
        Add(s.PaneViewSmallThumbs, PaneViewMode.SmallThumbs);
        Add(s.PaneViewLargeThumbs, PaneViewMode.LargeThumbs);
    }

    void FillBookmarks()
    {
        BookmarkItems.Children.Clear();
        if (Vm is not { Settings: { } settings } vm) return;
        var s = Strings.Current;
        var marks = settings.Value.Bookmarks;
        if (marks.Count == 0)
            BookmarkItems.Children.Add(MenuRow(s.BookmarkNone, () => { }, BookmarkPopup, enabled: false));
        foreach (var path in marks)
        {
            // 한 줄: [경로 ............ ✕]. 경로를 누르면 이동, ✕를 누르면 즐겨찾기에서 뺀다.
            var go = MenuRow(PathText(path), () => _ = vm.Controller.NavigateToAsync(path), BookmarkPopup);
            var remove = new Button { Classes = { "tool" }, Width = 28, Height = 28, VerticalAlignment = VerticalAlignment.Center };
            remove.Content = new Icons.DuoIcon { Icon = "close", Width = 14, Height = 14 };
            ToolTip.SetTip(remove, s.BookmarkRemoveTooltip);
            remove.Click += (_, _) =>
            {
                settings.ToggleBookmark(path);
                FillBookmarks(); // 열어 둔 채 목록만 새로 그린다
            };
            var line = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(remove, Dock.Right);
            line.Children.Add(remove);
            line.Children.Add(go);
            BookmarkItems.Children.Add(line);
        }
        BookmarkItems.Children.Add(MenuSeparator());
        var here = vm.CurrentPath;
        var marked = marks.Contains(here);
        BookmarkItems.Children.Add(MenuRow(
            marked ? s.BookmarkRemoveCurrent : s.BookmarkAddCurrent, () => settings.ToggleBookmark(here), BookmarkPopup));
    }

    /// <summary>네트워크 메뉴: 서버에 연결 · 저장한 서버 · 연결된 서버 해제.</summary>
    void FillNetwork()
    {
        NetworkItems.Children.Clear();
        if (Vm is not { Actions: { } act, Settings: { } settings }) return;
        var s = Strings.Current;
        NetworkItems.Children.Add(MenuRow(s.NetworkConnectSftp, () => act.Connect(null, "sftp"), NetworkPopup));
        NetworkItems.Children.Add(MenuRow(s.NetworkConnectFtp, () => act.Connect(null, "ftp"), NetworkPopup));
        NetworkItems.Children.Add(MenuRow(s.NetworkConnectWebDav, () => act.Connect(null, "webdav"), NetworkPopup));

        var profiles = settings.Value.NetworkProfiles;
        if (profiles.Count > 0) NetworkItems.Children.Add(MenuSeparator());
        foreach (var profile in profiles)
        {
            var label = Locations.FormatAuthority(profile.Scheme, profile.User, profile.Host, profile.Port);
            // 한 줄: [서버 ............ ✕]. 서버를 누르면 연결 대화상자(미리 채워짐), ✕를 누르면 저장 목록에서 뺀다.
            var go = MenuRow(PathText(label), () => act.Connect(profile, profile.Scheme), NetworkPopup);
            var remove = new Button { Classes = { "tool" }, Width = 28, Height = 28, VerticalAlignment = VerticalAlignment.Center };
            remove.Content = new Icons.DuoIcon { Icon = "close", Width = 14, Height = 14 };
            ToolTip.SetTip(remove, s.NetworkRemoveProfile);
            remove.Click += (_, _) =>
            {
                act.RemoveProfile(profile);
                FillNetwork(); // 열어 둔 채 목록만 새로 그린다
            };
            var line = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(remove, Dock.Right);
            line.Children.Add(remove);
            line.Children.Add(go);
            NetworkItems.Children.Add(line);
        }

        var connected = act.Connected();
        if (connected.Count > 0) NetworkItems.Children.Add(MenuSeparator());
        foreach (var server in connected)
            NetworkItems.Children.Add(MenuRow(s.NetworkDisconnect(server), () => act.Disconnect(server), NetworkPopup));
    }

    void FillRecent()
    {
        RecentItems.Children.Clear();
        if (Vm is not { Settings: { } settings } vm) return;
        var s = Strings.Current;
        var recent = settings.Value.RecentPaths;
        if (recent.Count == 0)
        {
            RecentItems.Children.Add(MenuRow(s.RecentNone, () => { }, RecentPopup, enabled: false));
            return;
        }
        foreach (var path in recent)
            RecentItems.Children.Add(MenuRow(PathText(path), () => _ = vm.Controller.NavigateToAsync(path), RecentPopup));
        RecentItems.Children.Add(MenuSeparator());
        RecentItems.Children.Add(MenuRow(s.RecentClear, () => settings.Update(x => x with { RecentPaths = [] }), RecentPopup));
    }
}
