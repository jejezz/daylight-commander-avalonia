using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using DaylightCommander.Domain;
using DaylightCommander.Services;

namespace DaylightCommander.App.Icons;

/// <summary>
/// Windows 탐색기와 같은 아이콘을 받는다: <c>SHGetFileInfo</c>로 시스템 이미지 목록의 번호를 얻고, 그 크기의 이미지 목록
/// (<c>SHGetImageList</c>: 16·32·48·256)에서 아이콘을 꺼내 BGRA 픽셀로 옮긴다.
/// <para>
/// 확장자로 정해지는 아이콘은 실제 파일을 열지 않고(<c>SHGFI_USEFILEATTRIBUTES</c>) 이름만으로 묻는다. 실제 경로로 묻는 항목
/// (<see cref="SystemIconPolicy.UsesOwnIcon"/>)은 바로 가기 화살표 같은 겹침 표시도 함께 그린다. 실제 경로로 못 받으면 확장자로 다시 묻는다.
/// COM 인터페이스(IImageList)는 필요한 메서드 하나(GetIcon)만 vtable로 직접 부른다 — NativeAOT에서 COM 상호 운용 생성 코드가 필요 없다.
/// 반드시 STA 스레드(<see cref="SystemIcons"/>의 전용 스레드)에서 부른다.
/// </para>
/// </summary>
[SupportedOSPlatform("windows")]
static unsafe partial class WindowsShellIcons
{
    const uint SHGFI_ICON = 0x100, SHGFI_SYSICONINDEX = 0x4000, SHGFI_USEFILEATTRIBUTES = 0x10, SHGFI_OVERLAYINDEX = 0x40;
    const uint FILE_ATTRIBUTE_DIRECTORY = 0x10, FILE_ATTRIBUTE_NORMAL = 0x80;
    const uint ILD_TRANSPARENT = 0x1;
    const int SHIL_LARGE = 0, SHIL_SMALL = 1, SHIL_EXTRALARGE = 2, SHIL_JUMBO = 4;

    static readonly Guid IID_IImageList = new("46EB5926-582E-4017-9FDF-E8998DAA0950");
    static readonly Dictionary<IconSizeClass, nint> ImageLists = [];

    public static Bitmap? Get(string path, bool isDirectory, IconSizeClass size, bool own)
    {
        var index = own ? IndexOf(path, isDirectory, real: true) : null;
        index ??= IndexOf(path, isDirectory, real: false);
        if (index is not { } found) return null;

        var pixels = Extract(found.Icon, found.Overlay, size);
        // 256 크기가 없는 아이콘은 작은 그림이 왼쪽 위에 붙어 온다: 48 크기로 받아 늘려 그린다.
        if (size == IconSizeClass.Jumbo && pixels is { } jumbo && SystemIconPolicy.IsSmallInLargeCanvas(jumbo.Bgra, jumbo.Width, jumbo.Height))
            pixels = Extract(found.Icon, found.Overlay, IconSizeClass.ExtraLarge);
        return pixels is { } p ? ToBitmap(p.Bgra, p.Width, p.Height) : null;
    }

    /// <summary>시스템 이미지 목록의 아이콘 번호와 겹침 표시 번호. <paramref name="real"/>이 아니면 이름(확장자)·속성만으로 묻는다.</summary>
    static (int Icon, int Overlay)? IndexOf(string path, bool isDirectory, bool real)
    {
        SHFILEINFOW info = default;
        nint result;
        if (real)
        {
            // SHGFI_OVERLAYINDEX는 SHGFI_ICON과 함께여야 겹침 번호를 준다 (그때 만든 아이콘은 쓰지 않으니 바로 지운다).
            result = SHGetFileInfoW(path, 0, &info, (uint)sizeof(SHFILEINFOW), SHGFI_SYSICONINDEX | SHGFI_ICON | SHGFI_OVERLAYINDEX);
            if (info.hIcon != 0) DestroyIcon(info.hIcon);
            if (result == 0) return null;
            // SHGFI_OVERLAYINDEX: 아래 24비트가 아이콘 번호, 위 8비트가 겹침 표시 번호(0이면 없음).
            return (info.iIcon & 0x00FFFFFF, (info.iIcon >> 24) & 0xFF);
        }
        var name = isDirectory ? "folder" : FileKinds.ExtensionOf(Path.GetFileName(path)) is { Length: > 0 } ext ? "file." + ext : "file";
        result = SHGetFileInfoW(name, isDirectory ? FILE_ATTRIBUTE_DIRECTORY : FILE_ATTRIBUTE_NORMAL, &info,
            (uint)sizeof(SHFILEINFOW), SHGFI_SYSICONINDEX | SHGFI_USEFILEATTRIBUTES);
        return result == 0 ? null : (info.iIcon, 0);
    }

    static nint ImageList(IconSizeClass size)
    {
        if (ImageLists.TryGetValue(size, out var list)) return list;
        var which = size switch
        {
            IconSizeClass.Small => SHIL_SMALL,
            IconSizeClass.Large => SHIL_LARGE,
            IconSizeClass.ExtraLarge => SHIL_EXTRALARGE,
            _ => SHIL_JUMBO,
        };
        var iid = IID_IImageList;
        if (SHGetImageList(which, &iid, out list) < 0) list = 0;
        ImageLists[size] = list; // 프로세스가 끝날 때까지 쓴다 (해제하지 않는다)
        return list;
    }

    static (byte[] Bgra, int Width, int Height)? Extract(int icon, int overlay, IconSizeClass size)
    {
        var list = ImageList(size);
        if (list == 0) return null;
        // IImageList vtable: IUnknown 3개, Add, ReplaceIcon, SetOverlayImage, Replace, AddMasked, Draw, Remove, GetIcon(10번째)
        var getIcon = (delegate* unmanaged[Stdcall]<nint, int, uint, nint*, int>)(*(nint**)list)[10];
        nint hicon = 0;
        var flags = ILD_TRANSPARENT | ((uint)overlay << 8); // INDEXTOOVERLAYMASK
        if (getIcon(list, icon, flags, &hicon) < 0 || hicon == 0) return null;
        try { return IconPixels(hicon); }
        finally { DestroyIcon(hicon); }
    }

    /// <summary>HICON의 픽셀(위에서 아래로 BGRA, 곱하지 않은 알파). 알파가 없는 옛 아이콘은 마스크로 투명한 곳을 정한다.</summary>
    static (byte[] Bgra, int Width, int Height)? IconPixels(nint hicon)
    {
        if (!GetIconInfo(hicon, out var info)) return null;
        try
        {
            if (info.hbmColor == 0) return null; // 흑백 아이콘: 지금은 다루지 않는다
            BITMAP bm;
            if (GetObjectW(info.hbmColor, sizeof(BITMAP), &bm) == 0 || bm.bmWidth <= 0 || bm.bmHeight <= 0) return null;
            int w = bm.bmWidth, h = bm.bmHeight;
            var color = Dib(info.hbmColor, w, h);
            if (color is null) return null;

            var hasAlpha = false;
            for (var i = 3; i < color.Length; i += 4) if (color[i] != 0) { hasAlpha = true; break; }
            if (!hasAlpha && info.hbmMask != 0 && Dib(info.hbmMask, w, h) is { } mask)
                for (var i = 0; i < color.Length; i += 4) color[i + 3] = mask[i] == 0 ? (byte)255 : (byte)0; // 마스크가 흰 곳이 투명
            return (color, w, h);
        }
        finally
        {
            if (info.hbmColor != 0) DeleteObject(info.hbmColor);
            if (info.hbmMask != 0) DeleteObject(info.hbmMask);
        }
    }

    static byte[]? Dib(nint bitmap, int w, int h)
    {
        var header = new BITMAPINFOHEADER
        {
            biSize = 40, // 머리말 크기만 (뒤의 색 표 자리는 빼고)
            biWidth = w, biHeight = -h, // 음수 높이 = 위에서 아래로
            biPlanes = 1, biBitCount = 32, biCompression = 0,
        };
        var pixels = new byte[w * h * 4];
        var dc = CreateCompatibleDC(0);
        try
        {
            fixed (byte* p = pixels)
                return GetDIBits(dc, bitmap, 0, (uint)h, p, &header, 0) == h ? pixels : null;
        }
        finally { DeleteDC(dc); }
    }

    static Bitmap ToBitmap(byte[] bgra, int w, int h)
    {
        fixed (byte* p = bgra)
            return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Unpremul, (nint)p, new PixelSize(w, h), new Vector(96, 96), w * 4);
    }

    // --- Win32 ---

    [StructLayout(LayoutKind.Sequential)]
    struct SHFILEINFOW
    {
        public nint hIcon;
        public int iIcon;
        public uint dwAttributes;
        public fixed char szDisplayName[260];
        public fixed char szTypeName[80];
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ICONINFO
    {
        public int fIcon;
        public uint xHotspot, yHotspot;
        public nint hbmMask, hbmColor;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAP
    {
        public int bmType, bmWidth, bmHeight, bmWidthBytes;
        public ushort bmPlanes, bmBitsPixel;
        public nint bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth, biHeight;
        public ushort biPlanes, biBitCount;
        public uint biCompression, biSizeImage;
        public int biXPelsPerMeter, biYPelsPerMeter;
        public uint biClrUsed, biClrImportant;
        // BITMAPINFO의 색 표 자리 (32비트 BI_RGB에서는 쓰지 않지만 GetDIBits가 쓸 수 있어 여유를 둔다)
        public fixed uint bmiColors[4];
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint SHGetFileInfoW(string pszPath, uint dwFileAttributes, SHFILEINFOW* psfi, uint cbFileInfo, uint uFlags);

    [LibraryImport("shell32.dll")]
    private static partial int SHGetImageList(int iImageList, Guid* riid, out nint ppv);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetIconInfo(nint hIcon, out ICONINFO piconinfo);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(nint hIcon);

    [LibraryImport("gdi32.dll")]
    private static partial int GetObjectW(nint h, int c, void* pv);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleDC(nint hdc);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteDC(nint hdc);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint ho);

    [LibraryImport("gdi32.dll")]
    private static partial int GetDIBits(nint hdc, nint hbm, uint start, uint cLines, void* lpvBits, BITMAPINFOHEADER* lpbmi, uint usage);
}
