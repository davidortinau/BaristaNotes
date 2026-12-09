using BaristaNotes.Core.Models;
using BaristaNotes.Core.Models.Enums;
using BaristaNotes.Core.Services;
using CoreFoundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

// App root. The released app hides the Shell tab bar and moves between pages with the bottom nav tiles,
// so the root switches one full-screen page from state.
internal sealed class AppRoot : Component
{
    private readonly DrinkScreen _drink;
    private readonly VoiceLayer _voice;
    private readonly ActivityScreen _activity;
    private readonly SettingsScreen _settings;
    private readonly BeansScreen _beans;
    private readonly EquipmentScreen _equipment;
    private readonly EquipmentDetailScreen _equipmentDetail;
    private readonly ProfilesScreen _profiles;
    private readonly ProfileDetailScreen _profileDetail;
    private readonly BeanDetailScreen _beanDetail;
    private readonly BagDetailScreen _bagDetail;
    private readonly ValueRangeSettingsScreen _ranges;
    private readonly ValueRangeEditorScreen _rangeEditor;
    private readonly GeocoderScreen _geocoder;
    private readonly AgentBudgetScreen _agentBudget;
    private readonly AgentRoastersScreen _agentRoasters;
    private readonly MemoryScreen _memory;
    private readonly CheckInScreen _checkIn;
    private readonly AgentScreen _agent;
    private readonly ProposalScreen _proposal;
    private string _memoryReturn = "settings";
    private string _agentReturn = "settings";
    private string _checkInReturn = "settings";
    private readonly DatabaseInitializationService _database;
    private readonly ILogger<AppRoot> _logger;
    private string _page = "drink";
    private ThemeMode _theme;
    private bool _databaseReady;
    private string? _databaseError;

    public AppRoot(ServiceProvider services)
    {
        _database = services.GetRequiredService<DatabaseInitializationService>();
        _logger = services.GetRequiredService<ILogger<AppRoot>>();
        _voice = new VoiceLayer(services);
        services.GetRequiredService<NextVoicePlatformActions>().Navigator = Navigate;
        _drink = new DrinkScreen(services, Navigate, () => _activity!.Load(), () => _ = _voice.ToggleAsync());
        _activity = new ActivityScreen(services, Navigate, id => { _drink.Open(id); Navigate("drink"); },
            () => { Navigate("drink"); _ = _voice.OpenAsync(); });
        _settings = new SettingsScreen(services, Navigate, mode => SetState(() => _theme = mode));
        _theme = ThemePreference.Read(services.GetRequiredService<IPreferencesStore>());
        _beans = new BeansScreen(services, Navigate, id => { _beanDetail!.Open(id); Navigate("bean-detail"); });
        _beanDetail = new BeanDetailScreen(services,
            message =>
            {
                Navigate("beans");
                if (message is not null) _beans.ShowToast(message);
            },
            (beanId, beanName, bagId) => { _bagDetail!.Open(beanId, beanName, bagId); Navigate("bag-detail"); },
            shotId => { _drink.Open(shotId); Navigate("drink"); });
        _bagDetail = new BagDetailScreen(services, message =>
        {
            _beanDetail.Refresh();
            Navigate("bean-detail");
            if (message is not null) _beanDetail.ShowToast(message);
        });
        _ranges = new ValueRangeSettingsScreen(services, () => Navigate("settings"),
            (metric, method) => { _rangeEditor!.Open(metric, method); Navigate("range-editor"); });
        _rangeEditor = new ValueRangeEditorScreen(services, () => { _ranges.Reload(); Navigate("ranges"); });
        _geocoder = new GeocoderScreen(services, () => Navigate("settings"));
        _agentBudget = new AgentBudgetScreen(_settings, () => Navigate("settings"));
        _agentRoasters = new AgentRoastersScreen(services, Navigate, () => Navigate("settings"));
        _memory = new MemoryScreen(services, Navigate, () => Navigate(_memoryReturn));
        _agent = new AgentScreen(services, Navigate, () => Navigate(_agentReturn), id => { _proposal!.Open(id); Navigate("proposal"); });
        _proposal = new ProposalScreen(services, Navigate, () => Navigate("agent"), shotId => { _drink.Open(shotId); Navigate("drink"); });
        _checkIn = new CheckInScreen(services, Navigate, message =>
        {
            Navigate(_checkInReturn);
            if (message is not null) ShowSuccess(_checkInReturn, message);
        });
        _equipment = new EquipmentScreen(services, Navigate, id => { _equipmentDetail!.Open(id); Navigate("equipment-detail"); });
        _equipmentDetail = new EquipmentDetailScreen(services, message =>
        {
            Navigate("equipment");
            if (message is not null) _equipment.ShowToast(message);
        });
        _profiles = new ProfilesScreen(services, Navigate, id => { _profileDetail!.Open(id); Navigate("profile-detail"); });
        _profileDetail = new ProfileDetailScreen(services, message =>
        {
            Navigate("profiles");
            if (message is not null) _profiles.ShowToast(message);
        });
    }

    // Released AppShell.InitializeDatabaseAsync(): no page reads data until the database is ready.
    public void Start() => _ = InitializeDatabaseAsync();

    private async Task InitializeDatabaseAsync()
    {
        string? error = null;
        try
        {
            await _database.InitializeAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Database initialization failed");
            error = ex.Message;
        }
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (error is null)
            {
                _drink.Open(null);
                _activity.Load();
            }
            SetState(() =>
            {
                _databaseReady = error is null;
                _databaseError = error;
            });
        });
    }

    // Released FeedbackService shows a toast on the page that the user returns to.
    private void ShowSuccess(string page, string message)
    {
        if (page == "settings") _settings.ShowSuccess(message);
        if (page == "activity") _activity.ShowSuccess(message);
    }

    private void RetryDatabase()
    {
        SetState(() => _databaseError = null);
        Start();
    }

    private void Navigate(string page)
    {
        if (page == "drink.new")
        {
            _drink.OpenNewOrResume();
            page = "drink";
        }
        if (page.StartsWith("ranges.", StringComparison.Ordinal)
            && Enum.TryParse<DrinkValueMetric>(page["ranges.".Length..], out var metric))
        {
            _ranges.Open(metric);
            page = "ranges";
        }
        if (page == "geocoder") _geocoder.Open();
        if (page == "agent-budget") _agentBudget.Open();
        if (page == "agent-roasters") _agentRoasters.Open();
        if (page == "memory")
        {
            if (_page is "agent" or "settings") _memoryReturn = _page;
            _memory.Open();
        }
        if (_page == "agent" && page != "agent") _agent.Close();
        if (_page == "activity" && page != "activity") _activity.Close();
        if (_page == "proposal" && page != "proposal") _proposal.Close();
        if (page == "agent" && _page != "agent")
        {
            var fresh = _page is "activity" or "settings";
            if (fresh) _agentReturn = _page;
            _agent.Open(fresh);
        }
        if (page == "checkin")
        {
            _checkInReturn = _page == "activity" ? "activity" : "settings";
            _checkIn.Open();
        }
        if (page == "activity") _activity.Appear();
        if (page == "beans") _beans.Load();
        if (page == "settings") _settings.Load();
        if (page == "equipment") _equipment.Load();
        if (page == "profiles") _profiles.Load();
        SetState(() => _page = page);
    }

    // Released ApplicationTheme: the coffee tint and the saved theme mode, as
    // VStack(spacing: 0) { page }.frame(maxWidth: .infinity, maxHeight: .infinity).tint(...).preferredColorScheme(...).
    // The VStack keeps one root while the page changes from the init shell to the app.
    protected override Element Body() =>
        new VStack("app.root") { Spacing = 0, Children = [_databaseReady ? WithVoice(PageWithKeyboardDone()) : InitializationShell()] }
            .Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity)
            .Tint(Color.Dynamic(Color.FromHex("#86543F"), Color.FromHex("#FCEFE1")))
            .PreferredColorScheme(_theme switch
            {
                ThemeMode.Light => ColorScheme.Light,
                ThemeMode.Dark => ColorScheme.Dark,
                _ => null,
            });

    // Released AppShell.RenderInitializationShell(): a "Starting" Shell page on iOS. The error column is
    // leading-aligned, as wide as its widest line, and the Try Again button fills that width.
    private Element InitializationShell() => new NavigationStack("app.init.navigation")
    {
        Children =
        [
            new VStack("app.init")
            {
                Spacing = 8,
                Alignment = _databaseError is null ? HorizontalAlignment.Center : HorizontalAlignment.Leading,
                Children = _databaseError is null
                    ?
                    [
                        new Progress("app.init.progress"),
                        Ui.Label("app.init.text", "Preparing your data", 16, color: Ui.TextSecondary),
                    ]
                    :
                    [
                        Ui.Label("app.init.title", "Database unavailable", 32, bold: true),
                        Ui.Label("app.init.error", _databaseError, 14, color: Ui.TextSecondary),
                        new Button("app.init.retry")
                        {
                            Action = RetryDatabase,
                            Children = [Ui.Label("app.init.retry.text", "Try Again", 14, color: Ui.OnPrimary)
                                .Padding(new EdgeInsets(10, 14, 10, 14))
                                .Frame(maxWidth: double.PositiveInfinity, minHeight: 44)
                                .Background(Ui.Accent, Shape.RoundedRectangle(8))]
                        }.ButtonStyle(PrimitiveButtonStyle.Plain),
                    ]
            }
            .FixedSize(horizontal: true, vertical: false)
            .Padding(16)
            // Released ContentPage.SafeAreaEdges defaults to None (edge-to-edge), so its VCenter column
            // centers in the full window, not in the area under the navigation bar.
            .Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity)
            .IgnoresSafeArea(SafeAreaRegions.Container, EdgeSet.All)
            .Background(Ui.Surface)
            .NavigationTitle("Starting")
            .ToolbarTitleDisplayMode(ToolbarTitleDisplayMode.Inline),
        ],
    };

    // Released MAUI Entry and Editor put a Done bar button above the keyboard (MauiDoneAccessoryView, added by
    // EntryHandler.iOS.cs:22 and EditorHandler.iOS.cs:30). Plain SwiftUI: .toolbar { ToolbarItem(placement: .keyboard) }
    // with a button that resigns the first responder. Known difference: the released Done is at the trailing
    // edge; Next has no ToolbarItemGroup or ToolbarSpacer, so this single keyboard item is centered.
    // A .keyboard ToolbarItem outside a NavigationStack does not reach the pushed pages of that stack,
    // so the beans stack puts the item on its root page and on the pushed detail page instead.
    private Element PageWithKeyboardDone() =>
        _page is "beans" or "bean-detail" ? Page() : WithKeyboardDone("app.keyboard", Page());

    private static Element WithKeyboardDone(string id, Element page) => new Toolbar(id)
    {
        Children =
        [
            page,
            new ToolbarItem($"{id}.done")
            {
                Placement = "keyboard",
                // Released MauiDoneAccessoryView exposes AXButton "Done"; the explicit label keeps that name on the X glyph.
                Children = [new Button($"{id}.done.button") { Title = "Done", SystemImage = "xmark", Action = DismissKeyboard }
                    .AccessibilityLabel("Done")],
            },
        ],
    };

    private static void DismissKeyboard() =>
        UIKit.UIApplication.SharedApplication.SendAction(new ObjCRuntime.Selector("resignFirstResponder"), null, null, null);

    // Released VoiceOverlay is a window overlay over every page (Services/VoiceOverlay.cs:14). The voice
    // layer stays in the tree, so its alert and session state survive a page change.
    private Element WithVoice(Element page) => new CustomLayout("app.voice")
    {
        Layout = AppOverlayLayout.Instance,
        Children = [PageFill("app.fill"), page, new ComponentHost("voice.host", _voice)],
    };

    // Keyboard avoidance shrinks the page, and the window color shows in the freed strip behind the
    // keyboard toolbar. background(_:ignoresSafeAreaEdges:) covers only the container region, so this layer
    // is ZStack { Color.ignoresSafeArea(); page } in SwiftUI: a page-color fill that ignores every region.
    // A pushed NavigationStack page has its own black container behind it, so each beans stack page gets this fill too.
    private static Element PageFill(string id) =>
        new VStack(id) { Spacing = 0 }
            .Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity)
            .Background(Ui.Surface)
            .IgnoresSafeArea(SafeAreaRegions.All, EdgeSet.All);

    private Element Page() => _page switch
    {
        "activity" => new ComponentHost("activity.host", _activity),
        "settings" => new ComponentHost("settings.host", _settings),
        "equipment" => new ComponentHost("equipment.host", _equipment),
        "equipment-detail" => new ComponentHost("equipment-detail.host", _equipmentDetail),
        "profiles" => new ComponentHost("profiles.host", _profiles),
        "profile-detail" => new ComponentHost("profile-detail.host", _profileDetail),
        "beans" or "bean-detail" => BeansStack(),
        "bag-detail" => new ComponentHost("bag-detail.host", _bagDetail),
        "ranges" => new ComponentHost("ranges.host", _ranges),
        "range-editor" => new ComponentHost("range-editor.host", _rangeEditor),
        "geocoder" => new ComponentHost("geocoder.host", _geocoder),
        "agent-budget" => new ComponentHost("agent-budget.host", _agentBudget),
        "agent-roasters" => new ComponentHost("agent-roasters.host", _agentRoasters),
        "memory" => new ComponentHost("memory.host", _memory),
        "agent" => new ComponentHost("agent.host", _agent),
        "proposal" => new ComponentHost("proposal.host", _proposal),
        "checkin" => new ComponentHost("checkin.host", _checkIn),
        _ => new ComponentHost("drink.host", _drink),
    };

    // The bean detail is pushed. Both pages hide the navigation bar, as the released pages do;
    // the detail CANCEL tile pops.
    private static Element StackPage(string id, Element page) => WithKeyboardDone(id, new CustomLayout($"{id}.layer")
    {
        Layout = AppOverlayLayout.Instance,
        Children = [PageFill($"{id}.fill"), page],
    });

    private Element BeansStack() => new NavigationStack("beans.navigation")
    {
        Children = [StackPage("beans.keyboard", new ComponentHost("beans.host", _beans))],
        Path = _page == "bean-detail" ? [StackPage("bean-detail.keyboard", new ComponentHost("bean-detail.host", _beanDetail))] : [],
        PathChanged = count =>
        {
            if (count == 0 && _page == "bean-detail") Navigate("beans");
        },
    };
}
