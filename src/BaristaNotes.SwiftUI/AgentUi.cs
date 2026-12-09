using CoreGraphics;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

// App-owned port of Components/AgentTiles.cs: the tiles of the agent pages (Agent, Memory, Roasters, Check-in)
// and of the agent rows in Settings and Activity.
internal static class AgentUi
{
    public const string GlyphInventory = "\ue1a1";
    public const string GlyphAutorenew = "\ue028";
    public const string GlyphSmartToy = "\uf06c";
    public const string GlyphVisibility = "\ue417";
    public const string GlyphShoppingCart = "\ue547";
    public const string GlyphQuickReorder = "\ueb15";
    public const string GlyphInfo = "\ue88e";
    public const string GlyphTaskAlt = "\ue2e6";
    public const string GlyphDoneAll = "\ue877";
    public const string GlyphCheckBox = "\ue834";
    public const string GlyphCheckBoxBlank = "\ue835";
    public const string GlyphArrowBack = "\ue5c4";
    public const string GlyphThumbUp = "\ue817";
    public const string GlyphThumbDown = "\ue816";
    public const string GlyphBlock = "\ue033";
    public const string GlyphPsychology = "\uea4a";
    public const string GlyphExpandLess = "\ue5ce";
    public const string GlyphExpandMore = "\ue5cf";
    public const string GlyphCloudUpload = "\ue2c3";
    public const string GlyphShield = "\ue9e0";
    public const string GlyphDeleteForever = "\ue92b";
    public const string GlyphDelete = "\ue872";
    public const string GlyphPlayArrow = "\ue037";
    public const string GlyphStopCircle = "\uef71";
    public const string GlyphWarning = "\ue002";
    public const string GlyphStorefront = "\uea12";
    public const string GlyphSkipNext = "\ue044";
    public const string GlyphLeaderboard = "\uf20c";
    public const string GlyphRecommend = "\ue9d2";
    public const string GlyphFactCheck = "\uf0c5";
    public const string GlyphAddShoppingCart = "\ue854";
    public const string GlyphRemoveShoppingCart = "\ue928";
    public const string GlyphShoppingCartCheckout = "\ueb88";
    public const string GlyphReplay = "\ue042";
    public const string GlyphReceiptLong = "\uef6e";
    public const string GlyphChecklist = "\ue6b1";
    public const string GlyphError = "\ue000";

    // Released PageFrame(): header, body, optional footer, and the bottom nav, with 1pt Outline lines and a 1pt Outline edge.
    // Measured on iOS: the released nav ends at the bottom safe area (840pt of 874pt); Outline fills the home-indicator area.
    public static Element PageFrame(string key, Element header, Element body, Element? footer, Action<string> navigate, Action back)
    {
        var children = new List<Element>
        {
            header,
            body.Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity).Background(Ui.Surface),
        };
        if (footer is not null)
            children.Add(footer.FixedSize(horizontal: false, vertical: true));
        children.Add(Ui.NavRow($"{key}.nav",
            Ui.NavTile($"{key}.nav.drink", Ui.GlyphCoffee, "New drink", () => navigate("drink.new"), fillSafeArea: false),
            Ui.NavTile($"{key}.nav.feed", Ui.GlyphFeed, "Activity", () => navigate("activity"), fillSafeArea: false),
            Ui.NavTile($"{key}.nav.back", GlyphArrowBack, "Back", back, fillSafeArea: false)));
        return new VStack(key) { Spacing = 1, Children = children.ToArray() }
            .Padding(EdgeSet.Horizontal, 1)
            .Background(Ui.Outline);
    }

    // Released HeaderTile(): micro label, 28pt title (2 lines), optional 14pt subtitle.
    // Measured: the released Grid "*" row and MinimumHeightRequest(120) collapse inside the page stack, so the title follows the label.
    public static Element HeaderTile(string key, string micro, string title, string? subtitle = null)
    {
        var children = new List<Element>
        {
            Ui.Caps($"{key}.label", micro).LineLimit(1),
            Ui.Label($"{key}.title", title, 28, bold: true).LineLimit(2),
        };
        if (!string.IsNullOrEmpty(subtitle))
            children.Add(Ui.Label($"{key}.subtitle", subtitle, 14, color: Ui.TextSecondary).Padding(EdgeSet.Top, 4));
        return new VStack(key) { Alignment = HorizontalAlignment.Leading, Spacing = 0, Children = children.ToArray() }
            .Padding(new EdgeInsets(14, 16, 14, 16))
            .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.TopLeading)
            .FixedSize(horizontal: false, vertical: true)
            .Background(Ui.Surface);
    }

    // Released ScrollBody(): tiles with 1pt lines, then a 16pt Surface spacer.
    // Measured on iOS: the Outline tile stack fills the viewport, so Outline (not Surface) shows below the spacer.
    // scrollToEndRequest: released AgentPage.ScrollToEndAsync (:326-337), called after catch-up (:194), attach (:211)
    // and poll with new steps (:240). Each new value above 0 scrolls, animated, to the bottom of the end spacer
    // (released: ScrollToAsync(0, ContentSize.Height, animated: true) after a 100 ms layout wait).
    // restoreOffset/restoreRequest: a return from a pushed page scrolls, not animated, back to the kept offset.
    // A scroll-to-end request has priority and removes the restore gap, so a shorter ledger leaves no blank extent.
    public static Element ScrollBody(string key, IEnumerable<Element> tiles, double scrollToEndRequest = 0,
        double restoreOffset = 0, double restoreRequest = 0,
        Action<CGRect>? onScrollFrame = null, Action<CGRect>? onContentFrame = null)
    {
        var toEnd = scrollToEndRequest > 0;
        var restore = !toEnd && restoreOffset > 0;
        return Ui.TileScroll(key, outlineFill: true, endLine: false,
            scrollTarget: toEnd ? $"{key}.end" : restore ? $"{key}.restore" : "",
            scrollAnchor: toEnd ? "bottom" : "top",
            scrollRequest: toEnd ? scrollToEndRequest : restore ? restoreRequest : 0,
            scrollAnimated: toEnd, restoreOffset: restore ? restoreOffset : 0,
            onScrollFrame: onScrollFrame, onContentFrame: onContentFrame,
            tiles: tiles.Append(new VStack($"{key}.end").Frame(maxWidth: double.PositiveInfinity, minHeight: 16, maxHeight: 16).Background(Ui.Surface)));
    }

    public static Element SectionLabel(string key, string text) =>
        Ui.Caps(key, text).LineLimit(1)
            .Padding(new EdgeInsets(24, 16, 10, 16))
            .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.BottomLeading)
            .Background(Ui.Surface);

    // Released StatusWithChevron(): 10pt status (tracking 1, Accent) and a chevron, 8pt apart.
    public static Element StatusWithChevron(string key, string status) => new HStack(key)
    {
        Spacing = 8,
        Children =
        [
            Ui.Label($"{key}.status", status, 10, color: Ui.Accent).Tracking(1),
            Ui.Glyph($"{key}.chevron", Ui.GlyphChevron, 24),
        ]
    };

    // Released InfoTile(): micro label over an 18pt bold value; optional leading glyph; chevron or status at the end.
    // The text fills the space between glyph and trailing, as the released Grid "*" column (ColumnSpacing 12) does.
    public static Element InfoTile(string key, string label, string value, Action? onTap = null,
        string? glyph = null, Color? glyphColor = null, string? status = null, string? accessibilityText = null)
    {
        // Released AgentTiles.InfoTile adds no trailing view without a tap or a status, so no extra 12 pt spacing.
        // Released trailing column is "Auto": the status keeps its natural width and the value wraps.
        Element? trailing = onTap is not null
            ? status is null ? Ui.Glyph($"{key}.chevron", Ui.GlyphChevron, 24) : StatusWithChevron($"{key}.status", status).FixedSize(horizontal: true, vertical: false)
            : status is not null ? Ui.Caps($"{key}.status", status, color: Ui.Accent).FixedSize(horizontal: true, vertical: false) : null;
        var body = new HStack($"{key}.body")
        {
            Spacing = 12,
            Children =
            [
                .. glyph is null ? Array.Empty<Element>() : [Ui.Glyph($"{key}.glyph", glyph, 24, glyphColor)],
                new VStack($"{key}.text")
                {
                    Alignment = HorizontalAlignment.Leading,
                    Spacing = 0,
                    Children = [Ui.Caps($"{key}.label", label).LineLimit(1), Ui.Label($"{key}.value", value, 18, bold: true)]
                }.Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading),
                .. trailing is null ? Array.Empty<Element>() : [trailing],
            ]
        }
        // Released tappable tile adds Border StrokeThickness(1) in the surface color: an invisible 1 pt inset.
        .Padding(onTap is null ? 16 : 17)
        .Frame(maxWidth: double.PositiveInfinity, minHeight: 80)
        .Background(Ui.Surface)
        .ContentShape(Shape.Rectangle);
        return onTap is null
            ? body
            : new Button(key) { AccessibilityText = accessibilityText ?? $"{label}: {value}", Action = onTap, Children = [body] }
                .ButtonStyle(PrimitiveButtonStyle.Plain);
    }

    // Released TextTile(): 16pt text (14pt secondary), optional 20pt leading glyph.
    public static Element TextTile(string key, string text, bool secondary = false, string? glyph = null, Color? glyphColor = null) =>
        new HStack(key)
        {
            Alignment = VerticalAlignment.Top,
            Spacing = 12,
            Children =
            [
                .. glyph is null ? Array.Empty<Element>() : [Ui.Glyph($"{key}.glyph", glyph, 20, glyphColor)],
                Ui.Label($"{key}.text", text, secondary ? 14 : 16, color: secondary ? Ui.TextSecondary : Ui.TextPrimary)
                    .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading),
            ]
        }
        .Padding(new EdgeInsets(14, 16, 14, 16))
        .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading)
        .Background(Ui.Surface);

    // Released ActionTile(): micro label over a 28pt glyph; primary is inverted; disabled is 40% opacity; busy shows a spinner.
    public static Element ActionTile(string key, string label, string glyph, Action onTap,
        bool primary = false, bool enabled = true, bool busy = false, string? accessibilityName = null)
    {
        var background = primary ? Ui.TextPrimary : Ui.Surface;
        var foreground = primary ? Ui.Surface : Ui.TextPrimary;
        return new Button(key)
        {
            AccessibilityText = accessibilityName ?? label,
            Action = () => { if (enabled && !busy) onTap(); },
            Children =
            [
                new VStack($"{key}.body")
                {
                    Alignment = HorizontalAlignment.Leading,
                    Spacing = 0,
                    Children =
                    [
                        Ui.Caps($"{key}.label", label, color: foreground.Opacity(0.7)).LineLimit(2),
                        // A flexible bottom-aligned frame, not a Spacer: Next Spacer has no minLength, and the
                        // SwiftUI default minimum adds about 8 pt that the released Grid("Auto,*") does not have.
                        (busy
                            ? (Element)new Progress($"{key}.busy").Tint(foreground)
                            : Ui.Glyph($"{key}.glyph", glyph, 28, foreground))
                            .Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity, alignment: Alignment.BottomLeading),
                    ]
                }
                .Padding(new EdgeInsets(14, 16, 14, 16))
                .Frame(maxWidth: double.PositiveInfinity, minHeight: 88, maxHeight: double.PositiveInfinity, alignment: Alignment.TopLeading)
                .Background(background)
                .Opacity(enabled ? 1 : 0.4)
                .ContentShape(Shape.Rectangle)
            ]
        }.ButtonStyle(PrimitiveButtonStyle.Plain);
    }

    // Released ActionRow(): equal columns, 1pt Outline lines.
    public static Element ActionRow(string key, params Element[] tiles) =>
        new HStack(key) { Spacing = 1, Children = tiles }.FixedSize(horizontal: false, vertical: true).Background(Ui.Outline);

    // Released MessageBody(): centered micro label, 18pt message, optional Accent button.
    // The button copies released ButtonStyles.Default (ApplicationTheme.cs:43-52): Manrope 14, padding 14,10, min height 44.
    public static Element MessageBody(string key, string micro, string message, string? buttonText = null, Action? onButton = null)
    {
        var children = new List<Element>
        {
            Ui.Caps($"{key}.label", micro),
            Ui.Label($"{key}.text", message, 18).MultilineTextAlignment(TextAlignment.Center),
        };
        if (buttonText is not null && onButton is not null)
            children.Add(new Button($"{key}.button")
            {
                Action = onButton,
                Children = [Ui.Label($"{key}.button.text", buttonText, 14, color: Ui.Surface)
                    .Padding(new EdgeInsets(10, 14, 10, 14)).Frame(minHeight: 44).Background(Ui.Accent, Shape.RoundedRectangle(8))]
            }.ButtonStyle(PrimitiveButtonStyle.Plain).Padding(EdgeSet.Top, 8));
        return new VStack(key) { Spacing = 12, Children = children.ToArray() }
            .Padding(24)
            .Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity)
            .Background(Ui.Surface);
    }

    public static Element LoadingBody(string key, string message = "Loading…") =>
        new VStack(key)
        {
            Spacing = 8,
            Children = [new Progress($"{key}.progress"), Ui.Label($"{key}.text", message, 14, color: Ui.TextSecondary)]
        }
        .Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity)
        .Background(Ui.Surface);
}
