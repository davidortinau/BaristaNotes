using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

// App-owned design tokens and tile views. Values come from BaristaNotes/Resources/Styles/AppColors.cs
// and the tile renders in Pages/ShotLoggingGridPage.cs and Pages/ActivityFeedPage.cs.
internal static class Ui
{
    public static readonly Color Surface = Color.Dynamic(Color.FromHex("#FCEFE1"), Color.FromHex("#48362E"));
    public static readonly Color Outline = Color.Dynamic(Color.FromHex("#D7C5B2"), Color.FromHex("#5A463B"));
    public static readonly Color TextPrimary = Color.Dynamic(Color.FromHex("#352B23"), Color.FromHex("#F8F6F4"));
    public static readonly Color TextSecondary = Color.Dynamic(Color.FromHex("#7C7067"), Color.FromHex("#C5BFBB"));
    public static readonly Color Accent = Color.FromHex("#86543F");
    public static readonly Color Warning = Color.FromHex("#FFA726");
    // Inverted tile: TextPrimary background, Surface text.
    public static readonly Color InvertedBackground = TextPrimary;
    public static readonly Color InvertedText = Surface;

    public const string Regular = "Manrope-Regular";
    public const string SemiBold = "Manrope-SemiBold";
    public const string Symbols = "MaterialSymbolsOutlined-Regular";

    // MaterialSymbolsFont glyphs used by the released app (Components/MaterialSymbolsFont.cs).
    public const string GlyphCoffee = "\uefef";
    public const string GlyphFeed = "\uf009";
    public const string GlyphSettings = "\ue8b8";
    public const string GlyphMic = "\ue029";
    public const string GlyphCamera = "\ue3b0";
    public const string GlyphFilter = "\ue152";
    public const string GlyphAi = "\uf136";
    public const string GlyphPerson = "\ue7fd";
    public const string GlyphArrow = "\ue941";
    public const string GlyphChevron = "\ue5cc";

    public static Text Label(string key, string value, double size, bool bold = false, Color? color = null) =>
        new Text(key) { Value = value }
            .Font(Font.Custom(bold ? SemiBold : Regular, size))
            .ForegroundStyle(color ?? TextPrimary);

    public static Text Caps(string key, string value, double size = 10, double tracking = 2, Color? color = null) =>
        Label(key, value.ToUpperInvariant(), size, bold: true, color: color ?? TextSecondary).Tracking(tracking);

    public static Text Glyph(string key, string glyph, double size, Color? color = null) =>
        new Text(key) { Value = glyph }
            .Font(Font.CustomFixedSize(Symbols, size))
            .ForegroundStyle(color ?? TextPrimary);

    public static double ValueFontSize(string value, bool hasUnit) => (value.Length, hasUnit) switch
    {
        ( <= 3, _) => 44,
        ( <= 6, true) => 36,
        ( <= 6, false) => 38,
        ( <= 10, _) => 28,
        ( <= 14, _) => 22,
        ( <= 20, _) => 18,
        _ => 16,
    };

    // Released Tile(): caps label at the top, large value with an optional unit at the bottom.
    public static Element Tile(string key, string label, string value, Action onTap, string? unit = null,
        bool inverted = false, double topInset = 0, double minHeight = 120, bool clip = false)
    {
        var size = ValueFontSize(value, unit is not null);
        var valueColor = inverted ? InvertedText : TextPrimary;
        var labelColor = inverted ? InvertedText.Opacity(0.7) : TextSecondary;
        var valueRow = new List<Element>
        {
            // Released tiles clip a value that is too wide (for example five rating stars); they do not truncate it.
            clip
                ? Label($"{key}.value", value, size, bold: true, color: valueColor).LineLimit(1).FixedSize(horizontal: true, vertical: false)
                : Label($"{key}.value", value, size, bold: true, color: valueColor).LineLimit(2),
        };
        if (unit is not null)
            valueRow.Add(Label($"{key}.unit", unit, Math.Max(12, size * 0.45), color: valueColor.Opacity(0.6))
                .Padding(EdgeSet.Bottom, size >= 32 ? 8 : 4));
        Element button = new Button(key)
        {
            AccessibilityText = $"{label} {value} {unit}".Trim(),
            Action = onTap,
            Children =
            [
                new VStack($"{key}.body")
                {
                    Alignment = HorizontalAlignment.Leading,
                    Spacing = 0,
                    Children =
                    [
                        Caps($"{key}.label", label, color: labelColor),
                        new Spacer($"{key}.spacer"),
                        new HStack($"{key}.row") { Alignment = VerticalAlignment.LastTextBaseline, Spacing = 4, Children = valueRow.ToArray() },
                    ]
                }
                .Padding(new EdgeInsets(14 + topInset, 16, 14, 16))
                .Frame(minWidth: 0, maxWidth: double.PositiveInfinity, minHeight: minHeight, maxHeight: double.PositiveInfinity, alignment: Alignment.TopLeading)
                .Background(inverted ? InvertedBackground : Surface)
                .ContentShape(Shape.Rectangle)
            ]
        }.ButtonStyle(PrimitiveButtonStyle.Plain);
        // A clip also stops the background from extending under the safe area, so only clip when asked.
        return clip ? button.ClipShape(Shape.Rectangle) : button;
    }

    // Released NavTile(): one icon cell in the bottom bar.
    public static Element NavTile(string key, string glyph, string accessibility, Action onTap) =>
        new Button(key)
        {
            AccessibilityText = accessibility,
            Action = onTap,
            Children =
            [
                Glyph($"{key}.icon", glyph, 32)
                    .Padding(new EdgeInsets(18, 16, 30, 16))
                    .Frame(maxWidth: double.PositiveInfinity, minHeight: 72)
                    .Background(Surface)
                    .ContentShape(Shape.Rectangle)
            ]
        }.ButtonStyle(PrimitiveButtonStyle.Plain);

    public static Element NavRow(string key, params Element[] tiles) =>
        new HStack(key) { Spacing = 1, Children = tiles };
}
