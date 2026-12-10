using System.Data;
using System.Net.Mail;
using Microsoft.EntityFrameworkCore;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Governance;
using RiseUp.Entities.Identity;
using RiseUp.Entities.Profiles;
using RiseUp.Framework.Constants;
using RiseUp.Framework.Results;

namespace RiseUp.DataAccess.Services;

/// <summary>Operator-only first administrator provisioning; never exposed as a web endpoint.</summary>
public sealed class AdminBootstrapper(RiseUpDbContext db, IPasswordHasher passwords, IMfaVerifier mfa)
{
    public async Task<Result> CreateAsync(string name, string email, string password, string secret, string code, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 150 || email.Length > 256 ||
            !MailAddress.TryCreate(email, out var address) || address.Address != email || !PasswordPolicy.IsValid(password))
            return Result.Failure(ErrorCodes.Validation, "Supply a name, a valid email and a password meeting the password policy.");
        if (string.IsNullOrWhiteSpace(secret) || !mfa.Verify(secret, code))
            return Result.Failure(ErrorCodes.Validation, "Confirm the new authenticator with its current six-digit code.");

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (await db.UserAccounts.AnyAsync(a => a.PrimaryRole == PrimaryRole.Admin, ct))
            return Result.Failure(ErrorCodes.Conflict, "An administrator already exists. Bootstrap cannot be used again.");
        var normalized = email.Trim().ToUpperInvariant();
        if (await db.UserAccounts.AnyAsync(a => a.NormalizedEmail == normalized, ct))
            return Result.Failure(ErrorCodes.EmailTaken, "That email is already assigned to an account.");
        var account = new UserAccount
        {
            FullName = name.Trim(), Email = email.Trim(), NormalizedEmail = normalized,
            PasswordHash = passwords.Hash(password), PrimaryRole = PrimaryRole.Admin, AdminRole = AdminRole.SuperAdmin,
            EmailVerified = true, MfaEnabled = true, MfaSecret = secret
        };
        db.UserAccounts.Add(account);
        await db.SaveChangesAsync(ct);
        db.MemberProfiles.Add(new MemberProfile { AccountId = account.Id });
        db.AdminAudit.Add(new AdminActionAudit { ActorAccountId = account.Id, ActorRole = "Bootstrap operator",
            Action = "First administrator provisioned", Target = $"account:{account.Id}", Reason = "Operator confirmed authenticator possession through the local bootstrap command." });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Result.Success("First administrator created with an enrolled authenticator.");
    }
}
