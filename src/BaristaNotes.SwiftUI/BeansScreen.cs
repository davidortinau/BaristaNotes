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
    private bool _loading = true;
    private string? _error;
    private string _toast = "";
    private bool _toastShown;

    public void ShowToast(string message) => SetState(() => { _toast = message; _toastShown = true; });

    protected override Element Body() => new Toast("beans.toast")
    {
        Message = _toast,
        IsPresented = _toastShown,
        Symbol = "checkmark.circle",
        Dismissed = _ => SetState(() => _toastShown = false),
        Children =
        [
            Ui.Page("beans.page",
                Ui.HeaderTile("beans.header", "Beans", _beans.Count == 1 ? "1 bean" : $"{_beans.Count} beans"),
                Content(),
                Ui.NavRow("beans.nav",
                    Ui.NavTile("beans.nav.drink", Ui.GlyphCoffee, "New drink", () => navigate("drink.new")),
                    Ui.NavTile("beans.nav.feed", Ui.GlyphFeed, "Activity", () => navigate("activity")),
                    Ui.NavTile("beans.nav.settings", Ui.GlyphSettings, "Settings", () => navigate("settings")),
                    Ui.NavTile("beans.nav.add", Ui.GlyphAdd, "Add bean", () => openDetail(null), inverted: true))),
        ],
    };

    private Element Content()
    {
        if (_loading)
            return new Progress("beans.loading");
        if (_error is not null)
            return Ui.ErrorTile("beans.error", _error).Frame(maxHeight: double.PositiveInfinity, alignment: Alignment.Top);
        if (_beans.Count == 0 || _origins is null)
            return Ui.EmptyState("beans.empty", "No beans", "Add your favorite coffee beans");
        var selected = _origins.Places.FirstOrDefault(place => place.Id == _place);
        var visible = selected is null ? _beans : _origins.BeansForPlaces([selected.Id]);
        var tiles = new List<Element> { MapTile() };
        if (selected is not null)
            tiles.Add(FilterTile(selected.Label, visible.Count));
        tiles.AddRange(visible.OrderBy(bean => bean.Name, StringComparer.OrdinalIgnoreCase).Select(bean =>
            Ui.ChevronRow($"beans.row.{bean.Id}", Caption(bean), bean.Name, () => openDetail(bean.Id))));
        return Ui.TileScroll("beans.list", tiles).Frame(maxHeight: double.PositiveInfinity, alignment: Alignment.Top);
    }

    // Released row caption: roaster in upper case, else origin, else BEAN.
    private static string Caption(BeanDto bean) =>
        !string.IsNullOrWhiteSpace(bean.Roaster) ? bean.Roaster.ToUpperInvariant()
        : !string.IsNullOrWhiteSpace(bean.Origin) ? bean.Origin
        : "BEAN";

    private Element MapTile()
    {
        var places = _origins!.Places;
        var placeIds = string.Join(",", places.Select(place => place.Id));
        // Runtime gap: the map does not draw pins again when Pins changes in place. A new key makes a new map view.
        return new Map($"beans.map.{(uint)placeIds.GetHashCode():x8}")
        {
            Pins = places.Select(place => new MapPin
            {
                Identifier = place.Id,
                Title = $"{place.Label} ({place.Beans.Count})",
                Latitude = place.Location.Latitude,
                Longitude = place.Location.Longitude
            }).ToArray(),
            SelectedId = _place,
            // The camera is applied again only when this token changes: refit when the pin set changes.
            ResetToken = placeIds,
            CenterLatitude = Center(places.Select(p => p.Location.Latitude), 15),
            CenterLongitude = Center(places.Select(p => p.Location.Longitude), 0),
            LatitudeSpan = Span(places.Select(p => p.Location.Latitude), 170),
            LongitudeSpan = Span(places.Select(p => p.Location.Longitude), 360),
            Height = 260,
            AccessibilityText = "Bean origin map",
            PinTapped = id => SetState(() => _place = id.Length == 0 || id == _place ? "" : id)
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
                    Action = () => SetState(() => _place = ""),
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

    private static double Center(IEnumerable<double> values, double fallback)
    {
        var list = values.ToArray();
        return list.Length == 0 ? fallback : (list.Min() + list.Max()) / 2;
    }

    private static double Span(IEnumerable<double> values, double maximum)
    {
        var list = values.ToArray();
        return list.Length == 0 ? maximum : Math.Clamp((list.Max() - list.Min()) * 1.6, 30, maximum);
    }
}
