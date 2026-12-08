using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

// App tab bar: Shots and Beans.
internal sealed class AppRoot(ShotLogScreen shots, BeansScreen beans) : Component
{
    private string _tab = "shots";

    protected override Element Body() => new Theme("app.theme")
    {
        TintLight = "#86543F",
        TintDark = "#FCEFE1",
        Children = [Content()]
    };

    private Element Content() => new Tabs("app.tabs")
    {
        Selection = _tab,
        Changed = tab =>
        {
            _tab = tab;
            if (tab == "beans")
                beans.Load();
        },
        Children =
        [
            new Tab("shots") { Title = "Shots", Symbol = "cup.and.saucer", Children = [new ComponentHost("shots.host", shots)] },
            new Tab("beans") { Title = "Beans", Symbol = "leaf", Children = [new ComponentHost("beans.host", beans)] }
        ]
    };
}
