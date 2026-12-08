using BaristaNotes.Core.Services;
using BaristaNotes.Services.Agent;
using BaristaNotes.Core.Services.DTOs;
using BaristaNotes.Core.Services.Workflows;
using CoreFoundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

// Activity feed. Port of Pages/ActivityFeedPage.cs: header tile, shot rows, empty and error states,
// the agent home card, the filter sheet, and the bottom bar.
internal sealed class ActivityScreen(ServiceProvider services, Action<string> navigate, Action<int> openShot, Action openVoice) : Component
{
    private const int PageSize = 50;
    private readonly ILogger<ActivityScreen> _logger = services.GetRequiredService<ILogger<ActivityScreen>>();
    private IReadOnlyList<ShotRecordDto> _shots = [];
    private int _total;
    private bool _loading = true;
    private string _error = "";
    private ShotFilterCriteria _filters = new();
    private ShotFilterCriteria? _working;
    private IReadOnlyList<BeanFilterOptionDto> _filterBeans = [];
    private IReadOnlyList<UserProfileDto> _filterPeople = [];
    private int _filteredTotal;
    private readonly ToastState _toast = new();
    private readonly AgentApiClient _agentApi = services.GetRequiredService<AgentApiClient>();
    private readonly AgentSnapshotBuilder _agentLocalData = services.GetRequiredService<AgentSnapshotBuilder>();
    private readonly IPreferencesStore _preferences = services.GetRequiredService<IPreferencesStore>();
    private AgentHomeCard? _agentCard;
    private CancellationTokenSource? _agentCardRefresh;

    public void ShowSuccess(string message) => SetState(() => _toast.Success(message));

    protected override Element Body() => _toast.Wrap("activity.toast", SetState, new Sheet("activity.filter")
    {
        Destination = _working is null
            ? null
            : ShotFilterSheet.Body(_working, _filterBeans, _filterPeople, change => SetState(change),
                () => ApplyFilters(_working), () => ApplyFilters(new ShotFilterCriteria()), () => SetState(() => _working = null)),
        Dismissed = _ => SetState(() => _working = null),
        Children = [Page()],
    });

    private Element Page() => new VStack("activity.page")
    {
        Spacing = 1,
        Children =
        [
            Header(),
            .. _agentCard is null ? Array.Empty<Element>() : [AgentCardTile(_agentCard)],
            Content().Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity).Background(Ui.Surface),
            Ui.NavRow("activity.nav",
                Ui.NavTile("activity.nav.drink", Ui.GlyphCoffee, "New drink", () => navigate("drink.new")),
                Ui.NavTile("activity.nav.settings", Ui.GlyphSettings, "Settings", () => navigate("settings")),
                Ui.NavTile("activity.nav.filter", Ui.GlyphFilter, _filters.HasFilters ? "Filter, active" : "Filter", OpenFilter,
                    glyphColor: _filters.HasFilters ? Ui.Accent : null),
                Ui.NavTile("activity.nav.voice", Ui.GlyphMic, "Voice", openVoice)),
        ]
    }.Padding(EdgeSet.Horizontal, 1).Background(Ui.Outline)
     .IgnoresSafeArea(SafeAreaRegions.Container, EdgeSet.Bottom);

    private Element Header() => new VStack("activity.header")
    {
        Alignment = HorizontalAlignment.Leading,
        Spacing = 0,
        Children =
        [
            Ui.Caps("activity.header.label", "Activity"),
            Ui.Label("activity.header.count", CountText(), 28, bold: true),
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
                Spacing = 12,
                Children = _filters.HasFilters
                    ?
                    [
                        Ui.Caps("activity.empty.label", "No matches", 12, 3),
                        Ui.Label("activity.empty.text", "Adjust or clear filters to see results.", 18),
                        new Button("activity.empty.clear")
                        {
                            Action = () => ApplyFilters(new ShotFilterCriteria()),
                            Children = [Ui.Label("activity.empty.clear.text", "Clear Filters", 16, color: Ui.TextPrimary)
                                .Padding(new EdgeInsets(10, 24, 10, 24)).Background(Ui.Accent, Shape.RoundedRectangle(8))]
                        }.ButtonStyle(PrimitiveButtonStyle.Plain).Padding(EdgeSet.Top, 8),
                    ]
                    :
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

    // Released AgentCardTile(): AdaptiveTwoLineTile with the kind glyph, label, title and action status.
    private Element AgentCardTile(AgentHomeCard card) => AgentUi.InfoTile("activity.agent", card.Label, card.Title,
        () => navigate(card.Kind == AgentHomeCardKind.CheckIn ? "checkin" : "agent"),
        glyph: card.Kind switch
        {
            AgentHomeCardKind.CheckIn => AgentUi.GlyphInventory,
            AgentHomeCardKind.Working => AgentUi.GlyphAutorenew,
            _ => AgentUi.GlyphSmartToy,
        },
        glyphColor: Ui.Accent, status: card.Action,
        accessibilityText: $"{card.Label}. {card.Title}. {card.Action}.");

    // Released LoadAgentCardAsync(): never throws; when the API is down the feed has no card.
    private async Task LoadAgentCardAsync()
    {
        if (!_agentApi.IsConnected) return;
        AgentHomeCard? card;
        try
        {
            var status = await _agentApi.GetStatusAsync();
            var openBags = status.CheckIn.Due ? (await _agentLocalData.GetOpenBagsAsync()).Count : 0;
            card = AgentHomeCard.Decide(status, openBags, _preferences.Get(AgentHomeCard.LastSeenRunIdKey, null));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not load the agent card for the activity feed");
            card = null;
        }
        DispatchQueue.MainQueue.DispatchAsync(() => SetState(() => _agentCard = card));
    }

    // Released RefreshAgentCardWhileVisibleAsync(): reload every 3 s until the page is left.
    private async Task RefreshAgentCardWhileVisibleAsync()
    {
        _agentCardRefresh?.Cancel();
        var refresh = _agentCardRefresh = new CancellationTokenSource();
        await LoadAgentCardAsync();
        while (_agentApi.IsConnected && !refresh.IsCancellationRequested)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(3), refresh.Token); }
            catch (OperationCanceledException) { return; }
            await LoadAgentCardAsync();
        }
    }

    // Cancel only. A load still finishing may read the token, so it is not disposed.
    public void Close()
    {
        _agentCardRefresh?.Cancel();
        _agentCardRefresh = null;
    }

    private string CountText() => _filters.HasFilters
        ? $"{_filteredTotal} of {_total} shots"
        : _total == 1 ? "1 shot" : $"{_total} shots";

    // Released OpenFilterPopup(): load the options, then edit a copy of the active filters.
    private void OpenFilter() => _ = OpenFilterAsync();

    private async Task OpenFilterAsync()
    {
        try
        {
            await using var scope = services.CreateAsyncScope();
            var shots = scope.ServiceProvider.GetRequiredService<IShotService>();
            var beans = await shots.GetBeansWithShotsAsync();
            var people = await shots.GetPeopleWithShotsAsync();
            DispatchQueue.MainQueue.DispatchAsync(() => SetState(() =>
            {
                _filterBeans = beans;
                _filterPeople = people;
                _working = _filters.Clone();
            }));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load shot filter options");
        }
    }

    private void ApplyFilters(ShotFilterCriteria filters)
    {
        SetState(() =>
        {
            _filters = filters.Clone();
            _working = null;
            _shots = [];
        });
        Load();
    }

    // Reload the shots only. The agent card poll runs only while the page is visible (Appear/Close).
    public void Load() => _ = LoadAsync();

    // Released OnAppearing(): load the shots and start the 3 s agent card refresh.
    public void Appear()
    {
        _ = LoadAsync();
        _ = RefreshAgentCardWhileVisibleAsync();
    }

    public async Task LoadAsync()
    {
        DispatchQueue.MainQueue.DispatchAsync(() => SetState(() => { _loading = true; _error = ""; }));
        IReadOnlyList<ShotRecordDto> shots = _shots;
        var total = _total;
        var filteredTotal = _filteredTotal;
        var filters = _filters;
        var error = "";
        try
        {
            await using var scope = services.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<IShotService>();
            if (filters.HasFilters)
            {
                var page = await service.GetFilteredShotHistoryAsync(filters.ToDto(), 0, PageSize);
                shots = page.Items;
                filteredTotal = page.TotalCount;
                total = (await service.GetShotHistoryAsync(0, 1)).TotalCount;
            }
            else
            {
                var page = await service.GetShotHistoryAsync(0, PageSize);
                shots = page.Items;
                total = page.TotalCount;
            }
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
            _filteredTotal = filteredTotal;
            _error = error;
            _loading = false;
        }));
    }
}
