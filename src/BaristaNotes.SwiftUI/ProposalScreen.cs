using BaristaNotes.Agent.Contracts;
using BaristaNotes.Services.Agent;
using CoreFoundation;
using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;
using UIKit;

namespace BaristaNotes.SwiftUI;

// Port of Pages/ProposalPage.cs: one pick, why, the evidence from your notes, what the agent does not know,
// and the budget. BUY opens the prepared cart in the browser; the order arrives later by webhook, so the
// screen checks again while a cart is open.
internal sealed class ProposalScreen(ServiceProvider services, Action<string> navigate, Action back, Action<int> openShot) : Component
{
    private const string Buy = "BUY";
    private const string NotNow = "NOT NOW";
    private const string Never = "NEVER THIS ROASTER";
    private static readonly TimeSpan OrderCheckInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan OrderCheckLimit = TimeSpan.FromMinutes(15);

    private readonly AgentApiClient _agentApi = services.GetRequiredService<AgentApiClient>();
    private readonly ILogger<ProposalScreen> _logger = services.GetRequiredService<ILogger<ProposalScreen>>();
    private readonly ToastState _toast = new();
    private Guid _proposalId;
    private Proposal? _proposal;
    private string? _error;
    private string? _busy;
    private bool _confirmNever;
    private CancellationTokenSource? _orderWatchCts;

    public void Open(Guid proposalId)
    {
        StopOrderWatch();
        SetState(() => { _proposalId = proposalId; _proposal = null; _error = null; _busy = null; _confirmNever = false; });
        _ = LoadAsync();
    }

    public void Close() => StopOrderWatch();

    private void OnMain(Action action) => DispatchQueue.MainQueue.DispatchAsync(() => SetState(action));

    private async Task LoadAsync()
    {
        if (!_agentApi.IsConnected)
            return;
        var id = _proposalId;
        try
        {
            var proposal = await _agentApi.GetProposalAsync(id);
            OnMain(() =>
            {
                if (id != _proposalId)
                    return;
                Show(proposal);
                _error = null;
                if (proposal.Status == ProposalStatus.CartReady)
                    StartOrderWatch();
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not load proposal {ProposalId}", id);
            OnMain(() => { if (id == _proposalId) _error = AgentText.Unreachable; });
        }
    }

    // Shows the proposal and announces an order that the webhook just delivered. Call inside SetState.
    private void Show(Proposal proposal)
    {
        var previous = _proposal?.Status;
        _proposal = proposal;
        if (previous is not null and not ProposalStatus.Ordered && proposal.Status == ProposalStatus.Ordered)
            _toast.Success(AgentText.ProposalStatusText(proposal));
    }

    private void StartOrderWatch()
    {
        if (_orderWatchCts is not null)
            return;
        var cts = new CancellationTokenSource(OrderCheckLimit);
        _orderWatchCts = cts;
        _ = WatchForOrderAsync(_proposalId, cts);
    }

    private void StopOrderWatch()
    {
        // Cancel only. The watch loop may still read the token, so it is not disposed.
        _orderWatchCts?.Cancel();
        _orderWatchCts = null;
    }

    private async Task WatchForOrderAsync(Guid id, CancellationTokenSource cts)
    {
        var ct = cts.Token;
        try
        {
            while (true)
            {
                await Task.Delay(OrderCheckInterval, ct);
                try
                {
                    var proposal = await _agentApi.GetProposalAsync(id, ct);
                    OnMain(() => { if (id == _proposalId && !ct.IsCancellationRequested) Show(proposal); });
                    if (proposal.Status != ProposalStatus.CartReady)
                        break;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    _logger.LogDebug(ex, "Order check for proposal {ProposalId} failed", id);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        // Ended by itself (order arrived, or the time limit): allow a new watch later.
        DispatchQueue.MainQueue.DispatchAsync(() => { if (_orderWatchCts == cts) _orderWatchCts = null; });
    }

    private async Task RunAsync(string action, Func<Task<Proposal>> call, Func<Proposal, string>? success,
        string failure, bool stopWatch, bool info = false)
    {
        if (_busy is not null)
            return;
        SetState(() => _busy = action);
        try
        {
            var proposal = await call();
            OnMain(() =>
            {
                Show(proposal);
                if (stopWatch)
                    StopOrderWatch();
                if (success is not null && info)
                    _toast.Info(success(proposal));
                else if (success is not null)
                    _toast.Success(success(proposal));
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Proposal action {Action} failed for {ProposalId}", action, _proposalId);
            OnMain(() => _toast.Error(failure));
        }
        finally
        {
            OnMain(() => _busy = null);
        }
    }

    private async Task BuyAsync()
    {
        if (_busy is not null)
            return;
        SetState(() => _busy = Buy);
        try
        {
            var proposal = await _agentApi.PrepareCartAsync(_proposalId);
            OnMain(() => Show(proposal));
            if (!Uri.TryCreate(proposal.CheckoutUrl, UriKind.Absolute, out var checkout))
            {
                OnMain(() => _toast.Error("The shop did not return a checkout link. Try again."));
                return;
            }
            DispatchQueue.MainQueue.DispatchAsync(() =>
            {
                StartOrderWatch();
                UIApplication.SharedApplication.OpenUrl(new NSUrl(checkout.AbsoluteUri), new UIApplicationOpenUrlOptions(), null);
            });
        }
        catch (AgentConflictException ex)
        {
            // For example, the price changed after the pick. Show why, then the new status.
            OnMain(() => _toast.Warning(ex.Message));
            _ = LoadAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not prepare the cart for proposal {ProposalId}", _proposalId);
            OnMain(() => _toast.Error("Could not open the cart. Check that the API and the shop are running."));
        }
        finally
        {
            OnMain(() => _busy = null);
        }
    }

    protected override Element Body()
    {
        var roaster = _proposal?.RoasterName ?? "this roaster";
        // Released AgentTiles.ConfirmAsync (Components/AgentTiles.cs:385-400): a UXDivers SimpleActionPopup,
        // called from ProposalPage.cs:222-229.
        var confirm = _confirmNever
            ? AppPopup.Confirm("proposal.never.confirm", $"Never {roaster}?",
                $"The agent will not suggest coffee from {roaster} again. You can remove this from Memory.", "Never",
                onAction: () =>
                {
                    SetState(() => _confirmNever = false);
                    _ = RunAsync(Never, () => _agentApi.NeverThisRoasterAsync(_proposalId),
                        p => $"The agent will not suggest {p.RoasterName} again.", "Could not save that. Try again.", stopWatch: true);
                },
                onCancel: () => SetState(() => _confirmNever = false))
            : null;
        return _toast.Wrap("proposal.toast", SetState, AppPopup.Over("proposal.popup",
            AgentUi.PageFrame("proposal.page", Header(), Content(), Footer(), navigate, back), confirm,
            onBackgroundTap: () => SetState(() => _confirmNever = false)));
    }

    private Element Header() => _proposal is not { } proposal
        ? AgentUi.HeaderTile("proposal.header", "PICK", _agentApi.IsConnected ? "Loading" : "Not connected")
        : AgentUi.HeaderTile("proposal.header", AgentText.ProposalKind(proposal), proposal.ProductTitle,
            $"{proposal.RoasterName}{AgentText.Separator}replaces {proposal.ForBeanName}");

    private Element Content()
    {
        if (!_agentApi.IsConnected)
            return AgentUi.MessageBody("proposal.none", "NOT CONNECTED", AgentText.NotConnected);
        if (_proposal is not { } proposal)
        {
            return _error is null
                ? AgentUi.LoadingBody("proposal.loading")
                : AgentUi.MessageBody("proposal.error", "PICK UNAVAILABLE", _error, "Retry", () =>
                {
                    SetState(() => _error = null);
                    _ = LoadAsync();
                });
        }

        // The reasons come first: this screen answers "why this one".
        var tiles = new List<Element>
        {
            AgentUi.InfoTile("proposal.status", "STATUS", AgentText.ProposalStatusText(proposal),
                glyph: StatusGlyph(proposal.Status), glyphColor: Ui.Accent),
        };
        if (!string.IsNullOrWhiteSpace(proposal.ActionNote))
            tiles.Add(AgentUi.TextTile("proposal.note", proposal.ActionNote, glyph: AgentUi.GlyphInfo));
        tiles.Add(AgentUi.ActionRow("proposal.money",
            // Released ActionRow is a Grid; both cells fill the row height.
            AgentUi.InfoTile("proposal.price", "PRICE", AgentText.PriceLine(proposal))
                .Frame(maxHeight: double.PositiveInfinity).Background(Ui.Surface),
            AgentUi.InfoTile("proposal.budget", "BUDGET LEFT", AgentText.Money(proposal.BudgetLeft, proposal.Currency))
                .Frame(maxHeight: double.PositiveInfinity).Background(Ui.Surface)));
        tiles.Add(AgentUi.SectionLabel("proposal.why.label", "WHY THIS ONE"));
        tiles.Add(AgentUi.TextTile("proposal.why", proposal.Why));
        tiles.Add(AgentUi.SectionLabel("proposal.evidence.label", "EVIDENCE FROM YOUR NOTES"));
        if (proposal.Evidence.Count == 0)
            tiles.Add(AgentUi.TextTile("proposal.evidence.none", "No notes cited.", secondary: true));
        else
            tiles.AddRange(proposal.Evidence.Select((evidence, i) => EvidenceTile($"proposal.evidence.{i}", evidence)));
        if (proposal.Unknowns.Count > 0)
        {
            tiles.Add(AgentUi.SectionLabel("proposal.unknowns.label", "WHAT I DON'T KNOW"));
            tiles.AddRange(proposal.Unknowns.Select((unknown, i) =>
                AgentUi.TextTile($"proposal.unknown.{i}", unknown, secondary: true, glyph: AgentUi.GlyphInfo, glyphColor: Ui.TextSecondary)));
        }
        if (!string.IsNullOrWhiteSpace(proposal.ProductDetails))
        {
            tiles.Add(AgentUi.SectionLabel("proposal.coffee.label", "THE COFFEE"));
            tiles.Add(AgentUi.TextTile("proposal.coffee", proposal.ProductDetails, secondary: true));
        }
        return AgentUi.ScrollBody("proposal.body", tiles);
    }

    // Released EvidenceTile(): rating glyph, micro heading, 16pt bold quote, 13pt point, chevron; the tile opens the drink.
    private Element EvidenceTile(string key, Evidence evidence)
    {
        var heading = AgentText.EvidenceHeading(evidence);
        var quote = AgentText.Quote(evidence.Note);
        var body = new HStack($"{key}.body")
        {
            Alignment = VerticalAlignment.Center,
            Spacing = 12,
            Children =
            [
                Ui.Glyph($"{key}.rating", RatingGlyph(evidence.Rating), 24, evidence.Rating is null ? Ui.TextSecondary : Ui.TextPrimary)
                    .Frame(maxHeight: double.PositiveInfinity, alignment: Alignment.Top),
                new VStack($"{key}.text")
                {
                    Alignment = HorizontalAlignment.Leading,
                    Spacing = 4,
                    Children =
                    [
                        // Released UILabel counts the kern after the last glyph when it fits the line;
                        // SwiftUI tracking does not. Reserve the 2 pt so truncation matches (4bc6d4e0 probe-g10).
                        Ui.Caps($"{key}.heading", heading.ToUpperInvariant()).LineLimit(1).Padding(EdgeSet.Trailing, 2),
                        Ui.Label($"{key}.quote", quote, 16, bold: true),
                        Ui.Label($"{key}.point", evidence.Point, 13, color: Ui.TextSecondary),
                    ]
                }.Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading),
                Ui.Glyph($"{key}.chevron", Ui.GlyphChevron, 24),
            ]
        }
        .Padding(new EdgeInsets(12, 16, 12, 16))
        .Frame(maxWidth: double.PositiveInfinity)
        .Background(Ui.Surface)
        .ContentShape(Shape.Rectangle);
        var shotId = evidence.ShotId;
        return new Button(key)
        {
            AccessibilityText = $"{heading}. {quote}. {evidence.Point}. Open the drink.",
            Action = () => openShot(shotId),
            Children = [body],
        }.ButtonStyle(PrimitiveButtonStyle.Plain);
    }

    private Element? Footer()
    {
        if (_proposal is not { } proposal || !_agentApi.IsConnected)
            return null;
        var canBuy = proposal.Status is ProposalStatus.Proposed or ProposalStatus.CartReady or ProposalStatus.CartRemoved;
        var canDismiss = proposal.Status is ProposalStatus.Proposed or ProposalStatus.CartReady;
        var canNever = canBuy;
        if (!canBuy && !canDismiss)
            return null;
        var tiles = new List<Element>();
        if (canBuy)
            tiles.Add(AgentUi.ActionTile("proposal.buy", Buy, AgentUi.GlyphShoppingCartCheckout, () => _ = BuyAsync(),
                primary: true, enabled: _busy is null, busy: _busy == Buy,
                accessibilityName: "Buy. Opens the prepared cart in your browser."));
        if (canDismiss)
            tiles.Add(AgentUi.ActionTile("proposal.notnow", NotNow, GlyphSchedule,
                () => _ = RunAsync(NotNow, () => _agentApi.DismissAsync(_proposalId), _ => "Dismissed. Nothing was ordered.",
                    "Could not dismiss this pick. Try again.", stopWatch: true, info: true),
                enabled: _busy is null, busy: _busy == NotNow));
        if (canNever)
            tiles.Add(AgentUi.ActionTile("proposal.never", Never, AgentUi.GlyphBlock,
                () => { if (_busy is null) SetState(() => _confirmNever = true); },
                enabled: _busy is null, busy: _busy == Never));
        return AgentUi.ActionRow("proposal.actions", tiles.ToArray());
    }

    private const string GlyphSchedule = "\ue192";
    private const string GlyphPriceChange = "\uf04a";

    // Released AppIcons.RatingIcons (0..4), neutral when there is no rating.
    private static string RatingGlyph(int? rating) => (rating ?? 2) switch
    {
        0 => "\ue814",
        1 => "\ue811",
        3 => "\ue0ed",
        4 => "\ue815",
        _ => "\ue812",
    };

    private static string StatusGlyph(ProposalStatus status) => status switch
    {
        ProposalStatus.CartReady => AgentUi.GlyphShoppingCart,
        ProposalStatus.Ordered => AgentUi.GlyphReceiptLong,
        ProposalStatus.Dismissed => GlyphSchedule,
        ProposalStatus.CartRemoved => AgentUi.GlyphRemoveShoppingCart,
        ProposalStatus.Stale => GlyphPriceChange,
        _ => AgentUi.GlyphRecommend,
    };
}
