using System.Diagnostics;

namespace DaylightCommander.Services.Interop;

/// <summary>
/// 등록 파일(<see cref="AppRegistry"/>)에서 Dove Zip을 찾아 명령줄로 부른다. Dove Zip이 없으면 <see cref="Find"/>가 null — 호출하는 쪽은
/// 메뉴를 숨기고 내장 zip 기능만 쓴다. 명령은 Dove Zip의 탐색기 우클릭 메뉴와 같은 <c>--compress-here</c>·<c>--extract-here</c>다
/// (압축 파일은 첫 항목이 있는 폴더에 만들어지고, 풀기는 압축 파일 이름의 새 폴더에 풀린다. 이름·형식·덮어쓰기는 Dove Zip이 묻는다).
/// Dove Zip의 명령줄 처리는 Windows 전용이라 Windows에서만 쓴다. 이 플래그를 바꾸면 Dove Zip의 <c>LaunchRequest</c>도 같이 고친다.
/// </summary>
public sealed class DoveZipBridge(RegisteredApp app, Func<string, IReadOnlyList<string>, Task<int>>? run = null)
{
    public const string Id = "dove-zip";

    /// <summary>자주 쓰는 압축 파일 확장자만 — 전체는 Dove Zip이 안다.</summary>
    static readonly string[] ArchiveExtensions = [".zip", ".7z", ".rar", ".tar", ".gz", ".tgz", ".bz2", ".tbz2", ".xz", ".txz", ".zst", ".iso", ".cab"];

    readonly Func<string, IReadOnlyList<string>, Task<int>> _run = run ?? RunProcessAsync;

    public static bool IsArchiveName(string name) => ArchiveExtensions.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    /// <summary>압축과 풀기를 모두 하는 Dove Zip이 등록돼 있으면 돌려준다 (Windows만).</summary>
    public static DoveZipBridge? Find(AppRegistry? registry = null, bool? isWindows = null, Func<string, IReadOnlyList<string>, Task<int>>? run = null)
    {
        if (!(isWindows ?? OperatingSystem.IsWindows())) return null;
        var found = (registry ?? new AppRegistry()).Find(Id, "compress");
        return found is { } app && app.Can("extract") ? new DoveZipBridge(app, run) : null;
    }

    /// <summary>끝날 때까지 기다린다 — 끝난 뒤 패널을 새로 읽기 위해서다. 종료 코드를 돌려준다.</summary>
    public Task<int> CompressAsync(IReadOnlyList<string> paths) => _run(app.Exe, ["--compress-here", .. paths]);

    public Task<int> ExtractAsync(IReadOnlyList<string> paths) => _run(app.Exe, ["--extract-here", .. paths]);

    static async Task<int> RunProcessAsync(string exe, IReadOnlyList<string> args)
    {
        var info = new ProcessStartInfo(exe) { UseShellExecute = false };
        foreach (var a in args) info.ArgumentList.Add(a);
        using var process = Process.Start(info) ?? throw new InvalidOperationException(exe);
        await process.WaitForExitAsync();
        return process.ExitCode;
    }
}
