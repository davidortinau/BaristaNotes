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
    private string _page = "drink";
    private ThemeMode _theme;

    public AppRoot(ServiceProvider services)
    {
        _drink = new DrinkScreen(services, Navigate, () => _activity!.Load());
        _activity = new ActivityScreen(services, Navigate, id => { _drink.Open(id); Navigate("drink"); });
        _settings = new SettingsScreen(services, Navigate, mode => SetState(() => _theme = mode));
        _theme = ThemePreference.Read(services.GetRequiredService<IPreferencesStore>());
        _beans = new BeansScreen(services);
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
        if (page == "activity") _activity.Load();
        if (page == "beans") _beans.Load();
        if (page == "settings") _settings.Load();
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
        "beans" => new VStack("beans.page")
        {
            Spacing = 0,
            Children =
            [
                new HStack("beans.bar")
                {
                    Children =
                    [
                        new Button("beans.close") { Title = "Close", Action = () => Navigate("settings") },
                        new Spacer("beans.bar.spacer"),
                    ]
                }.Padding(new EdgeInsets(4, 16, 4, 16)),
                new ComponentHost("beans.host", _beans),
            ]
        },
        _ => new ComponentHost("drink.host", _drink),
    };
}
