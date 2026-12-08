using BaristaNotes.Agent.Contracts;
using BaristaNotes.Services.Agent;
using CoreFoundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

// Port of Pages/MemoryPage.cs: what the agent learned, with the drinks it learned from, and what the app shared.
internal sealed class MemoryScreen(ServiceProvider services, Action<string> navigate, Action back) : Component
{
    private readonly AgentApiClient _agentApi = services.GetRequiredService<AgentApiClient>();
    private readonly ILogger<MemoryScreen> _logger = services.GetRequiredService<ILogger<MemoryScreen>>();
    private readonly AgentToast _toast = new();
    private bool _loading = true;
    private string? _error;
    private MemoryView? _view;
    private HashSet<Guid> _expanded = [];
    private HashSet<Guid> _removing = [];
    private bool _deletingShared;
    private MemoryItem? _confirmForget;
    private bool _confirmDeleteShared;

    public void Open()
    {
        SetState(() => { _loading = _view is null; _error = null; _confirmForget = null; _confirmDeleteShared = false; });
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
            var view = await _agentApi.GetMemoryAsync();
            OnMain(() => { _view = view; _loading = false; _error = null; });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not load the agent memory");
            OnMain(() => { _loading = false; _error = AgentText.Unreachable; });
        }
    }

    private void ToggleExpanded(Guid id) => SetState(() =>
        _expanded = _expanded.Contains(id) ? _expanded.Where(item => item != id).ToHashSet() : [.. _expanded, id]);

    private async Task ForgetAsync(MemoryItem item)
    {
        SetState(() => _removing = [.. _removing, item.Id]);
        try
        {
            await _agentApi.ForgetMemoryAsync(item.Id);
            await LoadAsync();
            OnMain(() => _toast.Success("Forgotten. The agent will not learn this again."));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not remove memory item {MemoryId}", item.Id);
            OnMain(() => _toast.Error("Could not remove this. Try again."));
        }
        finally
        {
            OnMain(() => _removing = _removing.Where(id => id != item.Id).ToHashSet());
        }
    }

    private async Task DeleteSharedAsync()
    {
        SetState(() => _deletingShared = true);
        try
        {
            await _agentApi.DeleteSnapshotAsync();
            await LoadAsync();
            OnMain(() => _toast.Success("Shared data deleted."));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not delete the shared snapshot");
            OnMain(() => _toast.Error("Could not delete shared data. Try again."));
        }
        finally
        {
            OnMain(() => _deletingShared = false);
        }
    }

    protected override Element Body()
    {
        var title = !_agentApi.IsConnected ? "Not connected"
            : _view is { } view ? AgentText.LearnedTitle(view.Items.Count)
            : "Loading";
        var header = AgentUi.HeaderTile("memory.header", "MEMORY", title);
        var forget = _confirmForget;
        return new Alert("memory.confirm")
        {
            Title = forget is not null ? "Forget this?" : "Delete shared data?",
            Message = forget is not null
                ? "The agent will forget this and not learn it again."
                : "The agent deletes the notes this app shared and everything it learned from them.",
            IsPresented = forget is not null || _confirmDeleteShared,
            Actions =
            [
                new DialogAction { Identifier = "ok", Title = forget is not null ? "Forget" : "Delete", Role = "destructive" },
                new DialogAction { Identifier = "cancel", Title = "Cancel", Role = "cancel" },
            ],
            Selected = id =>
            {
                var deleteShared = _confirmDeleteShared;
                SetState(() => { _confirmForget = null; _confirmDeleteShared = false; });
                if (id != "ok")
                    return;
                if (forget is not null)
                    _ = ForgetAsync(forget);
                else if (deleteShared)
                    _ = DeleteSharedAsync();
            },
            Dismissed = _ => SetState(() => { _confirmForget = null; _confirmDeleteShared = false; }),
            Children = [_toast.Wrap("memory.toast", SetState, AgentUi.PageFrame("memory.page", header, Content(), null, navigate, back))],
        };
    }

    private Element Content()
    {
        if (!_agentApi.IsConnected)
            return AgentUi.MessageBody("memory.none", "NOT CONNECTED", AgentText.NotConnected);
        if (_view is not { } view)
        {
            return _error is null || _loading
                ? AgentUi.LoadingBody("memory.loading")
                : AgentUi.MessageBody("memory.error", "MEMORY UNAVAILABLE", _error, "Retry", () => { SetState(() => { _error = null; _loading = true; }); _ = LoadAsync(); });
        }

        var tiles = new List<Element>();
        if (view.Items.Count == 0)
            tiles.Add(AgentUi.TextTile("memory.empty", "Nothing learned yet. Run the agent to start.", secondary: true));
        AddSection(tiles, "likes", "LIKES", view.Items.Where(item => item.Kind == MemoryKind.Likes));
        AddSection(tiles, "dislikes", "DISLIKES", view.Items.Where(item => item.Kind == MemoryKind.Dislikes));
        AddSection(tiles, "never", "NEVER", view.Items.Where(item => item.Kind == MemoryKind.NeverRoaster));

        if (view.Removed.Count > 0)
        {
            tiles.Add(AgentUi.SectionLabel("memory.removed.label", "REMOVED"));
            tiles.AddRange(view.Removed.Select(RemovedTile));
        }

        tiles.Add(AgentUi.SectionLabel("memory.shared.label", "WHAT WAS SHARED"));
        tiles.Add(view.LastSnapshot is { } snapshot
            ? AgentUi.TextTile("memory.shared.line", AgentText.SnapshotLine(snapshot), glyph: AgentUi.GlyphCloudUpload)
            : AgentUi.TextTile("memory.shared.none", "Nothing shared yet.", secondary: true));
        tiles.Add(AgentUi.TextTile("memory.shared.privacy", AgentText.NothingShared, secondary: true, glyph: AgentUi.GlyphShield, glyphColor: Ui.TextSecondary));
        if (view.LastSnapshot is not null)
        {
            tiles.Add(AgentUi.ActionRow("memory.shared.actions",
                AgentUi.ActionTile("memory.shared.delete", "DELETE SHARED DATA", AgentUi.GlyphDeleteForever,
                    () => SetState(() => _confirmDeleteShared = true), busy: _deletingShared)));
        }

        return AgentUi.ScrollBody("memory.body", tiles);
    }

    private void AddSection(List<Element> tiles, string key, string label, IEnumerable<MemoryItem> items)
    {
        var list = items.ToList();
        if (list.Count == 0)
            return;
        tiles.Add(AgentUi.SectionLabel($"memory.{key}.label", label));
        foreach (var item in list)
            tiles.AddRange(ItemTiles(item));
    }

    private IEnumerable<Element> ItemTiles(MemoryItem item)
    {
        var key = $"memory.item.{item.Id:N}";
        var expanded = _expanded.Contains(item.Id);
        var basis = AgentText.MemoryBasis(item);
        var body = new HStack($"{key}.body")
        {
            Spacing = 12,
            Children =
            [
                Ui.Glyph($"{key}.kind", KindGlyph(item.Kind), 24).Frame(maxHeight: double.PositiveInfinity, alignment: Alignment.Top),
                new VStack($"{key}.text")
                {
                    Alignment = HorizontalAlignment.Leading,
                    Spacing = 4,
                    Children =
                    [
                        Ui.Label($"{key}.statement", item.Statement, 18, bold: true),
                        Ui.Label($"{key}.basis", basis, 13, color: Ui.TextSecondary),
                    ]
                }.Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading),
                Ui.Glyph($"{key}.chevron", expanded ? AgentUi.GlyphExpandLess : AgentUi.GlyphExpandMore, 24),
            ]
        }
        .Padding(new EdgeInsets(14, 16, 14, 16))
        .Frame(maxWidth: double.PositiveInfinity)
        .Background(Ui.Surface)
        .ContentShape(Shape.Rectangle);

        yield return new Button(key)
        {
            AccessibilityText = $"{item.Statement}. {basis}. {(expanded ? "Hide" : "Show")} evidence.",
            Action = () => ToggleExpanded(item.Id),
            Children = [body],
        }.ButtonStyle(PrimitiveButtonStyle.Plain);

        if (!expanded)
            yield break;

        var index = 0;
        foreach (var evidence in item.Evidence)
            yield return EvidenceTile($"{key}.evidence.{index++}", evidence);

        yield return AgentUi.ActionRow($"{key}.actions",
            AgentUi.ActionTile($"{key}.forget", "FORGET THIS", AgentUi.GlyphDelete, () => SetState(() => _confirmForget = item),
                busy: _removing.Contains(item.Id), accessibilityName: $"Forget: {item.Statement}"));
    }

    private static Element EvidenceTile(string key, Evidence evidence)
    {
        var parts = new List<string>();
        if (evidence.Rating is { } rating)
            parts.Add($"{rating}/4");
        if (evidence.MadeAt is { } madeAt)
            parts.Add(AgentText.ShortDate(madeAt));
        if (!string.IsNullOrWhiteSpace(evidence.BeanName))
            parts.Add(evidence.BeanName!);
        parts.Add($"Shot {evidence.ShotId}");
        return new VStack(key)
        {
            Alignment = HorizontalAlignment.Leading,
            Spacing = 4,
            Children =
            [
                Ui.Label($"{key}.note", AgentText.Quote(evidence.Note), 15),
                Ui.Label($"{key}.meta", string.Join(AgentText.Separator, parts), 12, color: Ui.TextSecondary),
            ]
        }
        .Padding(new EdgeInsets(10, 52, 10, 16))
        .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading)
        .Background(Ui.Surface);
    }

    private static Element RemovedTile(MemoryItem item)
    {
        var key = $"memory.removed.{item.Id:N}";
        return new VStack(key)
        {
            Alignment = HorizontalAlignment.Leading,
            Spacing = 4,
            Children =
            [
                Ui.Label($"{key}.statement", item.Statement, 16, color: Ui.TextSecondary).Strikethrough(true),
                Ui.Label($"{key}.note", "Will not be learned again", 12, color: Ui.TextSecondary),
            ]
        }
        .Padding(new EdgeInsets(12, 16, 12, 16))
        .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading)
        .Background(Ui.Surface);
    }

    private static string KindGlyph(MemoryKind kind) => kind switch
    {
        MemoryKind.Likes => AgentUi.GlyphThumbUp,
        MemoryKind.Dislikes => AgentUi.GlyphThumbDown,
        MemoryKind.NeverRoaster => AgentUi.GlyphBlock,
        _ => AgentUi.GlyphPsychology,
    };
}
