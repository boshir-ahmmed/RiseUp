using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Wallets;
using RiseUp.Facade.Common;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Wallets;

public sealed class WalletFacade(IWalletRepository wallets, IUnitOfWork uow, ActivityRecorder activity) : IWalletFacade
{
    public async Task<Result<WalletDto>> GetAsync(Actor actor, CancellationToken ct = default)
    {
        if (!actor.IsFounder || actor.StartupId is null) return Guard.Forbidden("Only the Main Startup Owner can view the wallet.");
        var wallet = await wallets.GetByStartupAsync(actor.StartupId.Value, ct);
        var ledger = await wallets.ListLedgerAsync(actor.StartupId.Value, 100, ct);
        return Result.Success(new WalletDto(wallet?.WelcomeBalance ?? 0, wallet?.PurchasedBalance ?? 0,
            ledger.Select(l => new LedgerLine(l.Id, l.CreatedAtUtc, DisplayDescription(l), l.Bucket, l.Amount, l.Reference)).ToList()));
    }

    // Older purchases have the original label in the append-only ledger.
    private static string DisplayDescription(TokenLedgerEntry entry)
    {
        if (entry.Reference.StartsWith("order:", StringComparison.Ordinal) &&
            entry.Description.StartsWith("Token purchase · ", StringComparison.Ordinal))
        {
            var orderNumber = entry.Reference["order:".Length..];
            return $"Credit purchase · {entry.Amount} credits (order {orderNumber})";
        }
        return entry.Description;
    }

    /// <summary>Finance Administrator compensating entry (FR-131/158). Never edits history.</summary>
    public async Task<Result> AdjustAsync(Actor admin, int startupId, TokenBucket bucket, int amount, string reason, Guid adjustmentId, CancellationToken ct = default)
    {
        if (!admin.IsAdmin(AdminRole.FinanceAdmin)) return Result.Failure(Guard.Forbidden());
        if (!Enum.IsDefined(bucket) || amount == 0 || string.IsNullOrWhiteSpace(reason) || reason.Trim().Length is < 5 or > 180)
            return Result.Failure(ErrorCodes.Validation, "Choose a credit type, a nonzero amount and a reason of 5–180 characters.");
        if (adjustmentId == Guid.Empty)
            return Result.Failure(ErrorCodes.Validation, "Reload the finance page before submitting this adjustment.");
        // Reuse the form reference on retries. The unique ledger index covers concurrent submissions.
        var key = $"adj:{admin.AccountId}:{adjustmentId:N}";
        if (await wallets.LedgerKeyExistsAsync(key, ct))
            return Result.Failure(ErrorCodes.Conflict, "This adjustment was already posted. No additional credits were changed.");
        var wallet = await wallets.GetByStartupAsync(startupId, ct);
        if (wallet is null) return Result.Failure(Guard.NotFound("Wallet"));
        var current = bucket == TokenBucket.Welcome ? wallet.WelcomeBalance : wallet.PurchasedBalance;
        if ((long)current + amount > int.MaxValue) return Result.Failure(ErrorCodes.Validation, "The resulting balance is too large.");
        if ((long)current + amount < 0) return Result.Failure(ErrorCodes.NegativeBalance, "Adjustment would make the balance negative.");
        if (bucket == TokenBucket.Welcome) wallet.WelcomeBalance += amount; else wallet.PurchasedBalance += amount;
        await wallets.AddLedgerAsync(new TokenLedgerEntry { StartupId = startupId, Description = $"Finance adjustment: {reason.Trim()}", Bucket = bucket, Amount = amount, Reference = "finance", IdempotencyKey = key, ActorAccountId = admin.AccountId }, ct);
        await activity.AuditAsync(admin, "Ledger adjustment", $"startup:{startupId} {amount:+#;-#} {bucket}", reason.Trim(), ct: ct);
        try { await uow.SaveChangesAsync(ct); }
        catch (PersistenceConflictException) { return Result.Failure(ErrorCodes.Conflict, "The wallet changed. Check the latest balance before retrying."); }
        return Result.Success("Compensating entry posted and audited.");
    }
}
