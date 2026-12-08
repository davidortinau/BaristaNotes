using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

/// <summary>
/// The released UXDivers popups (SimpleActionPopup, ActionModalPopup): a dark brown rounded card in the
/// center of the window over a black scrim that blocks input. In SwiftUI:
/// ZStack { page.accessibilityHidden(shown); if shown { Color.black.opacity(0.67).ignoresSafeArea()
/// .onTapGesture {}; card.padding(.horizontal, 31) } }.
/// </summary>
internal static class AppPopup
{
    // The released popups use the UXDivers DarkTheme resources in both app themes (AppBuilderExtensions.cs:44-53).
    // Measured on p14-03-released-never-confirm.png: card #48362E, title #F8F6F4, text #C5BFBB,
    // secondary button #B3A291 with #86543F text, primary button #86543F with #F8F6F4 text.
    private static readonly Color Chrome = Color.FromHex("#48362E");
    private static readonly Color Ink = Color.FromHex("#F8F6F4");
    private static readonly Color Secondary = Color.FromHex("#C5BFBB");
    private static readonly Color SecondaryButton = Color.FromHex("#B3A291");
    // Measured: the page behind the popup is at 33 % (black at about 67 %), the same as the toast scrim.
    private const double ScrimOpacity = 0.67;
    // Measured: card 340.3 pt wide on a 402 pt window, corner radius about 20 pt, 24 pt inner padding.
    private const double SideMargin = 31;
    private const double Radius = 20;
    private const double Inset = 24;

    /// <summary>The page with the popup over it. The page keeps the same place in the tree when the popup closes.</summary>
    public static Element Over(string key, Element page, Element? popup)
    {
        // Next has no accessibilityHidden modifier and no .isModal trait, so the page is hidden from
        // VoiceOver through the stack property while the popup is shown.
        Element host = new VStack(key + ".host") { Spacing = 0, AccessibilityHidden = popup is not null, Children = [page] };
        if (popup is null)
            return new CustomLayout(key) { Layout = AppOverlayLayout.Instance, Children = [host] };
        // The released popups set CloseWhenBackgroundIsClicked to false: a background tap does nothing.
        Element scrim = new VStack(key + ".scrim") { Spacing = 0, AccessibilityHidden = true };
        scrim = scrim.Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity)
            .Background(Color.Black.Opacity(ScrimOpacity))
            .IgnoresSafeArea(SafeAreaRegions.Container, EdgeSet.All)
            .ContentShape(Shape.Rectangle)
            .OnTapGesture(() => { })
            .AccessibilityIdentifier(key + ".scrim");
        Element layer = new VStack(key + ".layer") { Spacing = 0, Children = [popup] };
        layer = layer.Padding(new EdgeInsets(0, SideMargin, 0, SideMargin))
            .Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity);
        return new CustomLayout(key) { Layout = AppOverlayLayout.Instance, Children = [host, scrim, layer] };
    }

    /// <summary>The card: a centered title, an optional close button at the trailing edge, then the content.</summary>
    public static Element Card(string key, string title, Action? close, double spacing, params Element[] content)
    {
        // Released title: TitleStyle at SmallTitleFontSize, centered (ActionModalPopupStyles.cs:69-74);
        // measured 24 pt semibold.
        Element heading = Ui.Label(key + ".title", title, 24, bold: true, color: Ink)
            .MultilineTextAlignment(TextAlignment.Center)
            .FixedSize(horizontal: false, vertical: true)
            .Frame(maxWidth: double.PositiveInfinity);
        if (close is not null)
        {
            // Released close button: a Material Symbols Close glyph in the title row (ActionModalPopupStyles.cs:80-96).
            Element closeButton = new Button(key + ".close")
            {
                Action = close,
                Children = [Ui.Glyph(key + ".close.glyph", "\ue5cd", 24, Ink).Frame(width: 44, height: 44)],
            };
            closeButton = closeButton.ButtonStyle(PrimitiveButtonStyle.Plain)
                .AccessibilityLabel("Close")
                .AccessibilityIdentifier(key + ".close");
            Element trailing = new HStack(key + ".close.row") { Spacing = 0, Children = [new Spacer(key + ".close.spacer"), closeButton] };
            heading = new CustomLayout(key + ".heading")
            {
                Layout = AppOverlayLayout.Instance,
                Children = [heading.Padding(new EdgeInsets(0, 44, 0, 44)), trailing.Padding(new EdgeInsets(-10, 0, 0, -10))],
            };
        }

        Element card = new VStack(key + ".card")
        {
            Spacing = spacing,
            Alignment = HorizontalAlignment.Center,
            Children = [heading, .. content],
        };
        return card.Padding(Inset)
            .Frame(maxWidth: double.PositiveInfinity)
            .Background(Chrome, Shape.RoundedRectangle(Radius));
    }

    /// <summary>The released SimpleActionPopup: title, text, then Cancel and the action button side by side.</summary>
    public static Element Confirm(string key, string title, string message, string actionText, Action onAction, Action onCancel)
    {
        // Measured: text 12 pt regular #C5BFBB, centered; buttons 53 pt high with a 16 pt gap, 12 pt below the text.
        // Measured: the released text wraps inside 226-248 pt of the 288 pt card content, so it has a 24 pt side inset.
        Element text = Ui.Label(key + ".message", message, 12, color: Secondary)
            .MultilineTextAlignment(TextAlignment.Center)
            .FixedSize(horizontal: false, vertical: true)
            .Padding(new EdgeInsets(0, 24, 0, 24))
            .Frame(maxWidth: double.PositiveInfinity);
        Element buttons = new HStack(key + ".buttons")
        {
            Spacing = 16,
            Children =
            [
                ConfirmButton(key + ".cancel", "Cancel", SecondaryButton, Ui.Accent, onCancel),
                ConfirmButton(key + ".ok", actionText, Ui.Accent, Ink, onAction),
            ],
        };
        Element body = new VStack(key + ".body")
        {
            Spacing = 12,
            Children = [text, buttons],
        };
        return Card(key, title, close: null, spacing: 4, body);
    }

    private static Element ConfirmButton(string key, string title, Color fill, Color ink, Action action)
    {
        Element label = Ui.Label(key + ".label", title, 16, color: ink)
            .Frame(maxWidth: double.PositiveInfinity, minHeight: 53)
            .Background(fill, Shape.RoundedRectangle(Radius))
            .ContentShape(Shape.Rectangle);
        Element button = new Button(key) { Action = action, Children = [label] };
        return button.ButtonStyle(PrimitiveButtonStyle.Plain)
            .AccessibilityLabel(title)
            .AccessibilityIdentifier(key);
    }
}
