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
    private OsmBeanMap? _map;
    private string? _mapError;
    private bool _heroPassed;
    private bool _loading = true;
    private string? _error;
    private readonly ToastState _toast = new();

    public void ShowToast(string message) => SetState(() => _toast.Success(message));

    protected override Element Body() => ((Element)new AppToast("beans.toast")
    {
        ToastId = _toast.Id,
        Message = _toast.Message,
        IsPresented = _toast.Shown,
        Kind = _toast.Kind,
        Dismissed = _toast.DismissFor(SetState),
        Children =
        [
            // Released iOS Beans page: one scroller (hero map, header, rows) over the bottom row.
            // The map starts under the status bar and the bottom row reaches the screen bottom.
            new CustomLayout("beans.chrome")
            {
                Layout = AppOverlayLayout.Instance,
                Children = [Page(), StatusBarTint()],
            },
        ],
    }).ToolbarVisibility(Visibility.Hidden, ToolbarPlacement.NavigationBar);

    private Element Page() =>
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
             .IgnoresSafeArea(SafeAreaRegions.Container, EdgeSet.Vertical);

    // Released BeanPageChrome.StatusBarTint: a Surface box with the height of the top inset, over the page.
    // Opacity is 0.65 while the hero map shows and 1 after the list scrolls past it (BeanPageChrome.cs:220, :365-366).
    // A zero-height frame at the safe-area top, with a background that ignores the top safe area, fills the
    // status bar region exactly. The background is drawn outside the zero-height frame, so it does not take
    // touches: a drag at y 55 pans the map in both apps, and a drag at y 38 (status bar content) pans neither
    // because the system takes it (measured, cc95bfe L1). Released uses InputTransparent = true for the same result.
    // The plain SwiftUI form is .allowsHitTesting(false); Microsoft.SwiftUI.Next .946 has no public C# modifier for
    // it (runtime gap), so the zero-height frame is the app-side equivalent.
    private Element StatusBarTint() =>
        new VStack("beans.tint") { Spacing = 0, AccessibilityHidden = true }
            .Frame(maxWidth: double.PositiveInfinity, minHeight: 0, maxHeight: 0)
            .Background(Ui.Surface.Opacity(_heroPassed ? 1 : 0.65), ignoresSafeAreaEdges: EdgeSet.Top)
            .Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity, alignment: Alignment.Top);

    private const double HeroHeight = 372;

    private Element Content()
    {
        var tiles = new List<Element>();
        var ready = !_loading && _error is null && _beans.Count > 0 && _origins is not null;
        tiles.Add((ready ? Hero() : new Spacer("beans.hero").Frame(height: HeroHeight).Background(Ui.Surface))
            // Released switches at offset >= hero height (BeanPageChrome.cs:365-366). The scroller starts at the
            // screen top, so that is the hero bottom at or above global 0. The map error row is inside the
            // hero, so it does not change the hero height.
            .OnGeometryChange(CoordinateSpace.Global, frame =>
            {
                var passed = frame.Y + frame.Height <= 0;
                if (passed != _heroPassed)
                    SetState(() => _heroPassed = passed);
            }));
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
        var cluster = (_map?.Clusters ?? []).FirstOrDefault(item => item.Selection.Key == key);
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

    // G8a: the released Mapsui OSM map is a native view, so the app hosts its own UIKit map
    // (OsmBeanMap) in a NativeView. The same instance is kept across renders.
    private Element MapTile()
    {
        _map ??= new OsmBeanMap(_logger)
        {
            GroupTapped = SelectGroup,
            TileFailed = message => SetState(() => _mapError = message),
        };
        _map.SetLocations(Locations());
        return new NativeView("beans.map")
        {
            View = _map,
            AccessibilityText = "Bean origin map",
        }.Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity);
    }

    // Released BeanMapView _surface: the map in a star row and the error row in an auto row, inside the
    // fixed hero height (BeanMapView.cs:66-79, BeanPageChrome.cs:138).
    private Element Hero() =>
        new VStack("beans.hero.map")
        {
            Spacing = 0,
            Children = _mapError is null ? [MapTile()] : [MapTile(), MapErrorRow(_mapError)]
        }
        .Frame(maxWidth: double.PositiveInfinity, minHeight: HeroHeight, maxHeight: HeroHeight)
        .Background(Ui.Surface);

    // Released error row: 12 pt regular TextPrimary message in a star column, and a "Retry map" button
    // (ManropeSemibold 14, padding 12/6, margin 4/0, min height 44) in an auto column, all on Surface
    // (BeanMapView.cs:31, :66-74, :96-106, :558-567).
    private Element MapErrorRow(string message) =>
        new HStack("beans.map.error")
        {
            // The released message Label fills its grid cell, so its text sits at the row top, not centered.
            Alignment = VerticalAlignment.Top,
            Spacing = 0,
            Children =
            [
                Ui.Label("beans.map.error.message", message, 12, color: Ui.TextPrimary)
                    .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading),
                new Button("beans.map.retry")
                {
                    AccessibilityText = "Retry map",
                    Action = RetryMap,
                    Children =
                    [
                        Ui.Label("beans.map.retry.text", "Retry map", 14, bold: true, color: Ui.TextPrimary)
                            .Padding(new EdgeInsets(6, 12, 6, 12))
                            .Frame(minHeight: 44)
                            .Background(Ui.Surface)
                            .ContentShape(Shape.Rectangle)
                    ]
                }.ButtonStyle(PrimitiveButtonStyle.Plain)
                .Padding(EdgeSet.Horizontal, 4),
            ]
        }
        .Padding(EdgeSet.Horizontal, 12)
        .Frame(maxWidth: double.PositiveInfinity)
        .Background(Ui.Surface);

    private void RetryMap()
    {
        SetState(() => _mapError = null);
        _map?.RetryTiles();
    }

    // Released filter bar (BeanPageChrome): the selected country and an "All beans" button on the row surface.
    private Element FilterTile(string label) =>
        new HStack("beans.filter")
        {
            Spacing = 12,
            Children =
            [
                Ui.Label("beans.filter.country", label, 12),
                new Spacer("beans.filter.spacer"),
                new Button("beans.filter.clear")
                {
                    AccessibilityText = "All beans",
                    Action = () => SetState(() => _selection = null),
                    Children =
                    [
                        Ui.Label("beans.filter.clear.text", "All beans", 14)
                            .Padding(new EdgeInsets(10, 14, 10, 14))
                            .Frame(minWidth: 44, minHeight: 44)
                            .Background(Ui.Surface, Shape.RoundedRectangle(8))
                    ]
                }.ButtonStyle(PrimitiveButtonStyle.Plain),
            ]
        }.Padding(new EdgeInsets(4, 12, 4, 12)).Frame(maxWidth: double.PositiveInfinity).Background(Ui.Surface);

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
            _error = error;
            _loading = false;
        }));
    }
}
