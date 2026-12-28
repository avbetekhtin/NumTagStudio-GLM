using System.Windows;
using SkiaSharp;
using SkiaSharp.Views.Desktop;
using SkiaSharp.Views.WPF;

namespace NumTag.App.Controls;

/// <summary>
/// Векторный предпросмотр листа. Сцена записывается один раз в миллиметрах,
/// а Skia воспроизводит её заново в физическом разрешении элемента при каждом
/// изменении масштаба, панорамы или размера окна. Поэтому текст и контуры
/// остаются чёткими при любом масштабе и любом DPI экрана.
/// </summary>
public sealed class SheetPreviewControl : SKElement
{
    private const double PreviewMarginDip = 8;
    private SKPicture? _picture;
    private double _sheetWidthMm;
    private double _sheetHeightMm;

    public static readonly DependencyProperty ZoomProperty = DependencyProperty.Register(
        nameof(Zoom), typeof(double), typeof(SheetPreviewControl),
        new FrameworkPropertyMetadata(1.0, OnViewportChanged));

    public static readonly DependencyProperty PanXProperty = DependencyProperty.Register(
        nameof(PanX), typeof(double), typeof(SheetPreviewControl),
        new FrameworkPropertyMetadata(0.0, OnViewportChanged));

    public static readonly DependencyProperty PanYProperty = DependencyProperty.Register(
        nameof(PanY), typeof(double), typeof(SheetPreviewControl),
        new FrameworkPropertyMetadata(0.0, OnViewportChanged));

    public double Zoom
    {
        get => (double)GetValue(ZoomProperty);
        set => SetValue(ZoomProperty, value);
    }

    public double PanX
    {
        get => (double)GetValue(PanXProperty);
        set => SetValue(PanXProperty, value);
    }

    public double PanY
    {
        get => (double)GetValue(PanYProperty);
        set => SetValue(PanYProperty, value);
    }

    public bool HasScene => _picture is not null && _sheetWidthMm > 0 && _sheetHeightMm > 0;

    /// <summary>Передаёт контролу новую сцену; владение picture переходит контролу.</summary>
    public void SetScene(SKPicture picture, double sheetWidthMm, double sheetHeightMm)
    {
        ArgumentNullException.ThrowIfNull(picture);
        if (sheetWidthMm <= 0 || sheetHeightMm <= 0)
        {
            picture.Dispose();
            ClearScene();
            return;
        }

        _picture?.Dispose();
        _picture = picture;
        _sheetWidthMm = sheetWidthMm;
        _sheetHeightMm = sheetHeightMm;
        InvalidateVisual();
    }

    public void ClearScene()
    {
        _picture?.Dispose();
        _picture = null;
        _sheetWidthMm = 0;
        _sheetHeightMm = 0;
        InvalidateVisual();
    }

    private static void OnViewportChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((SheetPreviewControl)d).InvalidateVisual();

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        base.OnPaintSurface(e);

        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        if (!HasScene || ActualWidth <= 0 || ActualHeight <= 0 ||
            e.Info.Width <= 0 || e.Info.Height <= 0)
            return;

        var widthDip = ActualWidth;
        var heightDip = ActualHeight;
        var availableWidth = Math.Max(1.0, widthDip - PreviewMarginDip * 2);
        var availableHeight = Math.Max(1.0, heightDip - PreviewMarginDip * 2);
        var fitScale = Math.Min(availableWidth / _sheetWidthMm, availableHeight / _sheetHeightMm);
        var zoom = Zoom is > 0 and < double.PositiveInfinity && !double.IsNaN(Zoom) ? Zoom : 1.0;
        var displayScale = Math.Max(0.0001, fitScale * zoom);

        var pageLeft = (widthDip - _sheetWidthMm * displayScale) / 2 + SafePan(PanX);
        var pageTop = (heightDip - _sheetHeightMm * displayScale) / 2 + SafePan(PanY);

        // SKElement создаёт поверхность в физических пикселях. Переводим DIP в
        // пиксели и только после этого рисуем сцену — она растеризуется сразу
        // в конечном разрешении, без промежуточного bitmap и Transform.
        var pixelScaleX = e.Info.Width / widthDip;
        var pixelScaleY = e.Info.Height / heightDip;

        canvas.Save();
        canvas.Scale((float)pixelScaleX, (float)pixelScaleY);
        canvas.Translate((float)pageLeft, (float)pageTop);
        canvas.Scale((float)displayScale);
        canvas.DrawPicture(_picture!);
        canvas.Restore();
    }

    private static double SafePan(double value)
        => double.IsFinite(value) ? value : 0.0;
}
