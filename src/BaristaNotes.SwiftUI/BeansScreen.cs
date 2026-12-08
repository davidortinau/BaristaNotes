using BaristaNotes.Core.Services;
using BaristaNotes.Core.Services.DTOs;
using BaristaNotes.Core.Services.Origins;
using OriginLocation = BaristaNotes.Core.Services.Origins.OriginLocation;
using OriginPrecision = BaristaNotes.Core.Services.Origins.OriginPrecision;
using OriginCountry = BaristaNotes.Core.Services.Origins.OriginCountry;
using CoreFoundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

// Beans list with the origin map. Port of Pages/BeanManagementPage.cs and Components/BeanPageChrome.cs.
internal sealed class BeansScreen(ServiceProvider services, Action<string> navigate, Action<int?> openDetail) : Component
{
    private readonly ILogger<BeansScreen> _logger = services.GetRequiredService<ILogger<BeansScreen>>();
    private List<BeanDto> _beans = [];
    private BeanOriginMapData? _origins;
    // Released BeanManagementPage keeps the selection as an OriginSelection (location keys), not a pin id.
    private OriginSelection? _selection;
    private MapCamera? _camera;
    private IReadOnlyList<OriginCluster> _clusters = [];
    private string _mapPosition = "automatic";
    private bool _loading = true;
    private string? _error;
    private readonly ToastState _toast = new();

    public void ShowToast(string message) => SetState(() => _toast.Show(message, "checkmark.circle", 3));

    protected override Element Body() => ((Element)new AppToast("beans.toast")
    {
        ToastId = _toast.Id,
        Message = _toast.Message,
        IsPresented = _toast.Shown,
        Symbol = _toast.Symbol,
        Duration = _toast.Duration,
        Dismissed = _toast.DismissFor(SetState),
        Children =
        [
            // Released iOS Beans page: one scroller (hero map, header, rows) over the bottom row.
            // The map starts under the status bar and the bottom row reaches the screen bottom.
            new VStack("beans.page")
            {
                Spacing = 1,
                Children =
                [
                    Content().Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity).Background(Ui.Surface),
                    Ui.NavRow("beans.nav",
                        Ui.NavTile("beans.nav.drink", Ui.GlyphCoffee, "New drink", () => navigate("drink.new")),
                        Ui.NavTile("beans.nav.feed", Ui.GlyphFeed, "Activity", () => navigate("activity")),
                        Ui.NavTile("beans.nav.settings", Ui.GlyphSettings, "Settings", () => navigate("settings")),
                        Ui.NavTile("beans.nav.add", Ui.GlyphAdd, "Add bean", () => openDetail(null), inverted: true)),
                ]
            }.Padding(EdgeSet.Horizontal, 1).Background(Ui.Outline)
             .IgnoresSafeArea(SafeAreaRegions.Container, EdgeSet.Vertical),
        ],
    }).ToolbarVisibility(Visibility.Hidden, ToolbarPlacement.NavigationBar);

    private const double HeroHeight = 372;

    private Element Content()
    {
        var tiles = new List<Element>();
        var ready = !_loading && _error is null && _beans.Count > 0 && _origins is not null;
        tiles.Add(ready ? MapTile() : new Spacer("beans.hero").Frame(height: HeroHeight).Background(Ui.Surface));
        tiles.Add(Header());
        if (_loading)
            tiles.Add(new Progress("beans.loading").Frame(maxWidth: double.PositiveInfinity, minHeight: 160).Background(Ui.Surface));
        else if (_error is not null)
            tiles.Add(Ui.ErrorTile("beans.error", _error));
        else if (!ready)
            tiles.Add(Ui.EmptyState("beans.empty", "No beans", "Add your favorite coffee beans").Frame(maxWidth: double.PositiveInfinity).Background(Ui.Surface));
        else
        {
            var visible = _selection is null ? _beans : _origins!.BeansForPlaces(_selection.LocationKeys);
            if (_selection is not null)
                tiles.Add(FilterTile(SelectionLabel(_selection)));
            tiles.AddRange(visible.OrderBy(bean => bean.Name, StringComparer.OrdinalIgnoreCase).Select(bean =>
                Ui.ChevronRow($"beans.row.{bean.Id}", Caption(bean), bean.Name, () => openDetail(bean.Id))));
        }
        return Ui.TileScroll("beans.list", tiles).Frame(maxHeight: double.PositiveInfinity, alignment: Alignment.Top);
    }

    // Released BeanPageChrome title: caps heading over the count, padding 10/16, spacing 4.
    private Element Header() =>
        new VStack("beans.header")
        {
            Alignment = HorizontalAlignment.Leading,
            Spacing = 4,
            Children =
            [
                Ui.Caps("beans.header.label", "Beans"),
                Ui.Label("beans.header.title", _beans.Count == 1 ? "1 bean" : $"{_beans.Count} beans", 28, bold: true),
            ]
        }
        .Padding(new EdgeInsets(10, 16, 10, 16))
        .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading)
        .Background(Ui.Surface);

    // Released row caption: roaster in upper case, else origin, else BEAN.
    private static string Caption(BeanDto bean) =>
        !string.IsNullOrWhiteSpace(bean.Roaster) ? bean.Roaster.ToUpperInvariant()
        : !string.IsNullOrWhiteSpace(bean.Origin) ? bean.Origin
        : "BEAN";

    // Released SelectOriginAsync: a tap on the selected group clears the filter. The camera does not move.
    private void SelectGroup(string key)
    {
        var cluster = _clusters.FirstOrDefault(item => item.Selection.Key == key);
        SetState(() => _selection = cluster is null || _selection?.Key == key ? null : cluster.Selection);
    }

    // Released SelectedOriginLabel: the label of the selected locations, regrouped as one cluster.
    private string SelectionLabel(OriginSelection selection)
    {
        var locations = Locations().Where(location => selection.LocationKeys.Contains(location.Key)).ToArray();
        return locations.Length == 0 ? "Origins (0)" : new OriginCluster(locations).Selection.Label;
    }

    private IReadOnlyList<OriginLocation> Locations() => _origins!.Places.Select(place => new OriginLocation(
        place.Id, new OriginCountry { Name = place.Country.Name },
        place.Location.Name, place.Location.Longitude, place.Location.Latitude,
        OriginPrecision.ApproximateCountry, place.Beans)).ToArray();

    // Released BeanMapView.UpdateOriginFeatures: group the locations whose screen points are within
    // OriginClusterer.SeparationDistance, for the current camera. Plain SwiftUI Map has no clustering.
    private IReadOnlyList<OriginCluster> Cluster(MapCamera? camera)
    {
        var locations = Locations();
        if (camera is null || camera.Width <= 0 || camera.Height <= 0 || camera.Distance <= 0)
            return locations.Select(location => new OriginCluster([location])).ToArray();
        return OriginClusterer.Build(locations, location => MapProjection.ToScreen(camera, location.Latitude, location.Longitude));
    }

    // The Map callback passes the native binding type; copy it into the public MapCamera record.
    private void CameraChanged(Microsoft.SwiftUI.Next.Native.Map.NXTMapCamera native)
    {
        var camera = new MapCamera
        {
            Reason = native.Reason, Latitude = native.Latitude, Longitude = native.Longitude, Distance = native.Distance,
            Heading = native.Heading, Pitch = native.Pitch, Width = native.Width, Height = native.Height
        };
        var clusters = Cluster(camera);
        var changed = !clusters.Select(item => item.Selection.Key).SequenceEqual(_clusters.Select(item => item.Selection.Key));
        _logger.LogDebug("Map camera {Reason} lat {Latitude} lon {Longitude} distance {Distance} size {Width}x{Height}; groups {Groups}",
            camera.Reason, camera.Latitude, camera.Longitude, camera.Distance, camera.Width, camera.Height,
            string.Join(" | ", clusters.Select(item => item.MarkerLabel)));
        _camera = camera;
        if (changed)
            SetState(() => _clusters = clusters);
    }

    private Element MapTile()
    {
        // As in the released map, a filter keeps every pin, and each group is one pin at the mean point.
        if (_clusters.Count == 0)
            _clusters = Cluster(_camera);
        return new Map("beans.map")
        {
            Pins = _clusters.Select(cluster => new MapPin
            {
                Identifier = cluster.Selection.Key,
                Title = cluster.MarkerLabel,
                Latitude = cluster.Locations.Average(location => location.Latitude),
                Longitude = MapProjection.MeanLongitude(cluster.Locations.Select(location => location.Longitude))
            }).ToArray(),
            SelectedId = _selection?.Key ?? "",
            Position = _mapPosition,
            PositionChanged = position => _mapPosition = position,
            CameraChanged = CameraChanged,
            Height = HeroHeight,
            AccessibilityText = "Bean origin map",
            // The runtime sends an empty id for a tap on the map background. The released map ignores
            // that tap (BeanMapView.OriginTapped), so only "All beans" clears the filter.
            PinTapped = id =>
            {
                if (id.Length > 0) SelectGroup(id);
            }
        };
    }

    // Released filter bar: the selected country and an "All beans" button that clears the filter.
    private Element FilterTile(string label) =>
        new HStack("beans.filter")
        {
            Spacing = 12,
            Children =
            [
                new VStack("beans.filter.text")
                {
                    Alignment = HorizontalAlignment.Leading,
                    Spacing = 2,
                    Children = [Ui.Caps("beans.filter.label", "Origin"), Ui.Label("beans.filter.country", label, 12)]
                },
                new Spacer("beans.filter.spacer"),
                new Button("beans.filter.clear")
                {
                    AccessibilityText = "All beans",
                    Action = () => SetState(() => _selection = null),
                    Children =
                    [
                        Ui.Label("beans.filter.clear.text", "All beans", 14, color: Ui.Surface)
                            .Padding(new EdgeInsets(10, 14, 10, 14))
                            .Frame(minHeight: 44)
                            .Background(Ui.TextPrimary, Shape.RoundedRectangle(8))
                    ]
                }.ButtonStyle(PrimitiveButtonStyle.Plain),
            ]
        }.Padding(new EdgeInsets(4, 16, 4, 16)).Frame(maxWidth: double.PositiveInfinity).Background(Ui.Surface);

    public void Load() => _ = LoadAsync();

    private async Task LoadAsync()
    {
        List<BeanDto> beans = _beans;
        string? error = null;
        try
        {
            await using var scope = services.CreateAsyncScope();
            var saved = await scope.ServiceProvider.GetRequiredService<IBeanService>().GetAllSavedBeansAsync();
            beans = saved.Where(bean => bean.IsActive).ToList();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load beans");
            error = $"Could not load beans: {ex.Message}";
        }
        DispatchQueue.MainQueue.DispatchAsync(() => SetState(() =>
        {
            _beans = beans;
            _origins = new BeanOriginMapData(beans);
            if (_selection is not null && !_selection.LocationKeys.All(key => _origins.Places.Any(place => place.Id == key)))
                _selection = null;
            _clusters = Cluster(_camera);
            _error = error;
            _loading = false;
        }));
    }
}
