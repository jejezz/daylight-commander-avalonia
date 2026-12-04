using DaylightCommander.Domain;

namespace DaylightCommander.Services;

/// <summary>OS 아이콘의 크기 단계. Windows 시스템 이미지 목록의 크기(16·32·48·256)와 같다.</summary>
public enum IconSizeClass { Small = 16, Large = 32, ExtraLarge = 48, Jumbo = 256 }

/// <summary>
/// 시스템 아이콘(탐색기·Finder 아이콘)을 어떻게 받고 캐시할지 정하는 규칙 — UI·OS 호출과 무관.
/// <para>
/// 대부분의 파일은 확장자만으로 아이콘이 정해져(.txt는 다 같다) 확장자 단위로 한 번만 받는다.
/// 파일마다 아이콘이 다른 것(실행 파일·바로 가기·아이콘 파일, 폴더 — 바탕 화면·다운로드 같은 특수 폴더와 사용자 지정 폴더 아이콘,
/// macOS의 .app 번들)은 실제 경로로 받는다. 원격·UNC 경로는 느려서 실제 경로로 묻지 않는다.
/// </para>
/// </summary>
public static class SystemIconPolicy
{
    /// <summary>Windows에서 파일마다 아이콘이 다를 수 있는 확장자 (탐색기도 파일을 열어 아이콘을 꺼낸다).</summary>
    static readonly HashSet<string> WindowsOwnIcon = new(StringComparer.Ordinal)
    {
        "exe", "lnk", "ico", "cur", "ani", "url", "scr", "cpl", "msc", "appref-ms", "website",
    };

    /// <summary>macOS에서 파일마다 아이콘이 다를 수 있는 확장자 (번들은 폴더라 따로 다룬다).</summary>
    static readonly HashSet<string> MacOwnIcon = new(StringComparer.Ordinal) { "icns", "webloc", "inetloc" };

    /// <summary>화면에 그릴 픽셀 크기에 맞는 크기 단계: 그보다 같거나 큰 것 중 가장 작은 것 (줄여 그리면 또렷하다).</summary>
    public static IconSizeClass ClassFor(int pixels) => pixels switch
    {
        <= 16 => IconSizeClass.Small,
        <= 32 => IconSizeClass.Large,
        <= 48 => IconSizeClass.ExtraLarge,
        _ => IconSizeClass.Jumbo,
    };

    /// <summary>OS에 실제 경로로 물을 수 있는 로컬 경로인가 (원격 스킴·UNC 공유가 아니고 절대 경로).</summary>
    public static bool IsLocal(string path) =>
        path.Length > 0 && !Locations.IsRemote(path) && !path.StartsWith(@"\\", StringComparison.Ordinal)
        && !path.StartsWith("//", StringComparison.Ordinal) && (Path.IsPathRooted(path) || IsDrivePath(path));

    /// <summary><c>C:\…</c> 모양 (Windows 경로를 다른 OS에서 테스트할 때도 같게 판단한다).</summary>
    static bool IsDrivePath(string path) =>
        path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/';

    /// <summary>이 항목의 아이콘을 실제 경로로 받아야 하는가 (확장자만으로는 정해지지 않는다).</summary>
    public static bool UsesOwnIcon(string path, bool isDirectory, bool mac)
    {
        if (!IsLocal(path)) return false;
        if (isDirectory) return true;
        var ext = FileKinds.ExtensionOf(Path.GetFileName(path));
        return mac ? MacOwnIcon.Contains(ext) : WindowsOwnIcon.Contains(ext);
    }

    /// <summary>
    /// 캐시 키. 실제 경로로 받는 항목은 경로마다, 나머지는 확장자마다(폴더는 하나) 같은 키다. 크기 단계가 다르면 다른 키.
    /// 경로는 대소문자를 구분하지 않는 Windows에 맞춰 소문자로 (macOS도 기본 파일 시스템은 구분하지 않는다).
    /// </summary>
    public static string CacheKey(string path, bool isDirectory, IconSizeClass size, bool mac)
    {
        var n = (int)size;
        if (UsesOwnIcon(path, isDirectory, mac)) return $"p|{n}|{path.ToLowerInvariant()}";
        if (isDirectory) return $"d|{n}";
        return $"e|{n}|{FileKinds.ExtensionOf(Path.GetFileName(path))}";
    }

    /// <summary>
    /// 256 크기로 받은 아이콘이 실은 작은 아이콘을 왼쪽 위에 놓은 것인가. 큰 그림이 없는 아이콘(옛 프로그램)은 Windows가 그렇게 준다.
    /// 그때는 48 크기로 받아 늘려 그리는 편이 낫다. <paramref name="bgra"/>는 위에서 아래로 놓인 BGRA 픽셀(한 줄 <paramref name="width"/>×4 바이트).
    /// </summary>
    public static bool IsSmallInLargeCanvas(ReadOnlySpan<byte> bgra, int width, int height, int limit = 48)
    {
        var any = false;
        for (var y = 0; y < height; y++)
        {
            var row = bgra.Slice(y * width * 4, width * 4);
            for (var x = 0; x < width; x++)
            {
                if (row[x * 4 + 3] == 0) continue;
                if (x >= limit || y >= limit) return false;
                any = true;
            }
        }
        return any;
    }
}
