using UIKit;

namespace BaristaNotes.SwiftUI;

// The native photo, camera and voice services present UIKit controllers. They need the topmost
// controller of the key window as the presenter.
internal static class Presenter
{
    public static UIViewController? Top()
    {
        var window = UIApplication.SharedApplication.ConnectedScenes
            .OfType<UIWindowScene>()
            .Where(s => s.ActivationState == UISceneActivationState.ForegroundActive)
            .SelectMany(s => s.Windows)
            .FirstOrDefault(w => w.IsKeyWindow);
        var top = window?.RootViewController;
        while (top?.PresentedViewController is { IsBeingDismissed: false } presented)
            top = presented;
        return top;
    }
}
