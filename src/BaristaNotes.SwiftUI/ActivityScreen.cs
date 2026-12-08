using BaristaNotes.Core.Services;
using BaristaNotes.Core.Services.DTOs;
using BaristaNotes.Core.Services.Workflows;
using CoreFoundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

// Activity feed. Port of Pages/ActivityFeedPage.cs: header tile, shot rows, empty and error states,
// and the bottom bar. The agent card and the filter popup are not moved (see the screen inventory).
internal sealed class ActivityScreen(ServiceProvider services, Action<string> navigate, Action<int> openShot) : Component
{
    private const int PageSize = 50;
    private readonly ILogger<ActivityScreen> _logger = services.GetRequiredService<ILogger<ActivityScreen>>();
    private IReadOnlyList<ShotRecordDto> _shots = [];
    private int _total;
    private bool _loading = true;
    private string _error = "";

    protected override Element Body() => new VStack("activity.page")
    {
        Spacing = 1,
        Children =
        [
            Header(),
            Content().Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity).Background(Ui.Surface),
            Ui.NavRow("activity.nav",
                Ui.NavTile("activity.nav.drink", Ui.GlyphCoffee, "New drink", () => navigate("drink.new")),
                Ui.NavTile("activity.nav.settings", Ui.GlyphSettings, "Settings", () => navigate("settings")),
                Ui.NavTile("activity.nav.filter", Ui.GlyphFilter, "Filter", () => { }),
                Ui.NavTile("activity.nav.voice", Ui.GlyphMic, "Voice", () => { })),
        ]
    }.Padding(EdgeSet.Horizontal, 1).Background(Ui.Outline);

    private Element Header() => new VStack("activity.header")
    {
        Alignment = HorizontalAlignment.Leading,
        Spacing = 0,
        Children =
        [
            Ui.Caps("activity.header.label", "Activity"),
            new Spacer("activity.header.spacer"),
            Ui.Label("activity.header.count", _total == 1 ? "1 shot" : $"{_total} shots", 28, bold: true),
        ]
    }
    .Padding(new EdgeInsets(14, 16, 14, 16))
    .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.TopLeading)
    .FixedSize(horizontal: false, vertical: true)
    .Background(Ui.Surface);

    private Element Content()
    {
        if (_loading && _shots.Count == 0)
            return new Progress("activity.loading");
        if (_error.Length > 0)
            return new VStack("activity.error")
            {
                Spacing = 12,
                Children =
                [
                    Ui.Caps("activity.error.label", "Error", 12, 3),
                    Ui.Label("activity.error.text", _error, 16),
                    new Button("activity.retry")
                    {
                        Action = Load,
                        Children = [Ui.Label("activity.retry.text", "Retry", 16, bold: true, color: Color.White)
                            .Padding(new EdgeInsets(10, 24, 10, 24)).Background(Ui.Accent, Shape.RoundedRectangle(8))]
                    }.ButtonStyle(PrimitiveButtonStyle.Plain),
                ]
            }.Padding(24);
        if (_shots.Count == 0)
            return new VStack("activity.empty")
            {
                Spacing = 8,
                Children =
                [
                    Ui.Caps("activity.empty.label", "No shots yet", 12, 3),
                    Ui.Label("activity.empty.text", "Log a drink to see it here.", 18),
                ]
            }.Padding(24);
        return new Scroll("activity.list")
        {
            Lazy = true,
            Spacing = 0,
            Padding = 0,
            BackgroundLight = "#FCEFE1",
            BackgroundDark = "#48362E",
            Children = _shots.Select(Row).ToArray(),
        };
    }

    private Element Row(ShotRecordDto shot)
    {
        var text = DrinkDisplay.ActivityRow(shot);
        var key = $"activity.row.{shot.Id}";
        return new Button(key)
        {
            AccessibilityText = $"{text.Title}, {text.Ratio}, {text.Subtitle}, {text.Result}",
            Action = () => openShot(shot.Id),
            Children =
            [
                new VStack(key + ".body")
                {
                    Alignment = HorizontalAlignment.Leading,
                    Spacing = 4,
                    Children =
                    [
                        new HStack(key + ".top")
                        {
                            Alignment = VerticalAlignment.FirstTextBaseline,
                            Children =
                            [
                                Ui.Label(key + ".title", text.Title, 22, bold: true).LineLimit(1),
                                new Spacer(key + ".s1"),
                                Ui.Label(key + ".ratio", text.Ratio, 18, bold: true),
                            ]
                        },
                        new HStack(key + ".bottom")
                        {
                            Alignment = VerticalAlignment.FirstTextBaseline,
                            Children =
                            [
                                Ui.Label(key + ".subtitle", text.Subtitle, 13, color: Ui.TextSecondary).LineLimit(1),
                                new Spacer(key + ".s2"),
                                Ui.Label(key + ".result", text.Result, 13, color: Ui.TextSecondary),
                            ]
                        },
                    ]
                }
                .Padding(new EdgeInsets(14, 16, 14, 16))
                .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading)
                .Background(Ui.Surface)
                .Padding(EdgeSet.Bottom, 1)
                .Background(Ui.Outline)
                .ContentShape(Shape.Rectangle)
            ]
        }.ButtonStyle(PrimitiveButtonStyle.Plain);
    }

    public void Load() => _ = LoadAsync();

    public async Task LoadAsync()
    {
        DispatchQueue.MainQueue.DispatchAsync(() => SetState(() => { _loading = true; _error = ""; }));
        IReadOnlyList<ShotRecordDto> shots = _shots;
        var total = _total;
        var error = "";
        try
        {
            await using var scope = services.CreateAsyncScope();
            var page = await scope.ServiceProvider.GetRequiredService<IShotService>().GetShotHistoryAsync(0, PageSize);
            shots = page.Items;
            total = page.TotalCount;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load shot history");
            error = ex.Message;
        }
        DispatchQueue.MainQueue.DispatchAsync(() => SetState(() =>
        {
            _shots = shots;
            _total = total;
            _error = error;
            _loading = false;
        }));
    }
}
