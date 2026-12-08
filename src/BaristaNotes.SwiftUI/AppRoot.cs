using BaristaNotes.Core.Models;
using BaristaNotes.Core.Models.Enums;
using BaristaNotes.Core.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

// App root. The released app hides the Shell tab bar and moves between pages with the bottom nav tiles,
// so the root switches one full-screen page from state.
internal sealed class AppRoot : Component
{
    private readonly DrinkScreen _drink;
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
    private string _page = "drink";
    private ThemeMode _theme;

    public AppRoot(ServiceProvider services)
    {
        _drink = new DrinkScreen(services, Navigate, () => _activity!.Load());
        _activity = new ActivityScreen(services, Navigate, id => { _drink.Open(id); Navigate("drink"); });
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

    public void Start()
    {
        _drink.Open(null);
        _activity.Load();
    }

    private void Navigate(string page)
    {
        if (page == "drink.new")
        {
            _drink.Open(null);
            page = "drink";
        }
        if (page.StartsWith("ranges.", StringComparison.Ordinal)
            && Enum.TryParse<DrinkValueMetric>(page["ranges.".Length..], out var metric))
        {
            _ranges.Open(metric);
            page = "ranges";
        }
        if (page == "geocoder") _geocoder.Open();
        if (page == "activity") _activity.Load();
        if (page == "beans") _beans.Load();
        if (page == "settings") _settings.Load();
        if (page == "equipment") _equipment.Load();
        if (page == "profiles") _profiles.Load();
        SetState(() => _page = page);
    }

    protected override Element Body() => new Theme("app.theme")
    {
        TintLight = "#86543F",
        TintDark = "#FCEFE1",
        // The Theme root applies its own preferredColorScheme; an inner .PreferredColorScheme does not win over it.
        ColorScheme = _theme switch
        {
            ThemeMode.Light => "light",
            ThemeMode.Dark => "dark",
            _ => "",
        },
        Children = [Page()]
    };

    private Element Page() => _page switch
    {
        "activity" => new ComponentHost("activity.host", _activity),
        "settings" => new ComponentHost("settings.host", _settings),
        "equipment" => new ComponentHost("equipment.host", _equipment),
        "equipment-detail" => new ComponentHost("equipment-detail.host", _equipmentDetail),
        "profiles" => new ComponentHost("profiles.host", _profiles),
        "profile-detail" => new ComponentHost("profile-detail.host", _profileDetail),
        "beans" => new ComponentHost("beans.host", _beans),
        "bean-detail" => new ComponentHost("bean-detail.host", _beanDetail),
        "bag-detail" => new ComponentHost("bag-detail.host", _bagDetail),
        "ranges" => new ComponentHost("ranges.host", _ranges),
        "range-editor" => new ComponentHost("range-editor.host", _rangeEditor),
        "geocoder" => new ComponentHost("geocoder.host", _geocoder),
        _ => new ComponentHost("drink.host", _drink),
    };
}
