using BaristaNotes.Core.Services;
using BaristaNotes.Core.Services.DTOs;
using CoreFoundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

// Profile list. Port of Pages/UserProfileManagementPage.cs.
internal sealed class ProfilesScreen(ServiceProvider services, Action<string> navigate, Action<int?> openDetail) : Component
{
    private readonly ILogger<ProfilesScreen> _logger = services.GetRequiredService<ILogger<ProfilesScreen>>();
    private IReadOnlyList<UserProfileDto> _items = [];
    private IReadOnlyDictionary<int, byte[]> _photos = new Dictionary<int, byte[]>();
    private bool _loading = true;
    private readonly ToastState _toast = new();

    public void ShowToast(string message) => SetState(() => _toast.Show(message, "checkmark.circle", 3));

    protected override Element Body() => new AppToast("profiles.toast")
    {
        ToastId = _toast.Id,
        Message = _toast.Message,
        IsPresented = _toast.Shown,
        Symbol = _toast.Symbol,
        Duration = _toast.Duration,
        Dismissed = _toast.DismissFor(SetState),
        Children =
        [
            Ui.Page("profiles.page",
                Ui.HeaderTile("profiles.header", "Profiles", _items.Count == 1 ? "1 profile" : $"{_items.Count} profiles"),
                Content(),
                Ui.NavRow("profiles.nav",
                    Ui.NavTile("profiles.nav.drink", Ui.GlyphCoffee, "New drink", () => navigate("drink.new")),
                    Ui.NavTile("profiles.nav.feed", Ui.GlyphFeed, "Activity", () => navigate("activity")),
                    Ui.NavTile("profiles.nav.settings", Ui.GlyphSettings, "Settings", () => navigate("settings")),
                    Ui.NavTile("profiles.nav.add", Ui.GlyphAdd, "Add profile", () => openDetail(null), inverted: true)))
                .IgnoresSafeArea(SafeAreaRegions.Container, EdgeSet.Bottom),
        ],
    };

    private Element Content()
    {
        if (_loading)
            return new Progress("profiles.loading");
        if (_items.Count == 0)
            return Ui.EmptyState("profiles.empty", "No profiles", "Add household members or coffee personas");
        return Ui.TileScroll("profiles.list", _items.Select(p =>
            Ui.TwoLine($"profiles.row.{p.Id}", "Member", p.Name, 20,
                Ui.Glyph($"profiles.row.{p.Id}.chevron", Ui.GlyphChevron, 24),
                () => openDetail(p.Id),
                leading: Avatar($"profiles.row.{p.Id}.avatar", 48, _photos.GetValueOrDefault(p.Id)), spacing: 12)), outlineFill: true)
            .Frame(maxHeight: double.PositiveInfinity, alignment: Alignment.Top);
    }

    // Released CircularAvatar: the photo (aspect fill), or a person glyph, in a light grey circle.
    public static Element Avatar(string key, double size, byte[]? photo = null) =>
        (photo is null
            ? (Element)Ui.Glyph(key + ".glyph", Ui.GlyphPerson, size * 0.5, Color.FromHex("#808080"))
            : new ByteImage(key + ".image") { Data = photo, ContentMode = "fill", Width = size, Height = size })
            .Frame(width: size, height: size)
            .Background(Color.FromHex("#D3D3D3").Opacity(0.3), Shape.Circle)
            .ClipShape(Shape.Circle)
            .Overlay(Shape.Circle.StrokeBorder(Color.FromHex("#D3D3D3"), 2), Alignment.Center)
            .Padding(8);

    public void Load() => _ = LoadAsync();

    private async Task LoadAsync()
    {
        IReadOnlyList<UserProfileDto> items = _items;
        var photos = _photos;
        try
        {
            await using var scope = services.CreateAsyncScope();
            items = (await scope.ServiceProvider.GetRequiredService<IUserProfileService>().GetAllProfilesAsync()).ToList();
            photos = ReadPhotos(scope.ServiceProvider.GetRequiredService<IImageProcessingService>(), items);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load profiles");
        }
        DispatchQueue.MainQueue.DispatchAsync(() => SetState(() => { _items = items; _photos = photos; _loading = false; }));
    }

    // Released list: CircularAvatar(GetImagePath(AvatarPath)) when ImageExists(AvatarPath).
    private Dictionary<int, byte[]> ReadPhotos(IImageProcessingService images, IEnumerable<UserProfileDto> items)
    {
        var photos = new Dictionary<int, byte[]>();
        foreach (var p in items)
        {
            if (string.IsNullOrEmpty(p.AvatarPath) || !images.ImageExists(p.AvatarPath))
                continue;
            try
            {
                photos[p.Id] = File.ReadAllBytes(images.GetImagePath(p.AvatarPath));
            }
            catch (IOException ex)
            {
                _logger.LogWarning(ex, "Failed to read the photo for profile {ProfileId}", p.Id);
            }
        }
        return photos;
    }
}
