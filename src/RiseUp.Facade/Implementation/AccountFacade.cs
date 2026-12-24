using FluentValidation;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Identity;
using RiseUp.Entities.Investors;
using RiseUp.Entities.Profiles;
using RiseUp.Entities.Startups;
using RiseUp.Entities.Wallets;
using RiseUp.Facade.Common;
using RiseUp.Facade.Promotions;
using RiseUp.Framework.Constants;
using RiseUp.Framework.Results;
using RiseUp.Framework.Time;

namespace RiseUp.Facade.Identity;

public sealed class AccountFacade(
    IUserAccountRepository accounts, IStartupRepository startups, IInvestorRepository investors, ITeamAccountRepository team,
    IConnectionRepository connections, IWalletRepository wallets, IProfileRepository profiles,
    IPostRepository posts, IPasswordHasher hasher, IMfaVerifier mfa, IUnitOfWork uow, IClock clock, IValidator<RegisterRequest> validator,
    ActivityRecorder activity, IPromotionFacade promotions) : IAccountFacade
{
    private const string VerifyPurpose = "verify-email";
    private const string ResetPurpose = "reset-password";
    private const string MfaPurpose = "mfa-challenge";
    private const string MfaReplayPurpose = "mfa-used-code";

    public async Task<Result<RegisteredAccount>> RegisterAsync(RegisterRequest request, CancellationToken ct = default)
    {
        if (await Guard.ValidateAsync(validator, request, ct) is { } invalid) return invalid;
        var publicName = request.Role == PrimaryRole.Founder && !string.IsNullOrWhiteSpace(request.PublicName) ? request.PublicName.Trim() : null;
        if (publicName is not null && Profiles.ProfileFacade.ValidateName(publicName) is { } error)
            return new Error(ErrorCodes.Validation, $"Public name: {error}");
        var normalized = request.Email.Trim().ToUpperInvariant();
        if (await accounts.FindByNormalizedEmailAsync(normalized, ct) is not null)
            return Result.Failure<RegisteredAccount>(ErrorCodes.EmailTaken, "An account with this email already exists.");

        var now = clock.UtcNow;
        var account = new UserAccount
        {
            Email = request.Email.Trim(), NormalizedEmail = normalized, FullName = request.FullName.Trim(), PublicName = publicName, Phone = ContactPhone.Normalize(request.Phone)!,
            PasswordHash = hasher.Hash(request.Password), PrimaryRole = request.Role,
            AcceptedTermsVersion = BusinessRules.TermsVersion, AcceptedPrivacyVersion = BusinessRules.PrivacyVersion, PolicyAcceptedAtUtc = now,
        };
        await using var transaction = await uow.BeginTransactionAsync(ct);
        try
        {
            var legalName = request.Role == PrimaryRole.Founder ? request.StartupName!.Trim().ToUpperInvariant() : null;
            if (legalName is not null && await startups.LegalNameExistsAsync(legalName, null, ct))
                return new Error(ErrorCodes.Conflict, "Another startup is registered with this legal name.");

            await accounts.AddAsync(account, ct);
            await uow.SaveChangesAsync(ct);

            await profiles.AddAsync(new MemberProfile { AccountId = account.Id }, ct);
            if (request.Role == PrimaryRole.Founder)
            {
                await startups.AddAsync(new Startup
                {
                    OwnerAccountId = account.Id, Name = request.StartupName!.Trim(), NormalizedLegalName = legalName!,
                    Tagline = "", Description = "", Industry = "", Location = "", FoundingYear = 0, Stage = FundingStage.PreSeed,
                    VerificationStatus = VerificationStatus.Unverified, ColorIndex = account.Id % 10,
                }, ct);
            }
            else
            {
                await investors.AddAsync(new InvestorProfile
                {
                    AccountId = account.Id, DisplayName = account.FullName, Affiliation = request.Affiliation?.Trim() ?? "Independent",
                    VerificationStatus = VerificationStatus.Unverified, ReceivePitches = true, ColorIndex = account.Id % 10,
                }, ct);
            }

            var token = await QueueVerificationAsync(account, ct);
            await uow.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return Result.Success(new RegisteredAccount(account.Id, token), "Check your email to verify your account.");
        }
        catch (PersistenceConflictException ex)
        {
            await transaction.RollbackAsync(ct);
            return ex.ContactError ?? new Error(ErrorCodes.Conflict, "The email, contact number, or startup name is already in use. Check the details and try again.");
        }
    }

    private async Task<string> QueueVerificationAsync(UserAccount account, CancellationToken ct)
    {
        var token = SecureTokens.NewUrlToken();
        await accounts.AddTokenAsync(new AccountToken { UserAccountId = account.Id, Purpose = VerifyPurpose, TokenHash = SecureTokens.Hash(token), ExpiresAtUtc = clock.UtcNow.AddDays(2) }, ct);
        await activity.OutboxAsync("email.verify", new { account.Email, token }, ct);
        return token;
    }

    public async Task<Result<string>> ResendVerificationAsync(string email, CancellationToken ct = default)
    {
        var account = await accounts.FindByNormalizedEmailAsync((email ?? "").Trim().ToUpperInvariant(), ct);
        var token = string.Empty;
        if (account is { DeletedAtUtc: null, IsSuspended: false, EmailVerified: false })
        {
            token = await QueueVerificationAsync(account, ct);
            await uow.SaveChangesAsync(ct);
        }
        return Result.Success(token, "If this address needs verification, a new link will be sent.");
    }

    public async Task<Result> VerifyEmailAsync(string token, CancellationToken ct = default)
    {
        const string invalid = "This verification link is invalid or has expired.";
        var account = await ConsumeLinkAsync(VerifyPurpose, token, ct);
        if (account is null) return Result.Failure(ErrorCodes.TokenInvalid, invalid);
        account.EmailVerified = true;
        return await SaveRedemptionAsync("Email verified. You can now sign in.", invalid, ct);
    }

    // A resend must not strand the user while email is in transit. Completing the action
    // consumes every remaining link for that account and purpose in the same save.
    private async Task<UserAccount?> ConsumeLinkAsync(string purpose, string token, CancellationToken ct)
    {
        var record = await accounts.FindTokenAsync(purpose, SecureTokens.Hash(token ?? ""), ct);
        if (record is null || record.UsedAtUtc is not null || record.ExpiresAtUtc <= clock.UtcNow) return null;
        var account = await accounts.GetByIdAsync(record.UserAccountId, ct);
        if (account is not { DeletedAtUtc: null, IsSuspended: false } ||
            (purpose == VerifyPurpose && account.EmailVerified)) return null;

        // Recheck after reading the versioned account in case a password change just committed.
        var now = clock.UtcNow;
        var active = await accounts.ListActiveTokensAsync(account.Id, purpose, now, ct);
        if (!active.Any(t => t.Id == record.Id)) return null;
        foreach (var link in active) link.UsedAtUtc = now;
        return account;
    }

    private async Task InvalidateLinksAsync(int accountId, string purpose, CancellationToken ct)
    {
        var now = clock.UtcNow;
        foreach (var link in await accounts.ListActiveTokensAsync(accountId, purpose, now, ct))
            link.UsedAtUtc = now;
    }

    private async Task<Result> SaveRedemptionAsync(string success, string invalid, CancellationToken ct)
    {
        try { await uow.SaveChangesAsync(ct); }
        catch (PersistenceConflictException) { return Result.Failure(ErrorCodes.TokenInvalid, invalid); }
        return Result.Success(success);
    }

    public async Task<Result<SignedInUser>> SignInAsync(string identifier, string password, CancellationToken ct = default)
    {
        identifier = (identifier ?? "").Trim();
        if (!identifier.Contains('@')) return await SignInTeamMemberAsync(identifier, password, ct);

        var account = await accounts.FindByNormalizedEmailAsync(identifier.ToUpperInvariant(), ct);
        if (account is null) return await SignInTeamMemberAsync(identifier, password, ct);

        var now = clock.UtcNow;
        if (account.DeletedAtUtc is not null || account.IsSuspended)
            return Result.Failure<SignedInUser>(ErrorCodes.InvalidCredentials, "Email, username or password is incorrect.");
        if (account.LockoutEndUtc > now)
            return Result.Failure<SignedInUser>(ErrorCodes.AccountLocked, "Too many failed attempts. Try again in 15 minutes.");

        if (!hasher.Verify(account.PasswordHash, password ?? ""))
        {
            account.FailedLoginCount++;
            if (account.FailedLoginCount >= BusinessRules.MaxFailedLogins)
            {
                account.LockoutEndUtc = now.Add(BusinessRules.LockoutDuration);
                account.FailedLoginCount = 0;
            }
            await uow.SaveChangesAsync(ct);
            return Result.Failure<SignedInUser>(ErrorCodes.InvalidCredentials, "Email, username or password is incorrect.");
        }

        if (!account.EmailVerified) return Result.Failure<SignedInUser>(ErrorCodes.EmailNotVerified, "Please verify your email before signing in.");
        int? startupId = null, investorId = null;
        if (account.PrimaryRole == PrimaryRole.Founder) startupId = (await startups.GetByOwnerAsync(account.Id, ct))?.Id;
        if (account.PrimaryRole == PrimaryRole.Investor) investorId = (await investors.GetByAccountAsync(account.Id, ct))?.Id;
        var mfaRequired = account.PrimaryRole == PrimaryRole.Admin || account.MfaEnabled;
        string? challenge = null;
        if (mfaRequired)
        {
            // Bind the second factor to a short-lived, server-side password proof. Starting
            // another sign-in must not reset the account-wide second-factor failure budget.
            challenge = SecureTokens.NewUrlToken();
            await accounts.AddTokenAsync(new AccountToken { UserAccountId = account.Id, Purpose = MfaPurpose,
                TokenHash = SecureTokens.Hash(challenge + ":" + SessionStamp(account)), ExpiresAtUtc = now.AddMinutes(5) }, ct);
        }
        else
        {
            account.FailedLoginCount = 0;
            account.LockoutEndUtc = null;
        }
        await uow.SaveChangesAsync(ct);
        return Result.Success(new SignedInUser(account.Id, null, account.DisplayName, account.PrimaryRole, account.AdminRole, startupId, investorId, mfaRequired, MfaChallenge: challenge, SecurityStamp: SessionStamp(account)));
    }

    public async Task<Result<SignedInUser>> SignInTeamMemberAsync(string identifier, string password, CancellationToken ct = default)
    {
        var member = await team.FindByLoginAsync((identifier ?? "").Trim(), ct);
        if (member is null || member.Status != TeamAccountStatus.Active || !hasher.Verify(member.PasswordHash, password ?? ""))
            return Result.Failure<SignedInUser>(ErrorCodes.InvalidCredentials, "Email, username or password is incorrect.");
        return Result.Success(new SignedInUser(null, member.Id, member.FullName, PrimaryRole.TeamMember, AdminRole.None, member.StartupId, null, false, member.SessionVersion));
    }

    public Task<bool> IsTeamSessionCurrentAsync(int memberId, int version, CancellationToken ct = default) =>
        team.HasActiveSessionAsync(memberId, version, ct);

    private static string SessionStamp(UserAccount account) => SecureTokens.Hash(
        $"{account.Id}:{account.PasswordHash}:{account.MfaSecret}:{account.MfaEnabled}:{account.PrimaryRole}:{account.AdminRole}");

    public async Task<bool> IsAccountSessionCurrentAsync(int accountId, string stamp, CancellationToken ct = default)
    {
        var account = await accounts.GetByIdAsync(accountId, ct);
        return account is { DeletedAtUtc: null, IsSuspended: false } && SessionStamp(account) == stamp;
    }

    public async Task<Result> ChangePasswordAsync(Actor actor, string currentPassword, string newPassword, CancellationToken ct = default)
    {
        if (!PasswordPolicy.IsValid(newPassword)) return Result.Failure(ErrorCodes.Validation, PasswordPolicy.Requirements);
        await using var transaction = await uow.BeginTransactionAsync(ct);
        if (actor.IsTeamMember && actor.TeamAccountId is int memberId)
        {
            var member = await team.GetByIdAsync(memberId, ct);
            if (member is null || member.Status != TeamAccountStatus.Active || member.StartupId != actor.StartupId)
                return Result.Failure(Guard.Forbidden());
            if (!hasher.Verify(member.PasswordHash, currentPassword ?? ""))
                return Result.Failure(ErrorCodes.InvalidCredentials, "The current password is incorrect.");
            member.PasswordHash = hasher.Hash(newPassword);
            member.SessionVersion++;
        }
        else if (actor.AccountId is int accountId)
        {
            var account = await accounts.GetByIdAsync(accountId, ct);
            if (account is null || account.DeletedAtUtc is not null || account.IsSuspended)
                return Result.Failure(Guard.Forbidden());
            if (!hasher.Verify(account.PasswordHash, currentPassword ?? ""))
                return Result.Failure(ErrorCodes.InvalidCredentials, "The current password is incorrect.");
            account.PasswordHash = hasher.Hash(newPassword);
            await InvalidateLinksAsync(account.Id, ResetPurpose, ct);
        }
        else return Result.Failure(Guard.Forbidden());
        await uow.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Result.Success("Password changed. Please sign in again on each device.");
    }

    public async Task<Result> VerifyMfaAsync(int accountId, string challenge, string code, CancellationToken ct = default)
    {
        await using var transaction = await uow.BeginTransactionAsync(ct);
        var account = await accounts.GetByIdAsync(accountId, ct);
        var proof = account is null ? null : await accounts.FindTokenAsync(MfaPurpose,
            SecureTokens.Hash((challenge ?? "") + ":" + SessionStamp(account)), ct);
        var now = clock.UtcNow;
        if (account is null || account.DeletedAtUtc is not null || account.IsSuspended ||
            proof is null || proof.UserAccountId != accountId || proof.UsedAtUtc is not null || proof.ExpiresAtUtc <= now)
            return Result.Failure(ErrorCodes.TokenInvalid, "This sign-in has expired. Please sign in again.");
        if (account.LockoutEndUtc > now)
            return Result.Failure(ErrorCodes.AccountLocked, "Too many failed attempts. Try again in 15 minutes.");

        // Persist consumed codes as well as challenges, so neither a copied TempData cookie
        // nor a fresh password sign-in can replay the same real TOTP within its validity window.
        var replayHash = SecureTokens.Hash($"{accountId}:{code}");
        var replay = string.IsNullOrEmpty(account.MfaSecret) ? null : await accounts.FindTokenAsync(MfaReplayPurpose, replayHash, ct);
        var valid = mfa.Verify(account.MfaSecret, code) && !(replay?.ExpiresAtUtc > now);
        if (!valid)
        {
            account.FailedLoginCount++;
            if (account.FailedLoginCount >= BusinessRules.MaxFailedLogins)
            {
                account.LockoutEndUtc = now.Add(BusinessRules.LockoutDuration);
                account.FailedLoginCount = 0;
                proof.UsedAtUtc = now;
            }
        }
        else
        {
            proof.UsedAtUtc = now;
            account.FailedLoginCount = 0;
            account.LockoutEndUtc = null;
            if (!string.IsNullOrEmpty(account.MfaSecret))
            {
                if (replay is null)
                    await accounts.AddTokenAsync(new AccountToken { UserAccountId = accountId, Purpose = MfaReplayPurpose,
                        TokenHash = replayHash, ExpiresAtUtc = now.AddSeconds(90), UsedAtUtc = now }, ct);
                else { replay.ExpiresAtUtc = now.AddSeconds(90); replay.UsedAtUtc = now; }
            }
        }
        try
        {
            await uow.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (PersistenceConflictException)
        {
            await transaction.RollbackAsync(ct);
            return Result.Failure(ErrorCodes.InvalidCredentials, "The sign-in was already processed. Please sign in again.");
        }
        return valid ? Result.Success() : Result.Failure(account.LockoutEndUtc > now ? ErrorCodes.AccountLocked : ErrorCodes.InvalidCredentials,
            account.LockoutEndUtc > now ? "Too many failed attempts. Try again in 15 minutes." : "The authentication code is not valid or was already used.");
    }

    public async Task<Result<string>> RequestPasswordResetAsync(string email, CancellationToken ct = default)
    {
        var account = await accounts.FindByNormalizedEmailAsync((email ?? "").Trim().ToUpperInvariant(), ct);
        // Same response whether or not the account exists (no account enumeration).
        if (account is not { DeletedAtUtc: null, IsSuspended: false })
            return Result.Success(string.Empty, "If an account exists, a reset link has been sent.");
        var token = SecureTokens.NewUrlToken();
        await accounts.AddTokenAsync(new AccountToken { UserAccountId = account.Id, Purpose = ResetPurpose, TokenHash = SecureTokens.Hash(token), ExpiresAtUtc = clock.UtcNow.Add(BusinessRules.PasswordResetLifetime) }, ct);
        await activity.OutboxAsync("email.password-reset", new { account.Email, token }, ct);
        await uow.SaveChangesAsync(ct);
        return Result.Success(token, "If an account exists, a reset link has been sent.");
    }

    public async Task<Result> ResetPasswordAsync(string token, string newPassword, CancellationToken ct = default)
    {
        if (!PasswordPolicy.IsValid(newPassword))
            return Result.Failure(ErrorCodes.Validation, PasswordPolicy.Requirements);
        const string invalid = "This reset link is invalid, already used or expired.";
        var account = await ConsumeLinkAsync(ResetPurpose, token, ct);
        if (account is null) return Result.Failure(ErrorCodes.TokenInvalid, invalid);
        account.PasswordHash = hasher.Hash(newPassword);
        // Password recovery must not clear the shared second-factor failure budget.
        if (account.PrimaryRole != PrimaryRole.Admin && !account.MfaEnabled)
        {
            account.FailedLoginCount = 0;
            account.LockoutEndUtc = null;
        }
        return await SaveRedemptionAsync("Password updated. Please sign in.", invalid, ct);
    }

    /// <summary>FR-161–166: revoke access, anonymise, cancel requests, forfeit credits, erase identity evidence.</summary>
    public async Task<Result> DeleteAccountAsync(Actor actor, string confirmation, CancellationToken ct = default)
    {
        if (confirmation != "DELETE") return Result.Failure(ErrorCodes.Validation, "Type DELETE to confirm.");
        if (actor.AccountId is null || !(actor.IsFounder || actor.IsInvestor)) return Result.Failure(Guard.Forbidden());
        var account = await accounts.GetByIdAsync(actor.AccountId.Value, ct);
        if (account is not { DeletedAtUtc: null, IsSuspended: false } || actor.Role != account.PrimaryRole)
            return Result.Failure(Guard.Forbidden());
        if ((actor.IsFounder && (actor.StartupId is null || (await startups.GetByOwnerAsync(account.Id, ct))?.Id != actor.StartupId)) ||
            (actor.IsInvestor && (actor.InvestorId is null || (await investors.GetByAccountAsync(account.Id, ct))?.Id != actor.InvestorId)))
            return Result.Failure(Guard.Forbidden());
        var now = clock.UtcNow;
        var cancelled = 0;

        if (actor.IsFounder && actor.StartupId is int sid && await startups.GetByIdAsync(sid, ct) is { } startup)
        {
            foreach (var r in await connections.ListPendingForStartupAsync(sid, ct)) { r.Status = Entities.Common.RequestStatus.Cancelled; r.DecidedAtUtc = now; r.DecisionNote = "account deleted"; cancelled++; }
            if (await wallets.GetByStartupAsync(sid, ct) is { } wallet)
            {
                if (wallet.WelcomeBalance > 0) await wallets.AddLedgerAsync(new TokenLedgerEntry { StartupId = sid, Description = "Forfeited on account deletion", Bucket = TokenBucket.Welcome, Amount = -wallet.WelcomeBalance, Reference = "deletion", IdempotencyKey = $"forfeit:w:{sid}" }, ct);
                if (wallet.PurchasedBalance > 0) await wallets.AddLedgerAsync(new TokenLedgerEntry { StartupId = sid, Description = "Forfeited on account deletion", Bucket = TokenBucket.Purchased, Amount = -wallet.PurchasedBalance, Reference = "deletion", IdempotencyKey = $"forfeit:p:{sid}" }, ct);
                wallet.WelcomeBalance = 0; wallet.PurchasedBalance = 0;
            }
            foreach (var p in await posts.ListByStartupAsync(sid, false, ct)) { var tracked = await posts.GetByIdAsync(p.Id, ct); if (tracked is not null) tracked.IsHidden = true; }
            // Permanent closure retires managed logins. Temporary deactivation still reserves them.
            foreach (var t in await team.ListForStartupAsync(sid, readOnly: false, ct))
            {
                t.Status = TeamAccountStatus.Deleted;
                t.Email = $"closed-team-{t.Id}@invalid";
                t.Username = $"closed:{t.Id}";
                t.PasswordHash = t.PreviousConversationIds = "";
                t.SessionVersion++;
            }
            await promotions.EndAllForStartupAsync(sid, ct);
            startup.IsDeleted = true; startup.Name = "Deleted startup"; startup.Description = ""; startup.Tagline = "";
        }
        if (actor.IsInvestor && await investors.GetByIdAsync(actor.InvestorId!.Value, ct) is { } investor)
        {
            foreach (var r in await connections.ListPendingForInvestorAsync(investor.Id, ct)) { r.Status = Entities.Common.RequestStatus.Cancelled; r.DecidedAtUtc = now; r.DecisionNote = "account deleted"; cancelled++; }
            investor.IsDeleted = true; investor.DisplayName = "Deleted investor"; investor.Bio = "";
        }
        await InvalidateLinksAsync(account.Id, ResetPurpose, ct);
        await InvalidateLinksAsync(account.Id, VerifyPurpose, ct);
        await InvalidateLinksAsync(account.Id, MfaPurpose, ct);
        account.MfaEnabled = account.EmailVerified = false;
        account.MfaSecret = null;
        account.DeletedAtUtc = now; account.FullName = "Deleted user"; account.PublicName = null; account.Phone = account.VerifiedPhone = account.PhoneChallenge = account.PendingPhone = null; account.PasswordHash = "";
        account.Email = $"deleted-{account.Id}@invalid"; account.NormalizedEmail = account.Email.ToUpperInvariant();
        await activity.AuditAsync(Actor.System, "Account permanently deleted", $"account:{account.Id}", $"{cancelled} pending request(s) cancelled; balances forfeited; eligible identity documents scheduled for erasure", ct: ct);
        await uow.SaveChangesAsync(ct);
        return Result.Success($"Your account was deleted. {cancelled} pending request(s) were cancelled.");
    }
}
