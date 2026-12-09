using CoreGraphics;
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
    public static readonly Color SurfaceVariant = Color.Dynamic(Color.FromHex("#ECDAC4"), Color.FromHex("#7D5A45"));
    public static readonly Color Accent = Color.FromHex("#86543F");
    public static readonly Color OnPrimary = Color.FromHex("#F8F6F4");
    public static readonly Color Error = Color.FromHex("#EF5350");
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
    public const string GlyphAdd = "\ue145";

    public static Text Label(string key, string value, double size, bool bold = false, Color? color = null) =>
        new Text(key) { Value = value }
            .Font(Font.Custom(bold ? SemiBold : Regular, size))
            .ForegroundStyle(color ?? TextPrimary);

    // Released italic labels set no FontFamily, so MAUI uses the system face with the italic trait
    // (dotnet/maui FontManager.iOS.cs:175-179). Manrope has no italic face.
    public static Text SystemItalic(string key, string value, double size, Color? color = null) =>
        new Text(key) { Value = value }
            .Font(Font.System(size, FontDesign.Default).Italic())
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

    // Released NavTile(): one icon cell in the bottom bar. The inverted cell is the page's primary action.
    public static Element NavTile(string key, string glyph, string accessibility, Action onTap, bool inverted = false, Color? glyphColor = null, bool fillSafeArea = true) =>
        new Button(key)
        {
            AccessibilityText = accessibility,
            Action = onTap,
            Children =
            [
                Glyph($"{key}.icon", glyph, NavGlyphSize(glyph), glyphColor ?? (inverted ? Surface : TextPrimary))
                    .Padding(new EdgeInsets(18, 16, 30, 16))
                    .Frame(maxWidth: double.PositiveInfinity, minHeight: 72, maxHeight: double.PositiveInfinity)
                    .Background((ShapeStyle)(inverted ? TextPrimary : Surface), fillSafeArea ? EdgeSet.All : EdgeSet.None)
                    .ContentShape(Shape.Rectangle)
            ]
        }.ButtonStyle(PrimitiveButtonStyle.Plain);

    // Released AppIcons: Add, Filter and Ai are 24pt; the other nav icons are 32pt.
    private static double NavGlyphSize(string glyph) => glyph is GlyphAdd or GlyphFilter or GlyphAi ? 24 : 32;

    // Released cells share one Grid row, so a 24pt-glyph cell stretches to the 32pt-glyph cell height.
    public static Element NavRow(string key, params Element[] tiles) =>
        new HStack(key) { Spacing = 1, Children = tiles }.FixedSize(horizontal: false, vertical: true);

    // Released list and form pages: header tile, body, and bottom row, separated by 1pt Outline lines.
    // Released list pages pad the root grid by 1 (Outline at the screen edges); released form pages do not: pass sideOutline: false.
    public static Element Page(string key, Element header, Element body, Element bottom, bool sideOutline = true) =>
        new VStack(key)
        {
            Spacing = 1,
            Children =
            [
                header,
                body.Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity).Background(Surface),
                bottom,
            ]
        }.Padding(EdgeSet.Horizontal, sideOutline ? 1 : 0).Background(Outline);

    public static Element HeaderTile(string key, string label, string title, double size = 28, double labelSize = 10) =>
        new VStack(key)
        {
            Alignment = HorizontalAlignment.Leading,
            Spacing = 0,
            Children = [Caps($"{key}.label", label, labelSize), Label($"{key}.title", title, size, bold: true).LineLimit(2)]
        }
        .Padding(new EdgeInsets(14, 16, 14, 16))
        .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.TopLeading)
        .FixedSize(horizontal: false, vertical: true)
        .Background(Surface);

    public static double HeaderTitleSize(string title) => title.Length switch { <= 12 => 28, <= 20 => 22, <= 28 => 18, _ => 16 };

    public static Element EmptyState(string key, string label, string text) =>
        new VStack(key)
        {
            Spacing = 12,
            Children = [Caps($"{key}.label", label), Label($"{key}.text", text, 16).MultilineTextAlignment(TextAlignment.Center)]
        }.Padding(32);

    // Scroll with 1pt Outline lines between Surface tiles. The area below the last tile stays Surface,
    // as the released pages fill it with a Surface spacer row.
    // Released CollectionView lists (Equipment, Profiles) use the divider color below the last row: pass outlineFill.
    // endLine adds a 1pt line after the last tile: the released list rows have a 1pt bottom margin, and the released
    // detail grids end on a zero-height row. The released Agent ScrollBody ends on its spacer with no line: pass false.
    // scrollTarget/scrollRequest: SwiftUI ScrollViewReader scrollTo(target, anchor). A new request scrolls again.
    // restoreOffset: a value above 0 adds a zero-height `{key}.restore` marker below a gap of that height, for a
    // scrollTo(marker, anchor: .top) that puts the content back where the user left it. The tiles get the same
    // negative top padding, so the layout does not change. onScrollFrame/onContentFrame: onGeometryChange(.global)
    // on the scroller and on the content, so the caller can read the scroll offset.
    public static Element TileScroll(string key, IEnumerable<Element> tiles, bool outlineFill = false, bool endLine = true,
        string scrollTarget = "", string scrollAnchor = "center", double scrollRequest = 0, bool scrollAnimated = true,
        double restoreOffset = 0, Action<CGRect>? onScrollFrame = null, Action<CGRect>? onContentFrame = null)
    {
        Element stack = new VStack($"{key}.tiles") { Spacing = 1, Children = tiles.ToArray() };
        if (endLine)
            stack = stack.Padding(EdgeSet.Bottom, 1);
        stack = stack.Background(Outline);
        // Measured before the restore wrap: the wrap keeps the same top, but its height is at least the gap.
        if (onContentFrame is not null)
            stack = stack.OnGeometryChange(CoordinateSpace.Global, onContentFrame);
        if (restoreOffset > 0)
        {
            stack = new VStack($"{key}.restoring")
            {
                Spacing = 0,
                Children =
                [
                    new VStack($"{key}.restore.gap").Frame(maxWidth: double.PositiveInfinity, minHeight: restoreOffset, maxHeight: restoreOffset),
                    new VStack($"{key}.restore").Frame(maxWidth: double.PositiveInfinity, minHeight: 0, maxHeight: 0),
                    stack.Padding(EdgeSet.Top, -restoreOffset),
                ],
            };
        }
        Element scroll = new Scroll(key)
        {
            Padding = 0,
            BackgroundLight = outlineFill ? "#D7C5B2" : "#FCEFE1",
            BackgroundDark = outlineFill ? "#5A463B" : "#48362E",
            ScrollTarget = scrollTarget,
            ScrollAnchor = scrollAnchor,
            ScrollRequest = scrollRequest,
            ScrollAnimated = scrollAnimated,
            Children = [stack],
        };
        return onScrollFrame is null ? scroll : scroll.OnGeometryChange(CoordinateSpace.Global, onScrollFrame);
    }

    // Released AdaptiveTwoLineTile: caps label over a bold line, with a trailing element.
    public static Element TwoLine(string key, string label, string subtitle, double size, Element trailing, Action tap, Element? leading = null, double spacing = 8, double minHeight = 80,
        double labelSize = 10, double labelTracking = 2) =>
        new Button(key)
        {
            AccessibilityText = $"{label}: {subtitle}",
            Action = tap,
            Children =
            [
                new HStack(key + ".body")
                {
                    Spacing = spacing,
                    Children =
                    [
                        .. leading is null ? Array.Empty<Element>() : [leading],
                        new VStack(key + ".text")
                        {
                            Alignment = HorizontalAlignment.Leading,
                            Spacing = 0,
                            Children = [Caps(key + ".label", label, labelSize, labelTracking).LineLimit(1), Label(key + ".subtitle", subtitle, size, bold: true).LineLimit(1)]
                        },
                        new Spacer(key + ".spacer"),
                        trailing,
                    ]
                }.Padding(16)
                 .Frame(maxWidth: double.PositiveInfinity, minHeight: minHeight)
                 .Background(Surface)
                 .ContentShape(Shape.Rectangle)
            ]
        }.ButtonStyle(PrimitiveButtonStyle.Plain);

    public static Element ChevronRow(string key, string label, string subtitle, Action tap, double size = 20) =>
        TwoLine(key, label, subtitle, size, Glyph(key + ".chevron", GlyphChevron, 24), tap);

    // Released AdaptiveTwoLineTile: rows "*,Auto,Auto,*", padding 16, so the label and the 44pt iOS Entry are centered.
    public static Element FieldTile(string key, string label, string value, string placeholder, Action<string> changed,
        double size = 22, double minHeight = 100) =>
        new VStack(key)
        {
            Alignment = HorizontalAlignment.Leading,
            Spacing = 0,
            Children =
            [
                Caps($"{key}.label", label),
                new TextField($"{key}.input")
                {
                    Value = value,
                    Placeholder = placeholder,
                    PlaceholderColorLight = "#7C706780",
                    PlaceholderColorDark = "#C5BFBB80",
                    Changed = changed,
                }.Font(Font.Custom(SemiBold, size)).ForegroundStyle(TextPrimary).Padding(new EdgeInsets(0, 4, 0, 0)).Frame(minHeight: 44),
            ]
        }
        .Padding(16)
        .Frame(maxWidth: double.PositiveInfinity, minHeight: minHeight, alignment: Alignment.Leading)
        .Background(Surface);

    public static Element NotesTile(string key, string label, string value, string placeholder, Action<string> changed,
        double editorHeight = 120, double minHeight = 160) =>
        new VStack(key)
        {
            Alignment = HorizontalAlignment.Leading,
            Spacing = 0,
            Children =
            [
                Caps($"{key}.label", label),
                new TextEditor($"{key}.input")
                {
                    Value = value,
                    Placeholder = placeholder,
                    PlaceholderColorLight = "#7C706780",
                    PlaceholderColorDark = "#C5BFBB80",
                    MinHeight = editorHeight,
                    HidesBackground = true,
                    Changed = changed,
                }.Font(Font.Custom(Regular, 16)).ForegroundStyle(TextPrimary),
            ]
        }
        .Padding(new EdgeInsets(14, 16, 14, 16))
        .Frame(maxWidth: double.PositiveInfinity, minHeight: minHeight, alignment: Alignment.TopLeading)
        .Background(Surface);

    public static Element ErrorTile(string key, string message) =>
        new VStack(key)
        {
            Alignment = HorizontalAlignment.Leading,
            Spacing = 4,
            Children = [Caps($"{key}.label", "Error", color: Surface.Opacity(0.8)), Label($"{key}.text", message, 16, bold: true, color: Surface)]
        }
        .Padding(new EdgeInsets(12, 16, 12, 16))
        .Frame(maxWidth: double.PositiveInfinity, minHeight: 60, alignment: Alignment.TopLeading)
        .Background(Error);

    // Released ActionTile(): Cancel / Delete / Save cells in a form's bottom row.
    public static Element ActionTile(string key, string label, Action onTap, bool inverted = false, bool danger = false)
    {
        var background = danger ? Error : inverted ? TextPrimary : Surface;
        var foreground = danger || inverted ? Surface : TextPrimary;
        return new Button(key)
        {
            AccessibilityText = label,
            Action = onTap,
            Children =
            [
                Label($"{key}.text", label, 18, bold: true, color: foreground).Tracking(1)
                    .Padding(new EdgeInsets(18, 8, 30, 8))
                    .Frame(maxWidth: double.PositiveInfinity, minHeight: 72)
                    .Background(background)
                    .ContentShape(Shape.Rectangle)
            ]
        }.ButtonStyle(PrimitiveButtonStyle.Plain);
    }
}
