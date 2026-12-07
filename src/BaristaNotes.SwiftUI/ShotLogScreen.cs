using System.Globalization;
using BaristaNotes.Core.Models;
using BaristaNotes.Core.Services;
using BaristaNotes.Core.Services.DTOs;
using BaristaNotes.Core.Services.Exceptions;
using CoreFoundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

internal sealed class ShotLogScreen(ServiceProvider services) : Component
{
    private readonly ILogger<ShotLogScreen> _logger = services.GetRequiredService<ILogger<ShotLogScreen>>();
    private List<ShotRecordDto> _shots = [];
    private List<BagSummaryDto> _bags = [];
    private bool _busy = true;
    private bool _operationRunning;
    private bool _editing;
    private int? _shotId;
    private string _bagId = "";
    private string _drink = "Espresso";
    private string _dose = "18";
    private string _output = "36";
    private string _time = "28";
    private string _notes = "";
    private string _coffee = "";
    private string _error = "";

    // Palette values from BaristaNotes/Resources/Styles/AppColors.cs.
    private const string BackgroundLight = "#D2BCA5";
    private const string BackgroundDark = "#48362E";
    private const string Primary = "#86543F";

    protected override Element Body() => new Theme("coffee.theme")
    {
        TintLight = Primary,
        TintDark = "#FCEFE1",
        Children =
        [
            new NavigationStack("shot.navigation")
            {
                Children = [new Form("shot.form")
                {
                    Title = _editing ? (_shotId.HasValue ? "Edit shot" : "Add shot") : "Shot log",
                    BackgroundLight = BackgroundLight,
                    BackgroundDark = BackgroundDark,
                    ScrollDismissesKeyboard = "interactively",
                    Children = Content()
                }]
            }
        ]
    };

    private Element[] Content()
    {
        if (_busy)
            return [new Text("loading") { Value = "Loading..." }];
        var content = new List<Element>();
        if (_error.Length > 0)
            content.Add(new Text("error") { Value = _error });
        if (_editing)
        {
            content.Add(new Section("recipe")
            {
                Title = "Recipe",
                Children =
                [
                    new Picker("bag") { Title = "Coffee", Selection = _bagId,
                        Options = _bags.Select(b => new PickerOption { Value = b.Id.ToString(), Title = b.BeanName }).ToArray(),
                        Changed = value => _bagId = value },
                    Field("drink", "Drink", _drink, value => _drink = value),
                    Field("dose", "Dose (g)", _dose, value => _dose = value),
                    Field("output", "Output (g)", _output, value => _output = value),
                    Field("time", "Time (s)", _time, value => _time = value),
                    Field("notes", "Tasting notes", _notes, value => _notes = value)
                ]
            });
            content.Add(new Button("save") { Title = "Save shot", Action = () => _ = SaveAsync() });
            content.Add(new Button("cancel") { Title = "Cancel", Action = () => { _editing = false; _error = ""; } });
        }
        else
        {
            content.Add(new Text("subtitle") { Value = "BaristaNotes / SwiftUI Next" }.Font(Font.Caption));
            if (_bags.Count == 0)
            {
                content.Add(new Section("coffee.setup") { Title = "Add your first coffee", Children =
                [
                    Field("coffee.name", "Coffee name", _coffee, value => _coffee = value),
                    new Button("coffee.add") { Title = "Add coffee bag", Action = () => _ = AddCoffeeAsync() }
                ]});
            }
            else
                content.Add(new Button("add") { Title = "Add shot", SystemImage = "plus", Action = () => Edit(null) });
            content.Add(new Section("history") { Title = "Recent shots", Children = _shots.Count == 0
                ? [new Text("empty") { Value = "No shots yet. Add a coffee, then log a shot." }]
                : _shots.Select(shot => (Element)new Button($"shot.{shot.Id}")
                {
                    Action = () => Edit(shot),
                    Children = [new VStack($"shot.{shot.Id}.body")
                    {
                        Alignment = HorizontalAlignment.Leading,
                        Spacing = 8,
                        Children =
                        [
                            new Text($"shot.{shot.Id}.title") { Value = $"{shot.DrinkType} - {shot.Bean?.Name}" }.Font(Font.Headline),
                            new Text($"shot.{shot.Id}.recipe") { Value = $"{shot.DoseIn:0.#} g in / {shot.ActualOutput:0.#} g out / {shot.ActualTime:0.#} s" },
                            new Text($"shot.{shot.Id}.notes") { Value = shot.TastingNotes ?? "" }.Font(Font.Caption),
                            new Text($"shot.{shot.Id}.date") { Value = shot.Timestamp.ToString("g") }.Font(Font.Caption)
                        ]
                    }]
                }).ToArray() });
        }
        return content.ToArray();
    }

    private static Element Field(string key, string title, string value, Action<string> changed) =>
        new HStack($"{key}.row") { Children =
        [
            new Text($"{key}.label") { Value = title },
            new TextField(key) { Placeholder = title, Value = value, Changed = changed, AccessibilityText = title }
                .Frame(minHeight: 44)
        ]};

    private void Edit(ShotRecordDto? shot)
    {
        _shotId = shot?.Id;
        _bagId = (shot?.Bag?.Id ?? _bags[0].Id).ToString();
        _drink = shot?.DrinkType ?? "Espresso";
        _dose = (shot?.DoseIn ?? 18).ToString(CultureInfo.CurrentCulture);
        _output = (shot?.ActualOutput ?? 36).ToString(CultureInfo.CurrentCulture);
        _time = (shot?.ActualTime ?? 28).ToString(CultureInfo.CurrentCulture);
        _notes = shot?.TastingNotes ?? "";
        _error = "";
        _editing = true;
    }

    public Task LoadAsync() => ExecuteAsync(async provider =>
    {
        await services.GetRequiredService<DatabaseInitializationService>().InitializeAsync();
        await ReloadAsync(provider);
    });

    private async Task ReloadAsync(IServiceProvider provider)
    {
        _bags = await provider.GetRequiredService<IBagService>().GetActiveBagsForShotLoggingAsync();
        _shots = (await provider.GetRequiredService<IShotService>().GetShotHistoryAsync(0, 100)).Items.ToList();
    }

    private Task AddCoffeeAsync() => ExecuteAsync(async provider =>
    {
        if (string.IsNullOrWhiteSpace(_coffee))
            throw new ArgumentException("Enter a coffee name.");
        var bean = await provider.GetRequiredService<IBeanService>().CreateBeanAsync(new CreateBeanDto { Name = _coffee.Trim() });
        if (!bean.Success || bean.Data is null)
            throw new InvalidOperationException(bean.ErrorMessage ?? bean.Message);
        var bag = await provider.GetRequiredService<IBagService>().CreateNewBagForBeanAsync(bean.Data.Id, DateTime.Today);
        if (!bag.Success)
            throw new InvalidOperationException(bag.ErrorMessage ?? bag.Message);
        await ReloadAsync(provider);
    });

    private Task SaveAsync() => ExecuteAsync(async provider =>
    {
        if (!decimal.TryParse(_dose, out var dose) || !decimal.TryParse(_output, out var output) ||
            !decimal.TryParse(_time, out var time) || !int.TryParse(_bagId, out var bagId))
            throw new ArgumentException("Enter valid numbers for dose, output, and time.");
        var shots = provider.GetRequiredService<IShotService>();
        if (_shotId is int id)
            await shots.UpdateShotAsync(id, new UpdateShotDto
            {
                BagId = bagId, DrinkType = _drink, DoseIn = dose,
                ActualOutput = output, ActualTime = time, TastingNotes = _notes
            });
        else
            await shots.CreateShotAsync(new CreateShotDto
            {
                BagId = bagId, DrinkType = _drink, DoseIn = dose, ExpectedOutput = output,
                ExpectedTime = time, ActualOutput = output, ActualTime = time, TastingNotes = _notes
            });
        // A saved record stays saved even if the subsequent list refresh fails.
        _editing = false;
        await ReloadAsync(provider);
    });

    private async Task ExecuteAsync(Func<IServiceProvider, Task> operation)
    {
        if (_operationRunning)
            return;
        _operationRunning = true;
        SetState(() => { _busy = true; _error = ""; });
        try
        {
            await using var scope = services.CreateAsyncScope();
            await operation(scope.ServiceProvider);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Shot log operation failed");
            _error = ex is ValidationException validation
                ? string.Join(" ", validation.Errors.Values.SelectMany(messages => messages))
                : ex.Message;
        }
        finally
        {
            DispatchQueue.MainQueue.DispatchAsync(() => SetState(() =>
            {
                _operationRunning = false;
                _busy = false;
            }));
        }
    }
}
