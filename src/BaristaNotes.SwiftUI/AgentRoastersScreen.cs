using BaristaNotes.Agent.Contracts;
using BaristaNotes.Services.Agent;
using CoreFoundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

// Port of Pages/AgentRoastersPage.cs: the roasters the agent may check. A tap toggles one and saves at once.
internal sealed class AgentRoastersScreen(ServiceProvider services, Action<string> navigate, Action back) : Component
{
    private readonly AgentApiClient _agentApi = services.GetRequiredService<AgentApiClient>();
    private readonly ILogger<AgentRoastersScreen> _logger = services.GetRequiredService<ILogger<AgentRoastersScreen>>();
    private readonly ToastState _toast = new();
    private bool _loading = true;
    private string? _error;
    private AgentSettings? _settings;
    private List<Roaster> _roasters = [];
    private string? _savingHandle;

    public void Open()
    {
        SetState(() => { _loading = true; _error = null; _savingHandle = null; });
        _ = LoadAsync();
    }

    private void OnMain(Action action) => DispatchQueue.MainQueue.DispatchAsync(() => SetState(action));

    private async Task LoadAsync()
    {
        if (!_agentApi.IsConnected)
        {
            OnMain(() => _loading = false);
            return;
        }
        try
        {
            var settings = await _agentApi.GetSettingsAsync();
            var roasters = await _agentApi.GetRoastersAsync();
            OnMain(() => { _settings = settings; _roasters = roasters.ToList(); _loading = false; _error = null; });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not load the roasters");
            OnMain(() => { _loading = false; _error = AgentText.Unreachable; });
        }
    }

    private async Task ToggleAsync(Roaster roaster)
    {
        if (_settings is not { } settings || _savingHandle is not null)
            return;
        var before = _roasters;
        var after = before.Select(item => item.Handle == roaster.Handle ? item with { Watched = !item.Watched } : item).ToList();
        var watched = after.Where(item => item.Watched).Select(item => item.Handle).ToList();
        // Show the change right away. Put it back if the save fails.
        SetState(() => { _roasters = after; _savingHandle = roaster.Handle; });
        try
        {
            var saved = await _agentApi.SaveSettingsAsync(settings with { WatchedRoasters = watched });
            var savedSet = saved.WatchedRoasters.ToHashSet(StringComparer.OrdinalIgnoreCase);
            OnMain(() =>
            {
                _settings = saved;
                _roasters = _roasters.Select(item => item with { Watched = savedSet.Contains(item.Handle) }).ToList();
                _savingHandle = null;
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not save watched roasters");
            OnMain(() => { _roasters = before; _savingHandle = null; _toast.Error("Could not save your roasters."); });
        }
    }

    protected override Element Body()
    {
        var title = !_agentApi.IsConnected ? "Not connected"
            : _loading ? "Loading"
            : $"{_roasters.Count(roaster => roaster.Watched)} watched";
        var header = AgentUi.HeaderTile("roasters.header", "ROASTERS", title, "The agent only checks roasters you watch.");
        return _toast.Wrap("roasters.toast", SetState, AgentUi.PageFrame("roasters.page", header, Content(), null, navigate, back));
    }

    private Element Content()
    {
        if (!_agentApi.IsConnected)
            return AgentUi.MessageBody("roasters.none", "NOT CONNECTED", AgentText.NotConnected);
        if (_loading)
            return AgentUi.LoadingBody("roasters.loading");
        if (_error is not null)
            return AgentUi.MessageBody("roasters.error", "ROASTERS UNAVAILABLE", _error, "Retry", () => { SetState(() => _loading = true); _ = LoadAsync(); });
        if (_roasters.Count == 0)
            return AgentUi.MessageBody("roasters.empty", "NO ROASTERS", "The shop has no roasters yet.");
        return AgentUi.ScrollBody("roasters.body", _roasters.Select(RoasterTile));
    }

    private Element RoasterTile(Roaster roaster)
    {
        var key = $"roasters.{roaster.Handle}";
        var label = $"{roaster.City.ToUpperInvariant()}{AgentText.Separator}{AgentText.Money(roaster.Shipping, roaster.Currency)} SHIPPING";
        Element trailing = _savingHandle == roaster.Handle
            ? new Progress($"{key}.saving")
            : Ui.Glyph($"{key}.check", roaster.Watched ? AgentUi.GlyphCheckBox : AgentUi.GlyphCheckBoxBlank, 24,
                roaster.Watched ? Ui.Accent : Ui.TextSecondary);
        return Ui.TwoLine(key, label, roaster.Name, 18, trailing, () => _ = ToggleAsync(roaster));
    }
}
