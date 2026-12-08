using BaristaNotes.Core.Services;
using BaristaNotes.Core.Services.DTOs;
using CoreFoundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

// Equipment list. Port of Pages/EquipmentManagementPage.cs.
internal sealed class EquipmentScreen(ServiceProvider services, Action<string> navigate, Action<int?> openDetail) : Component
{
    private readonly ILogger<EquipmentScreen> _logger = services.GetRequiredService<ILogger<EquipmentScreen>>();
    private IReadOnlyList<EquipmentDto> _items = [];
    private bool _loading = true;
    private readonly ToastState _toast = new();

    public void ShowToast(string message) => SetState(() => _toast.Show(message, "checkmark.circle", 3));

    protected override Element Body() => new AppToast("equipment.toast")
    {
        ToastId = _toast.Id,
        Message = _toast.Message,
        IsPresented = _toast.Shown,
        Symbol = _toast.Symbol,
        Duration = _toast.Duration,
        Dismissed = _toast.DismissFor(SetState),
        Children =
        [
            Ui.Page("equipment.page",
                Ui.HeaderTile("equipment.header", "Equipment", _items.Count == 1 ? "1 item" : $"{_items.Count} items"),
                Content(),
                Ui.NavRow("equipment.nav",
                    Ui.NavTile("equipment.nav.drink", Ui.GlyphCoffee, "New drink", () => navigate("drink.new")),
                    Ui.NavTile("equipment.nav.feed", Ui.GlyphFeed, "Activity", () => navigate("activity")),
                    Ui.NavTile("equipment.nav.settings", Ui.GlyphSettings, "Settings", () => navigate("settings")),
                    Ui.NavTile("equipment.nav.add", Ui.GlyphAdd, "Add equipment", () => openDetail(null), inverted: true)))
                .IgnoresSafeArea(SafeAreaRegions.Container, EdgeSet.Bottom),
        ],
    };

    private Element Content()
    {
        if (_loading)
            return new Progress("equipment.loading");
        if (_items.Count == 0)
            return Ui.EmptyState("equipment.empty", "No equipment", "Add machines, grinders, and accessories");
        return Ui.TileScroll("equipment.list", _items.Select(e =>
            Ui.ChevronRow($"equipment.row.{e.Id}", e.Type.ToString(), e.Name, () => openDetail(e.Id))), outlineFill: true)
            .Frame(maxHeight: double.PositiveInfinity, alignment: Alignment.Top);
    }

    public void Load() => _ = LoadAsync();

    private async Task LoadAsync()
    {
        IReadOnlyList<EquipmentDto> items = _items;
        try
        {
            await using var scope = services.CreateAsyncScope();
            items = await scope.ServiceProvider.GetRequiredService<IEquipmentService>().GetAllActiveEquipmentAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load equipment");
        }
        DispatchQueue.MainQueue.DispatchAsync(() => SetState(() => { _items = items; _loading = false; }));
    }
}
