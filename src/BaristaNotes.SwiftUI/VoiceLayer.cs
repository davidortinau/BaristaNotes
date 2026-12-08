using BaristaNotes.Core.Services;
using BaristaNotes.Core.Services.Workflows;
using BaristaNotes.Native.iOS;
using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;
using UIKit;

namespace BaristaNotes.SwiftUI;

/// <summary>
/// The voice session owner and its panel, over every page (the released VoiceOverlay is a window overlay).
/// The session logic is the shared VoiceSessionWorkflow, opened the same way as the UIKit head
/// NativeVoiceCoordinator.ToggleAsync: a new scope, the scoped speech and command services, this overlay.
/// </summary>
internal sealed class VoiceLayer : Component
{
    // Released VoiceOverlayPanel colors (Services/VoiceOverlay.cs:249-256). The panel is dark in both themes.
    private static readonly Color PanelColor = Color.FromHex("#1E1E1E");
    private static readonly Color AccentColor = Color.FromHex("#FF9500");
    private static readonly Color SecondaryText = Color.FromHex("#CCCCCC");
    private static readonly Color ResponseColor = Color.FromHex("#90EE90");
    private static readonly Color HintColor = Color.FromHex("#888888");
    private static readonly Color MicIdle = Color.FromHex("#333333");

    private readonly ServiceProvider _services;
    private readonly NextVoiceOverlay _overlay;
    private readonly ILogger<VoiceLayer> _logger;
    private VoiceSessionWorkflow? _current;
    private Task? _closing;
    private long _nextId;
    private string _lastResponse = "";
    private TaskCompletionSource<bool>? _denied;

    public VoiceLayer(ServiceProvider services)
    {
        _services = services;
        _overlay = services.GetRequiredService<NextVoiceOverlay>();
        _logger = services.GetRequiredService<ILogger<VoiceLayer>>();
        _overlay.Changed = () => SetState(() => { });
    }

    /// <summary>Released ActivityFeedPage.OpenVoiceFromActivityAsync (:247-254): go to the Drink page with the overlay open.</summary>
    public Task OpenAsync() => _current is null ? ToggleAsync() : Task.CompletedTask;

    // Released VoiceOverlayPanel reads the window inset (VoiceOverlay.cs:344-362) and adds it below the panel.
    private static double SafeBottom() =>
        UIApplication.SharedApplication.ConnectedScenes.ToArray().OfType<UIWindowScene>()
            .SelectMany(scene => scene.Windows).FirstOrDefault(window => window.IsKeyWindow)?.SafeAreaInsets.Bottom ?? 34;

    /// <summary>Released ShotLoggingGridPage.ToggleVoiceSheetAsync (:1836): open, or close the open session.</summary>
    public async Task ToggleAsync()
    {
        if (_closing is { IsCompleted: false })
        {
            await _closing;
            return;
        }
        if (_current is not null)
        {
            _closing = _current.CloseAsync();
            await _closing;
            return;
        }
        var scope = _services.CreateAsyncScope();
        VoiceSessionWorkflow? session = null;
        try
        {
            var commands = scope.ServiceProvider.GetRequiredService<IVoiceCommandService>();
            var speech = scope.ServiceProvider.GetRequiredService<ISpeechRecognitionService>();
            session = new VoiceSessionWorkflow(
                ++_nextId,
                speech,
                commands,
                _overlay,
                scope.DisposeAsync,
                NativeUiThread.Send,
                token => ShowPermissionDeniedAsync(token),
                () => EndOwner(session),
                _logger,
                _lastResponse,
                response =>
                {
                    if (session is not null && ReferenceEquals(_current, session))
                        _lastResponse = response;
                });
            _current = session;
            session.Open();
            _logger.LogInformation("Voice session {SessionId} opened with the singleton engine", session.Id);
        }
        catch (Exception error)
        {
            if (session is null)
                await scope.DisposeAsync();
            else
                session.Dispose();
            _logger.LogError(error, "Could not open voice session");
        }
    }

    private void EndOwner(VoiceSessionWorkflow? session)
    {
        if (session is not null && ReferenceEquals(_current, session))
            _current = null;
    }

    // Released ShotLoggingGridPage (:2063-2075) and NativeVoiceCoordinator (:156-180): the same title, text and actions.
    private async Task ShowPermissionDeniedAsync(CancellationToken token)
    {
        if (_denied is not null)
            return;
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        SetState(() => _denied = done);
        try
        {
            var openSettings = await done.Task.WaitAsync(token);
            if (openSettings)
                UIApplication.SharedApplication.OpenUrl(new NSUrl(UIApplication.OpenSettingsUrlString),
                    new UIApplicationOpenUrlOptions(), null);
        }
        finally
        {
            SetState(() => _denied = null);
        }
    }

    protected override Element Body()
    {
        Element layer = !_overlay.IsVisible
            ? new Spacer("voice.none")
            : _overlay.IsCollapsed ? CollapsedFab() : ExpandedPanel();
        return new Alert("voice.permission")
        {
            Title = "Permission Required",
            Message = "Speech recognition requires microphone and speech permissions. Please enable them in Settings.",
            IsPresented = _denied is not null,
            Actions =
            [
                new DialogAction { Identifier = "settings", Title = "Open Settings" },
                new DialogAction { Identifier = "cancel", Title = "Cancel", Role = "cancel" },
            ],
            Selected = id => _denied?.TrySetResult(id == "settings"),
            Dismissed = _ => _denied?.TrySetResult(false),
            Children = [layer.Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity)],
        };
    }

    // Released VoiceOverlayPanel.Draw (:331-500): a 420 pt dark sheet with 20 pt top corners at the bottom.
    // A tap outside the sheet collapses it (VoiceOverlay_Tapped :158-161).
    private Element ExpandedPanel()
    {
        var content = _overlay.Content;
        var active = content.IsListening || content.IsProcessing;
        var header = new HStack("voice.header")
        {
            Spacing = 0,
            Children =
            [
                Ui.Label("voice.state", (active ? "● " : "") + content.StateText, 20, bold: true, color: Color.White)
                    .LineLimit(1),
                new Spacer("voice.header.spacer"),
                IconButton("voice.minimize", "minus", 20, SecondaryText, "Minimize", _overlay.Collapse),
                IconButton("voice.close", "xmark", 20, Color.White, "Close", _overlay.RequestClose).Padding(EdgeSet.Leading, 4),
            ],
        };
        var body = new List<Element>();
        if (content.Transcript.Length > 0)
            body.Add(Ui.Label("voice.transcript", content.Transcript, 16, color: SecondaryText).LineLimit(3)
                .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading));
        if (!string.IsNullOrEmpty(content.AIResponse))
            // Released draws the response in Arial italic 15 (VoiceOverlay.cs:466-467).
            body.Add(new Text("voice.response") { Value = content.AIResponse }
                .Font(Font.Custom("Arial-ItalicMT", 15)).ForegroundStyle(ResponseColor)
                .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading));
        else if (content.Transcript.Length == 0 && content.IsReady)
            body.Add(Ui.Label("voice.hint", "Say something like \"Log shot 18 in, 36 out, 28 seconds\"", 14, color: HintColor)
                .MultilineTextAlignment(TextAlignment.Center).Frame(maxWidth: double.PositiveInfinity));
        var ready = content.IsReady && !content.IsListening && !content.IsProcessing;
        var sheet = new VStack("voice.sheet")
        {
            Spacing = 0,
            Children =
            [
                header.Frame(height: 40),
                new VStack("voice.body") { Spacing = 10, Children = [.. body] }.Padding(EdgeSet.Top, 10)
                    .Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity, alignment: Alignment.Top),
                MicButton(content),
                Ui.Label("voice.hold", ready ? "Hold to speak" : " ", 13, color: HintColor).Frame(height: 20).Padding(EdgeSet.Top, 6),
                new Spacer("voice.bottom").Frame(height: 24),
            ],
        }
        .Padding(new EdgeInsets(20, 20, 0, 20))
        .Frame(maxWidth: double.PositiveInfinity)
        .Frame(height: 420)
        .Padding(EdgeSet.Bottom, SafeBottom())
        .Background(Shape.UnevenRoundedRectangle(20, 0, 0, 20).Fill(PanelColor));
        var outside = new Spacer("voice.outside")
            .Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity)
            .ContentShape(Shape.Rectangle)
            .OnTapGesture(_overlay.Collapse);
        return new VStack("voice.panel") { Spacing = 0, Children = [outside, sheet] }
            .IgnoresSafeArea(SafeAreaRegions.Container, EdgeSet.Bottom);
    }

    // Released DrawMicButton (:505-575): an 80 pt circle, orange when pressed, listening or processing.
    private Element MicButton(OverlayContent content)
    {
        var active = _overlay.IsMicPressed || content.IsListening;
        var filled = active || content.IsProcessing;
        Element circle = new Symbol("voice.mic.glyph") { Name = "mic.fill" }
            .Font(Font.System(28)).ForegroundStyle(Color.White)
            .Frame(width: 80, height: 80)
            .Background(Shape.Circle.Fill(filled ? AccentColor : MicIdle))
            .Overlay(Shape.Circle.StrokeBorder(filled ? AccentColor : HintColor, filled ? 0 : 2.5));
        if (active)
            circle = circle.Padding(6).Overlay(Shape.Circle.Stroke(AccentColor, 2));
        else
            circle = circle.Padding(6);
        return new Button("voice.mic")
        {
            Action = _overlay.ToggleMic,
            Children = [circle],
        }.ButtonStyle(PrimitiveButtonStyle.Plain)
        .AccessibilityLabel(active ? "Stop listening" : "Start listening")
        .Frame(maxWidth: double.PositiveInfinity);
    }

    // Released DrawCollapsedFab (:579-640): a 56 pt accent circle, 16 pt from the trailing edge and
    // 16 + 60 pt above the safe bottom; a 4 pt outer ring while listening or processing. A tap expands.
    private Element CollapsedFab()
    {
        var busy = _overlay.Content.IsListening || _overlay.Content.IsProcessing;
        Element glyph = new Symbol("voice.fab.glyph") { Name = "mic.fill" }.Font(Font.System(22)).ForegroundStyle(Color.White)
            .Frame(width: 56, height: 56)
            .Background(Shape.Circle.Fill(AccentColor))
            .Padding(4);
        if (busy)
            glyph = glyph.Overlay(Shape.Circle.Stroke(Color.White, 2));
        var fab = new Button("voice.fab")
        {
            Action = _overlay.RequestExpand,
            Children = [glyph],
        }.ButtonStyle(PrimitiveButtonStyle.Plain).AccessibilityLabel("Expand voice");
        return new VStack("voice.fab.column")
        {
            Spacing = 0,
            Alignment = HorizontalAlignment.Trailing,
            Children = [new Spacer("voice.fab.spacer"), fab.Padding(new EdgeInsets(0, 0, 72, 12))],
        }.Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Trailing);
    }

    private static Element IconButton(string key, string symbol, double size, Color color, string label, Action action) =>
        new Button(key)
        {
            Action = action,
            Children = [new Symbol(key + ".glyph") { Name = symbol }.Font(Font.System(size)).ForegroundStyle(color).Frame(width: 44, height: 44).ContentShape(Shape.Rectangle)],
        }.ButtonStyle(PrimitiveButtonStyle.Plain).AccessibilityLabel(label);
}
