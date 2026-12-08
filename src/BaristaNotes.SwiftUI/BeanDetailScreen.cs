using BaristaNotes.Core.Services;
using BaristaNotes.Core.Services.DTOs;
using BaristaNotes.Core.Services.Workflows;
using CoreFoundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

// Add or edit one bean, with its ratings, recipes, bags, and shot history. Port of Pages/BeanDetailPage.cs.
internal sealed class BeanDetailScreen(
    ServiceProvider services,
    Action<string?> close,
    Action<int, string, int?> openBag,
    Action<int> openShot) : Component
{
    private readonly ILogger<BeanDetailScreen> _logger = services.GetRequiredService<ILogger<BeanDetailScreen>>();
    private BeanDraft _draft = new();
    private RatingAggregateDto? _rating;
    private IReadOnlyList<RecipeDto> _recipes = [];
    private IReadOnlyList<BagSummaryDto> _bags = [];
    private IReadOnlyList<ShotRecordDto> _shots = [];
    private bool _loading;
    private bool _saving;
    private bool _confirmDelete;
    private bool _refreshingRecipes;
    private string? _recipesError;
    private string? _error;
    private int _generation;
    private readonly ToastState _toast = new();

    public void ShowToast(string message) => SetState(() => _toast.Success(message));

    public void Open(int? id)
    {
        SetState(() =>
        {
            _generation++;
            _draft = new BeanDraft { BeanId = id };
            _rating = null;
            _recipes = [];
            _bags = [];
            _shots = [];
            _error = null;
            _saving = false;
            _confirmDelete = false;
            _refreshingRecipes = false;
            _recipesError = null;
            _loading = id is > 0;
        });
        if (_loading)
            _ = LoadAsync(id!.Value, _generation);
    }

    // Reload the bags after a bag write, without discarding unsaved bean edits.
    public void Refresh()
    {
        if (_draft.BeanId is int id)
            _ = LoadRelatedAsync(id, _generation);
    }

    protected override Element Body()
    {
        var editing = _draft.IsEditing;
        var title = editing ? (string.IsNullOrEmpty(_draft.Name) ? "Loading…" : _draft.Name) : "Add bean";
        Element body = _loading ? new Progress("bean.detail.loading") : Ui.TileScroll("bean.detail.body", Tiles());
        Element[] actions = editing
            ?
            [
                Ui.ActionTile("bean.detail.cancel", "CANCEL", () => close(null)),
                Ui.ActionTile("bean.detail.delete", "DELETE", () => SetState(() => _confirmDelete = true), danger: true),
                Ui.ActionTile("bean.detail.save", _saving ? "SAVING…" : "SAVE", Save, inverted: true),
            ]
            :
            [
                Ui.ActionTile("bean.detail.cancel", "CANCEL", () => close(null)),
                Ui.ActionTile("bean.detail.save", _saving ? "SAVING…" : "ADD", Save, inverted: true),
            ];
        return ((Element)new AppToast("bean.detail.toast")
        {
            ToastId = _toast.Id,
            Message = _toast.Message,
            IsPresented = _toast.Shown,
            Kind = _toast.Kind,
            Dismissed = _toast.DismissFor(SetState),
            Children = [Page(editing, title, body, actions)],
        })
        .ToolbarVisibility(Visibility.Hidden, ToolbarPlacement.NavigationBar);
    }

    private Element Page(bool editing, string title, Element body, Element[] actions) =>
        new Alert("bean.detail.delete.alert")
        {
            Title = "Delete Bean?",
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
                Ui.Page("bean.detail.page",
                    Ui.HeaderTile("bean.detail.header", editing ? "Edit bean" : "New bean", title, Ui.HeaderTitleSize(title)),
                    body,
                    Ui.NavRow("bean.detail.actions", actions), sideOutline: false)
                // Released BottomNavRow sets SafeAreaEdges None, so the row reaches the screen bottom.
                .IgnoresSafeArea(SafeAreaRegions.Container, EdgeSet.Bottom),
            ],
        };

    private IEnumerable<Element> Tiles()
    {
        // A focused field commits its text through Changed when it leaves the screen. Bind to this draft so that
        // a late commit cannot write into the next draft after Open().
        var draft = _draft;
        yield return Ui.FieldTile("bean.detail.name", "Name", _draft.Name, "Bean name (required)", text => SetState(() => draft.Name = text));
        yield return Ui.FieldTile("bean.detail.roaster", "Roaster", _draft.Roaster, "Roaster name", text => SetState(() => draft.Roaster = text), size: 18, minHeight: 90);
        yield return Ui.FieldTile("bean.detail.origin", "Origin", _draft.Origin, "Country or region", text => SetState(() => draft.Origin = text), size: 18, minHeight: 90);
        yield return Ui.FieldTile("bean.detail.url", "Roaster URL", _draft.RoasterUrl, "https://… (where to reorder these beans)", text => SetState(() => draft.RoasterUrl = text), size: 18, minHeight: 90);
        yield return Ui.NotesTile("bean.detail.notes", "Notes", _draft.Notes, "Tasting notes, processing method…", text => SetState(() => draft.Notes = text),
            editorHeight: 100, minHeight: 150);
        if (!_draft.IsEditing)
        {
            if (_error is not null)
                yield return Ui.ErrorTile("bean.detail.error", _error);
            yield break;
        }
        yield return Section("bean.detail.ratings", "Ratings", null,
            _rating is { HasRatings: true } rating
                ? [Ui.Label("bean.detail.ratings.avg", rating.FormattedAverage, 22, bold: true),
                   Ui.Label("bean.detail.ratings.count", $"{rating.RatedShots} of {rating.TotalShots} shots rated", 14, color: Ui.TextSecondary)]
                : [Ui.Label("bean.detail.ratings.none", "No ratings yet", 16, color: Ui.TextSecondary)], minHeight: 80);
        yield return Section("bean.detail.recipes", "Recipes", RecipesAction(), RecipesContent().ToArray());
        yield return Section("bean.detail.bags", "Bags",
            Chip("bean.detail.bags.add", "+ BAG", () => openBag(_draft.BeanId!.Value, _draft.Name, null)),
            _bags.Count == 0
                ? [Ui.Label("bean.detail.bags.none", "No bags added yet", 16, color: Ui.TextSecondary)]
                : _bags.Select(BagRow).ToArray());
        yield return Section("bean.detail.shots", "Shot history", null,
            _shots.Count == 0
                ? [Ui.Label("bean.detail.shots.none", "No shots recorded with this bean yet", 14, color: Ui.TextSecondary)]
                : _shots.Select(ShotRow).ToArray());
        // Released BeanDetailPage adds the error tile after the edit-mode sections.
        if (_error is not null)
            yield return Ui.ErrorTile("bean.detail.error", _error);
    }

    // Released sections: VStack spacing 10, padding 16/14; only Ratings has a minimum height (80).
    private static Element Section(string key, string label, Element? trailing, Element[] content, double minHeight = 0) =>
        new VStack(key)
        {
            Alignment = HorizontalAlignment.Leading,
            Spacing = 10,
            Children =
            [
                new HStack($"{key}.head")
                {
                    Children = [Ui.Caps($"{key}.label", label), new Spacer($"{key}.spacer"), .. trailing is null ? Array.Empty<Element>() : [trailing]]
                },
                .. content,
            ]
        }
        .Padding(new EdgeInsets(14, 16, 14, 16))
        .Frame(maxWidth: double.PositiveInfinity, minHeight: minHeight, alignment: Alignment.TopLeading)
        .Background(Ui.Surface);

    // Released MiniActionChip: a small inverted caps button in a section header.
    private static Element Chip(string key, string label, Action tap) =>
        new Button(key)
        {
            AccessibilityText = label,
            Action = tap,
            Children =
            [
                Ui.Label($"{key}.text", label, 11, bold: true, color: Ui.Surface).Tracking(1.5)
                    .Padding(new EdgeInsets(8, 12, 8, 12))
                    .Frame(minHeight: 32)
                    .Background(Ui.TextPrimary)
                    .ContentShape(Shape.Rectangle)
            ]
        }.ButtonStyle(PrimitiveButtonStyle.Plain);

    private Element BagRow(BagSummaryDto bag)
    {
        var key = $"bean.detail.bag.{bag.Id}";
        return new Button(key)
        {
            AccessibilityText = $"Bag roasted {bag.FormattedRoastDate}, {bag.StatusBadge}",
            Action = () => openBag(bag.BeanId, _draft.Name, bag.Id),
            Children =
            [
                new VStack($"{key}.body")
                {
                    Alignment = HorizontalAlignment.Leading,
                    Spacing = 4,
                    Children =
                    [
                        new HStack($"{key}.top")
                        {
                            Children =
                            [
                                Ui.Label($"{key}.date", $"Roasted {bag.FormattedRoastDate}", 16, bold: true),
                                new Spacer($"{key}.spacer"),
                                Ui.Caps($"{key}.status", bag.StatusBadge, 10, 1.5),
                            ]
                        },
                        .. string.IsNullOrWhiteSpace(bag.Notes) ? Array.Empty<Element>() : [Ui.Label($"{key}.notes", bag.Notes, 13, color: Ui.TextSecondary).LineLimit(2)],
                        new HStack($"{key}.stats")
                        {
                            Children =
                            [
                                Ui.Label($"{key}.shots", $"{bag.ShotCount} shots", 13, color: Ui.TextSecondary),
                                new Spacer($"{key}.stats.spacer"),
                                Ui.Label($"{key}.rating", bag.AverageRating.HasValue ? bag.FormattedRating : "no ratings", 13, color: Ui.TextSecondary),
                            ]
                        },
                    ]
                }
                .Padding(12)
                .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading)
                .Background(Ui.SurfaceVariant)
                .ContentShape(Shape.Rectangle)
            ]
        }.ButtonStyle(PrimitiveButtonStyle.Plain);
    }

    private Element ShotRow(ShotRecordDto shot)
    {
        var key = $"bean.detail.shot.{shot.Id}";
        var output = shot.ActualOutput is { } actual ? $"{actual:0.#}g" : $"{shot.ExpectedOutput:0.#}g";
        var time = shot.ActualTime is { } seconds ? $" in {seconds:0.#}s" : "";
        return new Button(key)
        {
            AccessibilityText = $"{shot.DrinkType} {shot.Timestamp:MMM d}",
            Action = () => openShot(shot.Id),
            Children =
            [
                new VStack($"{key}.body")
                {
                    Alignment = HorizontalAlignment.Leading,
                    Spacing = 4,
                    Children =
                    [
                        Ui.Caps($"{key}.when", shot.Timestamp.ToLocalTime().ToString("MMM d, h:mm tt"), 10, 1.5),
                        Ui.Label($"{key}.what", $"{shot.DrinkType}  {shot.DoseIn:0.#}g → {output}{time}", 16, bold: true).LineLimit(1),
                    ]
                }
                .Padding(12)
                .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading)
                .Background(Ui.SurfaceVariant)
                .ContentShape(Shape.Rectangle)
            ]
        }.ButtonStyle(PrimitiveButtonStyle.Plain);
    }

    // Released RecipesSection (BeanDetailPage.cs:736-795): FIND with no recipes, REFRESH otherwise, a spinner while refreshing.
    private Element RecipesAction() =>
        _refreshingRecipes
            ? new Progress("bean.detail.recipes.busy").Frame(width: 20, height: 20)
            : Chip("bean.detail.recipes.find", _recipes.Count == 0 ? "FIND" : "REFRESH", RefreshRecipes);

    private IEnumerable<Element> RecipesContent()
    {
        if (_recipesError is not null)
            yield return Ui.Label("bean.detail.recipes.error", _recipesError, 13, color: Ui.Error);
        if (!_refreshingRecipes && _recipes.Count == 0 && _recipesError is null)
        {
            yield return new VStack("bean.detail.recipes.empty")
            {
                Alignment = HorizontalAlignment.Leading,
                Spacing = 4,
                Children =
                [
                    Ui.Label("bean.detail.recipes.none", "No recipes yet.", 14),
                    Ui.Label("bean.detail.recipes.hint", "Tap REFRESH to look up brew guides.", 12, color: Ui.TextSecondary),
                ]
            };
        }
        foreach (var recipe in _recipes)
            yield return RecipeRow(recipe);
    }

    private void RefreshRecipes()
    {
        if (_refreshingRecipes || _draft.BeanId is not int id)
            return;
        SetState(() => { _refreshingRecipes = true; _recipesError = null; });
        _ = RefreshRecipesAsync(id, _generation);
    }

    // Released RefreshRecipesAsync (BeanDetailPage.cs:318-356): shared BeanService sourcing, then an info, success or error toast.
    private async Task RefreshRecipesAsync(int id, int generation)
    {
        IReadOnlyList<RecipeDto>? recipes = null;
        Exception? failure = null;
        try
        {
            await using var scope = services.CreateAsyncScope();
            recipes = await scope.ServiceProvider.GetRequiredService<IBeanService>().RefreshRecipesAsync(id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to refresh recipes for bean {BeanId}", id);
            failure = ex;
        }
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (generation != _generation)
                return;
            SetState(() =>
            {
                _refreshingRecipes = false;
                if (recipes is not null)
                {
                    _recipes = recipes;
                    if (recipes.Count == 0)
                        _toast.Info("No recipes found for this bean yet.");
                    else
                        _toast.Success($"Refreshed {recipes.Count} recipe(s).");
                }
                else
                {
                    _recipesError = $"Failed to refresh recipes: {failure?.Message}";
                    _toast.Error("Recipe refresh failed.");
                }
            });
        });
    }

    private static Element RecipeRow(RecipeDto recipe) =>
        new VStack($"bean.detail.recipe.{recipe.Id}")
        {
            Alignment = HorizontalAlignment.Leading,
            Spacing = 2,
            Children =
            [
                Ui.Caps($"bean.detail.recipe.{recipe.Id}.method", recipe.BrewMethod.ToString(), 10, 1.5),
                Ui.Label($"bean.detail.recipe.{recipe.Id}.title", recipe.Title ?? "Recipe", 16, bold: true).LineLimit(2),
            ]
        }.Padding(12).Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading).Background(Ui.SurfaceVariant);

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
        var name = _draft.Name;
        string? error = null;
        string? message = null;
        try
        {
            await using var scope = services.CreateAsyncScope();
            if (_draft.IsEditing)
            {
                await scope.ServiceProvider.GetRequiredService<BeanWorkflow>().UpdateAsync(_draft);
                message = $"Bean '{name}' updated";
            }
            else
            {
                var result = await scope.ServiceProvider.GetRequiredService<BeanCreationWorkflow>().CreateWithInitialBagAsync(_draft.ToCreateDto());
                if (result.Bean.Success)
                    message = $"Bean '{name}' created";
                else
                    error = result.Bean.ErrorMessage ?? "Failed to create bean";
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save bean");
            error = $"Failed to save bean: {ex.Message}";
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
        var id = _draft.BeanId!.Value;
        var name = _draft.Name;
        string? error = null;
        try
        {
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<BeanWorkflow>().DeleteAsync(id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete bean {BeanId}", id);
            error = $"Failed to delete bean: {ex.Message}";
        }
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (error is null)
                close($"Bean '{name}' deleted");
            else
                SetState(() => _error = error);
        });
    }

    private async Task LoadAsync(int id, int generation)
    {
        string? error = null;
        var draft = new BeanDraft { BeanId = id };
        RatingAggregateDto? rating = null;
        try
        {
            await using var scope = services.CreateAsyncScope();
            var bean = await scope.ServiceProvider.GetRequiredService<IBeanService>().GetBeanWithRatingsAsync(id);
            if (bean is null)
                error = "Bean not found";
            else
            {
                draft.ApplyLoadedData(bean);
                rating = bean.RatingAggregate;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load bean {BeanId}", id);
            error = $"Failed to load bean: {ex.Message}";
        }
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (generation != _generation)
                return;
            SetState(() => { _draft = draft; _rating = rating; _error = error; _loading = false; });
        });
        if (error is null)
            await LoadRelatedAsync(id, generation);
    }

    private async Task LoadRelatedAsync(int id, int generation)
    {
        IReadOnlyList<BagSummaryDto> bags = _bags;
        IReadOnlyList<ShotRecordDto> shots = _shots;
        IReadOnlyList<RecipeDto> recipes = _recipes;
        try
        {
            await using var scope = services.CreateAsyncScope();
            var provider = scope.ServiceProvider;
            bags = await provider.GetRequiredService<IBagService>().GetBagSummariesForBeanAsync(id, includeCompleted: true);
            shots = (await provider.GetRequiredService<IShotService>().GetShotHistoryByBeanAsync(id, 0, 20)).Items;
            recipes = await provider.GetRequiredService<IRecipeService>().GetRecipesForBeanAsync(id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load bags, shots, or recipes for bean {BeanId}", id);
        }
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (generation != _generation)
                return;
            SetState(() => { _bags = bags; _shots = shots; _recipes = recipes; });
        });
    }
}
