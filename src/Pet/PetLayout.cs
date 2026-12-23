using System.Windows;

namespace BBPet;

// Positions around the pet that stay within the screen.
internal static class PetLayout
{
    public const double Padding = 4;
    public const double ContentGap = 8;
    public const int DevicesPerRow = 6;
    public const int VisibleDeviceLimit = 2 * DevicesPerRow;
    private const double DragHandle = 28;
    private const double ArcRise = 9;
    private const double ColumnPitch = BatteryOrb.Diameter + ContentGap;
    private const double RowPitch = ColumnPitch + ArcRise;
    private const double Radius = BatteryOrb.Diameter / 2;

    public static Point ClampPet(Point origin, Rect pet, double scale, Rect desktop)
    {
        double handleX = Math.Min(DragHandle, pet.Width * scale);
        double handleY = Math.Min(DragHandle, pet.Height * scale);
        return new(
            Math.Clamp(origin.X, desktop.Left + handleX - pet.Right * scale, desktop.Right - handleX - pet.Left * scale),
            Math.Clamp(origin.Y, desktop.Top + handleY - pet.Bottom * scale, desktop.Bottom - handleY - pet.Top * scale));
    }

    public static Point[] DevicePositions(Rect pet, Rect screen, int count)
    {
        var positions = new Point[count];
        int firstRow = Math.Min(count, DevicesPerRow);
        int secondRow = count - firstRow;
        double height = ContentGap + BatteryOrb.Diameter + ArcRise + (secondRow > 0 ? RowPitch : 0);
        bool below = pet.Top - screen.Top < height && screen.Bottom - pet.Bottom > pet.Top - screen.Top;
        PlaceRow(positions.AsSpan(0, firstRow), pet, screen, 0, below);
        PlaceRow(positions.AsSpan(firstRow), pet, screen, RowPitch, below);
        return positions;
    }

    private static void PlaceRow(Span<Point> row, Rect pet, Rect screen, double offset, bool below)
    {
        if (row.IsEmpty)
            return;
        double width = (row.Length - 1) * ColumnPitch + BatteryOrb.Diameter;
        double x = FitX(pet.Left + pet.Width / 2, width, screen) + Radius;
        for (int i = 0; i < row.Length; i++)
        {
            double middle = (row.Length - 1) / 2d;
            double curve = middle == 0 ? 0 : ArcRise * (1 - Math.Abs(i - middle) / middle);
            double distance = ContentGap + Radius + offset + curve;
            row[i] = new(x + i * ColumnPitch, below ? pet.Bottom + distance : pet.Top - distance);
        }
    }

    public static Rect OrbBounds(Point center) =>
        new(center.X - Radius, center.Y - Radius, BatteryOrb.Diameter, BatteryOrb.Diameter);

    public static double FitX(double center, double width, Rect screen) =>
        Math.Clamp(center - width / 2, screen.Left, Math.Max(screen.Left, screen.Right - width));
}
