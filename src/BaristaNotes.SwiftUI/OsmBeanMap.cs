using BaristaNotes.Core.Services.Origins;
using CoreFoundation;
using CoreGraphics;
using CoreLocation;
using Foundation;
using MapKit;
using Microsoft.Extensions.Logging;
using UIKit;
using OriginLocation = BaristaNotes.Core.Services.Origins.OriginLocation;

namespace BaristaNotes.SwiftUI;

// App-owned UIKit map shown through the G8a NativeView element. Port of the released Mapsui map
// (Components/BeanMapView.cs): OpenStreetMap raster tiles, drawn dot pins with a label, screen-point
// grouping (OriginClusterer), the initial fit (OriginCameraFit), a pin tap selects the group, and a
// double tap zooms in. SwiftUI Map has no raster tile overlay and no drawn pin content, so this is UIKit.
internal sealed class OsmBeanMap : MKMapView
{
    // Spherical Mercator half extent (EPSG:3857), the unit of OriginCameraFit and Mapsui.
    private const double MercatorExtent = 20037508.342789244;
    private const string TileUserAgent = "BaristaNotes-Next-Maps/1.0 (bean map comparison)";

    private readonly ILogger _logger;
    private IReadOnlyList<OriginLocation> _locations = [];
    private bool _fitApplied;
    private bool _userExplored;
    private bool _tileErrorSent;

    public OsmBeanMap(ILogger logger)
    {
        _logger = logger;
        AccessibilityIdentifier = "BeanMap";
        ShowsCompass = false;
        Delegate = new MapDelegate(this);
        AddOverlay(new OsmTileOverlay(this)
        {
            CanReplaceMapContent = true,
            MaximumZ = 19,
            // Mapsui draws one tile pixel per point (BruTile picks the level nearest to the map resolution in
            // device-independent units). MapKit maps one tile pixel to one screen pixel, so on a 3x screen it
            // loads deeper tiles, with more and smaller place labels. A 512 tile size makes MapKit load z2 at
            // the world view, the same level as the released map (measured). The size must be a power of two:
            // 768 and 1024 put the tiles in the wrong place. Measured on a 3x screen only; on a 2x screen the
            // level may be one step from the released map (not measured).
            TileSize = new CoreGraphics.CGSize(512, 512),
        }, MKOverlayLevel.AboveLabels);
        var attribution = Attribution();
        AddSubview(attribution);
        NSLayoutConstraint.ActivateConstraints(
        [
            attribution.TrailingAnchor.ConstraintEqualTo(TrailingAnchor, -2),
            attribution.BottomAnchor.ConstraintEqualTo(BottomAnchor, -2),
        ]);
    }

    public IReadOnlyList<OriginCluster> Clusters { get; private set; } = [];
    public Action<string>? GroupTapped { get; set; }
    public Action<string>? TileFailed { get; set; }

    public void SetLocations(IReadOnlyList<OriginLocation> locations)
    {
        if (locations.Select(Point).SequenceEqual(_locations.Select(Point)))
            return;
        _locations = locations;
        if (!_userExplored)
            _fitApplied = false;
        TryInitialFit();
        UpdateGroups();
    }

    private static (string, double, double) Point(OriginLocation location) => (location.Key, location.Latitude, location.Longitude);

    // Released MapPointerPressed: any touch on the map stops the automatic fit.
    public override UIView? HitTest(CGPoint point, UIEvent? uievent)
    {
        var hit = base.HitTest(point, uievent);
        if (hit is not null && uievent?.Type == UIEventType.Touches)
            _userExplored = true;
        return hit;
    }

    public override void LayoutSubviews()
    {
        var resized = _lastSize != Bounds.Size;
        _lastSize = Bounds.Size;
        base.LayoutSubviews();
        // Released ViewportChanged: a size change before the user explores fits again.
        if (resized && !_userExplored)
            _fitApplied = false;
        TryInitialFit();
    }

    private CGSize _lastSize;

    private void TryInitialFit()
    {
        if (_fitApplied || _userExplored || Bounds.Width <= 0 || Bounds.Height <= 0)
            return;
        _fitApplied = true;
        var points = _locations.Count == 0
            ? new[] { (-MercatorExtent, -15000000d), (MercatorExtent, 15000000d) }
            : _locations.Select(location => ToMercator(location.Latitude, location.Longitude)).ToArray();
        var fit = OriginCameraFit.Calculate(points, Bounds.Width, Bounds.Height);
        var scale = MKMapSize.World.Width / (2 * MercatorExtent);
        var width = fit.Resolution * Bounds.Width * scale;
        var height = fit.Resolution * Bounds.Height * scale;
        var rect = new MKMapRect(
            (fit.CenterX + MercatorExtent) * scale - width / 2,
            (MercatorExtent - fit.CenterY) * scale - height / 2,
            width, height);
        SetVisibleMapRect(rect, false);
        _logger.LogDebug("Bean map fit center {X},{Y} resolution {Resolution} size {Width}x{Height}",
            fit.CenterX, fit.CenterY, fit.Resolution, Bounds.Width, Bounds.Height);
    }

    // Released UpdateOriginFeatures: group by screen points for the current camera, one pin per group
    // at the mean projected point.
    private void UpdateGroups()
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            Clusters = _locations.Select(location => new OriginCluster([location])).ToArray();
        }
        else
        {
            var clusters = OriginClusterer.Build(_locations, location =>
            {
                var screen = ConvertCoordinate(new CLLocationCoordinate2D(location.Latitude, location.Longitude), this);
                return (screen.X, screen.Y);
            });
            if (clusters.Select(Label).SequenceEqual(Clusters.Select(Label)) && Annotations.Length > 0)
                return;
            Clusters = clusters;
        }
        if (Annotations.Length > 0)
            RemoveAnnotations(Annotations);
        AddAnnotations(Clusters.Select(cluster =>
        {
            var points = cluster.Locations.Select(location => ToMercator(location.Latitude, location.Longitude)).ToArray();
            var (latitude, longitude) = FromMercator(points.Average(point => point.Item1), points.Average(point => point.Item2));
            return (IMKAnnotation)new OriginAnnotation(cluster.Selection.Key, cluster.MarkerLabel, new CLLocationCoordinate2D(latitude, longitude));
        }).ToArray());
    }

    private static string Label(OriginCluster cluster) => cluster.Selection.Key + "|" + cluster.MarkerLabel;

    private static (double, double) ToMercator(double latitude, double longitude)
    {
        var clamped = Math.Clamp(latitude, -85.05112878, 85.05112878);
        var y = Math.Log(Math.Tan((90 + clamped) * Math.PI / 360)) / (Math.PI / 180) * MercatorExtent / 180;
        return (longitude * MercatorExtent / 180, y);
    }

    private static (double Latitude, double Longitude) FromMercator(double x, double y) =>
        (Math.Atan(Math.Exp(y / MercatorExtent * Math.PI)) * 360 / Math.PI - 90, x / MercatorExtent * 180);

    // Released RetryClicked: hide the error and refresh the map. The flag is reset so a new failure shows again.
    public void RetryTiles()
    {
        _tileErrorSent = false;
#if DEBUG
        OsmTileOverlay.ForceFailure = false;
#endif
        foreach (var overlay in Overlays ?? [])
            (RendererForOverlay(overlay) as MKTileOverlayRenderer)?.ReloadData();
    }

    private void ReportTileError(NSError error)
    {
        _logger.LogWarning("Beans map tile request failed: {Error}", error.LocalizedDescription);
        if (_tileErrorSent)
            return;
        _tileErrorSent = true;
        DispatchQueue.MainQueue.DispatchAsync(() =>
            TileFailed?.Invoke("Map tiles could not load. Check your connection and retry."));
    }

    // Released attribution widget: white box with the OSM text; a tap opens the copyright page.
    private UIView Attribution()
    {
        var label = new UILabel
        {
            Text = "\u00A9 OpenStreetMap contributors",
            Font = UIFont.SystemFontOfSize(12)!,
            TextColor = UIColor.Black,
            TranslatesAutoresizingMaskIntoConstraints = false,
        };
        var box = new UIView
        {
            BackgroundColor = UIColor.White,
            TranslatesAutoresizingMaskIntoConstraints = false,
            IsAccessibilityElement = true,
            AccessibilityLabel = "OpenStreetMap contributors",
            AccessibilityTraits = UIAccessibilityTrait.Link,
        };
        box.Layer.CornerRadius = 4;
        box.AddSubview(label);
        box.AddGestureRecognizer(new UITapGestureRecognizer(() =>
            UIApplication.SharedApplication.OpenUrl(new NSUrl("https://www.openstreetmap.org/copyright"), new UIApplicationOpenUrlOptions(), null)));
        NSLayoutConstraint.ActivateConstraints(
        [
            label.LeadingAnchor.ConstraintEqualTo(box.LeadingAnchor, 4),
            label.TrailingAnchor.ConstraintEqualTo(box.TrailingAnchor, -4),
            label.TopAnchor.ConstraintEqualTo(box.TopAnchor, 2),
            label.BottomAnchor.ConstraintEqualTo(box.BottomAnchor, -2),
        ]);
        return box;
    }

    private static UIColor Dynamic(uint light, uint dark) =>
        new(traits => traits.UserInterfaceStyle == UIUserInterfaceStyle.Dark ? Rgb(dark) : Rgb(light));

    private static UIColor Rgb(uint hex) =>
        UIColor.FromRGB((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex);

    private static readonly UIColor SurfaceColor = Dynamic(0xFCEFE1, 0x48362E);
    private static readonly UIColor TextColor = Dynamic(0x352B23, 0xF8F6F4);
    private static readonly UIColor PrimaryColor = Rgb(0x86543F);

    private sealed class OriginAnnotation(string key, string label, CLLocationCoordinate2D coordinate) : MKAnnotation
    {
        public string Key { get; } = key;
        public string Label { get; } = label;
        public override CLLocationCoordinate2D Coordinate => coordinate;
    }

    // Released pin: SymbolStyle Ellipse, scale 0.75 (24 pt), Primary fill, 2 pt Surface outline
    // (centered on the edge, so 26 pt outside), and a 12 pt label on Surface, 32 pt below the center.
    private sealed class OriginPinView : MKAnnotationView
    {
        private const double Outer = 26;
        private const double Inner = 22;

        public OriginPinView(OriginAnnotation annotation) : base(annotation, "origin")
        {
            Frame = new CGRect(0, 0, Outer, Outer);
            ClipsToBounds = false;
            CanShowCallout = false;
            DisplayPriority = MKFeatureDisplayPriority.Required;
            CollisionMode = MKAnnotationViewCollisionMode.None;
            IsAccessibilityElement = true;
            AccessibilityLabel = annotation.Label;
            AccessibilityTraits = UIAccessibilityTrait.Button;

            var outline = new UIView(new CGRect(0, 0, Outer, Outer)) { BackgroundColor = SurfaceColor, UserInteractionEnabled = false };
            outline.Layer.CornerRadius = (nfloat)(Outer / 2);
            var fill = new UIView(new CGRect((Outer - Inner) / 2, (Outer - Inner) / 2, Inner, Inner)) { BackgroundColor = PrimaryColor, UserInteractionEnabled = false };
            fill.Layer.CornerRadius = (nfloat)(Inner / 2);
            AddSubview(outline);
            AddSubview(fill);

            var text = new UILabel
            {
                Text = annotation.Label,
                Font = UIFont.SystemFontOfSize(12)!,
                TextColor = TextColor,
                TextAlignment = UITextAlignment.Center,
                UserInteractionEnabled = false,
            };
            text.SizeToFit();
            var width = text.Bounds.Width + 8;
            var height = text.Bounds.Height + 4;
            var tag = new UIView(new CGRect(Outer / 2 - width / 2, Outer / 2 + 32 - height / 2, width, height))
            {
                BackgroundColor = SurfaceColor,
                UserInteractionEnabled = false,
            };
            tag.Layer.CornerRadius = 4;
            text.Frame = new CGRect(4, 2, text.Bounds.Width, text.Bounds.Height);
            tag.AddSubview(text);
            AddSubview(tag);
        }
    }

    private sealed class MapDelegate(OsmBeanMap map) : MKMapViewDelegate
    {
        public override MKOverlayRenderer OverlayRenderer(MKMapView mapView, IMKOverlay overlay) =>
            overlay is MKTileOverlay tiles ? new MKTileOverlayRenderer(tiles) : new MKOverlayRenderer(overlay);

        public override MKAnnotationView? GetViewForAnnotation(MKMapView mapView, IMKAnnotation annotation) =>
            annotation is OriginAnnotation origin ? new OriginPinView(origin) : null;

        public override void DidChangeVisibleRegion(MKMapView mapView) => map.UpdateGroups();

        public override void RegionChanged(MKMapView mapView, bool animated) => map.UpdateGroups();

        // Released OriginTapped: a single tap on a pin selects the group. MapKit selects the annotation,
        // so deselect it at once; the released pin has no selected state.
        public override void DidSelectAnnotationView(MKMapView mapView, MKAnnotationView view)
        {
            if (view.Annotation is not OriginAnnotation origin)
                return;
            mapView.DeselectAnnotation(origin, false);
            map.GroupTapped?.Invoke(origin.Key);
        }
    }

    // OpenStreetMap tile policy needs an app User-Agent, so the overlay loads the tiles itself.
    private sealed class OsmTileOverlay(OsmBeanMap map) : MKTileOverlay("https://tile.openstreetmap.org/{z}/{x}/{y}.png")
    {
#if DEBUG
        // Test hook: BN_FORCE_TILE_ERROR=1 fails each tile load until the first Retry map tap.
        internal static bool ForceFailure = Environment.GetEnvironmentVariable("BN_FORCE_TILE_ERROR") == "1";
#endif

        public override void LoadTileAtPath(MKTileOverlayPath path, MKTileOverlayLoadTileCompletionHandler result)
        {
#if DEBUG
            if (ForceFailure)
            {
                var forced = new NSError(NSError.NSUrlErrorDomain, (nint)(-1009));
                map.ReportTileError(forced);
                result(null, forced);
                return;
            }
#endif
            var request = new NSMutableUrlRequest(URLForTilePath(path));
            request["User-Agent"] = TileUserAgent;
            NSUrlSession.SharedSession.CreateDataTask(request, (data, response, error) =>
            {
                var status = (response as NSHttpUrlResponse)?.StatusCode ?? 0;
                if (error is not null)
                    map.ReportTileError(error);
                else if (status >= 400)
                    map.ReportTileError(new NSError(NSError.NSUrlErrorDomain, (nint)status));
                result(error is null && status < 400 ? data : null, error);
            }).Resume();
        }
    }
}
