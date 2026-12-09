using BaristaNotes.Core.Models.Enums;
using BaristaNotes.Core.Services;
using BaristaNotes.Core.Services.DTOs;
using BaristaNotes.Core.Services.Workflows;
using CoreFoundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

// Add or edit one bag of a bean. Port of Pages/BagDetailPage.cs.
internal sealed class BagDetailScreen(ServiceProvider services, Action<string?> close) : Component
{
    private readonly ILogger<BagDetailScreen> _logger = services.GetRequiredService<ILogger<BagDetailScreen>>();
    private BagDraft _draft = new();
    private int _shotCount;
    private RatingAggregateDto? _rating;
    private bool _loading;
    private bool _saving;
    private bool _confirmDelete;
    private string? _error;
    private int _generation;

    public void Open(int beanId, string beanName, int? bagId)
    {
        SetState(() =>
        {
            _generation++;
            _draft = new BagDraft { BeanId = beanId, BeanName = beanName, BagId = bagId, RoastDate = DateTime.Today };
            _shotCount = 0;
            _rating = null;
            _error = null;
            _saving = false;
            _confirmDelete = false;
            _loading = bagId is > 0;
        });
        if (_loading)
            _ = LoadAsync(bagId!.Value, beanName, _generation);
    }

    protected override Element Body()
    {
        var editing = _draft.IsEditing;
        var title = _draft.BeanName.Length > 0 ? _draft.BeanName : "Bag";
        Element body = _loading ? new Progress("bag.detail.loading") : Ui.TileScroll("bag.detail.body", Tiles());
        Element[] actions = editing
            ?
            [
                Ui.ActionTile("bag.detail.cancel", "CANCEL", () => close(null)),
                Ui.ActionTile("bag.detail.delete", "DELETE", () => SetState(() => _confirmDelete = true), danger: true),
                Ui.ActionTile("bag.detail.save", _saving ? "SAVING…" : "SAVE", Save, inverted: true),
            ]
            :
            [
                Ui.ActionTile("bag.detail.cancel", "CANCEL", () => close(null)),
                Ui.ActionTile("bag.detail.save", _saving ? "SAVING…" : "ADD", Save, inverted: true),
            ];
        return new Alert("bag.detail.delete.alert")
        {
            Title = "Delete Bag?",
            Message = $"Are you sure you want to delete this bag? This will also delete all {_shotCount} associated shot records. This action cannot be undone.",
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
                Ui.Page("bag.detail.page",
                    Ui.HeaderTile("bag.detail.header", editing ? "Edit bag" : "New bag", title, Ui.HeaderTitleSize(title)),
                    body,
                    Ui.NavRow("bag.detail.actions", actions), sideOutline: false)
                .IgnoresSafeArea(SafeAreaRegions.Container, EdgeSet.Bottom),
            ],
        };
    }

    private IEnumerable<Element> Tiles()
    {
        // A focused field commits its text through Changed when it leaves the screen. Bind to this draft so that
        // a late commit cannot write into the next draft after Open().
        var draft = _draft;
        yield return RoastDateTile();
        yield return Ui.NotesTile("bag.detail.notes", "Notes", _draft.Notes, "From Trader Joe's, gift from friend…", text => SetState(() => draft.Notes = text),
            editorHeight: 100, minHeight: 150);
        // The released body grid keeps rows 2-5 when they are empty (EmptyTile, zero height). Its RowSpacing(1) still
        // draws a divider for each one, so the dividers stack into one wider outline band. Zero-height tiles do the same here.
        if (!_draft.IsEditing)
        {
            for (var row = 2; row <= 4; row++)
                yield return EmptyTile($"bag.detail.empty{row}");
        }
        else
        {
            yield return Ui.TwoLine("bag.detail.status", "Status", _draft.IsComplete ? "COMPLETE" : "ACTIVE", 22,
                InvertedChip("bag.detail.status.toggle", _draft.IsComplete ? "REACTIVATE" : "MARK COMPLETE", ToggleStatus), () => { }, minHeight: 100);
            yield return Ui.TwoLine("bag.detail.stats", "Shots logged", _shotCount.ToString(), 28, new Spacer("bag.detail.stats.none"), () => { }, minHeight: 100);
            yield return new VStack("bag.detail.ratings")
            {
                Alignment = HorizontalAlignment.Leading,
                Spacing = 8,
                Children =
                [
                    Ui.Caps("bag.detail.ratings.label", "Ratings"),
                    _rating is { HasRatings: true } rating
                        ? Ui.Label("bag.detail.ratings.avg", $"{rating.FormattedAverage}  ({rating.RatedShots} rated)", 18, bold: true)
                        : Ui.Label("bag.detail.ratings.none", "No ratings yet", 16, color: Ui.TextSecondary),
                ]
            }.Padding(new EdgeInsets(14, 16, 14, 16)).Frame(maxWidth: double.PositiveInfinity, minHeight: 90, alignment: Alignment.TopLeading).Background(Ui.Surface);
        }
        yield return _error is not null ? Ui.ErrorTile("bag.detail.error", _error) : EmptyTile("bag.detail.empty5");
    }

    private static Element EmptyTile(string key) => new Spacer(key).Frame(height: 0);

    // Next has no DatePicker, so the app steps the roast date by one day. The released page uses a DatePicker
    // with MaximumDate = today; the + step stops at today for the same rule.
    private Element RoastDateTile()
    {
        var canForward = _draft.RoastDate.Date < DateTime.Today;
        return new VStack("bag.detail.roast")
        {
            Alignment = HorizontalAlignment.Leading,
            Spacing = 8,
            Children =
            [
                Ui.Caps("bag.detail.roast.label", "Roast date"),
                new HStack("bag.detail.roast.row")
                {
                    Spacing = 8,
                    Children =
                    [
                        Ui.Label("bag.detail.roast.value", _draft.RoastDate.ToString("MMM dd, yyyy"), 20, bold: true),
                        new Spacer("bag.detail.roast.spacer"),
                        InvertedChip("bag.detail.roast.back", "− DAY", () => SetState(() => _draft.RoastDate = _draft.RoastDate.AddDays(-1))),
                        InvertedChip("bag.detail.roast.forward", "+ DAY", () =>
                        {
                            if (canForward)
                                SetState(() => _draft.RoastDate = _draft.RoastDate.AddDays(1));
                        }),
                    ]
                },
            ]
        }.Padding(new EdgeInsets(14, 16, 14, 16)).Frame(maxWidth: double.PositiveInfinity, minHeight: 90, alignment: Alignment.TopLeading).Background(Ui.Surface);
    }

    private static Element InvertedChip(string key, string label, Action tap) =>
        new Button(key)
        {
            AccessibilityText = label,
            Action = tap,
            Children =
            [
                Ui.Label($"{key}.text", label, 11, bold: true, color: Ui.Surface).Tracking(1.5)
                    .Padding(new EdgeInsets(10, 14, 10, 14))
                    .Frame(minHeight: 44)
                    .Background(Ui.TextPrimary)
                    .ContentShape(Shape.Rectangle)
            ]
        }.ButtonStyle(PrimitiveButtonStyle.Plain);

    private void Save()
    {
        if (_saving)
            return;
        if (_draft.GetValidationError(DateTime.Now) is { } error)
        {
            SetState(() => _error = error);
            return;
        }
        SetState(() => { _saving = true; _error = null; });
        _ = SaveAsync(_generation);
    }

    private async Task SaveAsync(int generation)
    {
        var editing = _draft.IsEditing;
        string? error = null;
        try
        {
            await using var scope = services.CreateAsyncScope();
            var result = await scope.ServiceProvider.GetRequiredService<BagWorkflow>().SaveAsync(_draft);
            if (!result.Success)
                error = result.ErrorMessage ?? "Failed to save bag";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save bag");
            error = $"Failed to save bag: {ex.Message}";
        }
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (generation != _generation)
                return;
            if (error is null)
                close(editing ? "Bag updated" : $"Bag added for {_draft.BeanName}");
            else
                SetState(() => { _saving = false; _error = error; });
        });
    }

    private void ToggleStatus() => _ = ToggleStatusAsync(_generation);

    private async Task ToggleStatusAsync(int generation)
    {
        var id = _draft.BagId!.Value;
        var complete = !_draft.IsComplete;
        string? error = null;
        try
        {
            await using var scope = services.CreateAsyncScope();
            var bags = scope.ServiceProvider.GetRequiredService<IBagService>();
            if (complete)
                await bags.MarkBagCompleteAsync(id);
            else
                await bags.ReactivateBagAsync(id);
            // Released BagDetailPage.cs:178: the drink Bag picker reloads with no restart.
            services.GetRequiredService<IDataChangeNotifier>().NotifyDataChanged(DataChangeType.BagUpdated, id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to change status of bag {BagId}", id);
            error = $"Failed to update bag status: {ex.Message}";
        }
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (generation != _generation)
                return;
            SetState(() =>
            {
                if (error is null)
                    _draft.IsComplete = complete;
                _error = error;
            });
        });
    }

    private async Task DeleteAsync()
    {
        var id = _draft.BagId!.Value;
        string? error = null;
        try
        {
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<BagWorkflow>().DeleteAsync(id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete bag {BagId}", id);
            error = $"Failed to delete bag: {ex.Message}";
        }
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (error is null)
                close("Bag deleted");
            else
                SetState(() => _error = error);
        });
    }

    private async Task LoadAsync(int bagId, string beanName, int generation)
    {
        string? error = null;
        var draft = new BagDraft { BagId = bagId, BeanName = beanName };
        var shots = 0;
        RatingAggregateDto? rating = null;
        try
        {
            await using var scope = services.CreateAsyncScope();
            var bag = await scope.ServiceProvider.GetRequiredService<IBagService>().GetBagByIdAsync(bagId);
            if (bag is null)
                error = "Bag not found";
            else
            {
                draft.ApplyLoadedData(bag, beanName);
                shots = bag.ShotRecords?.Count ?? 0;
                rating = await scope.ServiceProvider.GetRequiredService<IRatingService>().GetBagRatingAsync(bagId);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load bag {BagId}", bagId);
            error = $"Failed to load bag: {ex.Message}";
        }
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (generation != _generation)
                return;
            SetState(() => { _draft = draft; _shotCount = shots; _rating = rating; _error = error; _loading = false; });
        });
    }
}
