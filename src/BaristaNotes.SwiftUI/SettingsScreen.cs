using BaristaNotes.Core.Models;
using BaristaNotes.Core.Models.Enums;
using BaristaNotes.Core.Services;
using BaristaNotes.Core.Services.Workflows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

// Settings. Port of Pages/SettingsPage.cs: header, appearance, manage, units, value ranges, about,
// and the bottom bar. The agent section needs the agent backend and is not moved.
internal sealed class SettingsScreen(ServiceProvider services, Action<string> navigate, Action<ThemeMode> themeChanged) : Component
{
    private readonly IPreferencesStore _store = services.GetRequiredService<IPreferencesStore>();
    private readonly IPreferencesService _preferences = services.GetRequiredService<IPreferencesService>();
    private readonly IDrinkValueRangeService _ranges = services.GetRequiredService<IDrinkValueRangeService>();
    private ThemeMode _theme;
    private TemperatureUnit _unit;
    private DrinkValueRangeSettingsSnapshot? _snapshot;

    public void Load() => SetState(() =>
    {
        _theme = ThemePreference.Read(_store);
        _unit = _preferences.GetTemperatureUnit();
        _snapshot = _ranges.GetSettings();
    });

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
        };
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

        return new VStack("settings.page")
        {
            Spacing = 1,
            Children =
            [
                new VStack("settings.header")
                {
                    Alignment = HorizontalAlignment.Leading,
                    Spacing = 0,
                    Children = [Ui.Caps("settings.header.label", "Settings"), new Spacer("settings.header.spacer"), Ui.Label("settings.header.mode", modeLabel, 28, bold: true)]
                }.Padding(new EdgeInsets(14, 16, 14, 16)).Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.TopLeading).FixedSize(horizontal: false, vertical: true).Background(Ui.Surface),
                new Scroll("settings.body") { Spacing = 1, Padding = 0, BackgroundLight = "#D7C5B2", BackgroundDark = "#5A463B", Children = rows.ToArray() }
                    .Frame(maxHeight: double.PositiveInfinity).Background(Ui.Surface),
                Ui.NavRow("settings.nav",
                    Ui.NavTile("settings.nav.drink", Ui.GlyphCoffee, "New drink", () => navigate("drink.new")),
                    Ui.NavTile("settings.nav.feed", Ui.GlyphFeed, "Activity", () => navigate("activity")),
                    Ui.NavTile("settings.nav.voice", Ui.GlyphMic, "Voice", () => { })),
            ]
        }.Padding(EdgeSet.Horizontal, 1).Background(Ui.Outline);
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

    private static Element TwoLine(string key, string label, string subtitle, double size, Element trailing, Action tap) =>
        new Button(key)
        {
            AccessibilityText = $"{label}: {subtitle}",
            Action = tap,
            Children =
            [
                new HStack(key + ".body")
                {
                    Children =
                    [
                        new VStack(key + ".text")
                        {
                            Alignment = HorizontalAlignment.Leading,
                            Spacing = 4,
                            Children = [Ui.Caps(key + ".label", label).LineLimit(1), Ui.Label(key + ".subtitle", subtitle, size, bold: true).LineLimit(1)]
                        },
                        new Spacer(key + ".spacer"),
                        trailing,
                    ]
                }.Padding(new EdgeInsets(14, 16, 14, 16))
                 .Frame(maxWidth: double.PositiveInfinity, minHeight: 72)
                 .Background(Ui.Surface)
                 .ContentShape(Shape.Rectangle)
            ]
        }.ButtonStyle(PrimitiveButtonStyle.Plain);

    private static Element Manage(string key, string label, string subtitle, Action tap) =>
        TwoLine(key, label, subtitle, 20, Ui.Glyph(key + ".chevron", Ui.GlyphChevron, 24), tap);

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
        return TwoLine(key, DrinkValueRangeFormatting.MetricTitle(metric), subtitle, 18, status, () => navigate($"ranges.{metric}"));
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
