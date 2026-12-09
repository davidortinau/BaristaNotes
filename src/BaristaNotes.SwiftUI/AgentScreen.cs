using BaristaNotes.Agent.Contracts;
using BaristaNotes.Core.Services;
using BaristaNotes.Services.Agent;
using CoreFoundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

// Port of Pages/AgentPage.cs: the latest agent run as a timeline. While the run is going the screen
// polls the ledger about once a second, so the steps appear one by one.
internal sealed class AgentScreen(ServiceProvider services, Action<string> navigate, Action back, Action<Guid> openProposal) : Component
{
    private const int MaxPollFailures = 5;
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan IdleCheckInterval = TimeSpan.FromSeconds(3);

    private readonly AgentApiClient _agentApi = services.GetRequiredService<AgentApiClient>();
    private readonly AgentSnapshotBuilder _snapshotBuilder = services.GetRequiredService<AgentSnapshotBuilder>();
    private readonly IPreferencesStore _preferences = services.GetRequiredService<IPreferencesStore>();
    private readonly ILogger<AgentScreen> _logger = services.GetRequiredService<ILogger<AgentScreen>>();
    private readonly ToastState _toast = new();
    private CancellationTokenSource? _watchCts;

    private bool _loading = true;
    private string? _error;
    private bool _connectionLost;
    private AgentStatus? _status;
    private RunInfo? _run;
    private List<LedgerEntry> _ledger = [];
    private List<Proposal> _proposals = [];
    private bool _skippedExpanded;
    private string? _startingStep;
    private bool _stopping;
    private HashSet<long> _removingCarts = [];
    // Changes on each fresh open. Late Stop or cart-removal results from an earlier open are ignored.
    private int _openGeneration;
    // Released ScrollToEndAsync: catch-up and poll with new steps, and attach to a new run. Load does not scroll.
    private double _scrollToEnd;
    // The request value already applied when the page was shown again. A return from a pushed page builds the
    // Scroll again; released keeps its page and does not scroll then, so only a newer request is sent.
    private double _scrollShown;
    // Released keeps its AgentPage on a push, so Back shows the same scroll position. Next builds the Scroll again,
    // so the position is read with onGeometryChange (no render), kept at Close, and sent back as a scrollTo
    // to a marker at that offset. Only a newer scroll-to-end request replaces it.
    private double _scrollFrameY;
    private double _contentFrameY;
    private double _scrollHeight;
    private double _contentHeight;
    private double _leftOffset;
    private double _restoreOffset;
    private double _restoreRequest;

    // fresh: a push from Activity or Settings. Released Shell creates a new AgentPage then,
    // so no earlier run stays on screen and a failed load shows the full error, not LOST CONTACT.
    public void Open(bool fresh)
    {
        SetState(() =>
        {
            if (fresh)
            {
                _status = null;
                _run = null;
                _ledger = [];
                _proposals = [];
                _connectionLost = false;
                _skippedExpanded = false;
                _stopping = false;
                _removingCarts = [];
                _scrollToEnd = 0;
                _scrollShown = 0;
                _leftOffset = 0;
                _restoreOffset = 0;
                _openGeneration++;
            }
            else
            {
                _scrollShown = _scrollToEnd;
                _restoreOffset = _leftOffset;
                if (_restoreOffset > 0)
                    _restoreRequest++;
            }
            _loading = _status is null;
            _error = null;
        });
        _ = LoadAsync();
    }

    public void Close()
    {
        _leftOffset = Math.Max(0, Math.Round(_scrollFrameY - _contentFrameY, 1));
        StopWatching();
    }

    private Element Body(List<Element> tiles) =>
        AgentUi.ScrollBody("agent.body", tiles, ScrollToEndRequest, _restoreOffset, _restoreRequest,
            frame => { _scrollFrameY = frame.Y; _scrollHeight = frame.Height; ClampRestore(); },
            frame => { _contentFrameY = frame.Y; _contentHeight = frame.Height; ClampRestore(); });

    // Released UIScrollView clamps a kept offset when its content becomes shorter (a new run or a reload while a page
    // was pushed). Without this the restore gap keeps the old offset and the shorter ledger sits above the viewport.
    private void ClampRestore()
    {
        if (_restoreOffset <= 0 || ScrollToEndRequest > 0 || _contentHeight <= 0 || _scrollHeight <= 0)
            return;
        var max = Math.Max(0, Math.Round(_contentHeight - _scrollHeight, 1));
        if (_restoreOffset <= max + 0.5)
            return;
        OnMain(() =>
        {
            if (_restoreOffset <= max + 0.5)
                return;
            _restoreOffset = max;
            if (max > 0)
                _restoreRequest++;
        });
    }

    private double ScrollToEndRequest => _scrollToEnd > _scrollShown ? _scrollToEnd : 0;

    private void OnMain(Action action) => DispatchQueue.MainQueue.DispatchAsync(() => SetState(action));

    private void OnMain(int generation, Action action) => DispatchQueue.MainQueue.DispatchAsync(() =>
    {
        if (generation == _openGeneration)
            SetState(action);
    });

    private CancellationToken RestartWatching()
    {
        StopWatching();
        _watchCts = new CancellationTokenSource();
        return _watchCts.Token;
    }

    // Cancel only. Calls still finishing may read the token, so it is not disposed.
    private void StopWatching()
    {
        _watchCts?.Cancel();
        _watchCts = null;
    }

    private async Task LoadAsync()
    {
        if (!_agentApi.IsConnected)
        {
            OnMain(() => _loading = false);
            return;
        }

        var ct = RestartWatching();
        try
        {
            var status = await _agentApi.GetStatusAsync(ct);
            var run = status.LatestRun;
            IReadOnlyList<LedgerEntry> ledger = [];
            IReadOnlyList<Proposal> proposals = [];
            if (run is not null)
            {
                ledger = await _agentApi.GetLedgerAsync(run.Id, -1, ct);
                proposals = await _agentApi.GetProposalsAsync(run.Id, ct);
            }

            OnMain(() =>
            {
                _status = status;
                _run = run;
                _ledger = ledger.OrderBy(entry => entry.Seq).ToList();
                _proposals = proposals.ToList();
                _loading = false;
                _error = null;
                _connectionLost = false;
            });

            await WatchAsync(run, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not load the agent run");
            OnMain(() =>
            {
                _loading = false;
                _error = AgentText.Unreachable;
                // With a run already on screen, keep it and offer a retry tile.
                _connectionLost = _status is not null;
            });
        }
    }

    // Follow a running run step by step, mark a finished run as seen, and pick up a run started elsewhere.
    private async Task WatchAsync(RunInfo? run, CancellationToken ct)
    {
        while (true)
        {
            if (run is { Status: RunStatus.Running })
            {
                if (!await PollAsync(run.Id, ct))
                    return;
            }
            else if (run is not null)
            {
                MarkSeen(run);
            }

            run = await WaitForNewRunAsync(run?.Id, ct);
            await AttachAsync(run, ct);
        }
    }

    // Waits for a different run. Meanwhile keeps the shown run's ledger current (an order by webhook, a removed cart).
    private async Task<RunInfo> WaitForNewRunAsync(Guid? currentRunId, CancellationToken ct)
    {
        while (true)
        {
            await Task.Delay(IdleCheckInterval, ct);
            try
            {
                var latest = await _agentApi.GetLatestRunAsync(ct);
                if (latest is not null && latest.Id != currentRunId)
                    return latest;
                if (latest is not null)
                    await CatchUpAsync(latest, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                _logger.LogDebug(ex, "Checking for agent run changes failed");
            }
        }
    }

    private async Task CatchUpAsync(RunInfo run, CancellationToken ct)
    {
        var entries = await _agentApi.GetLedgerAsync(run.Id, LastSeq(), ct);
        if (entries.Count == 0)
            return;
        var proposals = await _agentApi.GetProposalsAsync(run.Id, ct);
        var status = await _agentApi.GetStatusAsync(ct);
        AppendLedger(entries, run, () => { _proposals = proposals.ToList(); _status = status; _scrollToEnd++; });
    }

    private async Task AttachAsync(RunInfo run, CancellationToken ct)
    {
        var ledger = await _agentApi.GetLedgerAsync(run.Id, -1, ct);
        var proposals = await _agentApi.GetProposalsAsync(run.Id, ct);
        var status = await _agentApi.GetStatusAsync(ct);
        OnMain(() =>
        {
            _run = run;
            _ledger = ledger.OrderBy(entry => entry.Seq).ToList();
            _proposals = proposals.ToList();
            _status = status;
            _skippedExpanded = false;
            _scrollToEnd++;
        });
    }

    // Returns false when the connection is lost.
    private async Task<bool> PollAsync(Guid runId, CancellationToken ct)
    {
        var failures = 0;
        while (true)
        {
            await Task.Delay(PollInterval, ct);
            try
            {
                var entries = await _agentApi.GetLedgerAsync(runId, LastSeq(), ct);
                var run = await _agentApi.GetRunAsync(runId, ct);
                failures = 0;
                if (_run?.Id != runId)
                    return true;

                IReadOnlyList<Proposal>? proposals = entries.Any(entry => entry.ProposalId is not null)
                    ? await _agentApi.GetProposalsAsync(runId, ct)
                    : null;
                AppendLedger(entries, run, () =>
                {
                    if (proposals is not null)
                        _proposals = proposals.ToList();
                    if (entries.Count > 0)
                        _scrollToEnd++;
                });

                if (run.Status != RunStatus.Running)
                {
                    await FinishAsync(runId, ct);
                    return true;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Polling agent run {RunId} failed", runId);
                if (++failures >= MaxPollFailures)
                {
                    OnMain(() => _connectionLost = true);
                    return false;
                }
            }
        }
    }

    // Last catch-up after a run ends: remaining steps, picks, budget.
    private async Task FinishAsync(Guid runId, CancellationToken ct)
    {
        var entries = await _agentApi.GetLedgerAsync(runId, LastSeq(), ct);
        var run = await _agentApi.GetRunAsync(runId, ct);
        var proposals = await _agentApi.GetProposalsAsync(runId, ct);
        var status = await _agentApi.GetStatusAsync(ct);
        AppendLedger(entries, run, () => { _proposals = proposals.ToList(); _status = status; });
        MarkSeen(run);
    }

    // Reloads the current run after an action changed it (remove cart).
    private async Task RefreshRunAsync(int generation)
    {
        if (_run is not { } current)
            return;
        var run = await _agentApi.GetRunAsync(current.Id);
        var ledger = await _agentApi.GetLedgerAsync(current.Id, -1);
        var proposals = await _agentApi.GetProposalsAsync(current.Id);
        var status = await _agentApi.GetStatusAsync();
        OnMain(generation, () =>
        {
            _run = run;
            _ledger = ledger.OrderBy(entry => entry.Seq).ToList();
            _proposals = proposals.ToList();
            _status = status;
        });
    }

    private int LastSeq()
    {
        var ledger = _ledger;
        return ledger.Count == 0 ? -1 : ledger.Max(entry => entry.Seq);
    }

    private void AppendLedger(IReadOnlyList<LedgerEntry> entries, RunInfo run, Action? also = null)
    {
        // Update the snapshot now so the next poll asks only for newer steps.
        var known = _ledger.Select(entry => entry.Seq).ToHashSet();
        var merged = _ledger.Concat(entries.Where(entry => known.Add(entry.Seq))).OrderBy(entry => entry.Seq).ToList();
        _ledger = merged;
        OnMain(() =>
        {
            _ledger = merged;
            _run = run;
            also?.Invoke();
        });
    }

    private void MarkSeen(RunInfo run)
    {
        if (run.Status != RunStatus.Running)
            _preferences.Set(AgentHomeCard.LastSeenRunIdKey, run.Id.ToString());
    }

    private async Task RunNowAsync()
    {
        if (_startingStep is not null || _run?.Status == RunStatus.Running)
            return;

        var ct = RestartWatching();
        SetState(() => { _startingStep = "SHARING YOUR NOTES"; _connectionLost = false; });

        StartRunResult result;
        try
        {
            var snapshot = await _snapshotBuilder.BuildAsync(ct);
            await _agentApi.SendSnapshotAsync(snapshot, ct);
            OnMain(() => _startingStep = "STARTING");

            result = await _agentApi.StartRunAsync("app", ct);
            var ledger = await _agentApi.GetLedgerAsync(result.Run.Id, -1, ct);
            var ordered = ledger.OrderBy(entry => entry.Seq).ToList();
            _run = result.Run;
            _ledger = ordered;
            OnMain(() =>
            {
                _run = result.Run;
                _ledger = ordered;
                _proposals = [];
                _skippedExpanded = false;
                _startingStep = null;
                _error = null;
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            OnMain(() => _startingStep = null);
            return;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not start an agent run");
            OnMain(() => { _startingStep = null; _toast.Error("Could not start the agent. Check that the API is running, then try again."); });
            return;
        }

        if (result.AlreadyRunning)
            OnMain(() => _toast.Info("A run is already going. Showing it."));

        try
        {
            if (result.Run.Status != RunStatus.Running)
                await FinishAsync(result.Run.Id, ct);
            await WatchAsync(result.Run, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Lost the agent run");
            OnMain(() => _connectionLost = true);
        }
    }

    private async Task StopAsync()
    {
        if (_run is not { Status: RunStatus.Running } run || _stopping)
            return;

        var generation = _openGeneration;
        SetState(() => _stopping = true);
        try
        {
            var stopped = await _agentApi.StopRunAsync(run.Id);
            OnMain(generation, () =>
            {
                _run = stopped;
                _stopping = false;
                _toast.Info("Stopped. Anything already done is listed in the ledger.");
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not stop agent run {RunId}", run.Id);
            OnMain(generation, () => { _stopping = false; _toast.Error("Could not stop the run. Try again."); });
        }
    }

    private async Task RemoveCartAsync(LedgerEntry entry)
    {
        if (_removingCarts.Contains(entry.Id))
            return;

        var generation = _openGeneration;
        SetState(() => _removingCarts = [.. _removingCarts, entry.Id]);
        try
        {
            await _agentApi.RemoveCartAsync(entry.Id);
            await RefreshRunAsync(generation);
            OnMain(generation, () => _toast.Success("Cart removed"));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not remove the cart for ledger entry {EntryId}", entry.Id);
            OnMain(generation, () => _toast.Error("Could not remove the cart. Try again."));
        }
        finally
        {
            OnMain(generation, () => _removingCarts = _removingCarts.Where(id => id != entry.Id).ToHashSet());
        }
    }

    protected override Element Body()
    {
        string title;
        string? subtitle = null;
        if (!_agentApi.IsConnected)
        {
            title = "Not connected";
        }
        else
        {
            title = _loading && _status is null ? "Loading" : AgentText.RunTitle(_run, DateTimeOffset.Now);
            subtitle = _status is null ? null : AgentText.BudgetLine(_status);
        }
        var header = AgentUi.HeaderTile("agent.header", "AGENT", title, subtitle);
        return _toast.Wrap("agent.toast", SetState, AgentUi.PageFrame("agent.page", header, Content(), null, navigate, back));
    }

    private Element Content()
    {
        if (!_agentApi.IsConnected)
            return AgentUi.MessageBody("agent.none", "NOT CONNECTED", AgentText.NotConnected);
        if (_loading && _status is null)
            return AgentUi.LoadingBody("agent.loading");
        if (_error is not null && _status is null)
        {
            return AgentUi.MessageBody("agent.error", "AGENT UNAVAILABLE", _error, "Retry", () =>
            {
                SetState(() => _loading = true);
                _ = LoadAsync();
            });
        }

        var tiles = new List<Element> { ActionButtons() };
        if (_connectionLost)
        {
            tiles.Add(AgentUi.InfoTile("agent.lost", "LOST CONTACT", "Tap to try again", () => _ = LoadAsync(),
                AgentUi.GlyphWarning, Ui.Error));
        }

        if (_run is not { } run)
        {
            tiles.Add(AgentUi.TextTile("agent.empty", "No runs yet. Run now to check the roasters you watch.", secondary: true));
            return Body(tiles);
        }

        tiles.Add(AgentUi.SectionLabel("agent.ledger.label", $"LEDGER{AgentText.Separator}STARTED {AgentText.Clock(run.StartedAt)}"));
        tiles.AddRange(LedgerTiles());

        if (run.Status == RunStatus.Running && _ledger.Count == 0)
            tiles.Add(AgentUi.TextTile("agent.waiting", "Waiting for the first step…", secondary: true));

        if (_proposals.Count > 0)
        {
            tiles.Add(AgentUi.SectionLabel("agent.picks.label", _proposals.Count == 1 ? "PICK" : "PICKS"));
            tiles.AddRange(_proposals.Select(ProposalTile));
        }

        return Body(tiles);
    }

    private Element ActionButtons()
    {
        if (_startingStep is { } step)
        {
            return AgentUi.ActionRow("agent.actions",
                AgentUi.ActionTile("agent.run", step, AgentUi.GlyphPlayArrow, () => { }, primary: true, busy: true),
                AgentUi.ActionTile("agent.memory", "MEMORY", AgentUi.GlyphPsychology, () => navigate("memory")));
        }

        if (_run?.Status == RunStatus.Running)
        {
            return AgentUi.ActionRow("agent.actions",
                AgentUi.ActionTile("agent.run", "RUNNING", AgentUi.GlyphPlayArrow, () => { }, primary: true, busy: true),
                AgentUi.ActionTile("agent.stop", "STOP", AgentUi.GlyphStopCircle, () => _ = StopAsync(), busy: _stopping,
                    accessibilityName: "Stop the run"));
        }

        return AgentUi.ActionRow("agent.actions",
            AgentUi.ActionTile("agent.run", "RUN NOW", AgentUi.GlyphPlayArrow, () => _ = RunNowAsync(), primary: true,
                accessibilityName: "Run the agent now"),
            AgentUi.ActionTile("agent.memory", "MEMORY", AgentUi.GlyphPsychology, () => navigate("memory"),
                accessibilityName: "What the agent learned"));
    }

    // Steps in order. Skipped steps collapse into one tile where the latest one happened.
    private IEnumerable<Element> LedgerTiles()
    {
        var skipped = _ledger.Where(entry => entry.Kind == LedgerKind.Skipped).ToList();
        var lastSkippedSeq = skipped.Count == 0 ? -1 : skipped[^1].Seq;

        foreach (var entry in _ledger)
        {
            if (entry.Kind != LedgerKind.Skipped)
            {
                yield return LedgerTile(entry);
                continue;
            }
            if (entry.Seq != lastSkippedSeq)
                continue;

            yield return SkippedGroupTile(skipped);
            if (_skippedExpanded)
            {
                foreach (var skip in skipped)
                    yield return SkippedReasonTile(skip);
            }
        }
    }

    private Element LedgerTile(LedgerEntry entry)
    {
        var key = $"agent.ledger.{entry.Seq}";
        var (glyph, color) = LedgerGlyph(entry.Kind);
        var text = new List<Element>
        {
            Ui.Label($"{key}.title", entry.Title, 16, bold: true).Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading),
        };
        if (!string.IsNullOrWhiteSpace(entry.Detail))
            text.Add(Ui.Label($"{key}.detail", entry.Detail, 13, color: Ui.TextSecondary).Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading));
        if (entry.CartOpen)
            text.Add(RemoveCartButton(entry).Padding(EdgeSet.Top, 6));

        return new HStack(key)
        {
            Alignment = VerticalAlignment.Top,
            Spacing = 12,
            Children =
            [
                ClockLabel($"{key}.clock", entry.At),
                Ui.Glyph($"{key}.glyph", glyph, 20, color),
                // The released tile is a 3-row Auto grid with RowSpacing 4. MAUI keeps the spacing for empty
                // rows, and the glyph spans all rows. Add the missing spacing to the text column, so that the
                // 24 pt glyph does not add height to a 1-line title-only tile.
                new VStack($"{key}.text") { Alignment = HorizontalAlignment.Leading, Spacing = 4, Children = text.ToArray() }
                    .Padding(EdgeSet.Bottom, 4 * (3 - text.Count)),
            ]
        }
        .Padding(new EdgeInsets(12, 16, 12, 16))
        .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading)
        .Background(Ui.Surface);
    }

    private Element RemoveCartButton(LedgerEntry entry)
    {
        var key = $"agent.ledger.{entry.Seq}.remove";
        if (_removingCarts.Contains(entry.Id))
            return new Progress($"{key}.busy").Tint(Ui.TextPrimary);

        return new Button(key)
        {
            AccessibilityText = $"Remove cart. {entry.Title}",
            Action = () => _ = RemoveCartAsync(entry),
            Children =
            [
                Ui.Label($"{key}.text", "REMOVE CART", 11, bold: true).Tracking(1)
                    .Padding(new EdgeInsets(6, 12, 6, 12))
                    .Frame(minHeight: 44)
                    .Overlay(Shape.Rectangle.Stroke(Ui.TextPrimary, 1)),
            ]
        }.ButtonStyle(PrimitiveButtonStyle.Plain);
    }

    private Element SkippedGroupTile(IReadOnlyList<LedgerEntry> skipped)
    {
        var expanded = _skippedExpanded;
        var hint = expanded ? "Tap to hide reasons" : "Tap for reasons";
        return new Button("agent.skipped")
        {
            AccessibilityText = $"{skipped.Count} skipped. {hint}.",
            // The restore gap is not needed after the restore; removing it here keeps a collapse from leaving blank extent.
            Action = () => SetState(() => { _skippedExpanded = !_skippedExpanded; _restoreOffset = 0; }),
            Children =
            [
                new HStack("agent.skipped.body")
                {
                    Alignment = VerticalAlignment.Top,
                    Spacing = 12,
                    Children =
                    [
                        ClockLabel("agent.skipped.clock", skipped[0].At),
                        Ui.Glyph("agent.skipped.glyph", AgentUi.GlyphSkipNext, 20, Ui.TextSecondary),
                        new VStack("agent.skipped.text")
                        {
                            Alignment = HorizontalAlignment.Leading,
                            Spacing = 2,
                            Children =
                            [
                                Ui.Caps("agent.skipped.label", $"SKIPPED {skipped.Count}").Padding(EdgeSet.Top, 3),
                                Ui.Label("agent.skipped.hint", hint, 16, bold: true),
                            ]
                        },
                        new Spacer("agent.skipped.spacer"),
                        Ui.Glyph("agent.skipped.chevron", expanded ? AgentUi.GlyphExpandLess : AgentUi.GlyphExpandMore, 24)
                            .Frame(maxHeight: double.PositiveInfinity),
                    ]
                }
                .Padding(new EdgeInsets(12, 16, 12, 16))
                .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading)
                .Background(Ui.Surface)
                .ContentShape(Shape.Rectangle),
            ]
        }.ButtonStyle(PrimitiveButtonStyle.Plain);
    }

    private Element SkippedReasonTile(LedgerEntry entry)
    {
        var key = $"agent.skip.{entry.Seq}";
        return new HStack(key)
        {
            Alignment = VerticalAlignment.Top,
            Spacing = 12,
            Children =
            [
                ClockLabel($"{key}.clock", entry.At),
                new VStack($"{key}.text")
                {
                    Alignment = HorizontalAlignment.Leading,
                    Spacing = 2,
                    Children =
                    [
                        Ui.Label($"{key}.title", entry.Title, 14, bold: true),
                        Ui.Label($"{key}.detail", string.IsNullOrWhiteSpace(entry.Detail) ? "No reason recorded" : entry.Detail, 13, color: Ui.TextSecondary),
                    ]
                }.Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading),
            ]
        }
        .Padding(new EdgeInsets(10, 48, 10, 16))
        .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading)
        .Background(Ui.Surface);
    }

    private static Element ClockLabel(string key, DateTimeOffset at) =>
        Ui.Label(key, AgentText.Clock(at), 12, color: Ui.TextSecondary).Padding(EdgeSet.Top, 2);

    private static (string Glyph, Color Color) LedgerGlyph(LedgerKind kind) => kind switch
    {
        LedgerKind.Started => (AgentUi.GlyphPlayArrow, Ui.TextPrimary),
        LedgerKind.Learned => (AgentUi.GlyphPsychology, Ui.TextPrimary),
        LedgerKind.Checked => (AgentUi.GlyphStorefront, Ui.TextPrimary),
        LedgerKind.Skipped => (AgentUi.GlyphSkipNext, Ui.TextSecondary),
        LedgerKind.Ranking => (AgentUi.GlyphLeaderboard, Ui.TextPrimary),
        LedgerKind.Proposed => (AgentUi.GlyphRecommend, Ui.Accent),
        LedgerKind.EvidenceChecked => (AgentUi.GlyphFactCheck, Ui.TextPrimary),
        LedgerKind.CartCreating => (AgentUi.GlyphAddShoppingCart, Ui.TextPrimary),
        LedgerKind.CartReady => (AgentUi.GlyphShoppingCart, Ui.Accent),
        LedgerKind.CartRemoved => (AgentUi.GlyphRemoveShoppingCart, Ui.TextSecondary),
        LedgerKind.Ordering => (AgentUi.GlyphShoppingCartCheckout, Ui.TextPrimary),
        LedgerKind.Retrying => (AgentUi.GlyphReplay, Ui.Warning),
        LedgerKind.Ordered => (AgentUi.GlyphReceiptLong, Ui.Accent),
        LedgerKind.OrderReceived => (AgentUi.GlyphInventory, Ui.Accent),
        LedgerKind.DuplicateOrder => (AgentUi.GlyphWarning, Ui.Error),
        LedgerKind.Notice => (AgentUi.GlyphInfo, Ui.TextPrimary),
        LedgerKind.NothingToDo => (AgentUi.GlyphTaskAlt, Ui.TextPrimary),
        LedgerKind.NeedsCheckIn => (AgentUi.GlyphChecklist, Ui.Warning),
        LedgerKind.Stopped => (AgentUi.GlyphStopCircle, Ui.TextPrimary),
        LedgerKind.Completed => (AgentUi.GlyphDoneAll, Ui.TextPrimary),
        LedgerKind.Failed => (AgentUi.GlyphError, Ui.Error),
        _ => (AgentUi.GlyphInfo, Ui.TextPrimary),
    };

    private Element ProposalTile(Proposal proposal)
    {
        var label = $"{AgentText.ProposalKind(proposal)}{AgentText.Separator}{proposal.RoasterName.ToUpperInvariant()}";
        var status = $"{AgentText.Money(proposal.Price, proposal.Currency)}{AgentText.Separator}"
            + AgentText.ProposalStatusText(proposal).ToUpperInvariant();
        return AgentUi.InfoTile($"agent.pick.{proposal.Id:N}", label, proposal.ProductTitle,
            () => openProposal(proposal.Id),
            proposal.IsFavoriteReorder ? AgentUi.GlyphQuickReorder : AgentUi.GlyphRecommend,
            Ui.Accent,
            status);
    }
}
