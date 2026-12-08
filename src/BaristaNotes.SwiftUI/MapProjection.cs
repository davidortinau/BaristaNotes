using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

// Projects a coordinate to map-view points for a MapKit camera (north up, no pitch), as Mapsui
// Viewport.WorldToScreen does for the released map. MapKit gives the eye distance, not the visible region.
internal static class MapProjection
{
    private const double EarthRadius = 6378137;

    // Visible ground height = distance * 2 * tan(15 deg). On 1B3CE771 the projected pins are within 3 pt of the drawn pins.
    internal const double VisibleHeightPerDistance = 0.5359;

    public static (double X, double Y) ToScreen(MapCameraUpdateContext context, double latitude, double longitude)
    {
        var camera = context.Camera;
        var center = camera.CenterCoordinate;
        var groundPerPoint = camera.Distance * VisibleHeightPerDistance / context.Height;
        var mercatorPerPoint = groundPerPoint / Math.Cos(center.Latitude * Math.PI / 180);
        var dx = Wrap(longitude - center.Longitude) * Math.PI / 180 * EarthRadius;
        var dy = MercatorY(latitude) - MercatorY(center.Latitude);
        return (context.Width / 2 + dx / mercatorPerPoint, context.Height / 2 - dy / mercatorPerPoint);
    }

    public static double MeanLongitude(IEnumerable<double> longitudes)
    {
        var values = longitudes.ToArray();
        return values.Length == 0 ? 0 : values.Average();
    }

    private static double MercatorY(double latitude)
    {
        var clamped = Math.Clamp(latitude, -85.05112878, 85.05112878) * Math.PI / 180;
        return EarthRadius * Math.Log(Math.Tan(Math.PI / 4 + clamped / 2));
    }

    private static double Wrap(double degrees) => ((degrees + 540) % 360) - 180;
}
