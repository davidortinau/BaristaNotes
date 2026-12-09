using BaristaNotes.Core.Models;
using BaristaNotes.Core.Models.Enums;
using BaristaNotes.Core.Services;
using BaristaNotes.Core.Services.DTOs;
using BaristaNotes.Core.Services.Exceptions;
using BaristaNotes.Core.Services.Workflows;
using CoreFoundation;
using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

// New Drink / Edit Drink. Port of Pages/ShotLoggingGridPage.cs: the tile grid, the full-page pickers,
// the Log Drink tile, and the bottom bar. AI advice (edit mode) runs the shared AdviceWorkflow.
// The voice tile opens the app-wide VoiceLayer; the photo tile runs the shared PhotoWorkflow in PhotoLayer.
internal sealed class DrinkScreen(ServiceProvider services, Action<string> navigate, Action saved, Action toggleVoice) : Component
{
    private enum PickerKind { None, BrewMethod, DrinkType, Bag, Rating, DoseIn, Yield, Time, Grind, WaterTemp, People, Machine, Grinder }

    private readonly ILogger<DrinkScreen> _logger = services.GetRequiredService<ILogger<DrinkScreen>>();
    private readonly IDrinkValueRangeService _ranges = services.GetRequiredService<IDrinkValueRangeService>();
    private DrinkDraft _draft = new();
    // The new-drink draft while an edit is open. Null when no edit is open.
    private DrinkDraft? _newDraft;
    private int _loadGeneration;
    private int? _shotId;
    private bool _loading = true;
    private bool _saving;
    private PickerKind _picker;
    private decimal? _pickerValue;
    private int? _pickerGrind;
    private bool _pickerChanged;
    private bool _fullRange;
    private double _scrollRequest;
    private double _listHeight;
    // Lists that measured since the picker opened. Each list centers on its own first measure.
    private readonly HashSet<string> _measuredLists = [];
    private bool _subscribed;
    // People columns center one row when the picker opens and do not follow taps (released
    // ShotLoggingGridPage.cs:1069-1071 centers OnLoaded only; a tap at :1576-1613 does not scroll).
    private int? _peopleCenterBy;
    private int? _peopleCenterFor;
    private readonly ToastState _toast = new();
    private PhotoLayer? _photoLayer;
    private PhotoLayer Photo => _photoLayer ??= new PhotoLayer(services, () => true, Leave);
    private string _error = "";
    // Released ShotLoggingGridPage.cs:2409-2522 (AI tile) and Integrations/Popups/ShotAdvicePopup.cs.
    private AdviceWorkflow? _adviceWorkflow;
    private AdviceHost? _adviceHost;
    private CancellationTokenSource? _adviceOwner;
    private bool _adviceLoading;
    private double _adviceSweep;
    private NSTimer? _adviceTimer;
    private AIAdviceResponseDto? _adviceResult;
    private bool _advicePromptShown;

    public int? ShotId => _shotId;

    public void Open(int? shotId)
    {
        Subscribe();
        StopAdvice();
        // Released edit is a pushed page over the shots tab (ActivityFeedPage.cs:204), so an edit visit
        // does not replace the new-drink draft. Keep it aside until New drink opens again.
        if (shotId.HasValue && !_shotId.HasValue && !_loading && _error.Length == 0)
            _newDraft = _draft;
        else if (!shotId.HasValue)
            _newDraft = null;
        _shotId = shotId;
        _picker = PickerKind.None;
        _ = LoadAsync();
    }

    /// <summary>
    /// Released "New drink" goes to the Shell shots tab, which Shell keeps, so a new-drink draft survives
    /// Settings or Activity and back (SettingsPage.cs:680; ShotLoggingGridPage.cs:420-428). After an edit,
    /// the kept new-drink draft comes back. A screen that is not loaded yet opens a fresh draft. The
    /// temperature unit is read again on return.
    /// </summary>
    public void OpenNewOrResume()
    {
        Subscribe();
        if (_shotId.HasValue && _newDraft is not null)
        {
            StopAdvice();
            _loadGeneration++;
            _shotId = null;
            _picker = PickerKind.None;
            _loading = false;
            _error = "";
            _draft = _newDraft;
            _newDraft = null;
        }
        else if (_shotId.HasValue || _loading || _error.Length > 0)
        {
            Open(null);
            return;
        }
        var unit = services.GetRequiredService<IPreferencesService>().GetTemperatureUnit();
        SetState(() => _draft.TempUnit = unit);
    }

    // Released ShotLoggingGridPage.cs:169 and :1789-1829: a data change from Settings, Beans, or voice
    // reloads only the matching picker list. The draft values and selections stay. The screen lives as
    // long as AppRoot, so the subscription is never removed.
    private void Subscribe()
    {
        if (_subscribed)
            return;
        _subscribed = true;
        services.GetRequiredService<IDataChangeNotifier>().DataChanged += OnDataChanged;
    }

    private void OnDataChanged(object? sender, DataChangedEventArgs e) =>
        DispatchQueue.MainQueue.DispatchAsync(async () =>
        {
            try
            {
                await using var scope = services.CreateAsyncScope();
                var provider = scope.ServiceProvider;
                switch (e.ChangeType)
                {
                    case DataChangeType.BeanCreated:
                    case DataChangeType.BeanUpdated:
                    case DataChangeType.BagCreated:
                    case DataChangeType.BagUpdated:
                        // Bag rows show the bean name, so a bean change also reloads the bags.
                        var bags = await provider.GetRequiredService<IBagService>().GetActiveBagsForShotLoggingAsync();
                        SetState(() => { _draft.AvailableBags = bags; if (_newDraft is not null) _newDraft.AvailableBags = bags; });
                        break;
                    case DataChangeType.EquipmentCreated:
                    case DataChangeType.EquipmentUpdated:
                        var equipment = (await provider.GetRequiredService<IEquipmentService>().GetAllActiveEquipmentAsync()).ToList();
                        SetState(() => { _draft.AvailableEquipment = equipment; if (_newDraft is not null) _newDraft.AvailableEquipment = equipment; });
                        break;
                    case DataChangeType.ProfileCreated:
                    case DataChangeType.ProfileUpdated:
                        var users = await provider.GetRequiredService<IUserProfileService>().GetAllProfilesAsync();
                        SetState(() => { _draft.AvailableUsers = users; if (_newDraft is not null) _newDraft.AvailableUsers = users; });
                        break;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error refreshing pickers after data change {ChangeType}", e.ChangeType);
            }
        });

    protected override Element Body()
    {
        Element content = _loading
            ? new VStack("drink.loading") { Children = [new Progress("drink.loading.spinner"), Ui.Label("drink.loading.text", "Loading...", 14)] }
                .Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity).Background(Ui.Surface)
            : _picker != PickerKind.None ? ActivePicker() : Grid();
        // SwiftUI: content.overlay(alignment: .top) { bar }. Next has only a ShapeView overlay, so an
        // app CustomLayout places the bar over the grid; the top-aligned frame is the overlay alignment.
        // The host stays in the tree so a loading change does not create the grid again.
        content = new CustomLayout("drink.advice.loadingHost")
        {
            Layout = AppOverlayLayout.Instance,
            Children =
            [
                content,
                (_adviceLoading ? AdviceLoadingBar() : new Spacer("drink.advice.loading.none"))
                    .Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity, alignment: Alignment.Top),
            ],
        };
        var advice = new Sheet("drink.advice")
        {
            Detents = "large",
            Destination = _adviceResult is null ? null : AdviceBody(_adviceResult),
            Dismissed = _ => CloseAdvice(),
            Children = [content],
        };
        Element page = new CustomLayout("drink.photo")
        {
            Layout = AppOverlayLayout.Instance,
            Children = [advice, new ComponentHost("drink.photo.host", Photo)],
        };
        // Released FeedbackService: a top pill for 2 s; an error shows the Close glyph, a success a check.
        return new AppToast("drink.toast")
        {
            ToastId = _toast.Id,
            Message = _toast.Message,
            IsPresented = _toast.Shown,
            Kind = _toast.Kind,
            Dismissed = _toast.DismissFor(SetState),
            Children = [page],
        };
    }

    private Element Grid()
    {
        var d = _draft;
        var time = d.ActualTime ?? d.ExpectedTime;
        Element Row(string key, Element left, Element right) =>
            new HStack(key) { Spacing = 1, Children = [left, right] }.Frame(maxHeight: double.PositiveInfinity);
        // Released grid rows are "Auto,*,...": the Method/Bag row takes its content height only.
        Element AutoRow(string key, Element left, Element right) =>
            new HStack(key) { Spacing = 1, Children = [left, right] }.FixedSize(horizontal: false, vertical: true);
        static Element Tile(string key, string label, string value, Action tap, string? unit = null, bool inverted = false) =>
            Ui.Tile(key, label, value, tap, unit, inverted, minHeight: 0, clip: key == "drink.rating");
        var rows = new List<Element>
        {
            AutoRow("drink.r0",
                Tile("drink.method", "Method", d.BrewMethod.DisplayName(), () => OpenPicker(PickerKind.BrewMethod)),
                Tile("drink.bag", "Bag", BagName(), () => OpenPicker(PickerKind.Bag))),
            Row("drink.r1",
                Tile("drink.type", "Drink Type", d.DrinkType, () => OpenPicker(PickerKind.DrinkType)),
                Tile("drink.rating", "Rating", DrinkDisplay.RatingText(d.Rating), () => OpenPicker(PickerKind.Rating))),
            Row("drink.r2",
                Tile("drink.dose", "Dose In", $"{d.DoseIn:0.#}", () => OpenPicker(PickerKind.DoseIn), "g"),
                Tile("drink.yield", "Yield", $"{d.ExpectedOutput:0.#}", () => OpenPicker(PickerKind.Yield), "g")),
            Row("drink.r3",
                Tile("drink.time", "Time", DrinkDisplay.TimeValue(time), () => OpenPicker(PickerKind.Time), DrinkDisplay.TimeUnit(time)),
                Tile("drink.grind", "Grind", d.GrindMicrons?.ToString() ?? "—", () => OpenPicker(PickerKind.Grind), d.GrindMicrons.HasValue ? "µm" : null)),
            Row("drink.r4",
                Tile("drink.temp", "Water Temp", DrinkDisplay.WaterTemperatureValue(d.WaterTempC, d.TempUnit),
                    () => OpenPicker(PickerKind.WaterTemp), DrinkDisplay.WaterTemperatureUnit(d.WaterTempC, d.TempUnit)),
                PeopleTile()),
            Row("drink.r5",
                Tile("drink.machine", "Machine", EquipmentName(d.SelectedMachineId), () => OpenPicker(PickerKind.Machine)),
                Tile("drink.grinder", "Grinder", EquipmentName(d.SelectedGrinderId), () => OpenPicker(PickerKind.Grinder))),
            Tile("drink.save", _shotId.HasValue ? "Update" : "Save", _saving ? "Saving..." : _shotId.HasValue ? "Update" : "Log Drink",
                () => _ = SaveAsync(), inverted: true).Frame(maxHeight: double.PositiveInfinity),
        };
        if (_error.Length > 0)
            rows.Add(Ui.Label("drink.error", _error, 13, color: Ui.Warning).Padding(8).Frame(maxWidth: double.PositiveInfinity).Background(Ui.Surface));
        rows.Add(Ui.NavRow("drink.nav",
            Ui.NavTile("drink.nav.feed", Ui.GlyphFeed, "Activity", () => Leave("activity")),
            Ui.NavTile("drink.nav.settings", Ui.GlyphSettings, "Settings", () => Leave("settings")),
            Ui.NavTile("drink.nav.voice", Ui.GlyphMic, "Voice", toggleVoice),
            _shotId.HasValue
                ? Ui.NavTile("drink.nav.ai", Ui.GlyphAi, "Get AI advice", RequestAdvice)
                : Ui.NavTile("drink.nav.camera", Ui.GlyphCamera, "Photo", () => _ = Photo.RunAsync())));
        return new VStack("drink.grid") { Spacing = 1, Children = rows.ToArray() }
            .Padding(EdgeSet.Horizontal, 1)
            .Background(Ui.Outline)
            .IgnoresSafeArea(SafeAreaRegions.Container, EdgeSet.Bottom);
    }

    private Element PeopleTile()
    {
        Element Chip(string key, UserProfileDto? person) => new VStack(key)
        {
            Spacing = 3,
            Children =
            [
                Avatar($"{key}.avatar", person?.AvatarPath, 40, highlighted: false),
                Ui.Label($"{key}.name", string.IsNullOrWhiteSpace(person?.Name) ? "—" : person!.Name, 11,
                    color: string.IsNullOrWhiteSpace(person?.Name) ? Ui.TextSecondary : Ui.TextPrimary).LineLimit(1),
            ]
        };
        return new Button("drink.people")
        {
            AccessibilityText = $"Made by {_draft.SelectedMaker?.Name ?? "nobody"} for {_draft.SelectedRecipient?.Name ?? "nobody"}",
            Action = () => OpenPicker(PickerKind.People),
            Children =
            [
                new VStack("drink.people.body")
                {
                    Alignment = HorizontalAlignment.Leading,
                    Spacing = 0,
                    Children =
                    [
                        Ui.Caps("drink.people.label", "Made by / for"),
                        new HStack("drink.people.row")
                        {
                            Spacing = 8,
                            Children = [Chip("drink.people.by", _draft.SelectedMaker), Ui.Glyph("drink.people.arrow", Ui.GlyphArrow, 22, Ui.Accent), Chip("drink.people.for", _draft.SelectedRecipient)]
                        }.Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity),
                    ]
                }
                .Padding(new EdgeInsets(14, 16, 14, 16))
                .Frame(maxWidth: double.PositiveInfinity, minHeight: 0, maxHeight: double.PositiveInfinity, alignment: Alignment.TopLeading)
                .Background(Ui.Surface)
                .ContentShape(Shape.Rectangle)
            ]
        }.ButtonStyle(PrimitiveButtonStyle.Plain);
    }

    internal static Element Avatar(string key, string? path, double size, bool highlighted)
    {
        Element inner = path is not null && Path.IsPathRooted(path) && File.Exists(path)
            ? new ByteImage(key + ".image") { Data = File.ReadAllBytes(path), ContentMode = "fill", Width = size, Height = size }
            : Ui.Glyph(key + ".glyph", Ui.GlyphPerson, size * 0.55, Ui.TextSecondary);
        return inner
            .Frame(width: size, height: size)
            .Background(Ui.TextSecondary.Opacity(0.12), Shape.Circle)
            .ClipShape(Shape.Circle)
            .Overlay(Shape.Circle.StrokeBorder(highlighted ? Ui.Accent : Ui.TextSecondary.Opacity(0.4), highlighted ? 3 : 1));
    }

    private string BagName()
    {
        if (_draft.SelectedBagId is not int id) return "—";
        return _draft.AvailableBags.FirstOrDefault(b => b.Id == id)?.BeanName ?? _draft.BeanName ?? "—";
    }

    private string EquipmentName(int? id) =>
        id is null ? "—" : _draft.AvailableEquipment.FirstOrDefault(e => e.Id == id)?.Name ?? "—";

    // Released Open(): with no bags, the bag tile goes to bean setup instead of an empty picker.
    private void OpenPicker(PickerKind kind)
    {
        if (kind == PickerKind.Bag && _draft.AvailableBags.Count == 0)
        {
            navigate("beans");
            return;
        }
        SetState(() =>
        {
            _picker = kind;
            _peopleCenterBy = PeopleCenter(_draft.SelectedMaker?.Id);
            _peopleCenterFor = PeopleCenter(_draft.SelectedRecipient?.Id);
            _pickerChanged = false;
            _fullRange = false;
            _pickerGrind = null;
            _pickerValue = kind switch
            {
                PickerKind.DoseIn => _draft.DoseIn,
                PickerKind.Yield => _draft.ExpectedOutput,
                PickerKind.Time => _draft.ActualTime ?? _draft.ExpectedTime,
                PickerKind.WaterTemp => _draft.WaterTempC.HasValue
                    ? (Fahrenheit ? (decimal)DrinkDisplay.CelsiusToFahrenheit(_draft.WaterTempC.Value) : _draft.WaterTempC.Value)
                    : (Fahrenheit ? 200 : 93),
                _ => null,
            };
            _scrollRequest++;
            _measuredLists.Clear();
        });
    }

    // Released Math.Max(0, FindIndex(...)): a missing or unknown id centers row 0.
    private int? PeopleCenter(int? selectedId) =>
        _draft.AvailableUsers.Any(u => u.Id == selectedId) ? selectedId : _draft.AvailableUsers.FirstOrDefault()?.Id;

    private bool Fahrenheit => _draft.TempUnit == TemperatureUnit.Fahrenheit;

    private void ClosePicker() => SetState(() => { _picker = PickerKind.None; _pickerValue = null; _pickerGrind = null; });

    private Element ActivePicker()
    {
        var d = _draft;
        return _picker switch
        {
            PickerKind.BrewMethod => Categorical("Brew Method",
                BrewMethodExtensions.All.Select(m => (m.ToString(), m.DisplayName(), m == d.BrewMethod)).ToList(),
                key => Commit(() => ChangeBrewMethod(Enum.Parse<BrewMethod>(key)))),
            PickerKind.DrinkType => Categorical("Drink Type",
                d.BrewMethod.DrinkTypesFor().Select(t => (t, t, t == d.DrinkType)).ToList(),
                key => Commit(() => d.DrinkType = key)),
            PickerKind.Bag => Categorical("Bag",
                d.AvailableBags.Select(b => (b.Id.ToString(), $"{b.BeanName} · Roasted {b.FormattedRoastDate}", b.Id == d.SelectedBagId)).ToList(),
                key => Commit(() => d.SelectedBagId = int.Parse(key))),
            PickerKind.Rating => Categorical("Rating",
                Enumerable.Range(0, 5).Select(i => (i.ToString(), new string('★', i + 1) + new string('☆', 4 - i), i == d.Rating)).ToList(),
                key => Commit(() => d.Rating = int.Parse(key))),
            PickerKind.Machine => Categorical("Machine", Equipment(EquipmentType.Machine, d.SelectedMachineId),
                key => Commit(() => d.SelectedMachineId = int.Parse(key)),
                onClear: () => Commit(() => d.SelectedMachineId = null), empty: "No machines. Add equipment from Settings."),
            PickerKind.Grinder => Categorical("Grinder", Equipment(EquipmentType.Grinder, d.SelectedGrinderId),
                key => Commit(() => d.SelectedGrinderId = int.Parse(key)),
                onClear: () => Commit(() => d.SelectedGrinderId = null), empty: "No grinders. Add equipment from Settings."),
            PickerKind.DoseIn => Mass("Dose In", _ranges.Resolve(DrinkValueMetric.DoseIn, d.BrewMethod), d.DoseIn, v => d.DoseIn = v),
            PickerKind.Yield => Mass("Yield", _ranges.Resolve(DrinkValueMetric.Yield, d.BrewMethod), d.ExpectedOutput, v => d.ExpectedOutput = v),
            PickerKind.Time => Numeric("Time", _ranges.Resolve(DrinkValueMetric.Time, d.BrewMethod), d.ActualTime ?? d.ExpectedTime,
                v => { d.ActualTime = v; d.ExpectedTime = v; }, v => DrinkDisplay.TimeValue(v) + (DrinkDisplay.TimeUnit(v) ?? "")),
            PickerKind.WaterTemp => WaterTemp(),
            PickerKind.Grind => Grind(),
            PickerKind.People => People(),
            _ => Grid(),
        };
    }

    private List<(string, string, bool)> Equipment(EquipmentType type, int? selected) =>
        _draft.AvailableEquipment.Where(e => e.Type == type).Select(e => (e.Id.ToString(), e.Name, e.Id == selected)).ToList();

    private void Commit(Action change) => SetState(() =>
    {
        change();
        _picker = PickerKind.None;
        _pickerValue = null;
        _pickerGrind = null;
    });

    private void ChangeBrewMethod(BrewMethod method)
    {
        using var scope = services.CreateScope();
        scope.ServiceProvider.GetRequiredService<DrinkWorkflow>().ChangeBrewMethod(_draft, method, _shotId.HasValue);
    }

    // Released MAUI Buttons add about 14pt of inner horizontal inset.
    // Released picker header: Close at the leading edge, centered caps title, Done or Clear at the trailing edge.
    private static Element PickerHeader(string title, Action close, (string Title, Action Action)? trailing) =>
        new HStack("picker.header")
        {
            Children =
            [
                new Button("picker.close") { Action = close, Children = [Ui.Label("picker.close.text", "Close", 16, color: Ui.TextSecondary).Padding(new EdgeInsets(0, 14, 0, 14))] }
                    .ButtonStyle(PrimitiveButtonStyle.Plain).Frame(minWidth: 64, minHeight: 44, alignment: Alignment.Leading),
                new Spacer("picker.s1"),
                Ui.Caps("picker.title", title, 12, 3),
                new Spacer("picker.s2"),
                trailing is { } t
                    ? new Button("picker.trailing") { Action = t.Action, Children = [Ui.Label("picker.trailing.text", t.Title, 16, bold: t.Title == "Done", color: t.Title == "Done" ? Ui.Accent : Ui.TextSecondary).Padding(new EdgeInsets(0, 14, 0, 14))] }
                        .ButtonStyle(PrimitiveButtonStyle.Plain).Frame(minWidth: 64, minHeight: 44, alignment: Alignment.Trailing)
                    : new Spacer("picker.trailing.none").Frame(width: 64),
            ]
        }.Padding(new EdgeInsets(8, 12, 8, 12));

    // Released picker lists add header and footer spacers of half the list height, so the first and
    // last rows can scroll to the center. With no selection there are no spacers, so the rows start
    // at the top (ShotLoggingGridPage.cs:1576-1613; early return at :1580-1583). The People columns are
    // different: they always center a row, row 0 when there is no selection (ShotLoggingGridPage.cs:1069-1071),
    // so they always pass hasSelection: true.
    private Element[] Centered(string key, IEnumerable<Element> rows, bool hasSelection) =>
        hasSelection
            ? [new Spacer(key + ".head").Frame(height: _listHeight / 2), .. rows, new Spacer(key + ".foot").Frame(height: _listHeight / 2)]
            : [.. rows];

    // Released centers once when the picker opens (ShotLoggingGridPage.cs:1576-1613). Only the first measure
    // after an open can re-center; later height changes (rotation, Dynamic Type) keep the scroll position.
    private Element MeasureList(string key, Scroll list) => list.OnGeometryChange(size =>
    {
        var height = (double)size.Height;
        if (height <= 0)
            return;
        var first = _measuredLists.Add(key);
        if (Math.Abs(height - _listHeight) > 0.5)
            SetState(() => { _listHeight = height; if (first) _scrollRequest++; });
    });

    private Element PickerPage(string key, params Element[] children) =>
        new VStack(key) { Spacing = 0, Children = children }
            .Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity, alignment: Alignment.Top)
            .Background(Ui.Surface);

    private Element Categorical(string title, List<(string Key, string Display, bool Selected)> items, Action<string> select,
        Action? onClear = null, string? empty = null)
    {
        Element body = items.Count == 0
            ? Ui.Label("picker.empty", empty ?? "Nothing to choose from", 16, color: Ui.TextSecondary)
                .Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity)
            : MeasureList("picker.list", new Scroll("picker.list")
            {
                Padding = 0,
                Spacing = 0,
                Lazy = true,
                ScrollTarget = items.FirstOrDefault(i => i.Selected).Key is { } k ? $"picker.row.{k}" : "",
                ScrollAnchor = "center",
                ScrollRequest = _scrollRequest,
                Children = Centered("picker.list", items.Select(i => PickerRow($"picker.row.{i.Key}", i.Display, i.Selected, () => select(i.Key))), items.Any(i => i.Selected)),
            });
        return PickerPage("picker.categorical", PickerHeader(title, ClosePicker, onClear is null ? null : ("Clear", onClear)), body);
    }

    private static Element PickerRow(string key, string text, bool selected, Action tap) =>
        new Button(key)
        {
            AccessibilityText = text,
            AccessibilitySelected = selected,
            Action = tap,
            Children =
            [
                new HStack(key + ".body")
                {
                    Children =
                    [
                        Ui.Label(key + ".text", text, selected ? 28 : 22, bold: selected, color: selected ? Ui.Accent : Ui.TextPrimary),
                        new Spacer(key + ".spacer"),
                        selected ? Ui.Label(key + ".dot", "●", 14, color: Ui.Accent) : new Spacer(key + ".nodot").Frame(width: 0),
                    ]
                }
                .Padding(new EdgeInsets(18, 24, 18, 24))
                .Frame(maxWidth: double.PositiveInfinity)
                .ContentShape(Shape.Rectangle)
            ]
        }.ButtonStyle(PrimitiveButtonStyle.Plain);

    private Element RangeBar(EffectiveDrinkValueRange range, decimal original)
    {
        var outside = !range.Range.Contains(original);
        var description = DrinkDisplay.RangeDescription(range, original, _fullRange);
        return new Button("picker.range")
        {
            AccessibilityText = $"{description} {(_fullRange ? "Show preferred range." : "Show full allowed range.")}",
            Action = () => SetState(() => { _fullRange = !_fullRange; _scrollRequest++; }),
            Children =
            [
                new HStack("picker.range.body")
                {
                    Children =
                    [
                        Ui.Label("picker.range.text", description, 12, color: outside ? Ui.Warning : Ui.TextSecondary),
                        new Spacer("picker.range.spacer"),
                        Ui.Caps("picker.range.toggle", _fullRange ? "Preferred" : "Full range", 11, 1, Ui.Accent),
                    ]
                }
                .Padding(new EdgeInsets(10, 16, 10, 16))
                .Frame(maxWidth: double.PositiveInfinity, minHeight: 44)
                .Background(Ui.TextPrimary.Opacity(0.05))
                .ContentShape(Shape.Rectangle)
            ]
        }.ButtonStyle(PrimitiveButtonStyle.Plain);
    }

    private static Element ValueRow(string key, string text, bool selected, Action tap, bool preferred = true) =>
        new Button(key)
        {
            AccessibilityText = text,
            AccessibilitySelected = selected,
            Action = tap,
            Children =
            [
                Ui.Label(key + ".text", text, selected ? 56 : preferred ? 32 : 20, bold: selected,
                        color: selected ? Ui.Accent : preferred ? Ui.TextPrimary : Ui.TextSecondary.Opacity(0.5))
                    .Frame(maxWidth: double.PositiveInfinity, minHeight: selected ? 96 : preferred ? 72 : 48)
                    .ContentShape(Shape.Rectangle)
            ]
        }.ButtonStyle(PrimitiveButtonStyle.Plain);

    private Element Numeric(string title, EffectiveDrinkValueRange range, decimal original, Action<decimal> done, Func<decimal, string> format)
    {
        var selection = new NumericPickerState(range, original, _pickerValue, _pickerChanged, _fullRange);
        return PickerPage("picker.numeric",
            PickerHeader(title, ClosePicker, ("Done", () => Commit(() => done(selection.DoneValue)))),
            RangeBar(range, original),
            MeasureList("picker.values", new Scroll("picker.values")
            {
                Padding = 0,
                Spacing = 0,
                Lazy = true,
                ScrollTarget = $"picker.v.{selection.DisplayedValue:0.##}",
                ScrollAnchor = "center",
                ScrollRequest = _scrollRequest,
                Children = Centered("picker.values", selection.Values.Select(v => ValueRow($"picker.v.{v:0.##}", format(v), v == selection.DisplayedValue,
                    () => SetState(() => { selection.Select(v); _pickerValue = selection.StagedValue; _pickerChanged = selection.HasChanged; }))), selection.Values.Contains(selection.DisplayedValue)),
            }));
    }

    private Element WaterTemp()
    {
        var f = Fahrenheit;
        var span = f ? new DrinkValueRange(150, 212) : new DrinkValueRange(65, 100);
        var range = new EffectiveDrinkValueRange(span, span, f ? 200 : 93, f ? 1m : 0.5m, f ? "F" : "C", ValueRangeSource.Auto);
        var original = _draft.WaterTempC is decimal c ? (f ? (decimal)Math.Round(DrinkDisplay.CelsiusToFahrenheit(c)) : c) : range.Default;
        var unit = f ? "°F" : "°C";
        return Numeric("Water Temp", range, original,
            v => _draft.WaterTempC = f ? DrinkDisplay.FahrenheitToCelsius((double)v) : v,
            v => $"{v.ToString(f ? "0" : "0.#")}{unit}");
    }

    private Element Mass(string title, EffectiveDrinkValueRange range, decimal original, Action<decimal> done)
    {
        var selection = new MassPickerState(range, original, _pickerValue, _pickerChanged, _fullRange);
        void Stage() { _pickerValue = selection.StagedValue; _pickerChanged = selection.HasChanged; }
        Element Column(string key, IReadOnlyList<int> values, int selected, Action<int> pick) => MeasureList(key, new Scroll(key)
        {
            Padding = 0,
            Spacing = 0,
            Lazy = true,
            ScrollTarget = $"{key}.{selected}",
            ScrollAnchor = "center",
            ScrollRequest = _scrollRequest,
            Children = Centered(key, values.Select(v => ValueRow($"{key}.{v}", v.ToString(), v == selected, () => SetState(() => { pick(v); Stage(); }))), values.Contains(selected)),
        });
        return PickerPage("picker.mass",
            PickerHeader(title, ClosePicker, ("Done", () => Commit(() => done(selection.DoneValue)))),
            RangeBar(range, original),
            new HStack("picker.mass.columns")
            {
                Children =
                [
                    Column("picker.whole", selection.WholeValues, selection.SelectedWhole, selection.SelectWhole),
                    Ui.Label("picker.mass.dot", ".", 48, color: Ui.TextSecondary),
                    Column("picker.tenth", selection.TenthValues, selection.SelectedTenth, selection.SelectTenth),
                    Ui.Label("picker.mass.unit", "g", 20, color: Ui.TextSecondary).Padding(EdgeSet.Trailing, 16),
                ]
            }.Frame(maxHeight: double.PositiveInfinity));
    }

    private Element Grind()
    {
        var range = _ranges.Resolve(DrinkValueMetric.GrindMicrons, _draft.BrewMethod);
        var selection = new GrindPickerState(range, _draft.GrindMicrons, _pickerGrind, _pickerChanged, _fullRange);
        return PickerPage("picker.grind",
            PickerHeader("Grind", ClosePicker, ("Done", () => Commit(() => _draft.GrindMicrons = selection.DoneValue))),
            RangeBar(range, _draft.GrindMicrons ?? range.Default),
            MeasureList("picker.grind.values", new Scroll("picker.grind.values")
            {
                Padding = 0,
                Spacing = 0,
                Lazy = true,
                ScrollTarget = $"picker.g.{selection.StagedValue}",
                ScrollAnchor = "center",
                ScrollRequest = _scrollRequest,
                Children = Centered("picker.grind.values", selection.Values.Select(v => ValueRow($"picker.g.{v}", $"{v} µm", v == selection.StagedValue,
                    () => SetState(() => { selection.Select(v); _pickerGrind = selection.StagedValue; _pickerChanged = selection.HasChanged; }),
                    selection.IsPreferred(v))), selection.Values.Contains(selection.StagedValue)),
            }));
    }

    private Element People()
    {
        Element Column(string key, int? selectedId, int? centerId, Action<UserProfileDto> pick) => MeasureList(key, new Scroll(key)
        {
            Padding = 0,
            Spacing = 0,
            Lazy = true,
            ScrollTarget = centerId is int id ? $"{key}.{id}" : "",
            ScrollAnchor = "center",
            ScrollRequest = _scrollRequest,
            Children = Centered(key, _draft.AvailableUsers.Select(u =>
            {
                var selected = u.Id == selectedId;
                return (Element)new Button($"{key}.{u.Id}")
                {
                    AccessibilityText = u.Name,
                    AccessibilitySelected = selected,
                    Action = () => SetState(() => pick(u)),
                    Children =
                    [
                        new VStack($"{key}.{u.Id}.body")
                        {
                            Spacing = 6,
                            Children =
                            [
                                Avatar($"{key}.{u.Id}.avatar", u.AvatarPath, selected ? 72 : 52, selected),
                                Ui.Label($"{key}.{u.Id}.name", u.Name, selected ? 18 : 14, bold: selected, color: selected ? Ui.Accent : Ui.TextPrimary),
                            ]
                        }.Padding(EdgeSet.Vertical, 12).Frame(maxWidth: double.PositiveInfinity).ContentShape(Shape.Rectangle)
                    ]
                }.ButtonStyle(PrimitiveButtonStyle.Plain);
            }), hasSelection: true),
        });
        Element body = _draft.AvailableUsers.Count == 0
            ? Ui.Label("people.empty", "No people. Add a profile from Settings.", 16, color: Ui.TextSecondary)
                .Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity)
            : new HStack("people.columns")
            {
                Spacing = 0,
                Children =
                [
                    Column("people.by", _draft.SelectedMaker?.Id, _peopleCenterBy, u => _draft.SelectedMaker = u),
                    new Divider("people.divider"),
                    Column("people.for", _draft.SelectedRecipient?.Id, _peopleCenterFor, u => _draft.SelectedRecipient = u),
                ]
            }.Frame(maxHeight: double.PositiveInfinity);
        return PickerPage("picker.people",
            PickerHeader("Made by / for", ClosePicker, ("Done", ClosePicker)),
            new HStack("people.caps")
            {
                Children =
                [
                    Ui.Caps("people.caps.by", "By", 11).Frame(maxWidth: double.PositiveInfinity),
                    Ui.Glyph("people.caps.arrow", Ui.GlyphArrow, 20, Ui.Accent),
                    Ui.Caps("people.caps.for", "For", 11).Frame(maxWidth: double.PositiveInfinity),
                ]
            }.Padding(new EdgeInsets(4, 12, 8, 12)),
            body);
    }

    private void ShowToast(string message) => SetState(() => _toast.Success(message));

    private void ShowErrorToast(string message) => SetState(() => _toast.Error(message));

    private void Leave(string page)
    {
        StopAdvice();
        _photoLayer?.Retire();
        navigate(page);
    }

    private void RequestAdvice()
    {
        if (_shotId is not int shotId || _adviceWorkflow?.IsActive == true)
            return;
        StopAdvice();
        _adviceHost = new AdviceHost(this);
        _adviceOwner = new CancellationTokenSource();
        _adviceWorkflow = new AdviceWorkflow(_adviceHost, services.GetRequiredService<IAIAdviceService>(), _logger);
        _ = _adviceWorkflow.RunAsync(shotId, _adviceOwner.Token);
    }

    private void StopAdvice()
    {
        _adviceHost?.Detach();
        _adviceHost = null;
        _adviceOwner?.Cancel();
        _adviceOwner = null;
        _adviceWorkflow?.Dispose();
        _adviceWorkflow = null;
        SetAdviceLoading(false);
        if (_adviceResult is not null)
            SetState(() => _adviceResult = null);
    }

    private void SetAdviceLoading(bool loading)
    {
        if (loading == _adviceLoading)
            return;
        _adviceTimer?.Invalidate();
        _adviceTimer = null;
        if (loading)
        {
            var started = DateTime.UtcNow;
            _adviceTimer = NSTimer.CreateRepeatingScheduledTimer(1.0 / 30,
                _ => SetState(() => _adviceSweep = (DateTime.UtcNow - started).TotalSeconds % 1.0));
        }
        SetState(() => { _adviceLoading = loading; _adviceSweep = 0; });
    }

    private void CloseAdvice() => SetState(() => { _adviceResult = null; _advicePromptShown = false; });

    // Released AdviceLoadingBar: a 120 pt clear-Primary-clear gradient sweeps across the top of the grid
    // once per second. Next has no LinearGradient and no repeating animation, so 12 opacity steps stand
    // in for the gradient and an app timer moves them.
    private Element AdviceLoadingBar()
    {
        var steps = Enumerable.Range(0, 12)
            .Select(i => (Element)new Spacer($"drink.advice.loading.{i}")
                .Frame(width: 10, height: 4)
                .Background(Ui.Accent.Opacity(1 - Math.Abs(i - 5.5) / 6)))
            .ToArray();
        return new HStack("drink.advice.loading") { Spacing = 0, Children = steps }
            .Offset(x: -120 + 520 * _adviceSweep, y: 0)
            .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading)
            .Frame(height: 4)
            .ClipShape(Shape.Rectangle)
            .AccessibilityLabel("Loading AI advice");
    }

    // ShotAdvicePopup in ActionModalPopup chrome. The chrome is dark brown in both app themes,
    // so the content uses the dark palette (AppColors.Dark.*).
    private Element AdviceBody(AIAdviceResponseDto advice)
    {
        var chrome = Color.FromHex("#48362E");
        var textPrimary = Color.FromHex("#F8F6F4");
        var textSecondary = Color.FromHex("#C5BFBB");
        var surfaceVariant = Color.FromHex("#7D5A45");
        var rows = new List<Element>();
        var adjustments = advice.Adjustments ?? [];
        if (adjustments.Count == 0)
            rows.Add(Ui.Label("drink.advice.empty", AdvicePresentation.EmptyAdjustments, 14, color: textSecondary));
        for (var i = 0; i < adjustments.Count; i++)
        {
            rows.Add(new HStack($"drink.advice.row.{i}")
            {
                Spacing = 8,
                Alignment = VerticalAlignment.Top,
                Children =
                [
                    Ui.Label($"drink.advice.row.{i}.bullet", "•", 14, color: textSecondary),
                    Ui.Label($"drink.advice.row.{i}.text", AdvicePresentation.Adjustment(adjustments[i]), 14, color: textPrimary)
                        .FixedSize(horizontal: false, vertical: true),
                ]
            }.Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading));
        }
        if (!string.IsNullOrWhiteSpace(advice.Reasoning))
            rows.Add(Ui.SystemItalic("drink.advice.reasoning", advice.Reasoning, 13, color: textSecondary)
                .FixedSize(horizontal: false, vertical: true).Padding(EdgeSet.Top, 4));
        var source = new List<Element>();
        if (!string.IsNullOrWhiteSpace(advice.PromptSent))
        {
            source.Add(new Button("drink.advice.prompt")
            {
                AccessibilityText = _advicePromptShown ? "Hide prompt" : "Show prompt",
                Action = () => SetState(() => _advicePromptShown = !_advicePromptShown),
                Children =
                [
                    new HStack("drink.advice.prompt.chip")
                    {
                        Spacing = 6,
                        Children =
                        [
                            Ui.Label("drink.advice.prompt.glyph", _advicePromptShown ? "▾" : "▸", 12, color: textPrimary),
                            Ui.Label("drink.advice.prompt.text", _advicePromptShown ? "Hide prompt" : "Show prompt", 12, bold: true, color: textPrimary),
                        ]
                    }.Padding(new EdgeInsets(6, 10, 6, 10)).Background(surfaceVariant, Shape.RoundedRectangle(12)),
                ]
            }.ButtonStyle(PrimitiveButtonStyle.Plain));
        }
        source.Add(Ui.Label("drink.advice.source", advice.Source ?? "", 12, color: textSecondary)
            .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Trailing));
        rows.Add(new HStack("drink.advice.sourceRow") { Spacing = 8, Children = source.ToArray() }.Padding(EdgeSet.Top, 8));
        if (_advicePromptShown && !string.IsNullOrWhiteSpace(advice.PromptSent))
            rows.Add(Ui.Label("drink.advice.promptText", AdvicePresentation.Prompt(advice.PromptSent!, advice.HistoricalShotsCount), 11, color: textSecondary)
                .FixedSize(horizontal: false, vertical: true).Padding(EdgeSet.Top, 4));
        var body = new Scroll("drink.advice.body")
        {
            Padding = 0,
            BackgroundLight = "#48362E",
            BackgroundDark = "#48362E",
            Children = [new VStack("drink.advice.rows") { Spacing = 12, Alignment = HorizontalAlignment.Leading, Children = rows.ToArray() }.Padding(EdgeSet.Horizontal, 16)],
        }.Frame(maxHeight: AdvicePresentation.MaximumBodyHeight(UIKit.UIScreen.MainScreen.Bounds.Height));
        return new VStack("drink.advice")
        {
            Spacing = 16,
            Children =
            [
                Ui.Label("drink.advice.title", AdvicePresentation.Title, 20, bold: true, color: textPrimary)
                    .Frame(maxWidth: double.PositiveInfinity),
                body,
                new Button("drink.advice.close")
                {
                    AccessibilityText = "Close",
                    Action = CloseAdvice,
                    Children = [Ui.Label("drink.advice.close.text", "Close", 16, bold: true, color: textPrimary)
                        .Frame(maxWidth: double.PositiveInfinity, minHeight: 50)
                        .Background(Ui.Accent, Shape.RoundedRectangle(25))],
                }.ButtonStyle(PrimitiveButtonStyle.Plain),
            ]
        }
        .Padding(24)
        .Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity, alignment: Alignment.Top)
        .Background(chrome);
    }

    // The workflow can call back on a thread-pool thread; UI state changes on the main queue.
    private sealed class AdviceHost(DrinkScreen screen) : IAdviceWorkflowHost
    {
        private volatile bool _current = true;
        public bool IsCurrent => _current;
        public void Detach() => _current = false;
        public void SetLoading(bool loading) => OnMain(() => screen.SetAdviceLoading(loading));
        public Task PresentAsync(AIAdviceResponseDto response, CancellationToken cancellation)
        {
            OnMain(() => screen.SetState(() => { screen._adviceResult = response; screen._advicePromptShown = false; }));
            return Task.CompletedTask;
        }
        public void ShowError(string title, string detail) =>
            OnMain(() => screen.ShowErrorToast(AdvicePresentation.Error(title, detail)));
        private void OnMain(Action action) => DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (_current) action();
        });
    }

    public Task LoadAsync()
    {
        var generation = ++_loadGeneration;
        return ExecuteAsync(async provider =>
        {
            var workflow = provider.GetRequiredService<DrinkWorkflow>();
            var loaded = await workflow.LoadAsync(_shotId);
            var draft = new DrinkDraft();
            workflow.ApplyLoadedData(draft, loaded);
            // A New drink tap during an edit load restores the kept draft; the late edit load must not replace it.
            if (generation == _loadGeneration)
                _draft = draft;
        }, generation: generation);
    }

    // Released ShotLoggingGridPage.cs:233-262: a failed save shows an error toast and keeps the page and its
    // draft. It does not set the page error, so a tab trip and return keeps the draft.
    private Task SaveAsync() => ExecuteAsync(async provider =>
    {
        if (_saving) return;
        _saving = true;
        try
        {
            if (_draft.SelectedBagId is null)
            {
                _toast.Error("Please select a bag");
                return;
            }
            var editing = _shotId.HasValue;
            var shot = await provider.GetRequiredService<DrinkWorkflow>().SaveAsync(_draft, _shotId);
            _logger.LogInformation("Saved shot {ShotId}", shot.Id);
            _toast.Success(editing ? "Drink updated" : $"{_draft.DrinkType} logged");
            saved();
            if (!editing)
            {
                var workflow = provider.GetRequiredService<DrinkWorkflow>();
                var draft = new DrinkDraft();
                workflow.ApplyLoadedData(draft, await workflow.LoadAsync());
                _draft = draft;
            }
        }
        catch (ValidationException vex)
        {
            _toast.Error(vex.Errors.SelectMany(e => e.Value).FirstOrDefault() ?? "Invalid input");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save drink");
            _toast.Error($"Failed to save: {ex.Message}");
        }
        finally
        {
            _saving = false;
        }
    }, showLoading: false);

    // A load passes its generation. When a later Open or OpenNewOrResume changed the generation, the late
    // result must not write the page error or the loading flag of the newer screen.
    private async Task ExecuteAsync(Func<IServiceProvider, Task> operation, bool showLoading = true, int? generation = null)
    {
        bool Current() => generation is not int g || g == _loadGeneration;
        if (showLoading)
            SetState(() => { _loading = true; _error = ""; });
        try
        {
            await using var scope = services.CreateAsyncScope();
            await operation(scope.ServiceProvider);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Drink operation failed");
            if (Current())
                _error = ex.Message;
        }
        finally
        {
            DispatchQueue.MainQueue.DispatchAsync(() =>
            {
                if (Current())
                    SetState(() => _loading = false);
            });
        }
    }
}
