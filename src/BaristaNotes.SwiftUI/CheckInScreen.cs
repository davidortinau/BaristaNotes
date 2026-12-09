using BaristaNotes.Agent.Contracts;
using BaristaNotes.Core.Models.Enums;
using BaristaNotes.Services.Agent;
using CoreFoundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

// Port of Pages/CheckInPage.cs: mark each open bag "still have" or "finished", then tell the agent and mark the
// finished bags complete on this device.
internal sealed class CheckInScreen(ServiceProvider services, Action<string> navigate, Action<string?> back) : Component
{
    private readonly AgentApiClient _agentApi = services.GetRequiredService<AgentApiClient>();
    private readonly AgentSnapshotBuilder _localData = services.GetRequiredService<AgentSnapshotBuilder>();
    private readonly ILogger<CheckInScreen> _logger = services.GetRequiredService<ILogger<CheckInScreen>>();
    private readonly ToastState _toast = new();
    private bool _loading = true;
    private string? _error;
    private List<OpenBag> _bags = [];
    private HashSet<int> _finished = [];
    private bool _saving;

    public void Open()
    {
        SetState(() => { _loading = true; _error = null; _bags = []; _finished = []; _saving = false; });
        _ = LoadAsync();
    }

    private void OnMain(Action action) => DispatchQueue.MainQueue.DispatchAsync(() => SetState(action));

    private async Task LoadAsync()
    {
        try
        {
            var bags = await _localData.GetOpenBagsAsync();
            OnMain(() => { _bags = bags.ToList(); _finished = []; _loading = false; _error = null; });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not read open bags for the check-in");
            OnMain(() => { _loading = false; _error = "Could not read your bags."; });
        }
    }

    private void SetFinished(int bagId, bool finished) => SetState(() =>
    {
        if (finished) _finished.Add(bagId); else _finished.Remove(bagId);
    });

    private async Task SaveAsync()
    {
        if (_saving)
            return;
        var finished = _bags.Where(bag => _finished.Contains(bag.Id)).Select(bag => bag.Id).ToList();
        var stillHave = _bags.Where(bag => !_finished.Contains(bag.Id)).Select(bag => bag.Id).ToList();
        SetState(() => _saving = true);
        // Tell the agent first. If it cannot be reached, nothing changes on this device.
        try
        {
            await _agentApi.SendCheckInAsync(new CheckIn(finished, stillHave));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not send the check-in to the agent");
            OnMain(() => { _saving = false; _toast.Error("The agent could not be reached. Nothing was changed."); });
            return;
        }
        try
        {
            await using var scope = services.CreateAsyncScope();
            var bagService = scope.ServiceProvider.GetRequiredService<IBagService>();
            var notifier = services.GetRequiredService<IDataChangeNotifier>();
            foreach (var bagId in finished)
            {
                await bagService.MarkBagCompleteAsync(bagId);
                // Released CheckInPage.cs:99.
                notifier.NotifyDataChanged(DataChangeType.BagUpdated, bagId);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "The agent has the check-in, but finished bags could not be marked on this device");
            OnMain(() => { _saving = false; _toast.Error("The agent has your check-in, but this device could not mark the bags finished."); });
            return;
        }
        try
        {
            await _agentApi.SendSnapshotAsync(await _localData.BuildAsync());
        }
        catch (Exception ex)
        {
            // Not fatal: Run now sends a fresh snapshot first.
            _logger.LogWarning(ex, "Could not send the snapshot after the check-in");
        }
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            _saving = false;
            back(AgentText.CheckInThanks(finished.Count));
        });
    }

    protected override Element Body()
    {
        var title = _loading ? "Loading" : AgentText.Count(_bags.Count, "open bag", "open bags");
        var header = AgentUi.HeaderTile("checkin.header", "STILL HAVE THESE?", title, "Mark what you finished. The agent only replaces finished bags.");
        Element? footer = !_agentApi.IsConnected || _loading || _bags.Count == 0
            ? null
            : AgentUi.ActionTile("checkin.save", "SAVE", AgentUi.GlyphDoneAll, () => _ = SaveAsync(), primary: true, busy: _saving,
                accessibilityName: "Save the check-in");
        return _toast.Wrap("checkin.toast", SetState,
            AgentUi.PageFrame("checkin.page", header, Content(), footer, navigate, () => back(null)));
    }

    private Element Content()
    {
        if (!_agentApi.IsConnected)
            return AgentUi.MessageBody("checkin.none", "NOT CONNECTED", AgentText.NotConnected);
        if (_loading)
            return AgentUi.LoadingBody("checkin.loading");
        if (_error is not null)
            return AgentUi.MessageBody("checkin.error", "ERROR", _error, "Retry", () => { SetState(() => _loading = true); _ = LoadAsync(); });
        if (_bags.Count == 0)
            return AgentUi.MessageBody("checkin.empty", "NO OPEN BAGS", "Nothing to check. Add a bag when you buy coffee.");
        var today = DateTime.Today;
        return AgentUi.ScrollBody("checkin.body", _bags.SelectMany(bag => BagTiles(bag, today)));
    }

    private IEnumerable<Element> BagTiles(OpenBag bag, DateTime today)
    {
        var key = $"checkin.bag.{bag.Id}";
        var finished = _finished.Contains(bag.Id);
        var detail = string.IsNullOrWhiteSpace(bag.Roaster)
            ? AgentText.RoastedAgo(bag.RoastDate, today)
            : $"{bag.Roaster}{AgentText.Separator}{AgentText.RoastedAgo(bag.RoastDate, today)}";
        yield return new VStack(key)
        {
            Alignment = HorizontalAlignment.Leading,
            Spacing = 4,
            Children =
            [
                Ui.Label($"{key}.name", bag.BeanName, 20, bold: true),
                Ui.Label($"{key}.detail", detail, 13, color: Ui.TextSecondary),
            ]
        }
        .Padding(new EdgeInsets(14, 16, 12, 16))
        .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading)
        .Background(Ui.Surface);
        yield return AgentUi.ActionRow($"{key}.actions",
            AgentUi.ActionTile($"{key}.have", "STILL HAVE", AgentUi.GlyphInventory, () => SetFinished(bag.Id, false),
                primary: !finished, enabled: !_saving, accessibilityName: $"{bag.BeanName}: still have{(finished ? "" : ", selected")}"),
            AgentUi.ActionTile($"{key}.finished", "FINISHED", AgentUi.GlyphTaskAlt, () => SetFinished(bag.Id, true),
                primary: finished, enabled: !_saving, accessibilityName: $"{bag.BeanName}: finished{(finished ? ", selected" : "")}"));
    }
}
