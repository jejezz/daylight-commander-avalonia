using DaylightCommander.Services;
using DaylightCommander.Services.Interop;

namespace DaylightCommander.Services.Tests;

/// <summary>앱 간 연동: 공용 등록 파일(apps.json), Dove Zip 호출 명령줄, Daylight Terminal 우선 시도.</summary>
public sealed class InteropTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("interop_test").FullName;
    readonly string _exe;
    readonly AppRegistry _registry;

    public InteropTests()
    {
        _exe = Path.Combine(_dir, "app.exe");
        File.WriteAllText(_exe, "");
        _registry = new AppRegistry(Path.Combine(_dir, "Daylight", "apps.json"));
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    RegisteredApp App(string id = "dove-zip", params string[] capabilities) => new(id, "Dove Zip", _exe, capabilities.ToHashSet());

    [Fact]
    public void 등록한_앱을_찾는다()
    {
        _registry.Register(App(capabilities: ["compress", "extract"]));
        var found = _registry.Find("dove-zip", "compress");
        Assert.NotNull(found);
        Assert.Equal(_exe, found.Exe);
        Assert.True(found.Can("extract"));
    }

    [Fact]
    public void 등록_파일이_없으면_null()
    {
        Assert.Null(_registry.Find("dove-zip"));
    }

    [Fact]
    public void 할_수_없는_일을_물으면_null()
    {
        _registry.Register(App(capabilities: ["extract"]));
        Assert.Null(_registry.Find("dove-zip", "compress"));
    }

    [Fact]
    public void 실행_파일이_사라진_항목은_없는_것으로_본다()
    {
        _registry.Register(App(capabilities: ["compress"]));
        File.Delete(_exe);
        Assert.Null(_registry.Find("dove-zip"));
    }

    [Fact]
    public void 깨진_파일은_빈_등록부로_보고_다시_쓴다()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_registry.File)!);
        File.WriteAllText(_registry.File, "{ not json");
        Assert.Null(_registry.Find("dove-zip"));
        _registry.Register(App(capabilities: ["compress"]));
        Assert.NotNull(_registry.Find("dove-zip"));
    }

    [Fact]
    public void 다른_앱의_항목을_지우지_않는다()
    {
        _registry.Register(App("other", "x"));
        _registry.Register(App(capabilities: ["compress"]));
        var text = File.ReadAllText(_registry.File);
        Assert.Contains("\"other\"", text);
        Assert.Contains("\"dove-zip\"", text);
    }

    [Fact]
    public void Flutter_앱이_쓴_파일_모양도_읽는다()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_registry.File)!);
        var exeJson = _exe.Replace("\\", "\\\\");
        File.WriteAllText(_registry.File,
            "{\"version\":1,\"apps\":{\"dove-zip\":{\"name\":\"Dove Zip\",\"exe\":\"" + exeJson +
            "\",\"capabilities\":[\"compress\",\"extract\"],\"updatedAt\":\"2026-12-15T09:00:00.000\"}}}");
        Assert.NotNull(_registry.Find("dove-zip", "extract"));
    }

    [Fact]
    public async Task Dove_Zip을_탐색기_메뉴와_같은_명령줄로_부른다()
    {
        _registry.Register(App(capabilities: ["compress", "extract"]));
        var calls = new List<string[]>();
        var bridge = DoveZipBridge.Find(_registry, isWindows: true, run: (exe, args) => { calls.Add([exe, .. args]); return Task.FromResult(0); });
        Assert.NotNull(bridge);
        await bridge.CompressAsync([@"C:\a", @"C:\b.txt"]);
        await bridge.ExtractAsync([@"C:\c.7z"]);
        Assert.Equal([_exe, "--compress-here", @"C:\a", @"C:\b.txt"], calls[0]);
        Assert.Equal([_exe, "--extract-here", @"C:\c.7z"], calls[1]);
    }

    [Fact]
    public void Dove_Zip은_압축과_풀기를_모두_하고_Windows일_때만_쓴다()
    {
        _registry.Register(App(capabilities: ["compress"]));
        Assert.Null(DoveZipBridge.Find(_registry, isWindows: true));
        _registry.Register(App(capabilities: ["compress", "extract"]));
        Assert.NotNull(DoveZipBridge.Find(_registry, isWindows: true));
        Assert.Null(DoveZipBridge.Find(_registry, isWindows: false));
    }

    [Fact]
    public void 압축_파일_이름을_알아본다()
    {
        Assert.True(DoveZipBridge.IsArchiveName("A.ZIP"));
        Assert.True(DoveZipBridge.IsArchiveName("x.tar.gz"));
        Assert.False(DoveZipBridge.IsArchiveName("x.txt"));
    }

    [Fact]
    public void Daylight_Terminal이_등록돼_있으면_먼저_시도하고_OS_터미널로_물러난다()
    {
        _registry.Register(App("daylight-terminal", "terminal"));
        var c = new TerminalLauncher(isWindows: true, isMac: false, registry: _registry).CandidatesFor(@"C:\My Dir");
        Assert.Equal([_exe, "--cwd", @"C:\My Dir"], c[0]);
        Assert.Equal(["wt.exe", "-d", @"C:\My Dir"], c[1]);
    }

    [Fact]
    public void Daylight_Terminal이_없으면_OS_터미널만_시도한다()
    {
        var c = new TerminalLauncher(isWindows: true, isMac: false, registry: _registry).CandidatesFor(@"C:\x");
        Assert.Equal("wt.exe", c[0][0]);
    }
}
