using BaristaNotes.Core.Services;
using BaristaNotes.Core.Services.Workflows;
using BaristaNotes.Native.iOS;
using Foundation;
using Microsoft.Extensions.Logging;
using UIKit;

namespace BaristaNotes.SwiftUI;

/// <summary>
/// The overlay state that the shared VoiceSessionWorkflow drives. The released VoiceOverlay draws on a
/// window overlay (Services/VoiceOverlay.cs); here the state only changes, and DrinkScreen draws it.
/// </summary>
internal sealed class NextVoiceOverlay : IOverlayService
{
    public bool IsVisible { get; private set; }
    public bool IsCollapsed { get; private set; }
    public bool IsMicPressed { get; private set; }
    public OverlayContent Content { get; private set; } = new("Ready", "", false, false, IsReady: true);

    /// <summary>Called after each state change, so the owner screen renders again.</summary>
    public Action? Changed { get; set; }

    public event EventHandler<bool>? VisibilityChanged;
    public event EventHandler? CloseRequested;
    public event EventHandler? ExpandRequested;
    public event EventHandler? MicPressStarted;
    public event EventHandler? MicPressEnded;

    // Released VoiceOverlay.Show (:165-175): visible, expanded, mic released.
    public void Show()
    {
        IsVisible = true;
        IsCollapsed = false;
        IsMicPressed = false;
        VisibilityChanged?.Invoke(this, true);
        Changed?.Invoke();
    }

    public void Hide()
    {
        IsVisible = false;
        IsCollapsed = false;
        IsMicPressed = false;
        VisibilityChanged?.Invoke(this, false);
        Changed?.Invoke();
    }

    public void Collapse()
    {
        IsCollapsed = true;
        Changed?.Invoke();
    }

    public void Expand()
    {
        IsCollapsed = false;
        Changed?.Invoke();
    }

    public void UpdateContent(OverlayContent content)
    {
        Content = content;
        if (!content.IsListening && !content.IsProcessing)
            IsMicPressed = false;
        Changed?.Invoke();
    }

    public void RequestClose() => CloseRequested?.Invoke(this, EventArgs.Empty);

    public void RequestExpand() => ExpandRequested?.Invoke(this, EventArgs.Empty);

    // Released non-iOS tap-toggle (VoiceOverlay.cs:116-134). The released iOS hold gesture
    // (UILongPressGestureRecognizer, :55-98) has no Next equivalent: see the D1-5 record.
    public void ToggleMic()
    {
        if (Content.IsProcessing)
            return;
        IsMicPressed = !IsMicPressed;
        Changed?.Invoke();
        (IsMicPressed ? MicPressStarted : MicPressEnded)?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>
/// App routes for the shared voice tools. Same role as the UIKit head NativeVoicePlatformActions, with the
/// Next page names and the same native camera service.
/// </summary>
internal sealed class NextVoicePlatformActions(INativePhotoCapture camera, ILogger<NextVoicePlatformActions> logger) : IVoicePlatformActions
{
    public Action<string>? Navigator { get; set; }

    public bool IsCaptureSupported => camera.CaptureSupported;

    public void Navigate(VoiceNavigationRequest request) => UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
    {
        var plan = VoiceRoutePlan.From(request);
        // Detail routes open their list page: the Next AppRoot opens details from the list screens only.
        var page = plan.Kind switch
        {
            VoiceRouteKind.Drink or VoiceRouteKind.Shot => "drink",
            VoiceRouteKind.History => "activity",
            VoiceRouteKind.Settings => "settings",
            VoiceRouteKind.Profiles or VoiceRouteKind.Profile => "profiles",
            VoiceRouteKind.Beans or VoiceRouteKind.Bean or VoiceRouteKind.Bag => "beans",
            VoiceRouteKind.Equipment or VoiceRouteKind.EquipmentDetail => "equipment",
            VoiceRouteKind.Ranges => "ranges",
            _ => "drink",
        };
        logger.LogInformation("Voice navigation {Route} opens page {Page}", request.Route, page);
        Navigator?.Invoke(page);
    });

    public Task<VoicePhoto?> CapturePhotoAsync(VoiceCaptureOptions options) => NativeUiThread.InvokeAsync(() =>
    {
        var presenter = Presenter.Top() ?? throw new InvalidOperationException("No camera presenter.");
        return camera.CaptureAsync(presenter,
            new NativePhotoRequest(options.Title, options.MaximumWidth, options.MaximumHeight, options.CompressionQuality));
    });

    public Task OpenBrowserAsync(Uri uri) => NativeUiThread.InvokeAsync(async () =>
    {
        if (!uri.IsAbsoluteUri || uri.Scheme is not ("https" or "http"))
            throw new ArgumentException("Only absolute web URLs are supported.", nameof(uri));
        var opened = await UIApplication.SharedApplication.OpenUrlAsync(new NSUrl(uri.AbsoluteUri), new UIApplicationOpenUrlOptions());
        if (!opened)
            throw new InvalidOperationException("The platform could not open the web address.");
        return true;
    });
}
