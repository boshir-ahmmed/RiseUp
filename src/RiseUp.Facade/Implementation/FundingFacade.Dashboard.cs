using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Connections;
using RiseUp.Facade.Common;
using RiseUp.Framework.Results;
using RiseUp.Framework.Time;
using static RiseUp.Entities.Connections.FundingStatus;

namespace RiseUp.Facade.Investments;

public sealed partial class FundingFacade
{
    public async Task<Result<FundingDashboard>> DashboardAsync(Actor actor, CancellationToken ct)
    {
        var allowed = await ListAsync(actor, ct);
        if (allowed.Value is not { } entries || actor.AccountId is not int account) return Guard.Forbidden();
        var finance = Finance(actor);
        var now = clock.UtcNow;
        List<FundingPair> connections = finance ? [] :
            (await repo.ConnectionsAsync(actor.IsFounder ? actor.StartupId : null, actor.IsInvestor ? actor.InvestorId : null, now, ct))
            .Where(p => actor.IsInvestor ? p.SenderId == account : p.FounderId == account).ToList();
        var external = connections.Count == 0 ? new Dictionary<int, ExternalFundingDecision>() :
            (await repo.DecisionsAsync(connections.Select(p => p.Id).ToArray(), ct)).ToDictionary(x => x.ConnectionId);
        var history = finance ? await repo.ReviewedAsync(account, ct)
            : await repo.HistoryAsync(entries.Select(x => x.Case.Id).ToArray(), ct);

        var events = history.ToLookup(x => x.CaseId);
        var flagged = entries.Where(x => x.Case.GatewayFlag).Select(x => x.Pair.Id).ToHashSet();
        var disputed = entries.Where(x => x.Case.Stage is Disputed or Appealed).Select(x => x.Pair.Id).ToHashSet();
        var verified = new Dictionary<int, bool>();
        var rows = new List<FundingRow>();
        foreach (var item in entries)
        {
            var f = item.Case;
            var p = item.Pair;
            var issue = f.GatewayFlag || f.Stage is Hold or Disputed or Appealed or CorrectFounder or CorrectInvestor;
            DateTime? due = f.DueUtc();
            if (f.ReconciliationDueUtc is { } review && (due == null || review < due)) due = review;
            if (f.BeforeTransfer && f.Contract?.PaymentDue is { } date && date != DateOnly.MaxValue)
            {
                var cutoff = DhakaTime.FromDhaka(date.ToDateTime(TimeOnly.MaxValue));
                if (due == null || cutoff < due) due = cutoff;
            }

            string? visibility = null;
            if (!finance && f.Stage == Confirmed)
            {
                var changes = events[f.Id];
                var since = changes.Where(x => x.Action == FundingCase.DisputeOpened).Select(x => x.EventId).DefaultIfEmpty().Max();
                bool Saved(int id) => changes.Any(x => x.EventId > since && x.ActorId == id && x.Action == FundingCase.SharingDecision);
                var listed = p.Eligible && p.Company == f.Beneficiary && f.SenderLists && f.FounderLists && Saved(f.SenderId) && Saved(f.FounderId);
                visibility = !listed ? "Private" : f.SenderDiscloses && f.FounderDiscloses ? "Amount publicly visible" : "Listed · Amount private";
            }
            FundingRow Row(string next, bool mine = false, bool blocked = false) =>
                new(item, next, mine, due, issue || blocked) { Visibility = visibility, Overdue = due <= now };
            if (finance)
            {
                var action = f.GatewayFlag ? "Review checkout" : f.Stage switch
                {
                    Disputed or Appealed => "Resolve dispute",
                    Review => "Compare evidence",
                    Hold => "Investigate hold",
                    _ => "Waiting for a participant"
                };
                rows.Add(Row(f.ReviewerId == null ? "Claim case · " + action : action, f.GatewayFlag || f.Stage is Review or Hold or Disputed or Appealed));
                continue;
            }
            if (f.GatewayFlag || f.Active && flagged.Contains(p.Id))
                rows.Add(Row("Finance is checking a checkout · Do not pay again", blocked: true));
            else if (f.BeforeTransfer && f.Contract?.PaymentDue < Today)
                rows.Add(Row("Payment date passed · Close these terms", true, true));
            else if (f.IsDue(now))
                rows.Add(Row(f.BeforeTransfer ? "Expired · Awaiting closure" : "Overdue · Awaiting Finance", blocked: true));
            else if (disputed.Contains(p.Id) && f.Stage is Choose or BankProof or GatewayFailed or InvestorTotal or FounderTotal)
                rows.Add(Row("Awaiting dispute decision", blocked: true));
            else if (f.Active && f.Stage != Hold && (!p.Eligible || p.Company != f.Beneficiary))
                rows.Add(Row("Review eligibility or changed business details", true, true));
            else
            {
                if (f.Active && f.Stage is not (Terms or Hold or GatewayPending))
                {
                    if (!verified.TryGetValue(p.StartupId, out var ready))
                        verified[p.StartupId] = ready = (await verification.BusinessStatusAsync(p.StartupId, ct))?.Complete == true;
                    if (!ready)
                    {
                        rows.Add(Row(actor.IsFounder ? "Complete business verification" : "Waiting for business verification", actor.IsFounder, true));
                        continue;
                    }
                }
                var investor = actor.IsInvestor;
                rows.Add(f.Stage switch
                {
                    Terms => Row(investor ? "Waiting for founder approval" : "Review offer", !investor),
                    Choose or GatewayFailed => Row(investor ? "Choose payment method" : "Waiting for investor", investor),
                    GatewayPending => Row(investor ? "Check payment status" : "Waiting for gateway", investor),
                    BankProof or CorrectInvestor => Row(investor ? "Review and submit proof" : "Waiting for investor proof", investor),
                    Deposit or CorrectFounder => Row(investor ? "Waiting for founder evidence" : "Check incoming deposit", !investor),
                    InvestorTotal => Row(investor ? "Approve total" : "Waiting for investor approval", investor),
                    FounderTotal => Row(investor ? "Waiting for founder approval" : "Confirm total", !investor),
                    Hold or Review or Disputed or Appealed => Row("Waiting for Finance"),
                    Confirmed => Row("Receipt and sharing"),
                    TestValidated => Row("Test receipt only"),
                    _ => Row("View decision")
                });
            }
        }
        return Result.Success(new FundingDashboard(entries, rows.OrderByDescending(x => x.MyTurn)
            .ThenBy(x => x.Finished).ThenBy(x => x.Due ?? DateTime.MaxValue).ToList(), connections, history, now,
            actor.IsFounder && actor.StartupId is int startup ? connections.FirstOrDefault()?.GoalBdt ??
                await repo.FounderGoalAsync(startup, account, ct) : 0, external));
    }
}
