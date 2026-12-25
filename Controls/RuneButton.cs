using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LolWpfApp;

/// <summary>Runa, ścieżka albo czar. Niewybrana w rozstrzygniętym rzędzie robi się szara, jak w kliencie gry.</summary>
public class RuneButton : ToggleButton
{
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(
        nameof(Icon), typeof(BitmapSource), typeof(RuneButton),
        new PropertyMetadata(null, (d, e) => ((RuneButton)d).GrayIcon = ToGray(e.NewValue as BitmapSource)));
    public static readonly DependencyProperty GrayIconProperty = DependencyProperty.Register(
        nameof(GrayIcon), typeof(BitmapSource), typeof(RuneButton));
    public static readonly DependencyProperty IsDimmedProperty = DependencyProperty.Register(
        nameof(IsDimmed), typeof(bool), typeof(RuneButton), new PropertyMetadata(false));

    public int Id { get; init; }
    public BitmapSource? Icon { get => (BitmapSource?)GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public BitmapSource? GrayIcon { get => (BitmapSource?)GetValue(GrayIconProperty); private set => SetValue(GrayIconProperty, value); }
    public bool IsDimmed { get => (bool)GetValue(IsDimmedProperty); set => SetValue(IsDimmedProperty, value); }

    /// <summary>Odcienie szarości z zachowaniem przezroczystości (format Gray8 by ją zgubił).</summary>
    private static BitmapSource? ToGray(BitmapSource? source)
    {
        if (source == null || source.PixelWidth < 2) return source; // np. obrazek jeszcze się pobiera
        var bgra = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int stride = bgra.PixelWidth * 4;
        var pixels = new byte[stride * bgra.PixelHeight];
        bgra.CopyPixels(pixels, stride, 0);
        for (int i = 0; i < pixels.Length; i += 4)
            pixels[i] = pixels[i + 1] = pixels[i + 2] =
                (byte)(pixels[i] * 0.11 + pixels[i + 1] * 0.59 + pixels[i + 2] * 0.30);
        var gray = BitmapSource.Create(bgra.PixelWidth, bgra.PixelHeight, bgra.DpiX, bgra.DpiY,
            PixelFormats.Bgra32, null, pixels, stride);
        gray.Freeze();
        return gray;
    }
}
