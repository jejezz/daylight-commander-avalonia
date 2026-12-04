using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Media.Imaging;
using DaylightCommander.Domain;
using DaylightCommander.Services;

namespace DaylightCommander.App.Icons;

/// <summary>
/// macOS Finder와 같은 아이콘을 받는다: <c>NSWorkspace</c>의 <c>iconForFile:</c>(실제 경로 — 폴더·.app 번들·특수 폴더)와
/// <c>iconForFileType:</c>(확장자·UTI — 그 밖의 파일). 받은 <c>NSImage</c>를 요청 크기의 CGImage로 그려 PNG로 바꾼 뒤 Avalonia 비트맵으로 연다.
/// Avalonia에 해당 API가 없어 Objective-C 런타임을 직접 부른다 (<see cref="MacAppMenu"/>와 같은 방식). 백그라운드 스레드에서 부르므로
/// 호출마다 autorelease pool을 둔다.
/// </summary>
[SupportedOSPlatform("macos")]
static unsafe partial class MacWorkspaceIcons
{
    const ulong NSBitmapImageFileTypePNG = 4;

    public static Bitmap? Get(string path, bool isDirectory, IconSizeClass size, bool own)
    {
        var pool = objc_autoreleasePoolPush();
        try
        {
            var workspace = Send(Class("NSWorkspace"), Sel("sharedWorkspace"));
            if (workspace == 0) return null;
            nint image;
            if (own && (Directory.Exists(path) || File.Exists(path)))
                image = Send(workspace, Sel("iconForFile:"), NSString(path));
            else
            {
                // 확장자가 없는 파일은 일반 문서, 폴더는 일반 폴더 (실제 경로로 못 묻는 원격 항목).
                var ext = FileKinds.ExtensionOf(Path.GetFileName(path));
                var type = isDirectory ? "public.folder" : ext.Length > 0 ? ext : "public.data";
                image = Send(workspace, Sel("iconForFileType:"), NSString(type));
            }
            return image == 0 ? null : ToBitmap(image, (int)size);
        }
        finally { objc_autoreleasePoolPop(pool); }
    }

    static Bitmap? ToBitmap(nint image, int pixels)
    {
        var rect = new CGRect { Width = pixels, Height = pixels };
        var cgImage = SendRect(image, Sel("CGImageForProposedRect:context:hints:"), &rect, 0, 0);
        if (cgImage == 0) return null;
        var rep = Send(Send(Class("NSBitmapImageRep"), Sel("alloc")), Sel("initWithCGImage:"), cgImage);
        if (rep == 0) return null;
        try
        {
            var options = Send(Class("NSDictionary"), Sel("dictionary"));
            var data = SendULong(rep, Sel("representationUsingType:properties:"), NSBitmapImageFileTypePNG, options);
            if (data == 0) return null;
            var length = (int)Send(data, Sel("length"));
            var bytes = Send(data, Sel("bytes"));
            if (length <= 0 || bytes == 0) return null;
            using var stream = new UnmanagedMemoryStream((byte*)bytes, length);
            return new Bitmap(stream);
        }
        finally { Send(rep, Sel("release")); }
    }

    static nint NSString(string text) => SendUtf8(Class("NSString"), Sel("stringWithUTF8String:"), text);

    static nint Class(string name) => objc_getClass(name);
    static nint Sel(string name) => sel_registerName(name);

    [StructLayout(LayoutKind.Sequential)]
    struct CGRect { public double X, Y, Width, Height; }

    const string ObjC = "/usr/lib/libobjc.A.dylib";

    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint objc_getClass(string name);

    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint sel_registerName(string name);

    [LibraryImport(ObjC)]
    private static partial nint objc_autoreleasePoolPush();

    [LibraryImport(ObjC)]
    private static partial void objc_autoreleasePoolPop(nint pool);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial nint Send(nint receiver, nint selector);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial nint Send(nint receiver, nint selector, nint arg);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint SendUtf8(nint receiver, nint selector, string arg);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial nint SendRect(nint receiver, nint selector, CGRect* rect, nint context, nint hints);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial nint SendULong(nint receiver, nint selector, ulong value, nint arg);
}
