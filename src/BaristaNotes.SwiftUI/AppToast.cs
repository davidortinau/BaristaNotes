using CoreFoundation;
using CoreGraphics;
using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

// The released toast kinds (FeedbackService.cs:24-68): the Material Symbols glyph and the icon color.
internal enum ToastKind { Success, Error, Info, Warning }

// The toast state of one screen. Released FeedbackService.ShowToast shows every toast for 2 s (FeedbackService.cs:142).
internal sealed class ToastState
{
    private static long _nextId;

    public string Message { get; private set; } = "";
    public bool Shown { get; private set; }
    public ToastKind Kind { get; private set; }
    public long Id { get; private set; }

    public void Success(string message) => Show(message, ToastKind.Success);
    public void Error(string message) => Show(message, ToastKind.Error);
    public void Info(string message) => Show(message, ToastKind.Info);
    public void Warning(string message) => Show(message, ToastKind.Warning);

    public void Show(string message, ToastKind kind)
    {
        Message = message;
        Kind = kind;
        Shown = true;
        Id = Interlocked.Increment(ref _nextId);
    }

    public void Hide() => Shown = false;

    // Closes only the toast that is shown now, so a late timer of an earlier toast does not close a newer one.
    public Action<string> DismissFor(Action<Action> setState)
    {
        var id = Id;
        return _ => setState(() =>
        {
            if (Id == id)
                Shown = false;
        });
    }

    public Element Wrap(string key, Action<Action> setState, Element child) => new AppToast(key)
    {
        ToastId = Id,
        Message = Message,
        Kind = Kind,
        IsPresented = Shown,
        Dismissed = DismissFor(setState),
        Children = [child],
    };
}

/// <summary>
/// The released UXDivers toast: a dark capsule at the top of the window over a black scrim. In SwiftUI:
/// ZStack { page; Color.black.opacity(0.67).ignoresSafeArea(); VStack { HStack { icon; Text } .padding()
/// .background(Capsule().fill(...)).overlay(Capsule().stroke(...)); Spacer() } } with a task that closes it after 2 s.
/// </summary>
internal sealed class AppToast(string key)
{
    // The toast ids that have a timer, so a render does not start a second timer. Toast ids are unique in
    // the app, so two live screens with the same key do not share a timer.
    // Next .43 has no onDisappear or task modifier, so the timer is not cancelled when the screen goes away.
    // The late callback then closes a toast that is not on screen, which has no visible effect.
    private static readonly HashSet<long> Timers = [];
    // Released FeedbackService.ShowToast: 2 s for every kind (FeedbackService.cs:142).
    private const double Duration = 2;
    // The released toast uses the UXDivers DarkTheme resources in both app themes (AppBuilderExtensions.cs:44-53):
    // BackgroundColor AppColors.Dark.Surface, TextColor AppColors.Dark.TextPrimary. The 1 pt stroke is measured
    // #5A463B (AppColors.Dark.Outline).
    private static readonly Color Fill = Color.FromHex("#48362E");
    private static readonly Color Ink = Color.FromHex("#F8F6F4");
    private static readonly Color Stroke = Color.FromHex("#5A463B");
    // Measured: the released popup page dims the page to 33 % (black at about 67 %), and it blocks input
    // (UXDivers PopupPage.CloseWhenBackgroundIsClicked and BackgroundInputTransparent default to false).
    private const double ScrimOpacity = 0.67;

    public string Key { get; } = key;
    public long ToastId { get; init; }
    public string Message { get; init; } = "";
    public ToastKind Kind { get; init; }
    public bool IsPresented { get; init; }
    public Action<string>? Dismissed { get; init; }
    public Element[] Children { get; init; } = [];

    public static implicit operator Element(AppToast toast) => toast.Build();

    // Released FeedbackService.cs:26/47/63/68: MaterialSymbolsFont Check, Close, Info, Warning.
    private static (string Glyph, Color Color) Icon(ToastKind kind) => kind switch
    {
        ToastKind.Error => ("\ue14c", Color.FromHex("#FF6B6B")),
        ToastKind.Info => ("\ue88e", Color.FromHex("#4A9EFF")),
        ToastKind.Warning => ("\ue002", Color.FromHex("#FFB74A")),
        _ => ("\ue5ca", Color.FromHex("#7CFC00")),
    };

    private Element Build()
    {
        Element page = Children.Length == 1 ? Children[0] : new VStack(Key + ".page") { Spacing = 0, Children = Children };
        if (!IsPresented)
            return new CustomLayout(Key) { Layout = AppOverlayLayout.Instance, Children = [page] };
        Schedule();
        Element scrim = new VStack(Key + ".scrim") { Spacing = 0, AccessibilityHidden = true };
        scrim = scrim.Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity)
            .Background(Color.Black.Opacity(ScrimOpacity))
            .IgnoresSafeArea();
        Element layer = new VStack(Key + ".layer")
        {
            Spacing = 0,
            Alignment = HorizontalAlignment.Center,
            Announcement = Message,
            AnnouncementRequest = ToastId,
            Children = [Banner(), new Spacer(Key + ".spacer")],
        };
        layer = layer.Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity);
        return new CustomLayout(Key) { Layout = AppOverlayLayout.Instance, Children = [page, scrim, layer] };
    }

    private void Schedule()
    {
        if (!Timers.Add(ToastId))
            return;
        var id = ToastId;
        var dismissed = Dismissed;
        DispatchQueue.MainQueue.DispatchAfter(new DispatchTime(DispatchTime.Now, TimeSpan.FromSeconds(Duration)), () =>
        {
            if (Timers.Remove(id))
                dismissed?.Invoke("timeout");
        });
    }

    private Element Banner()
    {
        var (glyph, color) = Icon(Kind);
        var icon = Ui.Glyph(Key + ".symbol", glyph, 20, color).Frame(width: 24, height: 24);
        // Released TitleStyle: ManropeSemibold, LargeFontSize 16 on phone (UXDivers TitleStyle).
        var text = Ui.Label(Key + ".message", Message, 16, bold: true, color: Ink).MultilineTextAlignment(TextAlignment.Leading);
        var dismissed = Dismissed;
        var id = ToastId;
        Element content = new HStack(Key + ".banner") { Spacing = 10, Children = [icon, text] };
        content = content
            .Padding(new EdgeInsets(15.5, 22, 15.5, 23.5))
            .Background(Shape.Capsule.Fill(Fill))
            .Overlay(Shape.Capsule.StrokeBorder(Stroke, 1));
        Element banner = new Button(Key + ".dismiss")
        {
            Action = () =>
            {
                Timers.Remove(id);
                dismissed?.Invoke("tap");
            },
            Children = [content],
        };
        return banner.ButtonStyle(PrimitiveButtonStyle.Plain)
            .Padding(new EdgeInsets(20, 24, 0, 24))
            .AccessibilityLabel(Message)
            .AccessibilityIdentifier(Key + ".toast");
    }
}

/// <summary>Every child at the full bounds, later children over earlier ones (a SwiftUI ZStack that fills).</summary>
internal sealed record AppOverlayLayout : Layout
{
    internal static readonly AppOverlayLayout Instance = new();

    public override CGSize SizeThatFits(ProposedViewSize proposal, LayoutSubviews subviews)
    {
        if (proposal.Width is { } width && proposal.Height is { } height)
            return new CGSize(width, height);
        return subviews.Count == 0 ? CGSize.Empty : subviews[0].SizeThatFits(proposal);
    }

    public override void PlaceSubviews(CGRect bounds, ProposedViewSize proposal, LayoutSubviews subviews)
    {
        for (var index = 0; index < subviews.Count; index++)
            subviews[index].Place(new CGPoint(bounds.X, bounds.Y), UnitPoint.TopLeading,
                new ProposedViewSize(bounds.Width, bounds.Height));
    }
}
