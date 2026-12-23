using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Icon = System.Drawing.Icon;

namespace BBPet;

// Draws the portrait of a pet as a tray icon.
internal static class PetTrayIcon
{
    private const byte IconSize = 32;
    private const int EntryOffset = 22;
    private const ushort BitsPerPixel = 32;
    private const double Dpi = 96;
    private const double MarkRadius = 5;
    private const double MarkBorder = 2;
    // The tray follows the Windows theme instead of the BBPet theme, so the mark has a fixed color.
    private static readonly Color MarkColor = Color.FromRgb(0xE8, 0x11, 0x23);

    public static Icon Create(BitmapSource image, bool lowBattery)
    {
        double scale = (double)IconSize / Math.Max(image.PixelWidth, image.PixelHeight);
        double width = image.PixelWidth * scale;
        double height = image.PixelHeight * scale;
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var drawing = visual.RenderOpen())
        {
            drawing.DrawImage(image, new Rect((IconSize - width) / 2, (IconSize - height) / 2, width, height));
            if (lowBattery)
            {
                const double Center = IconSize - MarkRadius - MarkBorder;
                drawing.DrawEllipse(Brushes.White, null, new Point(Center, Center), MarkRadius + MarkBorder, MarkRadius + MarkBorder);
                drawing.DrawEllipse(new SolidColorBrush(MarkColor), null, new Point(Center, Center), MarkRadius, MarkRadius);
            }
        }
        var iconBitmap = new RenderTargetBitmap(IconSize, IconSize, Dpi, Dpi, PixelFormats.Pbgra32);
        iconBitmap.Render(visual);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(iconBitmap));
        using var png = new MemoryStream();
        encoder.Save(png);

        // A single-image ICO can contain a PNG, preserving the portrait's alpha channel.
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)0); // Reserved
        writer.Write((ushort)1); // ICO
        writer.Write((ushort)1); // Image count
        writer.Write(IconSize);
        writer.Write(IconSize);
        writer.Write((byte)0);   // No palette
        writer.Write((byte)0);   // Reserved
        writer.Write((ushort)1); // Color planes
        writer.Write(BitsPerPixel);
        writer.Write((uint)png.Length);
        writer.Write((uint)EntryOffset);
        png.Position = 0;
        png.CopyTo(stream);
        stream.Position = 0;
        return new Icon(stream, IconSize, IconSize);
    }
}
