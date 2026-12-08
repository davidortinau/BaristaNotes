using BaristaNotes.Services.Agent;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

// Port of the "Monthly budget" prompt in Pages/SettingsPage.cs (ChangeBudgetAsync). The released app uses
// DisplayPromptAsync. The Next Alert has no TextField, so the app shows the same text, field, and Save/Cancel as a
// page (same as GeocoderScreen).
internal sealed class AgentBudgetScreen(SettingsScreen settings, Action close) : Component
{
    private Draft _draft = new(string.Empty);
    private string _currency = "EUR";
    private string? _error;

    private sealed class Draft(string text)
    {
        public string Text { get; set; } = text;
    }

    public void Open()
    {
        var current = settings.Agent?.Settings;
        SetState(() =>
        {
            _currency = current?.Currency ?? "EUR";
            _draft = new Draft(current?.MonthlyBudget.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty);
            _error = null;
        });
    }

    protected override Element Body()
    {
        var draft = _draft;
        var tiles = new List<Element>
        {
            AgentUi.TextTile("budget.help", $"How much may the agent spend each month, in {_currency}?", secondary: true),
            new VStack("budget.field")
            {
                Alignment = HorizontalAlignment.Leading,
                Spacing = 6,
                Children =
                [
                    Ui.Caps("budget.field.label", "Monthly budget"),
                    new TextField("budget.field.input")
                    {
                        Value = draft.Text,
                        Placeholder = "80",
                        PlaceholderColorLight = "#7C706780",
                        PlaceholderColorDark = "#C5BFBB80",
                        Changed = text => SetState(() => { draft.Text = text.Length > 8 ? text[..8] : text; _error = null; }),
                    }.KeyboardType(KeyboardType.DecimalPad).Font(Font.Custom(Ui.SemiBold, 16)).ForegroundStyle(Ui.TextPrimary),
                ]
            }.Padding(new EdgeInsets(14, 16, 14, 16)).Frame(maxWidth: double.PositiveInfinity, minHeight: 96, alignment: Alignment.Leading).Background(Ui.Surface),
        };
        if (_error is not null)
            tiles.Add(Ui.ErrorTile("budget.error", _error));
        return Ui.Page("budget.page",
            Ui.HeaderTile("budget.header", "Agent", "Monthly budget", 28),
            Ui.TileScroll("budget.body", tiles),
            Ui.NavRow("budget.actions",
                Ui.ActionTile("budget.cancel", "CANCEL", close),
                Ui.ActionTile("budget.save", "SAVE", Save, inverted: true)));
    }

    private void Save()
    {
        if (!AgentText.TryParseBudget(_draft.Text, out var amount))
        {
            SetState(() => _error = $"Enter an amount from 0 to {AgentText.MaxMonthlyBudget:0}. Use digits only, for example 80 or 57.50.");
            return;
        }
        _ = settings.SaveBudgetAsync(amount);
        close();
    }
}
