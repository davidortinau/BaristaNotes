using BaristaNotes.Core.Models;
using BaristaNotes.Core.Models.Enums;
using BaristaNotes.Core.Services;
using BaristaNotes.Core.Services.Workflows;
using BaristaNotes.Agent.Contracts;
using BaristaNotes.Services.Agent;
using CoreFoundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

// Settings. Port of Pages/SettingsPage.cs: header, appearance, manage, units, value ranges, about,
// the agent section (SettingsPage.AgentRows), and the bottom bar.
internal sealed class SettingsScreen(ServiceProvider services, Action<string> navigate, Action<ThemeMode> themeChanged) : Component
{
    private readonly IPreferencesStore _store = services.GetRequiredService<IPreferencesStore>();
    private readonly IPreferencesService _preferences = services.GetRequiredService<IPreferencesService>();
    private readonly IDrinkValueRangeService _ranges = services.GetRequiredService<IDrinkValueRangeService>();
    private ThemeMode _theme;
    private TemperatureUnit _unit;
    private readonly AgentApiClient _agentApi = services.GetRequiredService<AgentApiClient>();
    private readonly ILogger<SettingsScreen> _logger = services.GetRequiredService<ILogger<SettingsScreen>>();
    private DrinkValueRangeSettingsSnapshot? _snapshot;
    private AgentStatus? _agent;
    private int? _agentMemoryCount;
    private bool _agentFailed;
    private bool _agentSaving;
    private readonly AgentToast _toast = new();

    public void ShowSuccess(string message) => SetState(() => _toast.Success(message));

    public AgentStatus? Agent => _agent;

    public void Load()
    {
        SetState(() =>
        {
            _theme = ThemePreference.Read(_store);
            _unit = _preferences.GetTemperatureUnit();
            _snapshot = _ranges.GetSettings();
        });
        _ = LoadAgentAsync();
    }

    private void OnMain(Action action) => DispatchQueue.MainQueue.DispatchAsync(() => SetState(action));

    private async Task LoadAgentAsync()
    {
        if (!_agentApi.IsConnected)
            return;
        try
        {
            var memoryCount = LoadAgentMemoryCountAsync();
            var status = await _agentApi.GetStatusAsync();
            var count = await memoryCount;
            OnMain(() => { _agent = status; _agentMemoryCount = count; _agentFailed = false; });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not load the agent status");
            OnMain(() => _agentFailed = true);
        }
    }

    private async Task<int?> LoadAgentMemoryCountAsync()
    {
        try
        {
            return (await _agentApi.GetMemoryAsync()).Items.Count;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not load the agent memory count");
            return null;
        }
    }

    private void OnAutonomySelected(Autonomy autonomy)
    {
        if (_agent is not { } status || status.Settings.Autonomy == autonomy || _agentSaving)
            return;
        _ = SaveAgentSettingsAsync(status.Settings with { Autonomy = autonomy });
    }

    // Called by AgentBudgetScreen after the released TryParseBudget check.
    public Task SaveBudgetAsync(decimal amount) =>
        _agent is { } status ? SaveAgentSettingsAsync(status.Settings with { MonthlyBudget = amount }) : Task.CompletedTask;

    private async Task SaveAgentSettingsAsync(AgentSettings settings)
    {
        var before = _agent;
        if (before is null)
            return;
        // Show the change right away. Put it back if the save fails.
        SetState(() => { _agent = before with { Settings = settings }; _agentSaving = true; });
        try
        {
            await _agentApi.SaveSettingsAsync(settings);
            OnMain(() => _agentSaving = false);
            await LoadAgentAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not save the agent settings");
            OnMain(() => { _agent = before; _agentSaving = false; _toast.Error("Could not save the agent settings."); });
        }
    }

    private IEnumerable<Element> AgentRows()
    {
        yield return Section("agent", "Agent");
        if (!_agentApi.IsConnected)
        {
            yield return AgentUi.InfoTile("settings.agent.none", "AGENT NOT CONNECTED", "Start the app from the Aspire AppHost.", glyph: AgentUi.GlyphInfo);
        }
        else if (_agent is not { } status)
        {
            yield return _agentFailed
                ? Manage("settings.agent.failed", "Agent unavailable", "Tap to try again", () => _ = LoadAgentAsync())
                : AgentUi.InfoTile("settings.agent.loading", "AGENT", "Loading\u2026");
        }
        else
        {
            var now = DateTimeOffset.Now;
            var autonomy = status.Settings.Autonomy;
            yield return AgentUi.ActionRow("settings.agent.autonomy",
                AutonomyTile(Autonomy.Watch, AgentUi.GlyphVisibility, autonomy),
                AutonomyTile(Autonomy.PrepareCart, AgentUi.GlyphShoppingCart, autonomy),
                AutonomyTile(Autonomy.ReorderFavorites, AgentUi.GlyphQuickReorder, autonomy));
            yield return AgentUi.TextTile("settings.agent.autonomy.text", AgentText.AutonomyDescription(autonomy), secondary: true);
            yield return Manage("settings.agent.budget", "Monthly budget", AgentText.BudgetTile(status), () => { if (!_agentSaving) navigate("agent-budget"); });
            yield return Manage("settings.agent.roasters", "Roasters", $"{status.Settings.WatchedRoasters.Count} watched", () => navigate("agent-roasters"));
            yield return Manage("settings.agent.activity", "Agent activity", AgentText.RunTitle(status.LatestRun, now), () => navigate("agent"));
            yield return Manage("settings.agent.memory", "Memory",
                _agentMemoryCount is { } learned ? AgentText.LearnedTitle(learned) : "What the agent learned", () => navigate("memory"));
            yield return Manage("settings.agent.checkin", "Check-in", AgentText.CheckInLine(status.CheckIn, now), () => navigate("checkin"));
        }
    }

    private Element AutonomyTile(Autonomy autonomy, string glyph, Autonomy selected)
    {
        var isSelected = autonomy == selected;
        return AgentUi.ActionTile($"settings.agent.autonomy.{autonomy}", AgentText.AutonomyLabel(autonomy), glyph,
            () => OnAutonomySelected(autonomy), primary: isSelected, enabled: !_agentSaving || isSelected,
            accessibilityName: $"Autonomy {AgentText.AutonomyLabel(autonomy)}. {AgentText.AutonomyDescription(autonomy)}{(isSelected ? " Selected." : "")}");
    }

    protected override Element Body()
    {
        var modeLabel = _theme switch { ThemeMode.Light => "Light theme", ThemeMode.Dark => "Dark theme", _ => "System theme" };
        var rows = new List<Element>
        {
            Section("appearance", "Appearance"),
            new HStack("settings.theme") { Spacing = 1, Children =
            [
                Option("settings.theme.light", "Light", _theme == ThemeMode.Light ? "●" : "○", _theme == ThemeMode.Light, () => SetTheme(ThemeMode.Light)),
                Option("settings.theme.dark", "Dark", _theme == ThemeMode.Dark ? "●" : "○", _theme == ThemeMode.Dark, () => SetTheme(ThemeMode.Dark)),
                Option("settings.theme.auto", "Auto", _theme == ThemeMode.System ? "●" : "○", _theme == ThemeMode.System, () => SetTheme(ThemeMode.System)),
            ]},
        };
        rows.AddRange(AgentRows());
        rows.AddRange(new[]
        {
            Section("manage", "Manage"),
            Manage("settings.equipment", "Equipment", "Machines, grinders, accessories", () => navigate("equipment")),
            Manage("settings.beans", "Beans", "Coffee beans and roasters", () => navigate("beans")),
            Manage("settings.profiles", "Profiles", "Coffee lovers", () => navigate("profiles")),
            Section("units", "Units"),
            new HStack("settings.units") { Spacing = 1, Children =
            [
                Option("settings.unit.f", "Fahrenheit", "°F", _unit == TemperatureUnit.Fahrenheit, () => SetUnit(TemperatureUnit.Fahrenheit)),
                Option("settings.unit.c", "Celsius", "°C", _unit == TemperatureUnit.Celsius, () => SetUnit(TemperatureUnit.Celsius)),
            ]},
            Section("ranges", "Value Ranges"),
        });
        rows.AddRange(new[] { DrinkValueMetric.DoseIn, DrinkValueMetric.Yield, DrinkValueMetric.GrindMicrons, DrinkValueMetric.Time }.Select(RangeTile));
        rows.Add(Section("about", "About"));
        rows.Add(new VStack("settings.about")
        {
            Alignment = HorizontalAlignment.Leading,
            Spacing = 2,
            Children =
            [
                Ui.Caps("settings.about.label", "BaristaNotes"),
                Ui.Label("settings.about.version", "Version 1.0", 18, bold: true),
                Ui.Label("settings.about.tagline", "Track your espresso journey", 13, color: Ui.TextSecondary),
            ]
        }.Padding(new EdgeInsets(14, 16, 18, 16)).Frame(maxWidth: double.PositiveInfinity, minHeight: 96, alignment: Alignment.TopLeading).Background(Ui.Surface));
        rows.Add(Manage("settings.geocoder", "Map Geocoder", "Change search service endpoint", () => navigate("geocoder")));

        return _toast.Wrap("settings.toast", SetState, new VStack("settings.page")
        {
            Spacing = 1,
            Children =
            [
                new VStack("settings.header")
                {
                    Alignment = HorizontalAlignment.Leading,
                    Spacing = 0,
                    Children = [Ui.Caps("settings.header.label", "Settings"), Ui.Label("settings.header.mode", modeLabel, 28, bold: true)]
                }.Padding(new EdgeInsets(14, 16, 14, 16)).Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.TopLeading).FixedSize(horizontal: false, vertical: true).Background(Ui.Surface),
                new Scroll("settings.body") { Spacing = 1, Padding = 0, BackgroundLight = "#D7C5B2", BackgroundDark = "#5A463B", Children = rows.ToArray() }
                    .Frame(maxHeight: double.PositiveInfinity).Background(Ui.Surface),
                Ui.NavRow("settings.nav",
                    Ui.NavTile("settings.nav.drink", Ui.GlyphCoffee, "New drink", () => navigate("drink.new")),
                    Ui.NavTile("settings.nav.feed", Ui.GlyphFeed, "Activity", () => navigate("activity")),
                    Ui.NavTile("settings.nav.voice", Ui.GlyphMic, "Voice", () => { })),
            ]
        }.Padding(EdgeSet.Horizontal, 1).Background(Ui.Outline)
         .IgnoresSafeArea(SafeAreaRegions.Container, EdgeSet.Bottom));
    }

    private static Element Section(string key, string text) =>
        Ui.Caps($"settings.section.{key}", text)
            .Padding(new EdgeInsets(24, 16, 10, 16))
            .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.BottomLeading)
            .Background(Ui.Surface);

    private static Element Option(string key, string label, string value, bool selected, Action tap)
    {
        var background = selected ? Ui.TextPrimary : Ui.Surface;
        var foreground = selected ? Ui.Surface : Ui.TextPrimary;
        return new Button(key)
        {
            AccessibilityText = label,
            AccessibilitySelected = selected,
            Action = tap,
            Children =
            [
                new VStack(key + ".body")
                {
                    Alignment = HorizontalAlignment.Leading,
                    Spacing = 0,
                    Children =
                    [
                        Ui.Caps(key + ".label", label, color: foreground.Opacity(0.7)),
                        new Spacer(key + ".spacer"),
                        Ui.Label(key + ".value", value, 28, bold: true, color: foreground),
                    ]
                }.Padding(new EdgeInsets(14, 16, 14, 16))
                 .Frame(maxWidth: double.PositiveInfinity, minHeight: 96, alignment: Alignment.TopLeading)
                 .Background(background)
                 .ContentShape(Shape.Rectangle)
            ]
        }.ButtonStyle(PrimitiveButtonStyle.Plain);
    }

    private static Element Manage(string key, string label, string subtitle, Action tap) => Ui.ChevronRow(key, label, subtitle, tap);

    private Element RangeTile(DrinkValueMetric metric)
    {
        var mode = _snapshot?.Modes.GetValueOrDefault(metric, ValueRangeMode.Auto) ?? ValueRangeMode.Auto;
        var count = _snapshot?.Overrides.Count(o => o.Metric == metric) ?? 0;
        var subtitle = mode == ValueRangeMode.Auto ? "Automatic by drink method"
            : count == 1 ? "Custom - 1 drink method" : $"Custom - {count} drink methods";
        var key = $"settings.range.{metric}";
        var status = new HStack(key + ".status")
        {
            Spacing = 4,
            Children =
            [
                Ui.Caps(key + ".mode", mode == ValueRangeMode.Auto ? "Auto" : "Custom", 10, 2, mode == ValueRangeMode.Custom ? Ui.Accent : Ui.TextSecondary),
                Ui.Glyph(key + ".chevron", Ui.GlyphChevron, 24),
            ]
        };
        return Ui.TwoLine(key, DrinkValueRangeFormatting.MetricTitle(metric), subtitle, 18, status, () => navigate($"ranges.{metric}"));
    }

    private void SetTheme(ThemeMode mode)
    {
        ThemePreference.Write(_store, mode);
        SetState(() => _theme = mode);
        themeChanged(mode);
    }

    private void SetUnit(TemperatureUnit unit)
    {
        _preferences.SetTemperatureUnit(unit);
        SetState(() => _unit = unit);
    }
}
