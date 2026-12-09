#if DEBUG
using System.Net;
using System.Net.Http.Json;
using BaristaNotes.Agent.Contracts;

namespace BaristaNotes.Services.Agent.Testing;

/// <summary>
/// DEBUG-only stand-in for the agent API. It answers in process from fixed
/// records: no socket, no key, and no model. The released app and the Next head
/// link this same file, so both apps get the same bytes for the same request.
/// <c>BN_AGENT_FIXTURE=loaded</c> serves the pick; <c>error</c> fails only
/// <c>GET proposals/{id}</c> with HTTP 500, so the Proposal route shows its error state.
/// <c>ordered</c>, <c>stale</c> and <c>removed</c> copy the server transitions that a fixed
/// pick cannot reach: an order that arrives while the cart is ready, a price change at BUY
/// (HTTP 409), and a cart that was removed.
/// <c>running</c> serves a running run whose ledger grows by one step about every 3 s, so the poll path
/// (released AgentPage.cs:240) runs. <c>attach</c> serves the completed run, then a second, longer completed run
/// from <c>runs/latest</c> about 6 s after the first ledger GET, so the attach path (released AgentPage.cs:211) runs.
/// <c>shrink</c> serves a long completed run, then a short completed run from <c>runs/latest</c> about 30 s after the
/// first ledger GET, so a restored scroll offset meets shorter content on the attach path.
/// Only <c>running</c>, <c>attach</c> and <c>shrink</c> honor <c>after</c>.
/// </summary>
public sealed class AgentFixtureHandler(string mode) : HttpMessageHandler
{
    public const string EnvironmentVariable = "BN_AGENT_FIXTURE";

    /// <summary>A reserved host (RFC 2606). The handler is the primary handler, so it is never resolved.</summary>
    public static readonly Uri BaseAddress = new("http://agent-fixture.invalid/");

    /// <summary>Returns the fixture for a known mode; otherwise null.</summary>
    public static AgentFixtureHandler? FromEnvironment() =>
        Environment.GetEnvironmentVariable(EnvironmentVariable) is { } mode
        && mode is "loaded" or "error" or "ordered" or "stale" or "removed" or "running" or "attach" or "shrink"
            ? new AgentFixtureHandler(mode)
            : null;

    const string StaleNote = "The price changed from €17.50 to €19.25 since I picked it. Run the agent again for a fresh pick.";

    static readonly Guid RunId = Guid.Parse("6f1c2a50-0000-4000-8000-000000000001");
    static readonly Guid Run2Id = Guid.Parse("6f1c2a50-0000-4000-8000-000000000003");
    static readonly Guid ProposalId = Guid.Parse("6f1c2a50-0000-4000-8000-000000000002");
    static readonly DateTimeOffset Started = new(2026, 12, 7, 9, 0, 0, TimeSpan.Zero);

    static readonly AgentSettings Settings = new(Autonomy.PrepareCart, 60m, "EUR", ["wickerline", "northfold"], 0);

    static readonly RunInfo Run = new(
        RunId, Started, Started.AddSeconds(42), RunStatus.Completed, Autonomy.PrepareCart, "app",
        "One pick: Wickerline Ethiopia Guji Natural.", RoastersChecked: 2, Skipped: 1, Picks: 1, [ProposalId]);

    static readonly TimeSpan AttachDelay = TimeSpan.FromSeconds(6);

    static readonly TimeSpan ShrinkDelay = TimeSpan.FromSeconds(30);

    static readonly TimeSpan GrowthInterval = TimeSpan.FromSeconds(3);

    static readonly string[] Roasters = ["Wickerline Coffee", "Northfold Roasters", "Harbor Lane", "Copperkettle", "Fieldstone", "Morrow & Daughters", "Little Ember"];

    static readonly CheckInStatus CheckIn = new(Started.AddDays(-3), Due: false, []);

    DateTimeOffset? _growthStart;

    // running: Started, one Checked step per roaster, then the pick and Done.
    // The clock starts at the first ledger GET, so the growth shows on the Agent page, not at launch.
    IReadOnlyList<LedgerEntry> GrowingLedger(bool startClock = true)
    {
        if (startClock)
            _growthStart ??= DateTimeOffset.UtcNow;
        if (_growthStart is null)
            return [];
        var all = new List<LedgerEntry> { new(1, RunId, 0, Started, LedgerKind.Started, "Started a run", null, null, null, null, false) };
        for (var i = 0; i < Roasters.Length; i++)
            all.Add(new(all.Count + 1, RunId, all.Count, Started.AddSeconds(5 * (i + 1)), LedgerKind.Checked, $"Checked {Roasters[i]}", $"{i + 3} coffees", null, null, null, false));
        all.Add(new(all.Count + 1, RunId, all.Count, Started.AddSeconds(40), LedgerKind.Proposed, "Picked Ethiopia Guji Natural", "Wickerline Coffee", "wickerline", ProposalId, null, false));
        all.Add(new(all.Count + 1, RunId, all.Count, Started.AddSeconds(42), LedgerKind.Completed, "Done", "One pick", null, null, null, false));
        var shown = Math.Min(all.Count, 2 + (int)((DateTimeOffset.UtcNow - _growthStart.Value) / GrowthInterval));
        return all.Take(shown).ToList();
    }

    bool GrowthDone => mode == "running" && GrowingLedger(startClock: false).Count == Roasters.Length + 3;

    DateTimeOffset? _attachStart;

    bool Attached => _attachStart is { } start && (mode == "attach" && DateTimeOffset.UtcNow - start >= AttachDelay
        || mode == "shrink" && DateTimeOffset.UtcNow - start >= ShrinkDelay);

    RunInfo Run2 => Run with { Id = Run2Id, StartedAt = Started.AddHours(1), EndedAt = Started.AddHours(1).AddSeconds(42), RoastersChecked = Roasters.Length, Skipped = 0 };

    RunInfo CurrentRun() => mode == "running" && !GrowthDone ? Run with { Status = RunStatus.Running, EndedAt = null }
        : Attached ? Run2 : Run;

    // shrink: run 1 checks each roaster three times (more than three screens); run 2 is the short fixed ledger.
    IReadOnlyList<LedgerEntry> LongLedger()
    {
        var all = new List<LedgerEntry> { new(1, RunId, 0, Started, LedgerKind.Started, "Started a run", null, null, null, null, false) };
        for (var i = 0; i < Roasters.Length * 3; i++)
            all.Add(new(all.Count + 1, RunId, all.Count, Started.AddSeconds(i + 1), LedgerKind.Checked, $"Checked {Roasters[i % Roasters.Length]}", $"{i + 3} coffees", null, null, null, false));
        all.Add(new(all.Count + 1, RunId, all.Count, Started.AddSeconds(42), LedgerKind.Completed, "Done", "One pick", null, null, null, false));
        return all;
    }

    IReadOnlyList<LedgerEntry> ShortLedger() =>
    [
        new(1, Run2Id, 0, Started.AddHours(1), LedgerKind.Started, "Started a run", null, null, null, null, false),
        new(2, Run2Id, 1, Started.AddHours(1).AddSeconds(42), LedgerKind.Completed, "Done", "No pick", null, null, null, false),
    ];

    // attach: the second run has one Checked step per roaster, so its tiles fill more than one screen.
    IReadOnlyList<LedgerEntry> Run2Ledger()
    {
        var all = new List<LedgerEntry> { new(1, Run2Id, 0, Started.AddHours(1), LedgerKind.Started, "Started a run", null, null, null, null, false) };
        for (var i = 0; i < Roasters.Length; i++)
            all.Add(new(all.Count + 1, Run2Id, all.Count, Started.AddHours(1).AddSeconds(5 * (i + 1)), LedgerKind.Checked, $"Checked {Roasters[i]}", $"{i + 3} coffees", null, null, null, false));
        all.Add(new(all.Count + 1, Run2Id, all.Count, Started.AddHours(1).AddSeconds(42), LedgerKind.Completed, "Done", "No pick", null, null, null, false));
        return all;
    }

    IReadOnlyList<LedgerEntry> LedgerFor(HttpRequestMessage request)
    {
        if (mode is "attach" or "shrink")
            _attachStart ??= DateTimeOffset.UtcNow;
        if (mode is not ("running" or "attach" or "shrink"))
            return Ledger();
        var run2 = request.RequestUri?.AbsolutePath.Contains(Run2Id.ToString(), StringComparison.Ordinal) == true;
        var query = request.RequestUri?.Query.TrimStart('?').Split('&') ?? [];
        var after = query.Where(part => part.StartsWith("after=", StringComparison.Ordinal))
            .Select(part => int.TryParse(part["after=".Length..], out var value) ? value : -1).DefaultIfEmpty(-1).First();
        var ledger = mode switch
        {
            "attach" => run2 ? Run2Ledger() : Ledger(),
            "shrink" => run2 ? ShortLedger() : LongLedger(),
            _ => GrowingLedger(),
        };
        return ledger.Where(entry => entry.Seq > after).ToList();
    }

    ProposalStatus _status = mode == "removed" ? ProposalStatus.CartRemoved : ProposalStatus.Proposed;
    string? _note;
    string? _cartId = mode == "removed" ? "fixture-cart" : null;
    string? _checkoutUrl;
    string? _orderNumber;

    Proposal CurrentProposal() => new(
        ProposalId, RunId, ForBagId: 1, ForBeanName: "Fixture House Blend",
        Roaster: "wickerline", RoasterName: "Wickerline Coffee",
        ProductId: 1001, VariantId: 2001,
        ProductTitle: "Ethiopia Guji Natural",
        ProductDetails: "Dried in the cherry on raised beds. Notes of blueberry, jasmine, and dark chocolate. 250 g whole bean.",
        Price: 17.50m, Shipping: 4.90m, Currency: "EUR",
        Why: "You rate naturals higher than washed coffees, and your last bag is almost finished. This one is close to the two drinks you liked most.",
        Evidence:
        [
            new Evidence(1, "You liked the fruit in a natural.", "Bright, berry, sweet finish", 4, new DateTime(2026, 12, 1, 8, 30, 0), "Fixture House Blend"),
            new Evidence(2, "A darker roast was flat for you.", "Flat, bitter", 1, new DateTime(2026, 11, 28, 7, 45, 0), "Fixture House Blend"),
        ],
        Unknowns: ["The roast date is not on the shop page."],
        IsFavoriteReorder: false, BudgetLeft: 42.50m,
        Status: _status, ActionNote: _note, CartId: _cartId, CheckoutUrl: _checkoutUrl, OrderNumber: _orderNumber,
        CreatedAt: Started.AddSeconds(40));

    IReadOnlyList<LedgerEntry> Ledger() =>
    [
        new(1, RunId, 0, Started, LedgerKind.Started, "Started a run", null, null, null, null, false),
        new(2, RunId, 1, Started.AddSeconds(10), LedgerKind.Checked, "Checked Wickerline Coffee", "6 coffees", "wickerline", null, null, false),
        new(3, RunId, 2, Started.AddSeconds(20), LedgerKind.Skipped, "Skipped Northfold Roasters", "Nothing new", "northfold", null, null, false),
        new(4, RunId, 3, Started.AddSeconds(40), LedgerKind.Proposed, "Picked Ethiopia Guji Natural", "Wickerline Coffee", "wickerline", ProposalId, null, false),
        new(5, RunId, 4, Started.AddSeconds(42), LedgerKind.Completed, "Done", "One pick", null, null, null, false),
    ];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri?.AbsolutePath.Trim('/') ?? "";
        var get = request.Method == HttpMethod.Get;
        var proposalPath = $"proposals/{ProposalId}";

        HttpResponseMessage response = (get, path) switch
        {
            (true, "agent/status") => Json(new AgentStatus(Settings, 17.50m, 42.50m, CurrentRun(), CheckIn, null), AgentJsonContext.Default.AgentStatus),
            (true, "agent/settings") => Json(Settings, AgentJsonContext.Default.AgentSettings),
            (true, "runs/latest") => Json(CurrentRun(), AgentJsonContext.Default.RunInfo),
            (true, "checkins/latest") => Json(CheckIn, AgentJsonContext.Default.CheckInStatus),
            (true, "proposals") => Json<IReadOnlyList<Proposal>>([CurrentProposal()], AgentJsonContext.Default.IReadOnlyListProposal),
            (true, _) when path == $"runs/{RunId}" => Json(CurrentRun(), AgentJsonContext.Default.RunInfo),
            (true, _) when path == $"runs/{Run2Id}" && mode is "attach" or "shrink" => Json(Run2, AgentJsonContext.Default.RunInfo),
            (true, _) when path == $"runs/{Run2Id}/ledger" && mode is "attach" or "shrink" => Json(LedgerFor(request), AgentJsonContext.Default.IReadOnlyListLedgerEntry),
            (true, _) when path == $"runs/{RunId}/ledger" => Json(LedgerFor(request), AgentJsonContext.Default.IReadOnlyListLedgerEntry),
            (true, _) when path == proposalPath => mode == "error"
                ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
                : GetProposal(),
            (false, _) when path == $"{proposalPath}/cart" && mode == "stale" => Conflict(),
            (false, _) when path == $"{proposalPath}/cart" => Act(ProposalStatus.CartReady, "Cart ready. Open it to place the order.", "fixture-cart", "https://example.invalid/cart/fixture-cart"),
            (false, _) when path == $"{proposalPath}/dismiss" => Act(ProposalStatus.Dismissed, null, null, null),
            (false, _) when path == $"{proposalPath}/never-roaster" => Act(ProposalStatus.Dismissed, "You will not get picks from Wickerline Coffee again.", null, null),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        };
        response.RequestMessage = request;
        return Task.FromResult(response);
    }

    /// <summary>Server OrderRecorder: the shop webhook marks a ready cart as ordered.</summary>
    HttpResponseMessage GetProposal()
    {
        if (mode == "ordered" && _status == ProposalStatus.CartReady)
        {
            _status = ProposalStatus.Ordered;
            _orderNumber = "1042";
        }

        return Json(CurrentProposal(), AgentJsonContext.Default.Proposal);
    }

    /// <summary>Server POST cart: the recheck finds a new price, so the pick is stale.</summary>
    HttpResponseMessage Conflict()
    {
        _status = ProposalStatus.Stale;
        _note = StaleNote;
        return new HttpResponseMessage(HttpStatusCode.Conflict)
        {
            Content = new StringContent($"{{\"error\":\"{System.Text.Json.JsonEncodedText.Encode(StaleNote)}\"}}",
                System.Text.Encoding.UTF8, "application/json"),
        };
    }

    HttpResponseMessage Act(ProposalStatus status, string? note, string? cartId, string? checkoutUrl)
    {
        _status = status;
        _note = note;
        _cartId = cartId;
        _checkoutUrl = checkoutUrl;
        return Json(CurrentProposal(), AgentJsonContext.Default.Proposal);
    }

    static HttpResponseMessage Json<T>(T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type) =>
        new(HttpStatusCode.OK) { Content = JsonContent.Create(value, type) };
}
#endif
