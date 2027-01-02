using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Connections;
using RiseUp.Facade.Common;
using RiseUp.Facade.Media;
using RiseUp.Framework.Results;
using RiseUp.Framework.Time;

namespace RiseUp.Facade.Investments;

public sealed class InvestmentFacade(IInvestmentRepository investments, IConnectionRepository connections, IStartupRepository startups,
    IInvestorRepository investors, IFileStorage storage, IMalwareScanner scanner, IUnitOfWork uow, IClock clock, ActivityRecorder activity, NameDirectory names, IFundingRepository sandbox, IProfileRepository profiles, FundingOptions? options = null) : IInvestmentFacade
{
    private sealed record Pair(int ConnectionId, string StartupName, string InvestorName, int OtherAccountId);

    private async Task<Pair?> AccessAsync(Actor actor, int startupId, int investorId, CancellationToken ct)
    {
        if (actor.AccountId is null || !(actor.IsFounder && actor.StartupId == startupId || actor.IsInvestor && actor.InvestorId == investorId)) return null;
        var connection = await connections.GetConnectionAsync(startupId, investorId, ct);
        if (connection is null || await connections.GetBlockAsync(startupId, investorId, ct) is not null) return null;
        var startup = await startups.GetByIdAsync(startupId, ct);
        var investor = await investors.GetByIdAsync(investorId, ct);
        if (startup is not { IsDeleted: false, IsSuspended: false } || investor is not { IsDeleted: false, IsSuspended: false }) return null;
        if (actor.AccountId != (actor.IsFounder ? startup.OwnerAccountId : investor.AccountId)) return null;
        return new Pair(connection.Id, startup.Name, investor.DisplayName, actor.IsFounder ? investor.AccountId : startup.OwnerAccountId);
    }

    public async Task<Result<InvestmentRoom>> GetAsync(Actor actor, int startupId, int investorId, CancellationToken ct)
    {
        var pair = await AccessAsync(actor, startupId, investorId, ct);
        if (pair is null) return Guard.Forbidden();
        var latest = await investments.LatestAsync(pair.ConnectionId, false, ct);
        var published = latest?.Decision == InvestmentDecision.Confirmed ? latest : await investments.LatestAsync(pair.ConnectionId, true, ct);
        InvestmentUpdate? Row(InvestmentRevision? r) => r is null ? null :
            new(r.Id, r.AmountPaisa / 100m, r.AsOf, r.Decision, r.ProposedByAccountId == actor.AccountId, r.EvidenceKey is not null, actor.IsFounder ? r.CompanyApprovedPublication : r.InvestorApprovedPublication, actor.IsFounder ? r.CompanyApprovedAmount : r.InvestorApprovedAmount);
        SharingState? sharing = null;
        if (published is { } record)
        {
            var respondents = await investments.PublicationRespondentsAsync(record.Id, ct);
            var company = new SharingChoice(record.CompanyApprovedPublication ||
                respondents.Contains(actor.IsFounder ? actor.AccountId!.Value : pair.OtherAccountId),
                record.CompanyApprovedPublication, record.CompanyApprovedAmount);
            var investor = new SharingChoice(record.InvestorApprovedPublication ||
                respondents.Contains(actor.IsInvestor ? actor.AccountId!.Value : pair.OtherAccountId),
                record.InvestorApprovedPublication, record.InvestorApprovedAmount);
            var listed = company.List && investor.List &&
                (await investments.ListPublishedAsync(startupId, investorId, clock.UtcNow, ct)).Count > 0;
            sharing = actor.IsFounder ? new(company, investor, listed) : new(investor, company, listed);
        }
        return Result.Success(new InvestmentRoom(startupId, pair.StartupName, investorId, pair.InvestorName, Row(latest), Row(published), sharing));
    }

    public async Task<Result> ProposeAsync(Actor actor, int startupId, int investorId, int previousId, decimal amount, DateOnly asOf, UploadedFile? file, CancellationToken ct)
    {
        var pair = await AccessAsync(actor, startupId, investorId, ct);
        if (pair is null) return Result.Failure(Guard.Forbidden());
        if (amount <= 0 || amount > 9999999999999999.99m || decimal.Round(amount, 2) != amount)
            return Result.Failure(ErrorCodes.Validation, "Enter a positive BDT amount with up to two decimal places.");
        if (asOf == default || asOf > DhakaTime.ToDhakaDate(clock.UtcNow))
            return Result.Failure(ErrorCodes.Validation, "Choose the date through which the investment was received.");
        var latest = await investments.LatestAsync(pair.ConnectionId, false, ct);
        if ((latest?.Id ?? 0) != previousId || latest?.Decision == InvestmentDecision.Pending) return Stale();
        if (file is not null)
        {
            if (file.ContentType != "application/pdf" || file.SizeBytes is <= 0 or > 5242880)
                return Result.Failure(ErrorCodes.Validation, "Choose a PDF up to 5 MB.");
            await using var source = await storage.OpenAsync(file.StorageKey, ct);
            if (source is null || await scanner.ScanAsync(source, ct) != ScanVerdict.Clean)
                return Result.Failure(ErrorCodes.UploadPendingScan, "The document could not be cleared for sharing.");
        }
        await investments.AddAsync(new InvestmentRevision
        {
            ConnectionId = pair.ConnectionId, PreviousRevisionId = previousId, ProposedByAccountId = actor.AccountId!.Value,
            AmountPaisa = (long)(amount * 100), AsOf = asOf, EvidenceKey = file?.StorageKey
        }, ct);
        await activity.NotifyAccountAsync(pair.OtherAccountId, $"{await names.CurrentNameAsync(actor, ct)} asked you to confirm an investment amount.", $"/investments/{startupId}/{investorId}", ct);
        return await SaveAsync("Investment sent for confirmation.", ct);
    }

    public async Task<Result> DecideAsync(Actor actor, int startupId, int investorId, int revisionId, bool publish, bool reviewed, CancellationToken ct)
    {
        var pair = await AccessAsync(actor, startupId, investorId, ct);
        if (pair is null) return Result.Failure(Guard.Forbidden());
        var revision = await investments.GetByIdAsync(revisionId, ct);
        if (revision?.ConnectionId != pair.ConnectionId || revision.Decision != InvestmentDecision.Pending) return Stale();
        var mine = actor.AccountId == revision.ProposedByAccountId;
        if (publish && revision.ProposedByAccountId != pair.OtherAccountId) return Result.Failure(Guard.Forbidden("The other party must confirm your proposal."));
        if (publish && revision.EvidenceKey is not null && (!reviewed || revision.EvidenceOpenedByAccountId != actor.AccountId))
            return Result.Failure(ErrorCodes.Validation, "Review the PDF and confirm that it supports this amount.");
        revision.Decision = publish ? InvestmentDecision.Confirmed : mine ? InvestmentDecision.Withdrawn : InvestmentDecision.Declined;
        revision.DecidedByAccountId = actor.AccountId;
        await activity.NotifyAccountAsync(pair.OtherAccountId, $"{await names.CurrentNameAsync(actor, ct)} {revision.Decision.ToString().ToLowerInvariant()} the investment update.",
            $"/investments/{startupId}/{investorId}", ct);
        return await SaveAsync(publish ? "Investment confirmed. Both parties can now approve public listing and amount visibility separately." : "Proposal closed.", ct);
    }

    public async Task<Result> PublicationConsentAsync(Actor actor, int startupId, int investorId, int revisionId, bool publish, bool showAmount, CancellationToken ct)
    {
        var pair = await AccessAsync(actor, startupId, investorId, ct);
        if (pair is null) return Result.Failure(Guard.Forbidden());
        var revision = await investments.GetByIdAsync(revisionId, ct);
        if (revision?.ConnectionId != pair.ConnectionId || revision.Decision != InvestmentDecision.Confirmed ||
            (await investments.LatestAsync(pair.ConnectionId, true, ct))?.Id != revisionId) return Stale();
        var listed = actor.IsFounder ? revision.CompanyApprovedPublication : revision.InvestorApprovedPublication;
        var disclosed = actor.IsFounder ? revision.CompanyApprovedAmount : revision.InvestorApprovedAmount;
        if (listed == publish && disclosed == (publish && showAmount) &&
            (listed || (await investments.PublicationRespondentsAsync(revisionId, ct)).Contains(actor.AccountId!.Value)))
            return Result.Success("Your publication choices are already saved.");
        if (actor.IsFounder)
        {
            revision.CompanyApprovedPublication = publish;
            revision.CompanyApprovedAmount = publish && showAmount;
        }
        else
        {
            revision.InvestorApprovedPublication = publish;
            revision.InvestorApprovedAmount = publish && showAmount;
        }
        await activity.AuditAsync(actor, "Investment publication consent", $"investment:{revisionId}", $"listing:{publish}; amount:{publish && showAmount}", ct: ct);
        return await SaveAsync(publish ? "Publication preferences saved. Both parties control what appears on profiles."
            : "This investment is private. You can change your approval later.", ct);
    }

    public async Task<Result<Stream>> OpenEvidenceAsync(Actor actor, int startupId, int investorId, int revisionId, CancellationToken ct)
    {
        var pair = await AccessAsync(actor, startupId, investorId, ct);
        if (pair is null) return Guard.Forbidden();
        var revision = await investments.GetByIdAsync(revisionId, ct);
        if (revision?.ConnectionId != pair.ConnectionId || revision.EvidenceKey is null) return Guard.NotFound("Document");
        var stream = await storage.OpenAsync(revision.EvidenceKey, ct);
        if (stream is null) return Guard.NotFound("Document");
        try
        {
            if (revision.Decision == InvestmentDecision.Pending && revision.ProposedByAccountId == pair.OtherAccountId
                && revision.EvidenceOpenedByAccountId != actor.AccountId)
            {
                revision.EvidenceOpenedByAccountId = actor.AccountId;
                await uow.SaveChangesAsync(ct);
            }
            return Result.Success(stream);
        }
        catch (PersistenceConflictException)
        {
            await stream.DisposeAsync();
            return new Error(ErrorCodes.Conflict, "The proposal changed. Reopen the investment record.");
        }
        catch
        {
            await stream.DisposeAsync();
            throw;
        }
    }

    public Task<IReadOnlyList<PublishedInvestment>> ForStartupAsync(int id, CancellationToken ct) => PublishedAsync(id, null, ct);
    public Task<IReadOnlyList<PublishedInvestment>> ForInvestorAsync(int id, CancellationToken ct) => PublishedAsync(null, id, ct);

    private async Task<IReadOnlyList<PublishedInvestment>> PublishedAsync(int? startup, int? investor, CancellationToken ct)
    {
        var rows = await investments.ListPublishedAsync(startup, investor, clock.UtcNow, ct);
        if (options?.Enabled == true)
            rows = rows.Concat(await sandbox.SharedAsync(startup, investor, clock.UtcNow, ct)).ToList();
        if (rows.Count == 0) return rows;
        var people = (await investors.GetManyAsync(rows.Select(r => r.InvestorId).Distinct().ToArray(), ct)).ToDictionary(i => i.Id);
        var photos = await profiles.PhotoIdsForAccountsAsync(people.Values.Select(i => i.AccountId).ToArray(), ct);
        var companies = (await startups.GetManyAsync(rows.Select(r => r.StartupId).Distinct().ToArray(), ct)).ToDictionary(s => s.Id);
        return rows.Select(r =>
        {
            if (people.TryGetValue(r.InvestorId, out var person))
                r = r with
                {
                    InvestorAffiliation = person.PublicAffiliation.Length > 0 ? person.PublicAffiliation : person.InvestorType,
                    InvestorPhotoId = photos.TryGetValue(person.AccountId, out var photo) ? photo : null
                };
            return companies.TryGetValue(r.StartupId, out var company)
                ? r with { StartupIndustry = company.Industry, StartupLogoId = company.LogoMediaId } : r;
        }).ToList();
    }

    private static Result Stale() => Result.Failure(ErrorCodes.Conflict, "The investment record changed. Review the latest proposal and try again.");

    private async Task<Result> SaveAsync(string message, CancellationToken ct)
    {
        try { await uow.SaveChangesAsync(ct); }
        catch (PersistenceConflictException) { return Stale(); }
        return Result.Success(message);
    }
}
