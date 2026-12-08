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
    public static Element ScrollBody(string key, IEnumerable<Element> tiles) =>
        Ui.TileScroll(key, outlineFill: true, tiles: tiles.Append(new VStack($"{key}.end").Frame(maxWidth: double.PositiveInfinity, minHeight: 16, maxHeight: 16).Background(Ui.Surface)));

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
    public static Element InfoTile(string key, string label, string value, Action? onTap = null,
        string? glyph = null, Color? glyphColor = null, string? status = null)
    {
        Element trailing = onTap is not null
            ? status is null ? Ui.Glyph($"{key}.chevron", Ui.GlyphChevron, 24) : StatusWithChevron($"{key}.status", status)
            : status is not null ? Ui.Caps($"{key}.status", status, color: Ui.Accent) : new Spacer($"{key}.none").Frame(width: 0);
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
                },
                new Spacer($"{key}.spacer"),
                trailing,
            ]
        }
        .Padding(16)
        .Frame(maxWidth: double.PositiveInfinity, minHeight: 80)
        .Background(Ui.Surface)
        .ContentShape(Shape.Rectangle);
        return onTap is null
            ? body
            : new Button(key) { AccessibilityText = $"{label}: {value}", Action = onTap, Children = [body] }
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
                        new Spacer($"{key}.spacer"),
                        busy
                            ? new Progress($"{key}.busy").Tint(foreground)
                            : Ui.Glyph($"{key}.glyph", glyph, 28, foreground),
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
                Children = [Ui.Label($"{key}.button.text", buttonText, 16, color: Ui.Surface)
                    .Padding(new EdgeInsets(10, 20, 10, 20)).Background(Ui.Accent, Shape.RoundedRectangle(8))]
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

// Released FeedbackService toasts at the top: success 2 s (check), error 5 s (close), info 3 s (info).
internal sealed class AgentToast
{
    public string Message { get; private set; } = "";
    public bool Shown { get; private set; }
    private string _symbol = "checkmark.circle";
    private double _duration = 2;

    public void Success(string message) => Set(message, "checkmark.circle", 2);
    public void Error(string message) => Set(message, "xmark", 5);
    public void Info(string message) => Set(message, "info.circle", 3);

    private void Set(string message, string symbol, double duration)
    {
        Message = message;
        _symbol = symbol;
        _duration = duration;
        Shown = true;
    }

    public Toast Wrap(string key, Action<Action> setState, Element child) => new(key)
    {
        Message = Message,
        IsPresented = Shown,
        Symbol = _symbol,
        Duration = _duration,
        Edge = "top",
        Dismissed = _ => setState(() => Shown = false),
        Children = [child],
    };
}
