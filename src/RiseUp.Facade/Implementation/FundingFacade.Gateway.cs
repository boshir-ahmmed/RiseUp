using System.Text.Json;
using RiseUp.Entities.Connections;
using RiseUp.Entities.Abstractions;
using RiseUp.Facade.Common;
using RiseUp.Framework.Results;
using static RiseUp.Entities.Connections.FundingStatus;

namespace RiseUp.Facade.Investments;

public sealed partial class FundingFacade
{
    public async Task<Result<string>> CheckoutAsync(Actor actor, int id, Guid version, Uri? origin, CancellationToken ct)
    {
        FundingRoom? room;
        FundingCase f;
        string order;
        FundingPaymentAttempt attempt;
        // Reserve the order under the same serializable check as proposals. Never hold locks over HTTP.
        await using (var tx = await uow.BeginTransactionAsync(ct))
        {
            room = (await GetAsync(actor, id, ct)).Value;
            if (room is not { IsInvestor: true, GatewayAllowed: true, Pair.Eligible: true } ||
                room.Case.Stage is not (Choose or GatewayFailed) || room.Case.Beneficiary != room.Pair.Company)
                return Guard.Forbidden("Sandbox checkout is unavailable for these terms.");
            f = room.Case;
            if (f.Version != version) return Stale;
            if (f.DueUtc() <= clock.UtcNow || f.Contract?.PaymentDue < Today) return Invalid("The payment deadline passed. Review funding activity.");
            order = $"RF-{Guid.NewGuid():N}"[..29];
            f.OrderNumber = order;
            attempt = new FundingPaymentAttempt { OrderNumber = order, AmountPaisa = f.AmountPaisa };
            f.Attempts.Add(attempt);
            var saved = await MoveAsync(f, GatewayPending, actor, new() { Action = "Test checkout requested", Note = order }, ct);
            if (!saved.IsSuccess) return saved.Error;
            await tx.CommitAsync(ct);
        }
        // Only synthetic billing details leave the demo. Never disclose user or bank evidence.
        var customer = new CheckoutCustomer("RiseUp Demo", "sandbox@example.com", "01700000000",
            new BillingAddress("Demo Road", "Dhaka", "1000", "Bangladesh"), origin);
        try
        {
            var session = await gateway.CreateCheckoutAsync(order, room.Amount, customer, ct);
            if (session.IsSandbox) return Result.Success<string>(session.RedirectUrl);
        }
        catch (Exception ex) when (Unavailable(ex) && !ct.IsCancellationRequested) { }
        attempt.Status = AttemptStatus.Failed;
        await MoveAsync(f, GatewayFailed, actor, new() { Action = "Could not open sandbox checkout" }, ct);
        return new Error(ErrorCodes.PaymentUnavailable, "The sandbox did not open. Check the connection or use the bank example.");
    }

    public async Task<Result> ReconcileAsync(string order, CancellationToken ct)
    {
        if (!Enabled || gateway is not IHostedPaymentGateway { Mode: PaymentMode.HostedTest } hosted ||
            order.Length != 29 || !order.StartsWith("RF-", StringComparison.Ordinal)) return Result.Failure(Guard.NotFound());
        var f = await repo.ByOrderAsync(order, ct);
        var attempt = f?.Attempts.SingleOrDefault(a => a.OrderNumber == order);
        if (f == null || attempt == null) return Result.Failure(Guard.NotFound());
        if (attempt.Status is AttemptStatus.Validated or AttemptStatus.Review or AttemptStatus.Resolved)
            return Result.Success("This attempt has already been reviewed.");
        ProviderPayment result;
        // Query the merchant by our saved order. Posted status, amount and validation IDs are untrusted.
        try { result = await hosted.CheckAsync(order, null, ct); }
        catch (Exception ex) when (Unavailable(ex) && !ct.IsCancellationRequested)
        {
            return Result.Failure(ErrorCodes.PaymentUnavailable, "Provider unavailable. Check this attempt again before retrying.");
        }
        if (result.Outcome == ProviderOutcome.Pending) return Result.Success("Still waiting for SSLCOMMERZ. Do not pay again.");
        var current = f.OrderNumber == order && f.Stage == GatewayPending;
        if (result.Outcome == ProviderOutcome.Failed && (string.IsNullOrEmpty(result.OrderNumber) || result.OrderNumber == order))
        {
            if (attempt.Status == AttemptStatus.Failed) return Result.Success("Attempt already marked unsuccessful.");
            attempt.CheckedAtUtc = clock.UtcNow;
            attempt.Status = AttemptStatus.Failed;
            return await MoveAsync(f, current ? GatewayFailed : f.Stage, Actor.System,
                new() { Action = "Test checkout declined or cancelled", Note = order }, ct);
        }
        attempt.CheckedAtUtc = clock.UtcNow;
        if (result.BankReference is { Length: <= 100 }) attempt.ProviderReference = result.BankReference;
        var matched = result.Outcome == ProviderOutcome.Paid && result.OrderNumber == order &&
            result.Amount == attempt.AmountPaisa / 100m && result.Currency == "BDT" &&
            !string.IsNullOrWhiteSpace(attempt.ProviderReference);
        var pair = await repo.PairAsync(f.ConnectionId, clock.UtcNow, ct);
        if (!current || !matched || f.DueUtc() <= clock.UtcNow || pair is not { Accessible: true, Eligible: true } || pair.Company != f.Beneficiary ||
            pair.SenderId != f.SenderId || pair.FounderId != f.FounderId ||
            (await verification.BusinessStatusAsync(pair.StartupId, ct))?.Complete != true)
        {
            // Preserve the selected route and any completed bank transfer when an older order changes.
            // A new flag on a previously completed case needs a new claim.
            if (!InQueue(f)) f.ReviewerId = null;
            attempt.Status = AttemptStatus.Review;
            return await MoveAsync(f, current ? Hold : f.Stage, Actor.System,
                new() { Action = current ? "Gateway response requires review" : "Earlier checkout requires review", Note = order }, ct);
        }
        f.ProviderReference = attempt.ProviderReference;
        attempt.Status = AttemptStatus.Validated;
        return await MoveAsync(f, TestValidated, Actor.System, new() { Action = "Test payment validated" }, ct);
    }

    private static bool Unavailable(Exception e) => e is HttpRequestException or IOException or InvalidDataException
        or OperationCanceledException or JsonException or InvalidOperationException;
}
