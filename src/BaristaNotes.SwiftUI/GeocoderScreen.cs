using BaristaNotes.Core.Services.Origins;
using NominatimOriginGeocoder = BaristaNotes.Core.Services.Origins.NominatimOriginGeocoder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

// Port of the "Map geocoder" prompt in Pages/SettingsPage.cs (ChangeGeocoderEndpointAsync). The released app uses
// DisplayPromptAsync. The Next Alert has only button actions (no TextField), so the app shows the same text, field,
// and Save/Cancel as a page.
internal sealed class GeocoderScreen(ServiceProvider services, Action close) : Component
{
    private readonly NominatimOriginGeocoder _geocoder = services.GetRequiredService<NominatimOriginGeocoder>();
    private readonly ILogger<GeocoderScreen> _logger = services.GetRequiredService<ILogger<GeocoderScreen>>();
    private Draft _draft = new(string.Empty);
    private string? _error;

    private sealed class Draft(string text)
    {
        public string Text { get; set; } = text;
    }

    public void Open()
    {
        SetState(() =>
        {
            _draft = new Draft(_geocoder.Endpoint);
            _error = null;
        });
    }

    protected override Element Body()
    {
        var draft = _draft;
        var tiles = new List<Element>
        {
            new VStack("geocoder.help")
            {
                Alignment = HorizontalAlignment.Leading,
                Spacing = 8,
                Children =
                [
                    Ui.Caps("geocoder.help.label", "Search endpoint"),
                    Ui.Label("geocoder.help.text",
                        "HTTPS Nominatim-compatible search endpoint. Only saved origin text is sent; successful lookups are cached per endpoint.",
                        14, color: Ui.TextSecondary),
                ]
            }.Padding(new EdgeInsets(14, 16, 14, 16)).Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.TopLeading).Background(Ui.Surface),
            new VStack("geocoder.field")
            {
                Alignment = HorizontalAlignment.Leading,
                Spacing = 6,
                Children =
                [
                    Ui.Caps("geocoder.field.label", "Endpoint"),
                    // Bind to this draft so that a late commit from a focused field cannot write into the next draft.
                    new TextField("geocoder.field.input")
                    {
                        Value = draft.Text,
                        Placeholder = NominatimOriginGeocoder.DefaultEndpoint,
                        PlaceholderColorLight = "#7C706780",
                        PlaceholderColorDark = "#C5BFBB80",
                        Changed = text => SetState(() => { draft.Text = text; _error = null; }),
                    }.KeyboardType(KeyboardType.Url).Font(Font.Custom(Ui.SemiBold, 16)).ForegroundStyle(Ui.TextPrimary),
                ]
            }.Padding(new EdgeInsets(14, 16, 14, 16)).Frame(maxWidth: double.PositiveInfinity, minHeight: 96, alignment: Alignment.Leading).Background(Ui.Surface),
        };
        if (_error is not null)
            tiles.Add(Ui.ErrorTile("geocoder.error", _error));
        return Ui.Page("geocoder.page",
            Ui.HeaderTile("geocoder.header", "Settings", "Map geocoder", 28),
            Ui.TileScroll("geocoder.body", tiles),
            Ui.NavRow("geocoder.actions",
                Ui.ActionTile("geocoder.cancel", "CANCEL", close),
                Ui.ActionTile("geocoder.save", "SAVE", Save, inverted: true)));
    }

    private void Save()
    {
        try
        {
            _geocoder.Endpoint = _draft.Text;
            close();
        }
        catch (Exception ex) when (ex is ArgumentException or UriFormatException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "Could not change the origin geocoder endpoint");
            SetState(() => _error = ex.Message);
        }
    }
}
