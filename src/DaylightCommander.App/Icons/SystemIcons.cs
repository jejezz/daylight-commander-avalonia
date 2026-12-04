using System.Collections.Concurrent;
using Avalonia.Media.Imaging;
using DaylightCommander.Domain.Settings;
using DaylightCommander.Services;

namespace DaylightCommander.App.Icons;

/// <summary>
/// OS가 주는 파일 아이콘(Windows 탐색기·macOS Finder와 같은 것)을 받아 캐시한다. 설정의 <see cref="IconStyle.System"/>일 때만 쓴다.
/// <para>
/// OS 호출은 전용 스레드 하나에서 차례로 한다 (Windows 셸은 COM STA 스레드가 필요하고, UI 스레드를 막지 않는다).
/// 같은 확장자는 한 번만 받고(<see cref="SystemIconPolicy.CacheKey"/>), 못 받은 것도 기억해 다시 묻지 않는다(그때는 앱 아이콘).
/// </para>
/// </summary>
public static class SystemIcons
{
    /// <summary>이 OS에서 시스템 아이콘을 가져올 수 있는가. Linux는 앱 아이콘만 쓴다.</summary>
    public static bool IsSupported => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    /// <summary>지금 시스템 아이콘을 보여 줄 것인가.</summary>
    public static bool Enabled { get; private set; }

    /// <summary>아이콘 모양 설정이 바뀌었다 (UI 스레드에서 부른다). 화면의 아이콘들이 다시 그린다.</summary>
    public static event Action? Changed;

    internal static void Apply(IconStyle style)
    {
        var enabled = IsSupported && style == IconStyle.System;
        if (enabled == Enabled) return;
        Enabled = enabled;
        Changed?.Invoke();
    }

    /// <summary>받은 아이콘. 값이 null이면 받지 못한 것 (앱 아이콘을 쓴다).</summary>
    static readonly LruCache<string, Bitmap?> Cache = new(2000);

    static readonly BlockingCollection<Action> Queue = [];
    static Thread? _worker;
    static readonly object WorkerGate = new();

    static string Key(string path, bool isDirectory, IconSizeClass size) =>
        SystemIconPolicy.CacheKey(path, isDirectory, size, OperatingSystem.IsMacOS());

    /// <summary>이미 받아 둔 아이콘이 있는가. <paramref name="bitmap"/>이 null이면 받지 못한 항목이다.</summary>
    public static bool TryGetCached(string path, bool isDirectory, int pixels, out Bitmap? bitmap) =>
        Cache.TryGet(Key(path, isDirectory, SystemIconPolicy.ClassFor(pixels)), out bitmap);

    /// <summary>아이콘을 전용 스레드에서 받는다. 실패하면 null. 기다리는 동안 취소되면 OS에 묻지 않는다.</summary>
    public static Task<Bitmap?> LoadAsync(string path, bool isDirectory, int pixels, CancellationToken ct)
    {
        var size = SystemIconPolicy.ClassFor(pixels);
        var key = Key(path, isDirectory, size);
        if (Cache.TryGet(key, out var hit)) return Task.FromResult(hit);

        var done = new TaskCompletionSource<Bitmap?>(TaskCreationOptions.RunContinuationsAsynchronously);
        EnsureWorker();
        Queue.Add(() =>
        {
            if (ct.IsCancellationRequested) { done.TrySetCanceled(ct); return; }
            // 같은 확장자가 대기열에 여러 번 들어오므로 앞의 작업이 이미 받았으면 그것을 쓴다.
            if (Cache.TryGet(key, out var cached)) { done.TrySetResult(cached); return; }
            Bitmap? bitmap = null;
            try { bitmap = Fetch(path, isDirectory, size); }
            catch (Exception) { /* OS 호출 실패: 앱 아이콘으로 둔다 */ }
            Cache.Set(key, bitmap);
            done.TrySetResult(bitmap);
        });
        return done.Task;
    }

    static Bitmap? Fetch(string path, bool isDirectory, IconSizeClass size)
    {
        var own = SystemIconPolicy.UsesOwnIcon(path, isDirectory, OperatingSystem.IsMacOS());
        if (OperatingSystem.IsWindows())
        {
            // 연결된 네트워크 드라이브는 실제 경로로 물으면 느리거나(끊긴 서버) 대기열 전체가 멈출 수 있다: 확장자로만 묻는다.
            if (own && IsNetworkDrive(path)) own = false;
            return WindowsShellIcons.Get(path, isDirectory, size, own);
        }
        if (OperatingSystem.IsMacOS()) return MacWorkspaceIcons.Get(path, isDirectory, size, own);
        return null;
    }

    /// <summary>드라이브 문자별 네트워크 드라이브 여부 (GetDriveType은 서버에 묻지 않아 빠르다). 전용 스레드에서만 쓴다.</summary>
    static readonly Dictionary<string, bool> NetworkRoots = new(StringComparer.OrdinalIgnoreCase);

    static bool IsNetworkDrive(string path)
    {
        var root = Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(root)) return false;
        if (!NetworkRoots.TryGetValue(root, out var network))
        {
            try { network = new DriveInfo(root).DriveType == DriveType.Network; }
            catch (ArgumentException) { network = false; }
            NetworkRoots[root] = network;
        }
        return network;
    }

    static void EnsureWorker()
    {
        if (_worker is not null) return;
        lock (WorkerGate)
        {
            if (_worker is not null) return;
            var thread = new Thread(() =>
            {
                foreach (var work in Queue.GetConsumingEnumerable()) work();
            })
            {
                IsBackground = true,
                Name = "SystemIcons",
            };
            // 셸의 이미지 목록(COM)은 STA 스레드에서 쓴다.
            if (OperatingSystem.IsWindows()) thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            _worker = thread;
        }
    }
}
