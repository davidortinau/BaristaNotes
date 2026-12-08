using BaristaNotes.Core.Services;
using BaristaNotes.Core.Services.DTOs;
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
    private string _place = "";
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
            var selected = _origins!.Places.FirstOrDefault(place => place.Id == _place);
            var visible = selected is null ? _beans : _origins.BeansForPlaces([selected.Id]);
            if (selected is not null)
                tiles.Add(FilterTile(selected.Location.Name, visible.Count));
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

    // As in the released map, a filter does not move the camera. A single-pin .automatic fit zooms to the
    // MapKit minimum distance (51 m measured) and shows no land.
    private void SelectPlace(string place) => SetState(() => _place = place);

    private Element MapTile()
    {
        // As in the released map, a filter keeps every pin and marks the selected one.
        var places = _origins!.Places;
        return new Map("beans.map")
        {
            Pins = places.Select(place => new MapPin
            {
                Identifier = place.Id,
                // Released marker label: place name and bean count.
                Title = $"{place.Location.Name} ({place.Beans.Count})",
                Latitude = place.Location.Latitude,
                Longitude = place.Location.Longitude
            }).ToArray(),
            SelectedId = _place,
            Position = _mapPosition,
            PositionChanged = position => _mapPosition = position,
            Height = HeroHeight,
            AccessibilityText = "Bean origin map",
            PinTapped = id => SelectPlace(id.Length == 0 || id == _place ? "" : id)
        };
    }

    // Released filter bar: the selected country and an "All beans" button that clears the filter.
    private Element FilterTile(string label, int count) =>
        new HStack("beans.filter")
        {
            Spacing = 12,
            Children =
            [
                new VStack("beans.filter.text")
                {
                    Alignment = HorizontalAlignment.Leading,
                    Spacing = 2,
                    Children = [Ui.Caps("beans.filter.label", "Origin"), Ui.Label("beans.filter.country", $"{label} ({count})", 12)]
                },
                new Spacer("beans.filter.spacer"),
                new Button("beans.filter.clear")
                {
                    AccessibilityText = "All beans",
                    Action = () => SelectPlace(""),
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
            if (_origins.Places.All(place => place.Id != _place))
                _place = "";
            _error = error;
            _loading = false;
        }));
    }
}
