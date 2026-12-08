using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

/// <summary>
/// The released UXDivers popups (SimpleActionPopup, ActionModalPopup): a dark brown rounded card in the
/// center of the window over a black scrim that blocks input. In SwiftUI:
/// ZStack { page.accessibilityHidden(shown); if shown { Color.black.opacity(0.67).ignoresSafeArea()
/// .onTapGesture { dismiss?() }; card.padding(.horizontal, 30).ignoresSafeArea(.container, edges: .bottom) } }.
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
    // Released card: root margin AirSpacing 30 (DarkTheme.cs:91), so 342 pt on a 402 pt window; 24 pt inner padding.
    private const double SideMargin = 30;
    private const double Inset = 24;
    // SimpleActionPopup: CornerRadiusXBig 20, TitleFontSize 24. Its title and text stack has
    // Margin = HorizontalAirSpacing (30, 0), so both wrap at 234 pt (UXDivers DarkTheme and PopupStyles template).
    private const double ConfirmRadius = 20;
    private const double ConfirmTitleSize = 24;
    private const double ConfirmTextInset = 30;
    // ActionModalPopup (photo intent): Border CornerRadius 24 (ActionModalPopupStyles.cs:62) and title
    // SmallTitleFontSize, 18 pt on phone (ActionModalPopupStyles.cs:74, DarkTheme.cs:163).
    private const double ModalRadius = 24;
    private const double ModalTitleSize = 18;

    /// <summary>The page with the popup over it. The page keeps the same place in the tree when the popup closes.</summary>
    /// <param name="onBackgroundTap">Runs when the user taps the scrim. Null: the tap does nothing.</param>
    public static Element Over(string key, Element page, Element? popup, Action? onBackgroundTap = null)
    {
        // Next has no accessibilityHidden modifier and no .isModal trait, so the page is hidden from
        // VoiceOver through the stack property while the popup is shown.
        Element host = new VStack(key + ".host") { Spacing = 0, AccessibilityHidden = popup is not null, Children = [page] };
        if (popup is null)
            return new CustomLayout(key) { Layout = AppOverlayLayout.Instance, Children = [host] };
        // UXDivers PopupBaseStyle sets CloseWhenBackgroundIsClicked = true, and a background tap pops the popup
        // without the action (PopupPage.OnBackgroundTapped). Only the released PhotoIntentPopup.cs:15 sets it to
        // false, so the caller gives the cancel action or null.
        Element scrim = new VStack(key + ".scrim") { Spacing = 0, AccessibilityHidden = true };
        scrim = scrim.Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity)
            .Background(Color.Black.Opacity(ScrimOpacity))
            .IgnoresSafeArea(SafeAreaRegions.Container, EdgeSet.All)
            .ContentShape(Shape.Rectangle)
            .OnTapGesture(() => onBackgroundTap?.Invoke())
            .AccessibilityIdentifier(key + ".scrim");
        Element layer = new VStack(key + ".layer") { Spacing = 0, Children = [popup] };
        // The released PopupPage has SafeAreaAsPadding = Top | Left | Right (UXDivers PopupPage.cs:39): it ignores
        // only the bottom safe area. So the card is centered between the top inset and the window bottom,
        // (62 + 874) / 2 = 468 pt on iPhone 17 Pro, not in the full window (437) or the safe area (451).
        // The released popup also has a MoveIn / MoveOut animation (PopupStyles.cs:25668-25693). Next has no
        // .transition or withAnimation API, so the card shows and closes with no animation (known difference).
        layer = layer.Padding(new EdgeInsets(0, SideMargin, 0, SideMargin))
            .Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity)
            .IgnoresSafeArea(SafeAreaRegions.Container, EdgeSet.Bottom);
        return new CustomLayout(key) { Layout = AppOverlayLayout.Instance, Children = [host, scrim, layer] };
    }

    /// <summary>The card: a centered title, an optional close button at the trailing edge, then the content.</summary>
    /// <summary>The released ActionModalPopup card (photo intent).</summary>
    public static Element Card(string key, string title, Action? close, double spacing, params Element[] content) =>
        Card(key, title, ModalTitleSize, ModalRadius, close, spacing, titleInset: 0, content);

    private static Element Card(string key, string title, double titleSize, double radius, Action? close, double spacing,
        double titleInset, Element[] content)
    {
        Element heading = Ui.Label(key + ".title", title, titleSize, bold: true, color: Ink)
            .MultilineTextAlignment(TextAlignment.Center)
            .FixedSize(horizontal: false, vertical: true)
            .Padding(new EdgeInsets(0, titleInset, 0, titleInset))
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
            .Background(Chrome, Shape.RoundedRectangle(radius));
    }

    /// <summary>The released SimpleActionPopup: title, text, then Cancel and the action button side by side.</summary>
    public static Element Confirm(string key, string title, string message, string actionText, Action onAction, Action onCancel)
    {
        // Measured: text 12 pt regular #C5BFBB, centered; buttons 53 pt high with a 16 pt gap, 12 pt below the text.
        Element text = Ui.Label(key + ".message", message, 12, color: Secondary)
            .MultilineTextAlignment(TextAlignment.Center)
            .FixedSize(horizontal: false, vertical: true)
            .Padding(new EdgeInsets(0, ConfirmTextInset, 0, ConfirmTextInset))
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
        return Card(key, title, ConfirmTitleSize, ConfirmRadius, close: null, spacing: 4, titleInset: ConfirmTextInset, [body]);
    }

    private static Element ConfirmButton(string key, string title, Color fill, Color ink, Action action)
    {
        Element label = Ui.Label(key + ".label", title, 16, color: ink)
            .Frame(maxWidth: double.PositiveInfinity, minHeight: 53)
            .Background(fill, Shape.RoundedRectangle(ConfirmRadius))
            .ContentShape(Shape.Rectangle);
        Element button = new Button(key) { Action = action, Children = [label] };
        return button.ButtonStyle(PrimitiveButtonStyle.Plain)
            .AccessibilityLabel(title)
            .AccessibilityIdentifier(key);
    }
}
