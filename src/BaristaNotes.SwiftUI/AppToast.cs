using CoreFoundation;
using CoreGraphics;
using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

// The toast state of one screen. Released FeedbackService toasts: success 2 s (check), error 5 s (close), info 3 s (info).
internal sealed class ToastState
{
    private static long _nextId;

    public string Message { get; private set; } = "";
    public bool Shown { get; private set; }
    public string Symbol { get; private set; } = "checkmark.circle";
    public double Duration { get; private set; } = 3;
    public long Id { get; private set; }

    public void Success(string message) => Show(message, "checkmark.circle", 2);
    public void Error(string message) => Show(message, "xmark", 5);
    public void Info(string message) => Show(message, "info.circle", 3);
    public void Warning(string message) => Show(message, "exclamationmark.triangle", 5);

    public void Show(string message, string symbol, double duration)
    {
        Message = message;
        Symbol = symbol;
        Duration = duration;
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

    public Element Wrap(string key, Action<Action> setState, Element child, string edge = "top") => new AppToast(key)
    {
        ToastId = Id,
        Message = Message,
        Symbol = Symbol,
        Duration = Duration,
        IsPresented = Shown,
        Edge = edge,
        Dismissed = DismissFor(setState),
        Children = [child],
    };
}

/// <summary>
/// A message banner over the top or bottom edge of the page. In SwiftUI:
/// page.overlay(alignment: edge) { HStack { Image(systemName:); Text } .padding().background(Capsule().fill) }
/// with a task that closes it after Duration. A tap on the banner closes it.
/// </summary>
internal sealed class AppToast(string key)
{
    // The toast ids that have a timer, so a render does not start a second timer. Toast ids are unique in
    // the app, so two live screens with the same key do not share a timer.
    // Next .43 has no onDisappear or task modifier, so the timer is not cancelled when the screen goes away.
    // The late callback then closes a toast that is not on screen, which has no visible effect.
    private static readonly HashSet<long> Timers = [];
    // A dark capsule in light mode and a light capsule in dark mode, the same colors the Next head showed before.
    private static readonly Color Fill = Color.Dynamic(Color.FromHex("#323232"), Color.FromHex("#E6E6E6"));
    private static readonly Color Ink = Color.Dynamic(Color.FromHex("#FFFFFF"), Color.FromHex("#000000"));

    public string Key { get; } = key;
    public long ToastId { get; init; }
    public string Message { get; init; } = "";
    public string Symbol { get; init; } = "";
    public bool IsPresented { get; init; }
    public double Duration { get; init; } = 3;
    public string Edge { get; init; } = "bottom";
    public Action<string>? Dismissed { get; init; }
    public Element[] Children { get; init; } = [];

    public static implicit operator Element(AppToast toast) => toast.Build();

    private Element Build()
    {
        Element page = Children.Length == 1 ? Children[0] : new VStack(Key + ".page") { Spacing = 0, Children = Children };
        if (!IsPresented)
            return new CustomLayout(Key) { Layout = AppOverlayLayout.Instance, Children = [page] };
        Schedule();
        var top = Edge == "top";
        var banner = Banner();
        var spacer = new Spacer(Key + ".spacer");
        Element layer = new VStack(Key + ".layer")
        {
            Spacing = 0,
            Alignment = HorizontalAlignment.Center,
            Announcement = Message,
            AnnouncementRequest = ToastId,
            Children = top ? [banner, spacer] : [spacer, banner],
        };
        layer = layer.Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity);
        return new CustomLayout(Key) { Layout = AppOverlayLayout.Instance, Children = [page, layer] };
    }

    private void Schedule()
    {
        if (Duration <= 0 || !Timers.Add(ToastId))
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
        var parts = new List<Element>();
        if (Symbol.Length > 0)
            parts.Add(new Symbol(Key + ".symbol") { Name = Symbol });
        parts.Add(new Text(Key + ".message") { Value = Message }.MultilineTextAlignment(TextAlignment.Leading));
        var dismissed = Dismissed;
        var id = ToastId;
        Element content = new HStack(Key + ".banner") { Spacing = 8, Children = [.. parts] };
        content = content.ForegroundStyle(Ink)
            .Padding(new EdgeInsets(12, 16, 12, 16))
            .Background(Shape.Capsule.Fill(Fill).Shadow(12, Color.Black.Opacity(0.18), 0, 4));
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
            .Padding(new EdgeInsets(8, 16, 8, 16))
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
