using BaristaNotes.Core.Services;
using BaristaNotes.Core.Services.Workflows;
using BaristaNotes.Native.iOS;
using CoreFoundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

// Add or edit one profile. Port of Pages/ProfileFormPage.cs.
internal sealed class ProfileDetailScreen(ServiceProvider services, Action<string?> close) : Component
{
    private const int ContextLimit = 2000;
    private readonly ILogger<ProfileDetailScreen> _logger = services.GetRequiredService<ILogger<ProfileDetailScreen>>();
    private ProfileDraft _draft = new();
    private bool _loading;
    private bool _saving;
    private bool _confirmDelete;
    private string? _error;
    private int _generation;
    private byte[]? _photo;
    private bool _photoBusy;
    private string? _photoError;
    private CancellationTokenSource? _photoCancel;

    public void Open(int? id)
    {
        SetState(() =>
        {
            _generation++;
            _photoCancel?.Cancel();
            _photoCancel = null;
            _photo = null;
            _photoBusy = false;
            _photoError = null;
            _draft = new ProfileDraft { ProfileId = id };
            _error = null;
            _saving = false;
            _confirmDelete = false;
            _loading = id is > 0;
        });
        if (_loading)
            _ = LoadAsync(id!.Value, _generation);
    }

    protected override Element Body()
    {
        var editing = _draft.IsEditing;
        var title = editing ? (string.IsNullOrEmpty(_draft.Name) ? "Loading…" : _draft.Name) : "Add profile";
        Element body = _loading
            ? new Progress("profile.detail.loading")
            : Ui.TileScroll("profile.detail.body", Fields());
        Element[] actions = editing
            ?
            [
                Ui.ActionTile("profile.detail.cancel", "CANCEL", () => close(null)),
                Ui.ActionTile("profile.detail.delete", "DELETE", () => SetState(() => _confirmDelete = true), danger: true),
                Ui.ActionTile("profile.detail.save", _saving ? "SAVING…" : "SAVE", Save, inverted: true),
            ]
            :
            [
                Ui.ActionTile("profile.detail.cancel", "CANCEL", () => close(null)),
                Ui.ActionTile("profile.detail.save", _saving ? "SAVING…" : "ADD", Save, inverted: true),
            ];
        return new Alert("profile.detail.delete.confirm")
        {
            Title = "Delete Profile?",
            Message = $"Are you sure you want to delete '{_draft.Name}'? This action cannot be undone.",
            IsPresented = _confirmDelete,
            Actions =
            [
                new DialogAction { Identifier = "delete", Title = "Delete", Role = "destructive" },
                new DialogAction { Identifier = "cancel", Title = "Cancel", Role = "cancel" },
            ],
            Selected = id => { SetState(() => _confirmDelete = false); if (id == "delete") _ = DeleteAsync(); },
            Dismissed = _ => SetState(() => _confirmDelete = false),
            Children =
            [
                Ui.Page("profile.detail.page",
                    Ui.HeaderTile("profile.detail.header", editing ? "Edit profile" : "New profile", title, Ui.HeaderTitleSize(title)),
                    body,
                    Ui.NavRow("profile.detail.actions", actions), sideOutline: false)
                .IgnoresSafeArea(SafeAreaRegions.Container, EdgeSet.Bottom),
            ],
        };
    }

    private IEnumerable<Element> Fields()
    {
        // A focused field commits its text through Changed when it leaves the screen. Bind to this draft so that
        // a late commit cannot write into the next draft after Open().
        var draft = _draft;
        yield return Ui.FieldTile("profile.detail.name", "Name", _draft.Name, "Profile name", text => SetState(() => draft.Name = text));
        yield return PhotoTile();
        yield return ContextTile();
        // Released row 3 is a zero-height Border when there is no error; it still adds a RowSpacing divider.
        yield return _error is not null
            ? Ui.ErrorTile("profile.detail.error", _error)
            : new Spacer("profile.detail.empty3").Frame(height: 0);
    }

    // Released PhotoTile: a hint before the first save, the ProfileImagePicker after it.
    private Element PhotoTile() =>
        new VStack("profile.detail.photo")
        {
            Alignment = HorizontalAlignment.Leading,
            Spacing = 10,
            Children =
            [
                Ui.Caps("profile.detail.photo.label", "Photo"),
                _draft.IsEditing
                    ? ImagePicker()
                    : Ui.Label("profile.detail.photo.hint", "Save the profile first to add a photo", 14, color: Ui.TextSecondary),
            ]
        }
        .Padding(new EdgeInsets(14, 16, 14, 16))
        .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.TopLeading)
        .Background(Ui.Surface);

    // Released Components/ProfileImagePicker.cs: avatar 120, then Change Photo and Remove, then progress and error.
    private Element ImagePicker()
    {
        var buttons = new List<Element> { PhotoButton("profile.detail.photo.change", "Change Photo", ChangePhoto) };
        if (_photo is not null)
            buttons.Add(PhotoButton("profile.detail.photo.remove", "Remove", RemovePhoto));
        var children = new List<Element>
        {
            ProfilesScreen.Avatar("profile.detail.photo.avatar", 120, _photo),
            new HStack("profile.detail.photo.buttons") { Spacing = 10, Children = [.. buttons] },
        };
        if (_photoBusy)
            children.Add(new Progress("profile.detail.photo.loading"));
        if (_photoError is not null)
            children.Add(Ui.Label("profile.detail.photo.error", _photoError, 14, color: Color.FromHex("#FF0000")));
        return new VStack("profile.detail.photo.picker") { Spacing = 10, Children = [.. children] }
            .Frame(maxWidth: double.PositiveInfinity);
    }

    // Released default Button style: Primary fill, OnPrimary Manrope 14, corner radius 8, padding 14,10, height 44.
    private Element PhotoButton(string key, string title, Action action) =>
        new Button(key)
        {
            Action = action,
            Children =
            [
                Ui.Label(key + ".text", title, 14, color: Color.FromHex("#F8F6F4"))
                    .Padding(new EdgeInsets(10, 14, 10, 14))
                    .Frame(minHeight: 44)
                    .Background(Ui.Accent, Shape.RoundedRectangle(8))
            ]
        }.ButtonStyle(PrimitiveButtonStyle.Plain);

    private void ChangePhoto()
    {
        if (_photoBusy || _draft.ProfileId is not int id)
            return;
        var presenter = Presenter.Top();
        if (presenter is null)
        {
            SetState(() => _photoError = "Failed to update image");
            return;
        }
        var cancel = new CancellationTokenSource();
        _photoCancel = cancel;
        SetState(() => { _photoBusy = true; _photoError = null; });
        _ = ChangePhotoAsync(id, presenter, _generation, cancel.Token);
    }

    private async Task ChangePhotoAsync(int id, UIKit.UIViewController presenter, int generation, CancellationToken token)
    {
        byte[]? photo = null;
        string? error = null;
        var cancelled = false;
        try
        {
            await using var scope = services.CreateAsyncScope();
            var provider = scope.ServiceProvider;
            var picker = new NativePhotoLibraryPicker(
                provider.GetRequiredService<ILogger<NativePhotoLibraryPicker>>(),
                provider.GetRequiredService<IImageProcessingService>());
            using var stream = await picker.PickAsync(presenter, token);
            if (stream is null)
            {
                cancelled = true;
            }
            else
            {
                var profiles = provider.GetRequiredService<IUserProfileService>();
                var result = await profiles.UpdateProfileImageAsync(id, stream);
                if (result.Success)
                    photo = await ReadPhotoAsync(profiles, id);
                else
                    error = result.ErrorMessage;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to update profile image for profile {ProfileId}", id);
            error = "Failed to update image";
        }
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (generation != _generation)
                return;
            SetState(() =>
            {
                _photoBusy = false;
                _photoError = error;
                if (!cancelled && error is null)
                    _photo = photo;
            });
        });
    }

    private void RemovePhoto()
    {
        if (_photoBusy || _draft.ProfileId is not int id)
            return;
        SetState(() => { _photoBusy = true; _photoError = null; });
        _ = RemovePhotoAsync(id, _generation);
    }

    private async Task RemovePhotoAsync(int id, int generation)
    {
        bool removed = false;
        string? error = null;
        try
        {
            await using var scope = services.CreateAsyncScope();
            removed = await scope.ServiceProvider.GetRequiredService<IUserProfileService>().RemoveProfileImageAsync(id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to remove profile image for profile {ProfileId}", id);
            error = "Failed to remove image";
        }
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (generation != _generation)
                return;
            SetState(() =>
            {
                _photoBusy = false;
                _photoError = error;
                if (removed)
                    _photo = null;
            });
        });
    }

    // As in the released avatar, an unreadable photo file shows no image; it is not a load or update error.
    private async Task<byte[]?> ReadPhotoAsync(IUserProfileService profiles, int id)
    {
        try
        {
            return await profiles.GetProfileImagePathAsync(id) is { } path && File.Exists(path)
                ? await File.ReadAllBytesAsync(path)
                : null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to read photo for profile {ProfileId}", id);
            return null;
        }
    }

    private Element ContextTile()
    {
        var draft = _draft;
        var count = (_draft.Context ?? "").Length;
        return new VStack("profile.detail.context")
        {
            Alignment = HorizontalAlignment.Leading,
            Spacing = 8,
            Children =
            [
                Ui.Caps("profile.detail.context.label", "About this person"),
                Ui.Label("profile.detail.context.help", "Preferences, history, notes the assistant can read and learn from.", 12, color: Ui.TextSecondary),
                new TextEditor("profile.detail.context.input")
                {
                    Value = _draft.Context ?? "",
                    Placeholder = "e.g. Likes single-origin pour overs in the morning. Sensitive to bitter notes.",
                    PlaceholderColorLight = "#7C706780",
                    PlaceholderColorDark = "#C5BFBB80",
                    MinHeight = 140,
                    HidesBackground = true,
                    Changed = text => SetState(() => draft.Context = text),
                }.Font(Font.Custom(Ui.Regular, 15)).ForegroundStyle(Ui.TextPrimary).Frame(height: 140),
                Ui.Label("profile.detail.context.count", $"{count}/{ContextLimit}", 11, color: count > ContextLimit ? Ui.Error : Ui.TextSecondary)
                    .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Trailing),
            ]
        }
        .Padding(new EdgeInsets(14, 16, 14, 16))
        .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.TopLeading)
        .Background(Ui.Surface);
    }

    private void Save()
    {
        if (_saving)
            return;
        if (_draft.ValidationError is { } error)
        {
            SetState(() => _error = error);
            return;
        }
        SetState(() => { _saving = true; _error = null; });
        _ = SaveAsync(_generation);
    }

    private async Task SaveAsync(int generation)
    {
        var message = $"Profile '{_draft.Name}' saved";
        string? error = null;
        try
        {
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ProfileWorkflow>().SaveDetailsAsync(_draft);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save profile");
            error = $"Failed to save: {ex.Message}";
        }
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (generation != _generation)
                return;
            if (error is null)
                close(message);
            else
                SetState(() => { _saving = false; _error = error; });
        });
    }

    private async Task DeleteAsync()
    {
        var id = _draft.ProfileId!.Value;
        var name = _draft.Name;
        string? error = null;
        try
        {
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ProfileWorkflow>().DeleteAsync(id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete profile {ProfileId}", id);
            error = $"Failed to delete: {ex.Message}";
        }
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (error is null)
                close($"Profile '{name}' deleted");
            else
                SetState(() => _error = error);
        });
    }

    private async Task LoadAsync(int id, int generation)
    {
        string? error = null;
        var draft = new ProfileDraft { ProfileId = id };
        byte[]? photo = null;
        try
        {
            await using var scope = services.CreateAsyncScope();
            var profiles = scope.ServiceProvider.GetRequiredService<IUserProfileService>();
            var profile = await profiles.GetProfileByIdAsync(id);
            if (profile is null)
                error = "Profile not found";
            else
            {
                draft.ApplyLoadedData(profile);
                photo = await ReadPhotoAsync(profiles, id);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load profile {ProfileId}", id);
            error = $"Failed to load profile: {ex.Message}";
        }
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (generation != _generation)
                return;
            SetState(() => { _draft = draft; _photo = photo; _error = error; _loading = false; });
        });
    }
}
