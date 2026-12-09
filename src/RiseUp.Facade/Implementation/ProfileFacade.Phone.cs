using System.Text.RegularExpressions;
using RiseUp.Entities.Identity;
using RiseUp.Entities.Abstractions;
using RiseUp.Facade.Common;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Profiles;

public sealed record PhoneStatus(string? Number, bool Verified, string? PendingNumber, bool DeliveryEnabled);

public sealed partial class ProfileFacade
{
    private Task<UserAccount?> PhoneOwnerAsync(Actor actor, CancellationToken ct) =>
        actor.IsFounder && actor.AccountId is int id ? accounts.GetByIdAsync(id, ct) : Task.FromResult<UserAccount?>(null);

    public async Task<Result<PhoneStatus>> PhoneAsync(Actor actor, CancellationToken ct)
    {
        var user = await PhoneOwnerAsync(actor, ct);
        if (user is null) return Guard.Forbidden();
        var pending = user.PhoneChallenge is not null && user.PhoneRequestedAtUtc > clock.UtcNow.AddMinutes(-10) ? user.PendingPhone : null;
        return Result.Success(new PhoneStatus(user.Phone, user.Phone is not null && user.Phone == user.VerifiedPhone, pending, phoneVerification.Enabled));
    }

    public async Task<Result> RequestCodeAsync(Actor actor, string? number, CancellationToken ct)
    {
        var user = await PhoneOwnerAsync(actor, ct);
        if (user is null) return Result.Failure(Guard.Forbidden());
        if (!phoneVerification.Enabled) return Result.Failure(ErrorCodes.Validation, "SMS delivery is unavailable.");
        var normalized = Regex.Replace(number?.Trim() ?? "", @"[ ()-]", "");
        if (Regex.IsMatch(normalized, @"^01[3-9][0-9]{8}$")) normalized = "+88" + normalized;
        if (!Regex.IsMatch(normalized, @"^\+[1-9][0-9]{7,14}$"))
            return Result.Failure(ErrorCodes.Validation, "Enter a Bangladesh mobile number or include the international country code.");
        if (user.PhoneRequestedAtUtc > clock.UtcNow.AddMinutes(-1)) return Result.Failure(ErrorCodes.Validation, "Wait one minute before requesting another code.");
        user.PhoneRequestedAtUtc = clock.UtcNow;
        user.PendingPhone = normalized;
        user.PhoneChallenge = null;
        try
        {
            // Reserve the send before contacting the provider so simultaneous requests cannot both send.
            await uow.SaveChangesAsync(ct);
            user.PhoneChallenge = await phoneVerification.StartAsync(normalized, ct);
            if (user.PhoneChallenge is null) return Result.Failure(ErrorCodes.Validation, "The code could not be sent. Check the number and try again.");
            await uow.SaveChangesAsync(ct);
        }
        catch (PersistenceConflictException) { return Result.Failure(ErrorCodes.Conflict, "Your verification changed. Reload the page."); }
        return Result.Success("Check your text messages for the verification code.");
    }

    public async Task<Result> ConfirmCodeAsync(Actor actor, string? code, CancellationToken ct)
    {
        var user = await PhoneOwnerAsync(actor, ct);
        if (user is null) return Result.Failure(Guard.Forbidden());
        if (user.PhoneChallenge is null || user.PendingPhone is null || user.PhoneRequestedAtUtc is null || user.PhoneRequestedAtUtc <= clock.UtcNow.AddMinutes(-10)
            || !Regex.IsMatch(code ?? "", @"^[0-9]{4,10}$") || !await phoneVerification.CheckAsync(user.PhoneChallenge, code!, ct))
            return Result.Failure(ErrorCodes.Validation, "The code is incorrect or expired.");
        user.Phone = user.VerifiedPhone = user.PendingPhone;
        user.PendingPhone = user.PhoneChallenge = null;
        try { await uow.SaveChangesAsync(ct); }
        catch (PersistenceConflictException ex) { return Result.Failure(ex.ContactError ?? new Error(ErrorCodes.Conflict, "Your phone record changed. Request a new code.")); }
        return Result.Success("Mobile number verified.");
    }
}
