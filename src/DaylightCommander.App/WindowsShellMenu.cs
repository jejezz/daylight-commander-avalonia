using System.Runtime.InteropServices;

namespace DaylightCommander.App;

/// <summary>
/// Windows 탐색기의 기본 우클릭 메뉴 (Shift+우클릭). 셸의 <c>IContextMenu</c>를 직접 불러 항목·폴더 배경에 대한 메뉴를 그대로 띄운다.
/// NativeAOT에서도 되도록 COM은 가상 함수 표를 함수 포인터로 부른다 (리플렉션·마샬러 없음).
/// "보내기"·"연결 프로그램" 같은 그려서 보여 주는 하위 메뉴는 숨은 창이 메뉴 메시지를 <c>IContextMenu2/3</c>에 넘겨 준다.
/// </summary>
internal static unsafe partial class WindowsShellMenu
{
    public enum Result { NotShown, Closed, Invoked }

    /// <summary>항목들(모두 같은 폴더 안)의 메뉴를 마우스 위치에 띄운다. 고를 때까지 돌아오지 않는다.</summary>
    public static Result ShowForItems(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return Result.NotShown;
        var full = paths.Select(p => TrimRoot(Path.GetFullPath(p))).ToList();
        var parent = Path.GetDirectoryName(full[0]);
        if (parent is not null && full.Any(p => !string.Equals(Path.GetDirectoryName(p), parent, StringComparison.OrdinalIgnoreCase)))
            return Result.NotShown;

        var absolute = new List<nint>();
        nint folder = 0, menu = 0;
        try
        {
            var children = new nint[full.Count];
            for (var i = 0; i < full.Count; i++)
            {
                if (SHParseDisplayName(full[i], 0, out var pidl, 0, out _) < 0) return Result.NotShown;
                absolute.Add(pidl);
                var iid = IidShellFolder;
                nint f;
                nint child;
                if (SHBindToParent(pidl, &iid, &f, &child) < 0) return Result.NotShown;
                children[i] = child;
                if (i == 0) folder = f; else Release(f);
            }
            fixed (nint* pChildren = children)
            {
                var iidMenu = IidContextMenu;
                // IShellFolder::GetUIObjectOf(hwnd, cidl, apidl, riid, reserved, ppv)
                var hr = ((delegate* unmanaged[Stdcall]<nint, nint, uint, nint*, Guid*, nint, nint*, int>)Slot(folder, 10))
                    (folder, 0, (uint)children.Length, pChildren, &iidMenu, 0, &menu);
                if (hr < 0 || menu == 0) return Result.NotShown;
            }
            return Track(menu);
        }
        finally
        {
            if (menu != 0) Release(menu);
            if (folder != 0) Release(folder);
            foreach (var pidl in absolute) CoTaskMemFree(pidl);
        }
    }

    /// <summary>폴더 빈 곳의 메뉴 (새로 만들기·붙여넣기 등).</summary>
    public static Result ShowForBackground(string directory)
    {
        nint pidl = 0, folder = 0, menu = 0;
        try
        {
            if (SHParseDisplayName(TrimRoot(Path.GetFullPath(directory)), 0, out pidl, 0, out _) < 0) return Result.NotShown;
            var iidFolder = IidShellFolder;
            if (SHBindToObject(0, pidl, 0, &iidFolder, &folder) < 0 || folder == 0) return Result.NotShown;
            var iidMenu = IidContextMenu;
            // IShellFolder::CreateViewObject(hwnd, riid, ppv)
            var hr = ((delegate* unmanaged[Stdcall]<nint, nint, Guid*, nint*, int>)Slot(folder, 8))(folder, 0, &iidMenu, &menu);
            if (hr < 0 || menu == 0) return Result.NotShown;
            return Track(menu);
        }
        finally
        {
            if (menu != 0) Release(menu);
            if (folder != 0) Release(folder);
            if (pidl != 0) CoTaskMemFree(pidl);
        }
    }

    // --- 메뉴 띄우기 ---

    const uint CMF_EXTENDEDVERBS = 0x100; // Shift로 열었을 때 탐색기가 보태 주는 항목 (경로로 복사 등)
    const uint TPM_RIGHTBUTTON = 0x2, TPM_RETURNCMD = 0x100;
    const uint FirstId = 1, LastId = 0x7FFF;

    static nint s_menu2, s_menu3; // 메뉴가 떠 있는 동안 창 프로시저가 메시지를 넘길 대상

    static Result Track(nint contextMenu)
    {
        var hwnd = EnsureHost();
        if (hwnd == 0) return Result.NotShown;
        var hmenu = CreatePopupMenu();
        if (hmenu == 0) return Result.NotShown;
        try
        {
            // IContextMenu::QueryContextMenu(hmenu, indexMenu, idCmdFirst, idCmdLast, uFlags)
            var hr = ((delegate* unmanaged[Stdcall]<nint, nint, uint, uint, uint, uint, int>)Slot(contextMenu, 3))
                (contextMenu, hmenu, 0, FirstId, LastId, CMF_EXTENDEDVERBS);
            if (hr < 0) return Result.NotShown;

            var iid3 = IidContextMenu3;
            var iid2 = IidContextMenu2;
            nint cm3 = 0, cm2 = 0;
            var qi = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(contextMenu, 0);
            qi(contextMenu, &iid3, &cm3);
            if (cm3 == 0) qi(contextMenu, &iid2, &cm2);
            s_menu3 = cm3;
            s_menu2 = cm2;

            GetCursorPos(out var pt);
            SetForegroundWindow(hwnd);
            var cmd = TrackPopupMenuEx(hmenu, TPM_RETURNCMD | TPM_RIGHTBUTTON, pt.X, pt.Y, hwnd, 0);
            PostMessageW(hwnd, 0, 0, 0); // 메뉴가 닫힌 뒤 메뉴 창이 남지 않게 하는 관례

            s_menu3 = s_menu2 = 0;
            if (cm3 != 0) Release(cm3);
            if (cm2 != 0) Release(cm2);
            if (cmd <= 0) return Result.Closed;

            var info = new CMINVOKECOMMANDINFO
            {
                cbSize = (uint)sizeof(CMINVOKECOMMANDINFO),
                hwnd = hwnd,
                lpVerb = (nint)(cmd - FirstId), // MAKEINTRESOURCE(명령 번호)
                nShow = 1, // SW_SHOWNORMAL
            };
            // IContextMenu::InvokeCommand(pici)
            var invoked = ((delegate* unmanaged[Stdcall]<nint, CMINVOKECOMMANDINFO*, int>)Slot(contextMenu, 4))(contextMenu, &info);
            return invoked >= 0 ? Result.Invoked : Result.Closed;
        }
        finally
        {
            s_menu3 = s_menu2 = 0;
            DestroyMenu(hmenu);
        }
    }

    // --- 숨은 창 (메뉴 메시지를 받는다) ---

    static nint s_host;
    static bool s_classRegistered;

    static nint EnsureHost()
    {
        if (s_host != 0) return s_host;
        var instance = GetModuleHandleW(null);
        fixed (char* name = "DaylightShellMenuHost")
        {
            if (!s_classRegistered)
            {
                var wc = new WNDCLASSEXW
                {
                    cbSize = (uint)sizeof(WNDCLASSEXW),
                    lpfnWndProc = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint>)&HostProc,
                    hInstance = instance,
                    lpszClassName = name,
                };
                if (RegisterClassExW(&wc) == 0) return 0;
                s_classRegistered = true;
            }
            // 보이지 않는 팝업 창 (WS_POPUP)
            s_host = CreateWindowExW(0, name, name, 0x80000000, 0, 0, 0, 0, 0, 0, instance, 0);
        }
        return s_host;
    }

    const uint WM_DRAWITEM = 0x2B, WM_MEASUREITEM = 0x2C, WM_INITMENUPOPUP = 0x117, WM_MENUCHAR = 0x120;

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    static nint HostProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        if (msg is WM_DRAWITEM or WM_MEASUREITEM or WM_INITMENUPOPUP or WM_MENUCHAR)
        {
            if (s_menu3 != 0)
            {
                nint result = 0;
                // IContextMenu3::HandleMenuMsg2(uMsg, wParam, lParam, plResult)
                var hr = ((delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint*, int>)Slot(s_menu3, 7))(s_menu3, msg, wParam, lParam, &result);
                if (hr >= 0) return msg is WM_DRAWITEM or WM_MEASUREITEM ? 1 : result;
            }
            else if (s_menu2 != 0 && msg != WM_MENUCHAR)
            {
                // IContextMenu2::HandleMenuMsg(uMsg, wParam, lParam)
                var hr = ((delegate* unmanaged[Stdcall]<nint, uint, nint, nint, int>)Slot(s_menu2, 6))(s_menu2, msg, wParam, lParam);
                if (hr >= 0) return msg is WM_DRAWITEM or WM_MEASUREITEM ? 1 : 0;
            }
        }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    // --- COM 보조 ---

    static nint Slot(nint obj, int index) => (*(nint**)obj)[index];

    static void Release(nint obj) => ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(obj, 2))(obj);

    /// <summary>"C:\" 같은 뿌리 말고는 끝의 구분자를 뗀다.</summary>
    static string TrimRoot(string path) =>
        Path.GetPathRoot(path) == path ? path : Path.TrimEndingDirectorySeparator(path);

    static readonly Guid IidShellFolder = new("000214E6-0000-0000-C000-000000000046");
    static readonly Guid IidContextMenu = new("000214E4-0000-0000-C000-000000000046");
    static readonly Guid IidContextMenu2 = new("000214F4-0000-0000-C000-000000000046");
    static readonly Guid IidContextMenu3 = new("BCFCE0A0-EC17-11D0-8D10-00A0C90F2719");

    [StructLayout(LayoutKind.Sequential)]
    struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    struct CMINVOKECOMMANDINFO
    {
        public uint cbSize, fMask;
        public nint hwnd, lpVerb, lpParameters, lpDirectory;
        public int nShow;
        public uint dwHotKey;
        public nint hIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WNDCLASSEXW
    {
        public uint cbSize, style;
        public nint lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public nint hInstance, hIcon, hCursor, hbrBackground;
        public char* lpszMenuName;
        public char* lpszClassName;
        public nint hIconSm;
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHParseDisplayName(string name, nint bindCtx, out nint pidl, uint attrsIn, out uint attrsOut);

    [LibraryImport("shell32.dll")]
    private static partial int SHBindToParent(nint pidl, Guid* riid, nint* ppv, nint* ppidlLast);

    [LibraryImport("shell32.dll")]
    private static partial int SHBindToObject(nint psf, nint pidl, nint pbc, Guid* riid, nint* ppv);

    [LibraryImport("ole32.dll")]
    private static partial void CoTaskMemFree(nint pv);

    [LibraryImport("user32.dll")]
    private static partial nint CreatePopupMenu();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyMenu(nint hmenu);

    [LibraryImport("user32.dll")]
    private static partial int TrackPopupMenuEx(nint hmenu, uint flags, int x, int y, nint hwnd, nint tpm);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out POINT pt);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessageW(nint hwnd, uint msg, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial nint DefWindowProcW(nint hwnd, uint msg, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial ushort RegisterClassExW(WNDCLASSEXW* wc);

    [LibraryImport("user32.dll")]
    private static partial nint CreateWindowExW(uint exStyle, char* className, char* windowName, uint style, int x, int y, int w, int h,
        nint parent, nint menu, nint instance, nint param);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetModuleHandleW(char* name);
}
