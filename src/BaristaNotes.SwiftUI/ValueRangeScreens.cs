using BaristaNotes.Core.Models;
using BaristaNotes.Core.Models.Enums;
using BaristaNotes.Core.Services;
using BaristaNotes.Core.Services.Workflows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

// Ranges of one metric for each brew method. Port of Pages/ValueRangeSettingsPage.cs.
internal sealed class ValueRangeSettingsScreen(ServiceProvider services, Action back, Action<DrinkValueMetric, BrewMethod> edit) : Component
{
    private readonly IDrinkValueRangeService _ranges = services.GetRequiredService<IDrinkValueRangeService>();
    private DrinkValueMetric _metric = DrinkValueMetric.DoseIn;
    private ValueRangeMode _mode;
    private int _overrideCount;
    private string? _warning;
    private bool _confirmReset;

    public void Open(DrinkValueMetric metric)
    {
        _metric = metric;
        _confirmReset = false;
        Reload();
    }

    public void Reload()
    {
        var snapshot = _ranges.GetSettings();
        SetState(() =>
        {
            _mode = snapshot.Modes.GetValueOrDefault(_metric, ValueRangeMode.Auto);
            _overrideCount = snapshot.Overrides.Count(item => item.Metric == _metric);
            _warning = snapshot.LoadWarning;
        });
    }

    protected override Element Body()
    {
        var title = $"{DrinkValueRangeFormatting.MetricTitle(_metric)} Ranges";
        return new Alert("ranges.reset.alert")
        {
            Title = "Reset custom ranges?",
            Message = $"Remove all custom {DrinkValueRangeFormatting.MetricTitle(_metric).ToLowerInvariant()} ranges?",
            IsPresented = _confirmReset,
            Actions =
            [
                new DialogAction { Identifier = "reset", Title = "Reset", Role = "destructive" },
                new DialogAction { Identifier = "cancel", Title = "Cancel", Role = "cancel" },
            ],
            Selected = id =>
            {
                SetState(() => _confirmReset = false);
                if (id == "reset")
                {
                    _ranges.ResetOverrides(_metric);
                    Reload();
                }
            },
            Dismissed = _ => SetState(() => _confirmReset = false),
            Children =
            [
                Ui.Page("ranges.page",
                    Ui.HeaderTile("ranges.header", "Value ranges", title, labelSize: 12),
                    Ui.TileScroll("ranges.body", Tiles(), outlineFill: true),
                    Ui.NavRow("ranges.actions", Ui.ActionTile("ranges.back", "BACK", back)), sideOutline: false)
                    .IgnoresSafeArea(SafeAreaRegions.Container, EdgeSet.Bottom),
            ],
        };
    }

    private IEnumerable<Element> Tiles()
    {
        yield return new VStack("ranges.mode.help")
        {
            Alignment = HorizontalAlignment.Leading,
            Spacing = 4,
            Children =
            [
                Ui.Caps("ranges.mode.help.label", "Mode", 12),
                Ui.Label("ranges.mode.help.text", _mode == ValueRangeMode.Auto
                    ? "Uses recommended ranges for each drink method."
                    : "Edited methods use custom ranges. Other methods stay automatic.", 14),
            ]
        }.Padding(new EdgeInsets(14, 16, 14, 16)).Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.TopLeading).Background(Ui.Surface);
        yield return new HStack("ranges.mode")
        {
            Spacing = 1,
            Children = [ModeTile(ValueRangeMode.Auto, "AUTO"), ModeTile(ValueRangeMode.Custom, "CUSTOM")],
        };
        if (_warning is not null)
            yield return Ui.Label("ranges.warning", _warning, 14, color: Ui.Surface)
                .Padding(new EdgeInsets(12, 16, 12, 16))
                .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading)
                .Background(Ui.Warning);
        // The released page keeps an empty warning slot (height 0) in its spacing-1 stack: one more 1pt line.
        var first = _warning is null;
        foreach (var method in BrewMethodExtensions.All)
        {
            yield return first ? MethodTile(method).Padding(EdgeSet.Top, 1) : MethodTile(method);
            first = false;
        }
        if (_overrideCount > 0)
            yield return new Button("ranges.reset")
            {
                AccessibilityText = "Reset all custom ranges",
                Action = () => SetState(() => _confirmReset = true),
                Children =
                [
                    Ui.Label("ranges.reset.text", "RESET ALL CUSTOM RANGES", 14, bold: true, color: Ui.Error).Tracking(1)
                        .Frame(maxWidth: double.PositiveInfinity, minHeight: 56)
                        .Background(Ui.Surface)
                        .ContentShape(Shape.Rectangle)
                ]
            }.ButtonStyle(PrimitiveButtonStyle.Plain);
    }

    private Element ModeTile(ValueRangeMode mode, string label)
    {
        var selected = _mode == mode;
        return new Button($"ranges.mode.{mode}")
        {
            AccessibilityText = label,
            Action = () =>
            {
                _ranges.SetMode(_metric, mode);
                Reload();
            },
            Children =
            [
                Ui.Label($"ranges.mode.{mode}.text", label, 14, bold: true, color: selected ? Ui.Surface : Ui.TextPrimary).Tracking(2)
                    .Frame(maxWidth: double.PositiveInfinity, minHeight: 56)
                    .Background(selected ? Ui.TextPrimary : Ui.Surface)
                    .ContentShape(Shape.Rectangle)
            ]
        }.ButtonStyle(PrimitiveButtonStyle.Plain);
    }

    // A tappable released AdaptiveTwoLineTile is an 80pt Border with a 1pt Surface stroke. On iOS its visible
    // surface is 0.5pt shorter at every edge, so the divider looks 2pt thick above and below and 0.5pt at the
    // sides, and the content moves 1pt in from each side (measured, row 11 and row 12 pairs).
    internal const double StrokedTileMinHeight = 79;

    internal static Element StrokedTile(Element tile) =>
        tile.Padding(EdgeSet.Horizontal, 0.5).Background(Ui.Surface).Padding(new EdgeInsets(0.5, 0.5, 0.5, 0.5));

    private Element MethodTile(BrewMethod method)
    {
        var effective = _ranges.Resolve(_metric, method);
        var source = effective.Source switch
        {
            ValueRangeSource.Custom => "CUSTOM",
            ValueRangeSource.AutoFallback => "AUTO FALLBACK",
            _ => "AUTO",
        };
        var custom = _mode == ValueRangeMode.Custom;
        var key = $"ranges.method.{method}";
        var trailing = new HStack($"{key}.trailing")
        {
            Spacing = 4,
            Children =
            [
                Ui.Caps($"{key}.source", source, 10, 1.5, effective.Source == ValueRangeSource.Custom ? Ui.Accent : Ui.TextSecondary),
                Ui.Glyph($"{key}.chevron", Ui.GlyphChevron, 24, custom ? Ui.TextPrimary : Ui.TextSecondary.Opacity(0.35)),
            ]
        };
        // In Auto mode the released tile has no tap handler.
        return StrokedTile(Ui.TwoLine(key, method.DisplayName(), DrinkValueRangeFormatting.FormatRange(_metric, effective.Range), 18, trailing,
            () => { if (custom) edit(_metric, method); }, minHeight: StrokedTileMinHeight, labelSize: 12, labelTracking: 1.5));
    }
}

// Custom range for one metric and brew method. Port of Pages/ValueRangeEditorPage.cs.
internal sealed class ValueRangeEditorScreen(ServiceProvider services, Action close) : Component
{
    private enum Prompt { None, Discard, Recommended }

    private readonly IDrinkValueRangeService _ranges = services.GetRequiredService<IDrinkValueRangeService>();
    private readonly ILogger<ValueRangeEditorScreen> _logger = services.GetRequiredService<ILogger<ValueRangeEditorScreen>>();
    private RangeEditorDraft? _draft;
    private string? _error;
    private Prompt _prompt;

    public void Open(DrinkValueMetric metric, BrewMethod method)
    {
        SetState(() =>
        {
            _draft = new RangeEditorDraft(metric, method, _ranges.GetSettings());
            _error = null;
            _prompt = Prompt.None;
        });
    }

    protected override Element Body()
    {
        if (_draft is null)
            return new Progress("range.editor.loading");
        var metric = DrinkValueRangeFormatting.MetricTitle(_draft.Metric);
        var title = _draft.Method.DisplayName();
        return new Alert("range.editor.alert")
        {
            Title = _prompt == Prompt.Discard ? "Discard changes?" : "Use recommended range?",
            Message = _prompt == Prompt.Discard
                ? "Your range changes have not been saved."
                : $"Remove the custom {metric.ToLowerInvariant()} range for {title}?",
            IsPresented = _prompt != Prompt.None,
            Actions = _prompt == Prompt.Discard
                ?
                [
                    new DialogAction { Identifier = "confirm", Title = "Discard", Role = "destructive" },
                    new DialogAction { Identifier = "cancel", Title = "Keep Editing", Role = "cancel" },
                ]
                :
                [
                    new DialogAction { Identifier = "confirm", Title = "Use Recommended" },
                    new DialogAction { Identifier = "cancel", Title = "Cancel", Role = "cancel" },
                ],
            Selected = Confirmed,
            Dismissed = _ => SetState(() => _prompt = Prompt.None),
            Children =
            [
                Ui.Page("range.editor.page",
                    Ui.HeaderTile("range.editor.header", $"Custom {metric}", title, labelSize: 12),
                    Ui.TileScroll("range.editor.body", Tiles(_draft), outlineFill: true),
                    Ui.NavRow("range.editor.actions",
                        Ui.ActionTile("range.editor.cancel", "CANCEL", Cancel),
                        Ui.ActionTile("range.editor.save", "SAVE", Save, inverted: true)), sideOutline: false)
                    .IgnoresSafeArea(SafeAreaRegions.Container, EdgeSet.Bottom),
            ],
        };
    }

    private IEnumerable<Element> Tiles(RangeEditorDraft draft)
    {
        yield return new VStack("range.editor.guide")
        {
            Alignment = HorizontalAlignment.Leading,
            Spacing = 8,
            Children =
            [
                Ui.Caps("range.editor.guide.label", $"Enter values in {draft.EditorUnit.Label}", 12),
                Ui.Label("range.editor.guide.auto", $"Recommended: {DrinkValueRangeFormatting.FormatRange(draft.Metric, draft.Definition.AutoRange)}", 14),
                Ui.Label("range.editor.guide.hard", $"Allowed: {DrinkValueRangeFormatting.FormatRange(draft.Metric, draft.Definition.HardRange)}", 14, color: Ui.TextSecondary),
            ]
        }.Padding(new EdgeInsets(14, 16, 14, 16)).Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.TopLeading).Background(Ui.Surface);
        // A focused field commits its text through Changed when it leaves the screen. The closures bind to this
        // draft so that a late commit cannot write into the next draft after Open().
        yield return ValueField("range.editor.min", "Minimum", draft.MinimumText, "Minimum value", draft.EditorUnit.Label,
            text => SetState(() => { draft.MinimumText = text; _error = draft.ValidationError; }));
        yield return ValueField("range.editor.max", "Maximum", draft.MaximumText, "Maximum value", draft.EditorUnit.Label,
            text => SetState(() => { draft.MaximumText = text; _error = draft.ValidationError; }));
        if (_error is not null)
            yield return Ui.ErrorTile("range.editor.error", _error);
        var recommended = ValueRangeSettingsScreen.StrokedTile(Ui.TwoLine("range.editor.recommended", "Use recommended range",
            DrinkValueRangeFormatting.FormatRange(draft.Metric, draft.Definition.AutoRange), 18,
            Ui.Glyph("range.editor.recommended.icon", GlyphRestart, 24, Ui.Accent), UseRecommended,
            minHeight: ValueRangeSettingsScreen.StrokedTileMinHeight, labelSize: 12, labelTracking: 1.5));
        // The released page keeps an empty error slot (height 0) in its spacing-1 stack: one more 1pt line.
        yield return _error is null ? recommended.Padding(EdgeSet.Top, 1) : recommended;
    }

    private const string GlyphRestart = "\uf053";

    private static Element ValueField(string key, string label, string value, string placeholder, string unit, Action<string> changed) =>
        new HStack(key)
        {
            Alignment = VerticalAlignment.Center,
            Spacing = 12,
            Children =
            [
                new VStack($"{key}.text")
                {
                    Alignment = HorizontalAlignment.Leading,
                    Spacing = 6,
                    Children =
                    [
                        Ui.Caps($"{key}.label", label, 12),
                        new TextField($"{key}.input")
                        {
                            Value = value,
                            Placeholder = placeholder,
                            PlaceholderColorLight = "#7C706780",
                            PlaceholderColorDark = "#C5BFBB80",
                            Changed = changed,
                        }.KeyboardType(KeyboardType.DecimalPad).Font(Font.Custom(Ui.SemiBold, 22)).ForegroundStyle(Ui.TextPrimary)
                         // The released iOS Entry is 6pt taller below its text and has a 4pt leading text inset (row 12 pair).
                         .Padding(new EdgeInsets(0, 4, 6, 0)),
                    ]
                },
                Ui.Label($"{key}.unit", unit, 14, color: Ui.TextSecondary),
            ]
        }
        .Padding(new EdgeInsets(14, 16, 14, 16))
        .Frame(maxWidth: double.PositiveInfinity, minHeight: 96, alignment: Alignment.Leading)
        .Background(Ui.Surface);

    private void Save()
    {
        var draft = _draft!;
        if (!draft.TryGetRange(out var range, out var error))
        {
            SetState(() => _error = error);
            return;
        }
        try
        {
            _ranges.SaveOverride(draft.Metric, draft.Method, range.Minimum, range.Maximum);
            close();
        }
        catch (ArgumentException ex)
        {
            _logger.LogWarning(ex, "Range override rejected for {Metric} {Method}", draft.Metric, draft.Method);
            SetState(() => _error = ex.Message);
        }
    }

    private void Cancel()
    {
        if (_draft!.IsDirty)
            SetState(() => _prompt = Prompt.Discard);
        else
            close();
    }

    private void UseRecommended()
    {
        var draft = _draft!;
        if (draft.HasOverride)
        {
            SetState(() => _prompt = Prompt.Recommended);
            return;
        }
        SetState(() => { draft.UseRecommended(); _error = null; });
    }

    private void Confirmed(string id)
    {
        var prompt = _prompt;
        SetState(() => _prompt = Prompt.None);
        if (id != "confirm")
            return;
        if (prompt == Prompt.Recommended)
            _ranges.RemoveOverride(_draft!.Metric, _draft.Method);
        close();
    }
}
