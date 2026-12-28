using System.Text.Json;
using RiseUp.Entities.Abstractions;
using RiseUp.Facade.Common;
using RiseUp.Framework.Results;
using static RiseUp.Entities.Connections.FundingStatus;

namespace RiseUp.Facade.Investments;

public sealed partial class FundingFacade
{
    public async Task<Result<string>> CheckoutAsync(Actor actor, int id, Guid version, Uri? origin, CancellationToken ct)
    {
        var room = (await GetAsync(actor, id, ct)).Value;
        if (room is not { IsInvestor: true, GatewayAllowed: true, Pair.Eligible: true } ||
            room.Case.Stage is not (Choose or GatewayFailed) || room.Case.Beneficiary != room.Pair.Company)
            return Guard.Forbidden("Sandbox checkout is unavailable for these terms.");
        var f = room.Case;
        if (f.Version != version) return Stale;
        var order = $"RF-{Guid.NewGuid():N}"[..29];
        f.OrderNumber = order;
        var saved = await MoveAsync(f, GatewayPending, actor, new() { Action = "Test checkout requested", Note = order }, ct);
        if (!saved.IsSuccess) return saved.Error;
        // Only synthetic billing details leave the demo. Never disclose user or bank evidence.
        var customer = new CheckoutCustomer("RiseUp Demo", "sandbox@example.com", "01700000000",
            new BillingAddress("Demo Road", "Dhaka", "1000", "Bangladesh"), origin);
        try
        {
            var session = await gateway.CreateCheckoutAsync(order, room.Amount, customer, ct);
            if (session.IsSandbox) return Result.Success<string>(session.RedirectUrl);
        }
        catch (Exception ex) when (Unavailable(ex) && !ct.IsCancellationRequested) { }
        await MoveAsync(f, GatewayFailed, actor, new() { Action = "Could not open sandbox checkout" }, ct);
        return new Error(ErrorCodes.PaymentUnavailable, "The sandbox did not open. Check the connection or use the bank example.");
    }

    public async Task<Result> ReconcileAsync(string order, CancellationToken ct)
    {
        if (!Enabled || gateway is not IHostedPaymentGateway { Mode: PaymentMode.HostedTest } hosted ||
            order.Length != 29 || !order.StartsWith("RF-", StringComparison.Ordinal)) return Result.Failure(Guard.NotFound());
        var f = await repo.ByOrderAsync(order, ct);
        if (f is null || order != f.OrderNumber) return Result.Failure(Guard.NotFound());
        if (f.Stage != GatewayPending) return Result.Success("This attempt has already been reviewed.");
        ProviderPayment result;
        // Query the merchant by our saved order. Posted status, amount and validation IDs are untrusted.
        try { result = await hosted.CheckAsync(order, null, ct); }
        catch (Exception ex) when (Unavailable(ex) && !ct.IsCancellationRequested)
        {
            return Result.Failure(ErrorCodes.PaymentUnavailable, "Provider unavailable. Check this attempt again before retrying.");
        }
        if (result.Outcome == ProviderOutcome.Pending) return Result.Success("Still waiting for SSLCOMMERZ. Do not pay again.");
        if (result.Outcome == ProviderOutcome.Failed)
            return await MoveAsync(f, GatewayFailed, Actor.System, new() { Action = "Test checkout declined or cancelled" }, ct);
        if (result.Outcome != ProviderOutcome.Paid || result.OrderNumber != order || result.Amount != f.AmountPaisa / 100m ||
            result.Currency != "BDT" || string.IsNullOrWhiteSpace(result.BankReference) || result.BankReference.Length > 100)
            return await MoveAsync(f, Hold, Actor.System, new() { Action = "Gateway response requires review" }, ct);
        var pair = await repo.PairAsync(f.ConnectionId, clock.UtcNow, ct);
        f.ProviderReference = result.BankReference;
        if (pair is not { Accessible: true, Eligible: true } || pair.Company != f.Beneficiary ||
            pair.SenderId != f.SenderId || pair.FounderId != f.FounderId ||
            (await verification.BusinessStatusAsync(pair.StartupId, ct))?.Complete != true)
            return await MoveAsync(f, Hold, Actor.System, new() { Action = "Eligibility changed during checkout" }, ct);
        return await MoveAsync(f, TestValidated, Actor.System, new() { Action = "Test payment validated" }, ct);
    }

    private static bool Unavailable(Exception e) => e is HttpRequestException or IOException or InvalidDataException
        or OperationCanceledException or JsonException or InvalidOperationException;
}
