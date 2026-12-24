using DaylightCommander.Domain;
using DaylightCommander.Services;

namespace DaylightCommander.Services.Tests;

public sealed class FolderPollerTests : IDisposable
{
    readonly string _root = Directory.CreateTempSubdirectory("dc-poll-test").FullName;
    readonly string _dir;
    readonly ListLocalDirectory _lister = new();
    readonly PaneController _pane;
    readonly FolderPoller _poller;
    int _changes;

    public FolderPollerTests()
    {
        _dir = Directory.CreateDirectory(Path.Combine(_root, "up", "dir")).FullName;
        foreach (var name in new[] { "b", "d", "f" }) File.WriteAllText(P(name), name);
        _pane = new PaneController(_dir, (p, ct) => _lister.InvokeAsync(p, ct));
        _poller = new FolderPoller(_pane, (p, ct) => _lister.InvokeAsync(p, ct), work => work());
    }

    public void Dispose()
    {
        _poller.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    string P(string name) => Path.Combine(_dir, name);
    IEnumerable<string> Names => _pane.State.VisibleEntries.Select(e => e.Name);

    async Task StartAsync()
    {
        await _pane.StartAsync();
        _pane.StateChanged += _ => _changes++;
    }

    [Fact]
    public async Task 그대로면_상태를_바꾸지_않는다()
    {
        await StartAsync();
        await _poller.CheckAsync();
        Assert.Equal(0, _changes);
    }

    [Fact]
    public async Task 생기고_지워지고_커진_파일을_반영하고_커서와_선택과_오류를_지킨다()
    {
        await StartAsync();
        _pane.ClickEntry(P("b"), ctrl: true);
        _pane.ClickEntry(P("f"), ctrl: true);
        _pane.ReportError(new FileError.Other("보이던 오류"));
        File.WriteAllText(P("a"), "");
        File.Delete(P("b"));
        File.WriteAllText(P("d"), "더 긴 내용");
        await _poller.CheckAsync();

        Assert.Equal(["a", "d", "f"], Names);
        Assert.True(_pane.State.VisibleEntries[1].SizeBytes > 1);
        Assert.Equal([P("f")], _pane.State.Selected);
        Assert.Equal(P("f"), _pane.State.CursorEntry!.Path);
        Assert.NotNull(_pane.State.Error);
    }

    [Theory]
    [InlineData("d", "f")] // 그다음 항목
    [InlineData("f", "d")] // 마지막이면 그 앞 항목
    public async Task 커서_항목이_사라지면_이웃으로_간다(string gone, string next)
    {
        await StartAsync();
        _pane.ClickEntry(P(gone));
        File.Delete(P(gone));
        await _poller.CheckAsync();
        Assert.Equal(P(next), _pane.State.CursorEntry!.Path);
    }

    [Fact]
    public async Task 커서를_옮긴_적이_없어도_앞에_생긴_파일로_커서가_넘어가지_않는다()
    {
        await StartAsync();
        File.WriteAllText(P("a"), "");
        await _poller.CheckAsync();
        Assert.Equal(P("b"), _pane.State.CursorEntry!.Path);
    }

    [Fact]
    public async Task 읽는_사이에_이동했거나_다시_읽었으면_버린다()
    {
        await StartAsync();
        var seen = _pane.State;
        await _pane.RefreshAsync();
        _pane.ApplyExternalChange(seen, []);
        Assert.Equal(["b", "d", "f"], Names);
        seen = _pane.State;
        await _pane.NavigateToAsync(_root);
        _pane.ApplyExternalChange(seen, []);
        Assert.Equal(["up"], Names);
    }

    [Fact]
    public async Task 보던_폴더가_지워지면_가까운_상위_폴더로_간다()
    {
        await StartAsync();
        Directory.Delete(_dir, recursive: true);
        await _poller.CheckAsync();
        Assert.Equal(Path.GetDirectoryName(_dir), _pane.State.CurrentPath);
    }

    [Fact]
    public async Task 폴더를_잡아_두지_않아_상위_폴더의_이름을_바꿀_수_있다()
    {
        await StartAsync();
        _poller.Start(TimeSpan.FromMilliseconds(50));
        File.WriteAllText(P("new"), "");
        for (var i = 0; i < 100 && !Names.Contains("new"); i++) await Task.Delay(50);
        Assert.Contains("new", Names);
        _poller.Paused = true;
        await Task.Delay(100); // 읽는 순간과 겹치지 않게
        Directory.Move(Path.Combine(_root, "up"), Path.Combine(_root, "up2"));
        Assert.True(Directory.Exists(Path.Combine(_root, "up2", "dir")));
    }

    [Fact]
    public void 읽는_데_오래_걸리면_간격을_늘린다()
    {
        var second = TimeSpan.FromSeconds(1);
        Assert.Equal(second, FolderPoller.NextWait(second, TimeSpan.FromMilliseconds(5)));
        Assert.Equal(TimeSpan.FromSeconds(5), FolderPoller.NextWait(second, TimeSpan.FromMilliseconds(100)));
        Assert.Equal(TimeSpan.FromSeconds(30), FolderPoller.NextWait(second, TimeSpan.FromSeconds(10)));
    }
}
