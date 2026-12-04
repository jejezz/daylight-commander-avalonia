using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace DaylightCommander.App.Icons;

/// <summary>
/// 파일·폴더 아이콘 자리. 안에 앱 아이콘(<see cref="DuoIcon"/>·<see cref="TileIcon"/>)을 담아 두고, 설정이 시스템 아이콘이면
/// <see cref="SystemIcons"/>가 받아 온 OS 아이콘을 그 자리에 대신 그린다. 받기 전·받지 못했을 때·시스템 아이콘을 끈 때는 안의 앱 아이콘이 보인다.
/// 크기는 안의 아이콘이 정한다 (OS 아이콘으로 바뀌어도 행 배치가 흔들리지 않게 안의 아이콘은 투명하게만 숨긴다).
/// </summary>
public sealed class SystemFileIcon : Decorator
{
    public static readonly StyledProperty<string?> PathProperty = AvaloniaProperty.Register<SystemFileIcon, string?>(nameof(Path));
    public static readonly StyledProperty<bool> IsDirectoryProperty = AvaloniaProperty.Register<SystemFileIcon, bool>(nameof(IsDirectory));

    public string? Path { get => GetValue(PathProperty); set => SetValue(PathProperty, value); }
    public bool IsDirectory { get => GetValue(IsDirectoryProperty); set => SetValue(IsDirectoryProperty, value); }

    Bitmap? _bitmap;
    CancellationTokenSource? _loading;
    int _requestedPixels;

    public SystemFileIcon() => RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        SystemIcons.Changed += Reload;
        Reload();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        SystemIcons.Changed -= Reload;
        CancelLoading();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PathProperty || change.Property == IsDirectoryProperty) Reload();
        else if (change.Property == ChildProperty) ShowChild(_bitmap is null);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (PixelSize() != _requestedPixels) Reload();
    }

    int PixelSize()
    {
        var side = Math.Max(Bounds.Width, Bounds.Height);
        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        return side <= 0 ? 0 : (int)Math.Ceiling(side * scaling);
    }

    void Reload()
    {
        CancelLoading();
        var pixels = _requestedPixels = PixelSize();
        var path = Path;
        if (!SystemIcons.Enabled || string.IsNullOrEmpty(path) || pixels == 0 || !this.IsAttachedToVisualTree())
        {
            Show(null);
            return;
        }
        // 이미 받아 둔 아이콘은 바로 (목록을 스크롤해 행이 재활용될 때 깜박이지 않게).
        if (SystemIcons.TryGetCached(path, IsDirectory, pixels, out var cached))
        {
            Show(cached);
            return;
        }
        Show(null); // 받는 동안은 앱 아이콘
        var cts = _loading = new CancellationTokenSource();
        _ = LoadAsync(path, IsDirectory, pixels, cts);
    }

    async Task LoadAsync(string path, bool isDirectory, int pixels, CancellationTokenSource cts)
    {
        try
        {
            var bitmap = await SystemIcons.LoadAsync(path, isDirectory, pixels, cts.Token); // 이어지는 코드는 UI 스레드
            if (!cts.IsCancellationRequested && SystemIcons.Enabled) Show(bitmap);
        }
        catch (OperationCanceledException) { }
        finally { if (ReferenceEquals(_loading, cts)) _loading = null; }
    }

    void CancelLoading()
    {
        _loading?.Cancel();
        _loading = null;
    }

    void Show(Bitmap? bitmap)
    {
        if (ReferenceEquals(_bitmap, bitmap)) return;
        _bitmap = bitmap;
        ShowChild(bitmap is null);
        InvalidateVisual();
    }

    void ShowChild(bool visible)
    {
        if (Child is { } child) child.Opacity = visible ? 1 : 0;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (_bitmap is not { } bitmap) return;
        var source = new Rect(0, 0, bitmap.PixelSize.Width, bitmap.PixelSize.Height);
        if (source.Width <= 0 || source.Height <= 0) return;
        // 큰 그림이 없는 아이콘(옛 프로그램의 48 크기)은 늘리면 흐려진다: 탐색기처럼 제 크기로 가운데에 둔다.
        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var side = Math.Min(Math.Min(Bounds.Width, Bounds.Height), Math.Max(source.Width, source.Height) / scaling);
        if (side <= 0) return;
        var scale = side / Math.Max(source.Width, source.Height);
        var w = source.Width * scale;
        var h = source.Height * scale;
        using var enabled = context.PushOpacity(IsEffectivelyEnabled ? 1 : 0.4);
        context.DrawImage(bitmap, source, new Rect((Bounds.Width - w) / 2, (Bounds.Height - h) / 2, w, h));
    }
}
