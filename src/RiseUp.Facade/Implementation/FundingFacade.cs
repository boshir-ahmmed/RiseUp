using System.Security.Cryptography;
using System.Text.RegularExpressions;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Connections;
using RiseUp.Facade.Common;
using RiseUp.Framework.Results;
using RiseUp.Framework.Time;
using static RiseUp.Entities.Connections.FundingStatus;

namespace RiseUp.Facade.Investments;

public sealed partial class FundingFacade(IFundingRepository repo, IUnitOfWork uow, ActivityRecorder activity,
    IClock clock, FundingOptions options, IPaymentGateway gateway, IMalwareScanner scanner,
    IFundingProtector protector, Verification.IProfileEvidenceFacade verification) : IFundingFacade
{
    public bool Enabled => options.Enabled;
    public decimal Cap => Math.Clamp(options.GatewayCap, 0m, 500000m);
    public bool Hosted => gateway is IHostedPaymentGateway { Mode: PaymentMode.HostedTest };
    private DateOnly Today => DhakaTime.ToDhakaDate(clock.UtcNow);
    private static Error Stale => new(ErrorCodes.Conflict, "This funding case changed or another transfer is open. Review Funding activity.");
    private static Error Invalid(string message) => new(ErrorCodes.Validation, message);
    private static bool Valid(decimal amount) => amount is > 0 and <= 999999999.99m && decimal.Round(amount, 2) == amount;
    private static bool Shared(FundingCase f) => f.SenderLists && f.FounderLists &&
        f.SharedBy(f.SenderId) && f.SharedBy(f.FounderId);
    private static bool Finance(Actor a) => a.AccountId.HasValue && a.IsAdmin(AdminRole.FinanceAdmin);
    private static bool Member(Actor a, FundingPair p, FundingCase f) => p.Accessible && p.FounderId == f.FounderId &&
        p.SenderId == f.SenderId && (a.IsFounder && a.StartupId == p.StartupId && a.AccountId == p.FounderId ||
        a.IsInvestor && a.InvestorId == p.InvestorId && a.AccountId == p.SenderId);
    // A historical reviewer ID alone must never grant access to completed cases.
    private static bool InQueue(FundingCase f) => f.Stage is Review or Hold or Disputed or Appealed ||
        (f.ReviewerId.HasValue && f.Stage is CorrectInvestor or CorrectFounder or Deposit or InvestorTotal or FounderTotal) ||
        f.Attempts.Any(x => x.Status == AttemptStatus.Review);
    private static bool CanReview(Actor a, FundingCase f) => Finance(a) && InQueue(f) &&
        (f.ReviewerId is null || f.ReviewerId == a.AccountId);

    public async Task<Result<List<FundingEntry>>> ListAsync(Actor actor, CancellationToken ct)
    {
        if (!Enabled || actor.AccountId is null || !(actor.IsFounder || actor.IsInvestor || Finance(actor))) return Guard.Forbidden();
        var entries = await repo.ListAsync(actor.IsFounder ? actor.AccountId : null, actor.IsInvestor ? actor.AccountId : null,
            Finance(actor) ? actor.AccountId : null, clock.UtcNow, ct);
        return Result.Success(entries.Where(x => Member(actor, x.Pair, x.Case) || CanReview(actor, x.Case)).ToList());
    }

    public async Task<Result<FundingRoom>> GetAsync(Actor actor, int id, CancellationToken ct)
    {
        if (!Enabled || actor.AccountId is null) return Guard.Forbidden();
        var f = await repo.LoadAsync(id, ct);
        if (f is null) return Guard.NotFound();
        var p = await repo.PairAsync(f.ConnectionId, clock.UtcNow, ct);
        if (p is null || !(Member(actor, p, f) || CanReview(actor, f))) return Guard.Forbidden();
        f.Events.Sort((x, y) => x.Id.CompareTo(y.Id));
        var business = await verification.BusinessStatusAsync(p.StartupId, ct);
        var agreementFile = f.Events.FirstOrDefault(e => e.Action == "Terms proposed" && e.Fingerprint != null)?.Id;
        if (agreementFile == null && f.ContractId.HasValue)
            agreementFile = await repo.AgreementFileAsync(f, ct);
        return Result.Success(new FundingRoom(f, p, actor.IsInvestor, actor.IsFounder,
            Finance(actor) && f.ReviewerId == actor.AccountId, Hosted, Cap, business?.Complete == true,
            f.ContractId is int contract ? await repo.AllocatedAsync(contract, ct) : 0, agreementFile,
            await repo.HasGatewayReviewAsync(f.ConnectionId, f.Id, ct),
            (f.BeforeTransfer || f.Stage is InvestorTotal or FounderTotal or Confirmed) && await repo.UnresolvedAsync(f.ConnectionId, ct),
            (f.BeforeTransfer || f.Stage == Confirmed) && f.Contract?.PaymentDue < Today,
            !f.Active && await repo.ActiveAsync(f.ConnectionId, ct)));
    }

    public async Task<Result<int>> InstallmentAsync(Actor actor, int id, decimal amount, Guid key, bool declared, CancellationToken ct)
    {
        if (!Enabled || !actor.IsInvestor) return Guard.Forbidden();
        await using var tx = await uow.BeginTransactionAsync(ct);
        var room = (await GetAsync(actor, id, ct)).Value;
        if (room is not { IsInvestor: true, TermsAllowed: true, Case.Stage: Confirmed } || room.Case.Contract is not { } agreement)
            return Guard.Forbidden();
        if (amount > room.Remaining) return Invalid("The amount exceeds the unallocated agreement balance.");
        var f = room.Case;
        var terms = new FundingTerms(amount, f.Agreement, f.AgreedOn, f.Purpose, key, declared,
            agreement.InvestmentType, agreement.Round, agreement.PaymentDue, agreement.TotalPaisa / 100m);
        var result = await ProposeAsync(actor, room.Pair.StartupId, room.Pair.InvestorId, terms, null, agreement, ct);
        if (result.IsSuccess) await tx.CommitAsync(ct);
        return result;
    }

    public Task<Result<int>> StartAsync(Actor a, int startup, int investor, FundingTerms t, CancellationToken ct, byte[]? agreementPdf = null) =>
        ProposeAsync(a, startup, investor, t, agreementPdf, null, ct);

    private async Task<Result<int>> ProposeAsync(Actor a, int startup, int investor, FundingTerms t,
        byte[]? agreementPdf, FundingAgreement? existing, CancellationToken ct)
    {
        if (!Enabled || !a.IsInvestor || a.InvestorId != investor) return Guard.Forbidden();
        if (!t.Declared) return Invalid("Confirm the agreed terms before sending.");
        if (!Valid(t.Amount) || t.RequestKey == Guid.Empty || t.AgreedOn == default || t.AgreedOn > Today ||
            t.Agreement?.Length > 64 ||
            string.IsNullOrWhiteSpace(t.Purpose) || t.Purpose.Length > 160)
            return Invalid("Enter a positive amount up to ৳99,99,99,999 with up to two decimals, a purpose and valid date.");
        if (t.InvestmentType == null || !FundingAgreement.Types.Contains(t.InvestmentType) ||
            t.Round == null || !FundingAgreement.Rounds.Contains(t.Round) || t.PaymentDue < Today)
            return Invalid("Choose an investment type and round. Leave the payment date blank or select today or later.");
        if (t.AgreementTotal is decimal total && (!Valid(total) || total < t.Amount))
            return Invalid("The agreement total must cover this transfer and have at most two decimals.");
        var termsEvent = new FundingEvent { ActorId = a.AccountId, Action = "Terms proposed" };
        if (agreementPdf != null && !await AttachAsync(termsEvent, agreementPdf, ct))
            return Invalid("Choose a clean, fictional agreement PDF up to 5 MB.");
        await using var tx = await uow.BeginTransactionAsync(ct);
        var p = await repo.PairAsync(startup, investor, clock.UtcNow, ct);
        if (p is not { Accessible: true } || a.AccountId != p.SenderId) return Guard.Forbidden();
        if (await repo.ActiveAsync(p.Id, ct)) return Stale;
        if (await repo.HasGatewayReviewAsync(p.Id, 0, ct))
            return Invalid("Finance must review an earlier checkout for this connection before you propose another transfer.");
        if (await repo.UnresolvedAsync(p.Id, ct)) return Invalid("Resolve the existing investment dispute before proposing new terms.");
        if (!p.Eligible) return Invalid("Check investor verification and affiliation, founder verification and startup publication before funding.");
        var f = new FundingCase
        {
            ConnectionId = p.Id, FounderId = p.FounderId, SenderId = p.SenderId, Beneficiary = p.Company,
            Contract = existing ?? new FundingAgreement
            {
                InvestmentType = t.InvestmentType, Round = t.Round, PaymentDue = t.PaymentDue,
                TotalPaisa = (long)((t.AgreementTotal ?? t.Amount) * 100)
            },
            RequestKey = t.RequestKey, Agreement = string.IsNullOrWhiteSpace(t.Agreement) ? $"AG-{t.RequestKey:N}" : t.Agreement.Trim(), Purpose = t.Purpose.Trim(), AgreedOn = t.AgreedOn,
            AmountPaisa = (long)(t.Amount * 100), PriorPaisa = await repo.PreviousAsync(p.Id, ct)
        };
        f.Events.Add(termsEvent);
        await DeclareAsync(a, f, "propose", f.RequestKey, ct);
        await repo.AddAsync(f, ct);
        await activity.NotifyAccountAsync(p.FounderId, "Review the proposed sandbox funding terms.", "/funding", ct);
        try { await uow.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (PersistenceConflictException) { return Stale; }
        return Result.Success(f.Id, "Terms sent to the founder.");
    }

    private Task DeclareAsync(Actor actor, FundingCase f, string command, Guid version, CancellationToken ct) =>
        activity.AuditAsync(actor, "Funding declaration v1", $"funding-request:{f.RequestKey}",
            $"accepted {command} | version {version} | agreed paisa {f.AmountPaisa} | cumulative paisa {f.PriorPaisa + f.AmountPaisa}", ct: ct);

    private async Task<Result> MoveAsync(FundingCase f, FundingStatus next, Actor a, FundingEvent e, CancellationToken ct)
    {
        f.Stage = next;
        if (!InQueue(f)) f.ReviewerId = null;
        if (next == Closed) f.MatchedReference = null; // Keep the original evidence events for audit.
        if (f.ReviewerId.HasValue && f.Attempts.Any(x => x.Status == AttemptStatus.Review))
            f.ReconciliationDueUtc ??= clock.UtcNow.AddDays(3);
        else
            f.ReconciliationDueUtc = null;
        f.Active = next is not (Closed or Confirmed or TestValidated or Disputed or Reversed or Refunded or Appealed);
        f.Version = Guid.NewGuid();
        e.ActorId = a.AccountId;
        f.Events.Add(e);
        var url = $"/funding/{f.Id}";
        await activity.AuditAsync(a, "Sandbox funding", $"funding:{f.Id}", e.Action, ct: ct);
        if (e.Action != FundingCase.SharingDecision)
            foreach (var who in new int?[] { f.SenderId, f.FounderId, f.ReviewerId })
                if (who.HasValue && who != a.AccountId)
                    await activity.NotifyAccountAsync(who, $"Funding demo RF-{f.Id} · {e.Action}", url, ct);
        try { await uow.SaveChangesAsync(ct); }
        catch (PersistenceConflictException) { return Result.Failure(Stale); }
        return Result.Success(e.Action + ".");
    }

    public async Task ProcessDeadlinesAsync(CancellationToken ct)
    {
        if (!Enabled) return;
        foreach (var id in await repo.DueAsync(clock.UtcNow, ct))
        {
            var f = await repo.LoadAsync(id, ct);
            if (f != null && f.IsDue(clock.UtcNow) && !(await TimeoutAsync(f, ct)).IsSuccess)
                break; // Discard this scope after a concurrent update. The next tick retries.
        }
    }

    private Task<Result> TimeoutAsync(FundingCase f, CancellationToken ct)
    {
        if (!(f.DueUtc() <= clock.UtcNow))
        {
            f.ReviewerId = null;
            return MoveAsync(f, f.Stage, Actor.System, new() { Action = "Overdue gateway review returned to queue" }, ct);
        }
        var unused = f.Stage is Terms or Choose or BankProof or GatewayFailed;
        var reassignment = f.Stage is Hold or Disputed or Appealed;
        f.ReviewerId = null;
        return MoveAsync(f, unused ? Closed : reassignment ? f.Stage : Hold, Actor.System,
            new() { Action = unused ? "Unused proposal expired" : reassignment ? "Overdue review returned to queue" : "Deadline reached · Finance review required" }, ct);
    }

    public async Task<Result> ActAsync(Actor a, int id, FundingAction input, byte[]? pdf, CancellationToken ct)
    {
        await using var transaction = input.Command is "accept" or "receipt" or "deposit" or "bank" or "match" or "agree" or "confirm" or "challenge" or "uphold" or "partial-refund" or "refund" or "reverse" or "appeal"
            ? await uow.BeginTransactionAsync(ct) : null;
        var result = await ApplyAsync(a, id, input, pdf, ct);
        if (transaction != null && result.IsSuccess) await transaction.CommitAsync(ct);
        return result;
    }

    private async Task<Result> ApplyAsync(Actor a, int id, FundingAction input, byte[]? pdf, CancellationToken ct)
    {
        var r = await GetAsync(a, id, ct);
        if (r.Value is not { } room) return Result.Failure(r.Error);
        var f = room.Case;
        if (input.Version != f.Version) return Result.Failure(Stale);
        if (f.IsDue(clock.UtcNow))
            return await TimeoutAsync(f, ct);
        if (input.Command is "accept" or "receipt" or "deposit" or "match" or "agree" or "confirm" && !input.Declared)
            return Result.Failure(Invalid("Accept the declaration for this step to continue."));
        var investor = room.IsInvestor;
        var founder = room.IsFounder;
        var reviewer = room.Assigned;
        if (input.Command is "accept" or "bank" or "receipt" && f.Contract?.PaymentDue < Today && f.Stage != CorrectInvestor)
            return Result.Failure(Invalid("The agreed payment date has passed. Withdraw these terms and agree a new date."));
        var needsReason = input.Command is "resolve-attempt" or "issue" or "hold" or "fix-debit" or "fix-credit" or "reject"
            or "release" or "challenge" or "appeal" or "uphold" or "reverse" or "partial-refund" or "refund" or "resume";
        var note = needsReason || input.Command == "cancel" ? input.Note?.Trim() : null;
        if (note?.Length > 400) return Result.Failure(Invalid("Keep notes under 400 characters."));
        if (needsReason && string.IsNullOrEmpty(note))
            return Result.Failure(Invalid("Give a short reason without including sensitive account details."));
        if (input.Command is "accept" or "bank" or "receipt" or "deposit" or "match" or "agree" or "confirm" &&
            !room.TermsAllowed)
            return Result.Failure(Invalid("Eligibility or the receiving business changed. Resolve verification or close this case before continuing."));
        if (room.OpenDispute && input.Command is "bank" or "receipt" or "agree" or "confirm")
            return Result.Failure(Invalid("Resolve the open dispute before proceeding with this transfer."));
        if (input.Command is "bank" or "receipt" or "deposit" or "match" or "agree" or "confirm" && !room.PaymentAllowed)
            return Result.Failure(Invalid(room.NeedsReconciliation || room.OtherGatewayReview ? "Finance must review the gateway result first." : "Complete business verification before proceeding with payment."));
        async Task<Result> Move(FundingStatus next, string action)
        {
            if (input.Command is "accept" or "match" or "agree" or "confirm")
                await DeclareAsync(a, f, input.Command, input.Version, ct);
            return await MoveAsync(f, next, a, new() { Action = action, Note = note }, ct);
        }

        if ((input.Command == "agree" && investor && f.Stage == InvestorTotal) ||
            (input.Command == "confirm" && founder && f.Stage == FounderTotal))
        {
            var previous = await repo.PreviousAsync(f.ConnectionId, ct);
            if (f.PriorPaisa != previous)
            {
                f.PriorPaisa = previous;
                return await MoveAsync(f, InvestorTotal, a, new() { Action = "Prior balance changed · approve the updated total" }, ct);
            }
        }

        switch (input.Command)
        {
            case "accept" when founder && f.Stage == Terms:
                return await Move(Choose, "Founder confirmed terms");
            case "cancel" when (investor || founder) && f.Stage is Terms or Choose or BankProof or GatewayFailed:
                return await Move(Closed, founder ? "Founder declined terms" : "Terms withdrawn");
            case "bank" when investor && f.Stage is Choose or GatewayFailed:
                f.OrderNumber = null; // A failed test attempt remains in the event history.
                return await Move(BankProof, "Bank transfer selected");
            case "back" when investor && f.Stage == BankProof:
                return await Move(Choose, "Returned to payment selection");
            case "receipt" when investor && f.Stage is BankProof or CorrectInvestor:
            case "deposit" when founder && f.Stage is Deposit or CorrectFounder:
                return await SubmitProofAsync(room, a, input, pdf, ct);
            case "recheck" when founder && f.Stage == CorrectFounder && f.ReviewerId == null &&
                    room.Credit?.Note == FundingCase.ReferenceMismatch:
                return await Move(CorrectInvestor, "Founder checked the reference · investor review requested");
            case "issue" when (investor || founder) && f.Stage is GatewayPending or Deposit or Review or CorrectInvestor or CorrectFounder or InvestorTotal or FounderTotal:
                return await Move(Hold, "Transfer disputed");
            case "challenge" when (investor || founder) && f.Stage == Confirmed:
                f.ReviewerId = null;
                f.SenderLists = f.FounderLists = f.SenderDiscloses = f.FounderDiscloses = false;
                return await Move(Disputed, FundingCase.DisputeOpened);
            case "appeal" when (investor || founder) && f.Stage is Refunded or Reversed &&
                !f.Events.Any(e => e.Action == "Decision appealed"):
                f.ReviewerId = null;
                return await Move(Appealed, "Decision appealed");
            case "release" when reviewer && (f.Stage is Review or Hold or Disputed or Appealed || room.NeedsReconciliation):
                f.ReviewerId = null;
                return await Move(f.Stage, "Reviewer released assignment");
            case "uphold" when reviewer && f.Stage is Disputed or Appealed && room.PaymentAllowed:
                return await Move(Confirmed, FundingCase.Upheld);
            case "partial-refund" when reviewer && f.Stage is Disputed or Appealed && room.PaymentAllowed:
                if (input.Amount is not decimal refund || !Valid(refund) || refund >= f.NetPaisa / 100m)
                    return Result.Failure(Invalid("Enter a positive refund below the remaining balance with at most two decimal places."));
                var paisa = (long)(refund * 100);
                f.PartialRefundPaisa += paisa;
                return await MoveAsync(f, Confirmed, a,
                    new() { Action = FundingCase.PartialRefund, AmountPaisa = paisa, Note = note }, ct);
            case "refund" when reviewer && f.Stage is Disputed or Appealed:
                return await Move(Refunded, "Simulated full refund recorded");
            case "reverse" when reviewer && f.Stage is Disputed or Appealed:
                return await Move(Reversed, "Simulated reversal recorded");
            case "resume" when reviewer && f.Stage == Hold && room.Debit != null && room.Credit != null &&
                f.OrderNumber == null && !room.NeedsReconciliation:
                return await Move(Review, "Finance reopened evidence review");
            case "claim" when room.Finance && f.ReviewerId is null && (f.Stage is Review or Hold or Disputed or Appealed || room.NeedsReconciliation):
                f.ReviewerId = a.AccountId;
                return await Move(f.Stage, "Finance reviewer assigned");
            case "resolve-attempt" when reviewer && room.NeedsReconciliation:
                var attempt = f.Attempts.SingleOrDefault(x => x.Id == input.AttemptId && x.Status == AttemptStatus.Review);
                if (attempt == null) return Result.Failure(Invalid("Select a flagged checkout for this case."));
                attempt.Status = AttemptStatus.Resolved;
                return await MoveAsync(f, f.Stage, a,
                    new() { Action = FundingCase.GatewayReviewed, Reference = attempt.OrderNumber, Note = note }, ct);
            case "hold" when reviewer && f.Stage == Review:
                return await Move(Hold, "Finance paused the review");
            case "fix-debit" when reviewer && f.Stage is Review or Hold && f.OrderNumber is null:
                return await Move(CorrectInvestor, "Investor correction requested");
            case "fix-credit" when reviewer && f.Stage is Review or Hold && room.Debit != null && f.OrderNumber is null:
                return await Move(CorrectFounder, "Founder correction requested");
            case "reject" when reviewer && f.Stage is Review or Hold:
                return await Move(Closed, "Finance closed the case without confirmation");
            case "match" when reviewer && f.Stage == Review && room.Debit is { } d && room.Credit is { } c:
                if (d.Reference != c.Reference || d.AmountPaisa != f.AmountPaisa || c.AmountPaisa != f.AmountPaisa ||
                    d.ValueDate != c.ValueDate || d.Reference is null)
                    return Result.Failure(Invalid("The bank entries differ. Request a correction."));
                foreach (var entry in new[] { d, c })
                    if (entry.Fingerprint != null && !await repo.OpenedAsync(a.AccountId!.Value, $"funding:{id}/file:{entry.Id}", ct))
                        return Result.Failure(Invalid("Open both current PDF attachments before matching evidence."));
                if (await repo.DuplicateAsync(f.Id, d.Reference, d.Fingerprint, ct) ||
                    await repo.DuplicateAsync(f.Id, d.Reference, c.Fingerprint, ct) ||
                    d.Fingerprint != null && d.Fingerprint == c.Fingerprint)
                    return Result.Failure(Invalid("Resolve duplicate proof before matching."));
                f.MatchedReference = d.Reference;
                return await Move(InvestorTotal, "Finance matched the evidence");
            case "agree" when investor && f.Stage == InvestorTotal:
                return await Move(FounderTotal, "Investor confirmed the total");
            case "confirm" when founder && f.Stage == FounderTotal:
                return await Move(Confirmed, FundingCase.ConfirmedAction);
            case "visibility" when (investor || founder) && f.Stage == Confirmed:
                var mine = room.Sharing.Mine;
                if (mine.Saved && mine.List == input.List && mine.Amount == (input.List && input.Disclose))
                    return Result.Success("Your sharing choices are already saved.");
                var wasShared = Shared(f);
                var wasDisclosed = wasShared && f.FounderDiscloses && f.SenderDiscloses;
                if (investor) { f.SenderLists = input.List; f.SenderDiscloses = input.List && input.Disclose; }
                else { f.FounderLists = input.List; f.FounderDiscloses = input.List && input.Disclose; }
                var nowShared = f.FounderLists && f.SenderLists && f.SharedBy(investor ? f.FounderId : f.SenderId);
                if (nowShared != wasShared || wasDisclosed != (nowShared && f.FounderDiscloses && f.SenderDiscloses))
                    await activity.NotifyAccountAsync(investor ? f.FounderId : f.SenderId,
                        $"Demo profile visibility changed for RF-{f.Id}.", $"/funding/{f.Id}", ct);
                return await Move(Confirmed, FundingCase.SharingDecision);
            default: return Result.Failure(Guard.Forbidden("That action is unavailable at this step."));
        }
    }

    private async Task<bool> AttachAsync(FundingEvent entry, byte[] pdf, CancellationToken ct)
    {
        using var stream = new MemoryStream(pdf, false);
        if (pdf.Length is < 5 or > 5242880 || !pdf.AsSpan().StartsWith("%PDF-"u8) ||
            await scanner.ScanAsync(stream, ct) != ScanVerdict.Clean) return false;
        entry.Fingerprint = Convert.ToHexString(SHA256.HashData(pdf));
        entry.Document = new FundingDocument { ProtectedPdf = protector.Protect(pdf) };
        return true;
    }

    private async Task<Result> SubmitProofAsync(FundingRoom room, Actor actor, FundingAction input, byte[]? pdf, CancellationToken ct)
    {
        var f = room.Case;
        var reference = input.Reference?.Trim().ToUpperInvariant();
        if (reference is null || !Regex.IsMatch(reference, @"\A[A-Z0-9][A-Z0-9/-]{3,63}\z") ||
            input.ValueDate is not { } day || day < f.AgreedOn || day > Today ||
            input.Amount is not { } value || !Valid(value) || (pdf == null) != input.Sample)
            return Result.Failure(Invalid("Check the amount, date, 4–64 character bank reference and choose either the sample or a PDF."));
        var e = new FundingEvent
        {
            Action = room.IsInvestor ? "Transfer receipt submitted" : "Deposit evidence submitted",
            Reference = reference, ValueDate = day, AmountPaisa = (long)(value * 100)
        };
        if (pdf != null && !await AttachAsync(e, pdf, ct))
            return Result.Failure(Invalid("Use a clean, redacted PDF up to 5 MB."));
        if (pdf != null && (await GetAsync(actor, f.Id, ct)).Value?.PaymentAllowed != true)
            return Result.Failure(Invalid("Verification changed. Review eligibility before submitting proof."));
        var other = room.IsInvestor ? room.Credit : room.Debit;
        var next = other == null ? Deposit : Review;
        if (await repo.DuplicateAsync(f.Id, reference, e.Fingerprint, ct) ||
            e.Fingerprint != null && e.Fingerprint == other?.Fingerprint)
            e.Note = "Potential duplicate evidence. Finance review required.";
        else if (e.AmountPaisa != f.AmountPaisa || other != null &&
            (day != other.ValueDate || other.AmountPaisa != f.AmountPaisa))
            e.Note = "Transfer details differ. Finance review required.";
        else if (other != null && reference != other.Reference)
        {
            // Only a reference-only mismatch can be retried. Persist every attempt, including across sessions.
            if (f.ReviewerId == null && f.Events.Count(x => x.Note == FundingCase.ReferenceMismatch && x.ValueDate.HasValue) < 2)
            {
                next = room.IsInvestor ? CorrectInvestor : CorrectFounder;
                e.Note = FundingCase.ReferenceMismatch;
            }
            else e.Note = "References still differ. Finance review required.";
        }
        if (e.Note != null && e.Note != FundingCase.ReferenceMismatch) next = Hold;
        await DeclareAsync(actor, f, input.Command!, input.Version, ct);
        return await MoveAsync(f, next, actor, e, ct);
    }

    public async Task<Result<byte[]>> OpenAsync(Actor a, int id, int eventId, CancellationToken ct)
    {
        var room = (await GetAsync(a, id, ct)).Value;
        if (room is null || (room.Finance && !room.Assigned)) return Guard.NotFound();
        if (room.AgreementFileId != eventId && !room.Case.Events.Any(e =>
            e.Id == eventId && e.Fingerprint != null && (room.Assigned || a.AccountId == e.ActorId)))
            return Guard.NotFound();
        var bytes = await repo.DocumentAsync(eventId, ct);
        if (bytes is null) return Guard.NotFound();
        byte[] pdf;
        try { pdf = protector.Unprotect(bytes); }
        catch (CryptographicException) { return Guard.NotFound("PDF"); }
        await activity.AuditAsync(a, "Opened funding PDF", $"funding:{id}/file:{eventId}", "Private demo evidence", true, ct);
        await uow.SaveChangesAsync(ct);
        return Result.Success(pdf);
    }
}
