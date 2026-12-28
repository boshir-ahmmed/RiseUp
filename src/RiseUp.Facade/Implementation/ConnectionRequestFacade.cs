using Microsoft.Extensions.Logging;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Connections;
using RiseUp.Entities.Conversations;
using RiseUp.Entities.Investors;
using RiseUp.Entities.Startups;
using RiseUp.Entities.Wallets;
using RiseUp.Facade.Common;
using RiseUp.Framework.Constants;
using RiseUp.Framework.Results;
using RiseUp.Framework.Time;

namespace RiseUp.Facade.ConnectionRequests;

public sealed class ConnectionRequestFacade(IConnectionRepository requests, IStartupRepository startups, IInvestorRepository investors,
    IWalletRepository wallets, IConversationRepository conversations, IContentSafetyModel model1, IUnitOfWork uow, IClock clock,
    ActivityRecorder activity, ILogger<ConnectionRequestFacade> logger, IPitchRepository pitchPackages, IMediaRepository media, IProfileRepository memberProfiles, ITeamAccountRepository team, TeamGroupMembership groupMembership) : IConnectionRequestFacade
{
    // ---------------------------------------------------------------- shared eligibility
    private async Task<Error?> PairBlockersAsync(int startupId, int investorId, RequestType type, CancellationToken ct)
    {
        if (await requests.GetBlockAsync(startupId, investorId, ct) is not null) return new Error(ErrorCodes.Blocked, "A block exists between this startup and investor.");
        if (await requests.GetConnectionAsync(startupId, investorId, ct) is not null) return new Error(ErrorCodes.AlreadyConnected, "You are already connected; use your existing conversation.");
        if (await requests.GetPendingForPairAsync(startupId, investorId, ct) is not null)
            return new Error(ErrorCodes.PendingRequestExists, "A pending pitch or invitation already exists for this pair. Nothing was charged.");
        // FR-075/086: after an early rejection, resend only after ORIGINAL send + 14 days (ExpiresAtUtc).
        if (await requests.GetActiveCooldownAsync(startupId, investorId, type, clock.UtcNow, ct) is { } rejected)
            return new Error(ErrorCodes.CooldownActive, $"The previous {type.ToString().ToLowerInvariant()} was declined. You can send again after {rejected.ExpiresAtUtc:yyyy-MM-dd HH:mm} UTC.");
        return null;
    }

    // Advisory only. SendPitchAsync still checks the pair before and after moderation.
    public async Task<IReadOnlyDictionary<int, string>> PitchRestrictionsAsync(Actor actor, int[] investorIds, CancellationToken ct)
    {
        var restrictions = new Dictionary<int, string>();
        if (investorIds.Length == 0 || actor.StartupId is not int sid || !await OwnsStartupAsync(actor, ct)) return restrictions;
        foreach (var pair in await requests.PitchPairStatesAsync(sid, investorIds, clock.UtcNow, ct))
        {
            if (pair.Blocked) restrictions[pair.InvestorId] = "Unavailable for pitching";
            else if (pair.Connected) restrictions[pair.InvestorId] = "Already connected. Use Messages";
            else if (pair.Pending) restrictions[pair.InvestorId] = "Request pending. Check Requests";
            else if (pair.CoolingDown) restrictions[pair.InvestorId] = "Previous pitch declined. Wait until the original 14-day window ends";
        }
        return restrictions;
    }

    private async Task<Error?> PitchEligibilityAsync(Startup startup, InvestorProfile? investor, CancellationToken ct)
    {
        if (startup.IsSuspended) return new Error(ErrorCodes.AccountSuspended, "Your startup account is suspended.");
        if (!startup.IsActiveVerifiedAt(clock.UtcNow)) return new Error(ErrorCodes.NotVerified, "Your startup must be verified before pitching.");
        if (startup.PublicationStatus != PublicationStatus.Published) return new Error(ErrorCodes.Validation, "Publish your startup page in Startup profile before sending a pitch. Your draft is saved and no credit was charged.");
        if (investor is null || !investor.IsActiveVerifiedAt(clock.UtcNow)) return new Error(ErrorCodes.InvestorNotVerified, "This investor is not verified.");
        if (await PairBlockersAsync(startup.Id, investor.Id, RequestType.Pitch, ct) is { } e) return e;
        if (!investor.ReceivePitches || !investor.CanAcceptPitches) return new Error(ErrorCodes.PitchDisabled, "This investor is not accepting pitches right now. No credit was charged.");
        if (!await wallets.HasCreditAsync(startup.Id, ct)) return new Error(ErrorCodes.InsufficientTokens, "You have no credits left. Buy credits to send a pitch.");
        return null;
    }

    // ---------------------------------------------------------------- founder pitch
    public Task<Result<int>> SaveDraftAsync(Actor actor, int? investorId, string text, int? draftId, CancellationToken ct = default) =>
        SaveDraftCoreAsync(actor, investorId, text, draftId, null, ct);

    private async Task<bool> OwnsStartupAsync(Actor actor, CancellationToken ct) =>
        actor.IsFounder && actor.StartupId is int sid && await startups.GetByIdAsync(sid, ct) is { IsDeleted: false } startup &&
        startup.OwnerAccountId == actor.AccountId;

    private async Task<Result<int>> SaveDraftCoreAsync(Actor actor, int? investorId, string text, int? draftId, string? sendKey, CancellationToken ct)
    {
        if (actor.StartupId is null || !await OwnsStartupAsync(actor, ct)) return Guard.Forbidden("Only the Main Startup Owner can write pitches.");
        if (string.IsNullOrWhiteSpace(text) || text.Length > BusinessRules.PitchMax) return new Error(ErrorCodes.Validation, $"Pitch text is required (max {BusinessRules.PitchMax:N0} characters).");
        var draft = draftId is int id ? await requests.GetDraftAsync(id, ct)
            : sendKey is not null ? await requests.GetDraftByKeyAsync(actor.StartupId.Value, sendKey, ct) : null;
        if (draftId.HasValue && draft is null) return Guard.NotFound("Pitch draft");
        if (draft is not null && draft.StartupId != actor.StartupId) return Guard.Forbidden();
        if (draft is null) { draft = new PitchDraft { StartupId = actor.StartupId.Value }; await requests.AddDraftAsync(draft, ct); }
        if (sendKey is not null) draft.SendKey = sendKey;
        draft.InvestorId = investorId; draft.Text = text; draft.State = ModerationState.None; draft.ReasonCode = null;
        try { await uow.SaveChangesAsync(ct); }
        catch (PersistenceConflictException)
        {
            return new Error(ErrorCodes.Conflict, "This draft changed during submission. Reopen it before trying again.");
        }
        return Result.Success(draft.Id, "Draft saved.");
    }

    public async Task<IReadOnlyList<DraftDto>> ListDraftsAsync(Actor actor, CancellationToken ct = default) =>
        actor.StartupId is null || !await OwnsStartupAsync(actor, ct) ? [] :
        (await requests.ListDraftsAsync(actor.StartupId.Value, ct)).Select(d => new DraftDto(d.Id, d.InvestorId, d.Text, d.State, d.ReasonCode, d.SendKey)).ToList();

    /// <summary>
    /// Founder pitch (master prompt §9): manual text → preflight → AI Model 1 (fail-closed) → recheck inside a
    /// serializable transaction → debit 1 credit (Welcome first) + append ledger + create Pending request → commit.
    /// Rejection, AI outage or any ineligibility leaves an editable draft and costs nothing.
    /// </summary>
    public async Task<Result<int>> SendPitchAsync(Actor actor, SendPitchRequest request, CancellationToken ct = default)
    {
        if (!actor.IsFounder || actor.StartupId is null) return Guard.Forbidden("Only the Main Startup Owner can pitch.");
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey)) return new Error(ErrorCodes.Validation, "Missing idempotency key.");
        // A retried POST for an already delivered pitch must never debit twice.
        var replayKey = $"pitch:{actor.StartupId}:{request.IdempotencyKey}";
        if (replayKey.Length > 100) return new Error(ErrorCodes.Validation, "Invalid pitch reference.");
        if (await wallets.LedgerKeyExistsAsync(replayKey, ct)) return new Error(ErrorCodes.PitchAlreadyDelivered, "This pitch was already delivered. Check Sent pitches before starting another.");

        var draftResult = await SaveDraftCoreAsync(actor, request.InvestorId, request.Text, request.DraftId, request.IdempotencyKey, ct);
        if (draftResult.IsFailure) return draftResult;
        var draft = await requests.GetDraftAsync(draftResult.Value, ct);
        if (draft is null) return new Error(ErrorCodes.Conflict, "Reopen Pitch Studio to check the latest draft.");

        var startup = (await startups.GetByIdAsync(actor.StartupId.Value, ct))!;
        var investor = await investors.GetByIdAsync(request.InvestorId, ct);
        if (startup is null || startup.OwnerAccountId != actor.AccountId) return Guard.Forbidden();
        if (await PitchEligibilityAsync(startup, investor, ct) is { } pre) return pre;

        var selected = (request.DocumentIds ?? []).Distinct().Order().ToArray();
        ContentSafetyResult safety;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(model1.Timeout);
            safety = await model1.CheckAsync("pitch", request.Text, cts.Token);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("AI Model 1 failed for pitch draft {DraftId}: {Error}", draft.Id, ex.GetType().Name);
            safety = new ContentSafetyResult(SafetyOutcome.Unavailable, null, "unknown");
        }
        // Moderation runs without database locks. Re-read the submitted draft inside the
        // serializable transaction before applying any result, including a rejection.
        await using var tx = await uow.BeginTransactionAsync(ct);
        // Serialize competing debits before either sender takes shared locks on the same draft or pair.
        var wallet = safety.Outcome == SafetyOutcome.Approve ? await wallets.GetForDebitAsync(startup.Id, ct) : null;
        var latest = await requests.ReadDraftSnapshotAsync(draft.Id, ct);
        if (latest is null || latest.StartupId != startup.Id || latest.SendKey != request.IdempotencyKey ||
            latest.InvestorId != request.InvestorId || latest.Text != request.Text)
            return new Error(ErrorCodes.Conflict, "The draft changed during review. Check the latest version before sending.");

        if (safety.Outcome is not (SafetyOutcome.Approve or SafetyOutcome.Reject) ||
            string.IsNullOrWhiteSpace(safety.ModelVersion) || safety.ModelVersion.Length > 40 || safety.ReasonCode?.Length > 60)
        {
            draft.State = ModerationState.AiUnavailable;
            await uow.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new Error(ErrorCodes.AiTemporarilyUnavailable, "The safety check is unavailable. Your draft is saved, nothing was sent and no credit was charged.");
        }
        if (safety.Outcome == SafetyOutcome.Reject)
        {
            draft.State = ModerationState.Rejected; draft.ReasonCode = safety.ReasonCode;
            await uow.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new Error(ErrorCodes.ContentRejected, SafetyFeedback.For(safety.ReasonCode) + " No credit was charged.");
        }

        // Recheck at commit time: state may have changed while the model was running (master prompt §9).
        // Read snapshots outside the EF identity map after the external moderation call.
        var current = (await startups.GetManyAsync([startup.Id], ct)).SingleOrDefault();
        if (current is null || current.OwnerAccountId != actor.AccountId) return Guard.Forbidden();
        startup = current;
        investor = (await investors.GetManyAsync([request.InvestorId], ct)).SingleOrDefault();
        if (await PitchEligibilityAsync(startup, investor, ct) is { } recheck) return recheck;

        // An omitted selection means no optional files. Never silently substitute or drop a file.
        var package = await pitchPackages.GetPackageAsync(startup.Id, ct);
        if (selected.Length > 0)
        {
            var files = package?.Documents.Where(d => selected.Contains(d.Id)).Select(d => d.MediaId).ToArray() ?? [];
            if (files.Length != selected.Length ||
                (await media.GetManyAsync(files, ct)).Count(a => a.Kind == MediaKind.PitchDocument &&
                    a.OwnerStartupId == startup.Id && a.ScanStatus == ScanStatus.Clean) != selected.Length)
                return new Error(ErrorCodes.Validation, "A selected document is no longer available. Review your attachments and send again. No credit was charged.");
        }

        await requests.ExpirePairAsync(startup.Id, request.InvestorId, clock.UtcNow, ct);
        if (wallet is null || (wallet.WelcomeBalance <= 0 && wallet.PurchasedBalance <= 0))
            return new Error(ErrorCodes.InsufficientTokens, "You have no credits left. Your pitch is saved as a draft.");
        var bucket = wallet.WelcomeBalance > 0 ? TokenBucket.Welcome : TokenBucket.Purchased;   // FR-125
        if (bucket == TokenBucket.Welcome) wallet.WelcomeBalance--; else wallet.PurchasedBalance--;
        var now = clock.UtcNow;
        var pitch = new ConnectionRequest
        {
            Type = RequestType.Pitch, StartupId = startup.Id, InvestorId = investor!.Id, Message = request.Text.Trim(), SentAtUtc = now,
            ExpiresAtUtc = now.Add(BusinessRules.RequestWindow), Status = RequestStatus.Pending, TokenBucket = bucket,
            AiDecisionVersion = safety.ModelVersion, IdempotencyKey = replayKey,
            PackageVersion = package?.PackageVersion, AttachedDocumentIds = string.Join(',', selected),
        };
        await requests.AddAsync(pitch, ct);
        await wallets.AddLedgerAsync(new TokenLedgerEntry { StartupId = startup.Id, Description = $"Pitch delivered → {investor.DisplayName}", Bucket = bucket, Amount = -1, Reference = $"pitch:{request.IdempotencyKey}", IdempotencyKey = replayKey, ActorAccountId = actor.AccountId }, ct);
        requests.RemoveDraft(draft);
        await activity.NotifyAccountAsync(investor.AccountId, $"New pitch from {startup.Name}.", "/requests", ct);
        try
        {
            await uow.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (PersistenceConflictException)
        {
            // Unique pending-pair index or wallet concurrency token rejected a racing request: nothing is debited.
            await tx.RollbackAsync(ct);
            return new Error(ErrorCodes.PendingRequestExists, "Another request for this pair was submitted at the same time. No credit was charged.");
        }
        return Result.Success(pitch.Id, $"Pitch delivered to {investor.DisplayName}. 1 {bucket.ToString().ToLowerInvariant()} credit used.");
    }

    // ---------------------------------------------------------------- investor invitation
    public async Task<Result<int>> SendInvitationAsync(Actor actor, int startupId, string? note, string idempotencyKey, CancellationToken ct = default)
    {
        if (!actor.IsInvestor) return Guard.Forbidden("Only verified investors can send invitations.");
        var key = $"invite:{actor.InvestorId}:{idempotencyKey}";
        if (string.IsNullOrWhiteSpace(idempotencyKey) || key.Length > 100)
            return new Error(ErrorCodes.Validation, "Invalid invitation reference. Refresh the page and try again.");
        await using var tx = await uow.BeginTransactionAsync(ct);
        var investor = (await investors.GetManyAsync([actor.InvestorId!.Value], ct)).SingleOrDefault();
        if (investor is null || investor.AccountId != actor.AccountId) return Guard.Forbidden();
        if (!investor.IsActiveVerifiedAt(clock.UtcNow)) return new Error(ErrorCodes.NotVerified, "Only verified investors can send invitations.");
        if (!investor.HasCurrentAffiliation) return new Error(ErrorCodes.NotVerified, "Verify your current organization or independent role before inviting founders.");
        if (investor.NoFeePledgeAcceptedAtUtc is null) return new Error(ErrorCodes.Validation, "Accept the investor no-fee pledge in settings before inviting founders.");
        var startup = (await startups.GetManyAsync([startupId], ct)).SingleOrDefault();
        if (startup is null || !startup.IsActiveVerifiedAt(clock.UtcNow)) return new Error(ErrorCodes.StartupNotVerified, "Invitations can only be sent to verified startups.");
        if (startup.PublicationStatus != PublicationStatus.Published)
            return new Error(ErrorCodes.Validation, "The startup page is no longer published. No invitation was used.");
        if (note?.Length > 500) return new Error(ErrorCodes.Validation, "Notes are limited to 500 characters.");
        // FR-081: Receive Pitches has no effect on invitations. FR-087: blocked/duplicate attempts never consume allowance.
        if (await PairBlockersAsync(startup.Id, investor.Id, RequestType.Invitation, ct) is { } blocked) return blocked;

        var now = clock.UtcNow;
        await requests.ExpirePairAsync(startup.Id, investor.Id, now, ct);
        var today = DhakaTime.ToDhakaDate(now);   // FR-082/083: Asia/Dhaka civil day, resets at 00:00, no carry-over
        var counter = await requests.GetCounterAsync(investor.Id, today, ct);
        if (counter is null) { counter = new InvitationDailyCounter { InvestorId = investor.Id, DhakaDate = today }; await requests.AddCounterAsync(counter, ct); }
        if (counter.Count >= BusinessRules.DailyInvitationLimit)
            return new Error(ErrorCodes.InvitationDailyLimit, "You have used all 10 invitations for today (Asia/Dhaka). Your allowance resets at midnight.");
        counter.Count++;
        var invitation = new ConnectionRequest
        {
            Type = RequestType.Invitation, StartupId = startup.Id, InvestorId = investor.Id, Message = note?.Trim() ?? "", SentAtUtc = now,
            ExpiresAtUtc = now.Add(BusinessRules.RequestWindow), Status = RequestStatus.Pending, IdempotencyKey = key,
        };
        await requests.AddAsync(invitation, ct);
        await activity.NotifyAccountAsync(startup.OwnerAccountId, $"{investor.DisplayName} sent you an invitation.", "/requests", ct);
        try
        {
            await uow.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (PersistenceConflictException)
        {
            await tx.RollbackAsync(ct);
            return new Error(ErrorCodes.PendingRequestExists, "A request for this pair was created at the same time. Your daily allowance was not used.");
        }
        return Result.Success(invitation.Id, $"Invitation sent to {startup.Name}. {BusinessRules.DailyInvitationLimit - counter.Count} left today.");
    }

    public async Task<int> InvitationsUsedTodayAsync(int investorId, CancellationToken ct = default) =>
        (await requests.GetCounterAsync(investorId, DhakaTime.ToDhakaDate(clock.UtcNow), ct))?.Count ?? 0;

    // ---------------------------------------------------------------- decisions
    /// <summary>
    /// Accepting creates exactly ONE connection and ONE group chat (owner + investor), protected by unique indexes
    /// and a serializable transaction against concurrent double-accepts (FR-089/090). Declines never refund credits.
    /// </summary>
    public async Task<Result> RespondAsync(Actor actor, int requestId, bool accept, string? note, CancellationToken ct = default)
    {
        note = note?.Trim();
        if (note?.Length > 300) return Result.Failure(ErrorCodes.Validation, "Keep the optional decision note within 300 characters.");
        await using var tx = await uow.BeginTransactionAsync(ct);
        var r = await requests.GetByIdAsync(requestId, ct);
        if (r is null) return Result.Failure(Guard.NotFound("Request"));
        var startup = await startups.GetByIdAsync(r.StartupId, ct);
        var investor = await investors.GetByIdAsync(r.InvestorId, ct);
        if (startup is null || investor is null) return Result.Failure(Guard.NotFound("Request"));
        var isRecipient = r.Type == RequestType.Pitch
            ? actor.IsInvestor && actor.InvestorId == investor.Id && actor.AccountId == investor.AccountId && !investor.IsDeleted && !investor.IsSuspended
            : actor.IsFounder && actor.StartupId == startup.Id && actor.AccountId == startup.OwnerAccountId && !startup.IsDeleted && !startup.IsSuspended;
        if (!isRecipient) return Result.Failure(Guard.Forbidden("Only the recipient can decide this request."));
        var now = clock.UtcNow;
        if (r.Status == RequestStatus.Pending && r.StatusAt(now) == RequestStatus.Expired)
        {
            r.Status = RequestStatus.Expired;
            r.DecidedAtUtc = r.ExpiresAtUtc;
            await uow.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        if (r.Status != RequestStatus.Pending) return Result.Failure(ErrorCodes.NotPending, "This request is no longer pending.");

        if (accept && await requests.GetBlockAsync(startup.Id, investor.Id, ct) is not null)
            return Result.Failure(ErrorCodes.Blocked, "This connection is blocked.");
        if (accept && (!startup.IsActiveVerifiedAt(now) || !investor.IsActiveVerifiedAt(now)))
            return Result.Failure(ErrorCodes.NotVerified, "Both parties must have current verification to accept this request.");
        if (accept && !investor.HasCurrentAffiliation)
            return Result.Failure(ErrorCodes.NotVerified, "The investor’s current affiliation must be approved before connecting.");
        r.DecidedAtUtc = now; r.DecisionNote = note;
        if (!accept)
        {
            r.Status = RequestStatus.Rejected;
            await activity.NotifyAccountAsync(r.Type == RequestType.Pitch ? startup.OwnerAccountId : investor.AccountId,
                $"{(r.Type == RequestType.Pitch ? investor.DisplayName : startup.Name)} declined your {r.Type.ToString().ToLowerInvariant()}.", "/requests", ct);
            await uow.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Result.Success("Declined. A new request is possible 14 days after the original send time.");
        }
        if (await requests.GetConnectionAsync(r.StartupId, r.InvestorId, ct) is not null) return Result.Failure(ErrorCodes.AlreadyConnected, "Already connected.");

        r.Status = RequestStatus.Accepted;
        var conversation = new Conversation { StartupId = r.StartupId, InvestorId = r.InvestorId };
        conversation.Members.Add(new ConversationMember { Kind = MemberKind.Owner, AccountId = startup.OwnerAccountId, AddedAtUtc = now });
        conversation.Members.Add(new ConversationMember { Kind = MemberKind.Investor, AccountId = investor.AccountId, AddedAtUtc = now });
        await conversations.AddAsync(conversation, ct);
        try
        {
            await uow.SaveChangesAsync(ct);   // assigns conversation id
            await conversations.AddMessageAsync(new Message { ConversationId = conversation.Id, AuthorKind = MemberKind.Owner, AuthorName = "RiseUp", IsSystem = true, SentAtUtc = now,
                Body = "Connection established. Contact details are now visible to both parties. Investment agreements and transfers happen outside RiseUp." }, ct);
            foreach (var member in await team.ListForStartupAsync(r.StartupId, readOnly: true, ct))
                if (member.Status == TeamAccountStatus.Active && member.GroupMode is TeamGroupMode.All or TeamGroupMode.AllExcept)
                    await groupMembership.AddAsync(conversation, member, ct);
            await requests.AddConnectionAsync(new StartupInvestorConnection { StartupId = r.StartupId, InvestorId = r.InvestorId, ConversationId = conversation.Id }, ct);
            await activity.NotifyAccountAsync(startup.OwnerAccountId, $"You are now connected with {investor.DisplayName}.", $"/conversations/{conversation.Id}", ct);
            await activity.NotifyAccountAsync(investor.AccountId, $"You are now connected with {startup.Name}.", $"/conversations/{conversation.Id}", ct);
            await uow.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (PersistenceConflictException)
        {
            await tx.RollbackAsync(ct);
            return Result.Failure(ErrorCodes.AlreadyConnected, "This pair was connected by a concurrent request.");
        }
        return Result.Success("Accepted — one connection and one private group chat were created.");
    }

    public async Task<int?> ConversationForRequestAsync(Actor actor, int requestId, CancellationToken ct = default)
    {
        var request = await requests.GetByIdAsync(requestId, ct);
        if (request?.Status != RequestStatus.Accepted || !(actor.IsFounder && actor.StartupId == request.StartupId ||
            actor.IsInvestor && actor.InvestorId == request.InvestorId)) return null;
        return (await requests.GetConnectionAsync(request.StartupId, request.InvestorId, ct))?.ConversationId;
    }

    public async Task<IReadOnlyList<ConnectedProfileDto>> ListConnectedStartupsAsync(Actor actor, CancellationToken ct = default)
    {
        if (!actor.IsInvestor || actor.InvestorId is not int investorId) return [];
        var connections = await requests.ListInvestorConnectionsAsync(investorId, ct);
        if (connections.Count == 0) return [];
        var profiles = (await startups.GetManyAsync(connections.Select(c => c.StartupId).ToList(), ct)).ToDictionary(s => s.Id);
        return connections.Select(c =>
        {
            if (!profiles.TryGetValue(c.StartupId, out var s) || s.IsDeleted || s.IsSuspended || s.VerificationStatus == VerificationStatus.Unverified)
                return new ConnectedProfileDto(c.StartupId, c.ConversationId, c.CreatedAtUtc, "Startup profile unavailable", null, null, null, false);
            return new ConnectedProfileDto(s.Id, c.ConversationId, c.CreatedAtUtc, s.Name, s.Industry, s.Location,
                s.LogoMediaId.HasValue ? UrlRewrite.Media(s.LogoMediaId) : null, true);
        }).ToList();
    }

    public async Task<IReadOnlyList<ConnectedProfileDto>> ListConnectedInvestorsAsync(Actor actor, CancellationToken ct = default)
    {
        if (!actor.IsFounder || actor.StartupId is not int startupId) return [];
        var connections = await requests.ListStartupConnectionsAsync(startupId, ct);
        if (connections.Count == 0) return [];
        var matches = await investors.GetManyAsync(connections.Select(c => c.InvestorId).ToList(), ct);
        var visible = matches.Where(i => i.IsActiveVerifiedAt(clock.UtcNow)).ToDictionary(i => i.Id);
        var photos = await memberProfiles.PhotoIdsForAccountsAsync(visible.Values.Select(i => i.AccountId).ToList(), ct);
        return connections.Select(c =>
        {
            if (!visible.TryGetValue(c.InvestorId, out var investor))
                return new ConnectedProfileDto(c.InvestorId, c.ConversationId, c.CreatedAtUtc, "Investor profile unavailable", null, null, null, false);
            var photoUrl = photos.TryGetValue(investor.AccountId, out var photo) ? UrlRewrite.Media(photo) : null;
            return new ConnectedProfileDto(investor.Id, c.ConversationId, c.CreatedAtUtc, investor.DisplayName,
                investor.PublicAffiliation, investor.Location, photoUrl, true);
        }).ToList();
    }

    public async Task<IReadOnlyList<RequestDto>> ListForActorAsync(Actor actor, CancellationToken ct = default)
    {
        IReadOnlyList<ConnectionRequest> list;
        if (actor.StartupId is int sid && await OwnsStartupAsync(actor, ct))
            list = await requests.ListForStartupAsync(sid, ct);
        else if (actor.IsInvestor && actor.InvestorId is int iid &&
            await investors.GetByIdAsync(iid, ct) is { IsDeleted: false } investor && investor.AccountId == actor.AccountId)
            list = await requests.ListForInvestorAsync(iid, ct);
        else return [];
        var sNames = (await startups.GetManyAsync(list.Select(r => r.StartupId).Distinct().ToList(), ct)).ToDictionary(s => s.Id, s => s.Name);
        var participants = (await investors.GetManyAsync(list.Select(r => r.InvestorId).Distinct().ToList(), ct)).ToDictionary(i => i.Id);
        var now = clock.UtcNow;
        var pendingInfoIds = list.Where(r => actor.IsFounder && r.Type == RequestType.Pitch && r.InfoRequestedAtUtc.HasValue
            && r.StatusAt(now) == RequestStatus.Pending).Select(r => r.Id).ToList();
        var awaitingReply = pendingInfoIds.Count == 0 ? [] : (await pitchPackages.ListPitchesAwaitingInfoAsync(pendingInfoIds, ct)).ToHashSet();
        return list.Select(r => new RequestDto(r.Id, r.Type, r.StartupId, sNames.GetValueOrDefault(r.StartupId, "?"), r.InvestorId, participants.GetValueOrDefault(r.InvestorId)?.DisplayName ?? "?",
            r.Message, r.SentAtUtc, r.ExpiresAtUtc, r.StatusAt(now), r.DecisionNote, r.TokenBucket, r.Status == RequestStatus.Rejected ? r.ExpiresAtUtc : null, r.InfoRequestedAtUtc.HasValue, awaitingReply.Contains(r.Id),
            participants.TryGetValue(r.InvestorId, out var participant) && participant.IsActiveVerifiedAt(now) && participant.HasCurrentAffiliation)).ToList();
    }

    public async Task<int> ExpireDueAsync(CancellationToken ct = default)
    {
        var due = await requests.ListPendingDueAsync(clock.UtcNow, 500, ct);
        foreach (var r in due) { r.Status = RequestStatus.Expired; r.DecidedAtUtc = r.ExpiresAtUtc; }   // no refunds (FR-077)
        if (due.Count > 0) await uow.SaveChangesAsync(ct);
        return due.Count;
    }
}
