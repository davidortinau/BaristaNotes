using BaristaNotes.Core.Services;
using BaristaNotes.Core.Services.DTOs;
using BaristaNotes.Core.Services.Workflows;
using BaristaNotes.Native.iOS;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

/// <summary>
/// The New Drink photo tile host. The capture, the vision call and the intent routing are the shared
/// Core PhotoWorkflow, hosted the same way as the UIKit head PhotoWorkflowSession. This component draws
/// the processing overlay (released ShotLoggingGridPage.RenderPhotoProcessingOverlay :390-415),
/// the alerts and the intent choice.
/// </summary>
internal sealed class PhotoLayer : Component, IPhotoWorkflowHost
{
    private readonly ServiceProvider _services;
    private readonly Func<bool> _isCurrent;
    private readonly Action<string> _navigate;
    private readonly ILogger<PhotoLayer> _logger;
    private CancellationTokenSource? _run;
    private bool _processing;
    private (string Title, string Message, TaskCompletionSource Done)? _alert;
    private TaskCompletionSource<PhotoIntentChoice>? _intent;

    public PhotoLayer(ServiceProvider services, Func<bool> isCurrent, Action<string> navigate)
    {
        _services = services;
        _isCurrent = isCurrent;
        _navigate = navigate;
        _logger = services.GetRequiredService<ILogger<PhotoLayer>>();
    }

    public bool IsCurrent => _run is { IsCancellationRequested: false } && _isCurrent();

    public bool IsCaptureSupported => IsCurrent && _services.GetRequiredService<INativePhotoCapture>().CaptureSupported;

    /// <summary>Released CaptureAndAnalyzePhotoAsync (:2166): one run at a time.</summary>
    public async Task RunAsync()
    {
        if (_run is not null)
            return;
        _run = new CancellationTokenSource();
        var workflow = new PhotoWorkflow(this, _services.GetRequiredService<IVisionService>(), _logger);
        try
        {
            await workflow.RunAsync(_run.Token);
        }
        catch (Exception error)
        {
            _logger.LogError(error, "Photo workflow failed");
        }
        finally
        {
            workflow.Dispose();
            _run.Dispose();
            _run = null;
            SetState(() => { _processing = false; _alert = null; _intent = null; });
        }
    }

    public void Retire()
    {
        _run?.Cancel();
        _alert?.Done.TrySetResult();
        _intent?.TrySetResult(PhotoIntentChoice.Cancel);
    }

    public Task<VoicePhoto?> CaptureAsync(CancellationToken cancellation) =>
        _services.GetRequiredService<INativePhotoCapture>()
            .CaptureAsync(Presenter.Top() ?? throw new InvalidOperationException("No presenter for the camera"), NativePhotoRequest.General, cancellation);

    public async Task<PhotoIntentChoice> ChooseIntentAsync(CancellationToken cancellation)
    {
        var choice = new TaskCompletionSource<PhotoIntentChoice>(TaskCreationOptions.RunContinuationsAsynchronously);
        SetState(() => _intent = choice);
        try
        {
            return await choice.Task.WaitAsync(cancellation);
        }
        finally
        {
            SetState(() => _intent = null);
        }
    }

    // The bean form prefill route is not moved to Next; the shared workflow still runs the vision call.
    public Task OpenCoffeeAsync(BeanLabelExtraction prefill, CancellationToken cancellation)
    {
        _logger.LogInformation("Photo coffee route: prefill {Name}; opening Beans", prefill.Name);
        _navigate("beans");
        return Task.CompletedTask;
    }

    public Task OpenProfileAsync(byte[] image)
    {
        _logger.LogInformation("Photo profile route: {Bytes} bytes; opening Profiles", image.Length);
        _navigate("profiles");
        return Task.CompletedTask;
    }

    public async Task AlertAsync(string title, string message, CancellationToken cancellation)
    {
        if (!IsCurrent && _run is null)
            return;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        SetState(() => _alert = (title, message, done));
        try
        {
            await done.Task.WaitAsync(cancellation);
        }
        finally
        {
            SetState(() => _alert = null);
        }
    }

    public void SetProcessing(bool processing)
    {
        var value = processing && IsCurrent;
        if (value != _processing)
            SetState(() => _processing = value);
    }

    protected override Element Body()
    {
        Element layer = _processing ? ProcessingOverlay() : new Spacer("photo.none");
        layer = layer.Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity);
        var alert = _alert;
        Element withAlert = new Alert("photo.alert")
        {
            Title = alert?.Title ?? "",
            Message = alert?.Message ?? "",
            IsPresented = alert is not null,
            Actions = [new DialogAction { Identifier = "ok", Title = "OK" }],
            Selected = _ => alert?.Done.TrySetResult(),
            Dismissed = _ => alert?.Done.TrySetResult(),
            Children = [layer],
        };
        var intent = _intent;
        return AppPopup.Over("photo.intent", withAlert, intent is null ? null : IntentPopup(intent));
    }

    // Released PhotoIntentPopup (Integrations/Popups/PhotoIntentPopup.cs:11-111): an ActionModalPopup titled
    // "Use This Photo" with a close button that returns Cancel, an intro line, and four choice cards.
    private static Element IntentPopup(TaskCompletionSource<PhotoIntentChoice> intent)
    {
        Element intro = Ui.Label("photo.intent.intro", "I could not determine the next step. What do you want to create?", 14,
                color: Color.FromHex("#C5BFBB"))
            .FixedSize(horizontal: false, vertical: true)
            .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading)
            .Padding(new EdgeInsets(0, 0, 8, 0));
        Element choices = new VStack("photo.intent.choices")
        {
            Spacing = 8,
            Children =
            [
                intro,
                Choice("photo.intent.coffee", "Add coffee", "Fill a new bean and bag card from the image", () => intent.TrySetResult(PhotoIntentChoice.Coffee)),
                Choice("photo.intent.profile", "Create profile", "Use the image as a new profile photo", () => intent.TrySetResult(PhotoIntentChoice.Profile)),
                Choice("photo.intent.room", "Count people", "Calculate coffee needs for a room or group", () => intent.TrySetResult(PhotoIntentChoice.Room)),
                Choice("photo.intent.retake", "Take another photo", "Open the camera again", () => intent.TrySetResult(PhotoIntentChoice.Retake)),
            ],
        };
        // Released body: VerticalStackLayout Spacing 8, Padding (16,8) (PhotoIntentPopup.cs:24-28).
        choices = choices.Padding(new EdgeInsets(8, 16, 8, 16));
        return AppPopup.Card("photo.intent.popup", "Use This Photo", () => intent.TrySetResult(PhotoIntentChoice.Cancel), 16, choices);
    }

    // Released CreateChoice: Border Dark.SurfaceVariant, corner radius 16, MinHeight 64, Padding (16,8); title
    // ManropeSemibold 16 Dark.TextPrimary, description Manrope 12 Dark.TextSecondary (PhotoIntentPopup.cs:60-111).
    private static Element Choice(string key, string title, string description, Action action)
    {
        Element text = new VStack(key + ".text")
        {
            Spacing = 4,
            Alignment = HorizontalAlignment.Leading,
            Children =
            [
                Ui.Label(key + ".title", title, 16, bold: true, color: Color.FromHex("#F8F6F4")),
                Ui.Label(key + ".description", description, 12, color: Color.FromHex("#C5BFBB")).FixedSize(horizontal: false, vertical: true),
            ],
        };
        Element card = text.Padding(new EdgeInsets(8, 16, 8, 16))
            .Frame(maxWidth: double.PositiveInfinity, minHeight: 64, alignment: Alignment.Leading)
            .Background(Color.FromHex("#7D5A45"), Shape.RoundedRectangle(16))
            .ContentShape(Shape.Rectangle);
        Element button = new Button(key) { Action = action, Children = [card] };
        return button.ButtonStyle(PrimitiveButtonStyle.Plain)
            .AccessibilityLabel($"{title}. {description}")
            .AccessibilityIdentifier(key);
    }

    private static Element ProcessingOverlay() =>
        new VStack("photo.processing.card")
        {
            Spacing = 8,
            Children =
            [
                new Progress("photo.processing.indicator").Tint(Ui.TextPrimary),
                Ui.Label("photo.processing.title", "Reviewing photo", 16, bold: true),
                Ui.Label("photo.processing.detail", "Finding the best next step…", 14, color: Ui.TextSecondary),
            ],
        }
        .Padding(24)
        .Background(Shape.RoundedRectangle(12).Fill(Ui.Surface))
        .Padding(24)
        .Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity)
        .Background(Color.FromHex("#48362E").Opacity(0.72))
        .IgnoresSafeArea(SafeAreaRegions.Container, EdgeSet.All)
        .ContentShape(Shape.Rectangle)
        .OnTapGesture(() => { })
        .AccessibilityIdentifier("PhotoProcessingOverlay");
}
