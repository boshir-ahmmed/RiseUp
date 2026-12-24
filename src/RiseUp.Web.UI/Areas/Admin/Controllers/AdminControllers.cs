using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RiseUp.Entities.Common;
using RiseUp.Facade.Moderation;
using RiseUp.Facade.Payments;
using RiseUp.Facade.Profiles;
using RiseUp.Facade.Startups;
using RiseUp.Facade.Verification;
using RiseUp.Facade.Wallets;
using RiseUp.Framework.Constants;
using RiseUp.Framework.Results;
using RiseUp.Web.UI.Infrastructure;
using RiseUp.Web.UI.ViewModels;

namespace RiseUp.Web.UI.Areas.Admin.Controllers;

/// <summary>Least privilege: each controller is locked to one admin role; all require a satisfied second factor.</summary>
[Area("Admin"), Authorize(Policy = Policies.AnyAdmin)]
public sealed class OverviewController(IVerificationFacade verification, IModerationFacade moderation, IPaymentFacade payments) : AppController
{
    [HttpGet("/admin")]
    public async Task<IActionResult> Index(CancellationToken ct) => View(new AdminOverviewViewModel(
        Actor.AdminRole,
        (await verification.ListQueueAsync(Actor, ct)).Count(a => a.Status == VerificationStatus.Pending),
        (await verification.ListTransfersAsync(Actor, ct)).Count(t => t.Status is TransferStatus.AwaitingIncomingConsent or TransferStatus.AwaitingReview),
        await moderation.CountOpenReportsAsync(Actor, ct),
        await payments.CountReviewOrdersAsync(Actor, ct),
        (await moderation.ListAuditAsync(Actor, ct)).Count));
}

[Area("Admin"), Authorize(Policy = Policies.VerificationAdmin)]
public sealed class VerificationController(IVerificationFacade verification) : AppController
{
    [HttpGet("/admin/verification")]
    public async Task<IActionResult> Index(CancellationToken ct) =>
        View(new VerificationQueueViewModel(await verification.ListQueueAsync(Actor, ct), await verification.ListTransfersAsync(Actor, ct), await verification.PortraitsAsync(Actor, ct)));

    [HttpPost("/admin/verification/portraits/{accountId:int}/{photoId:int}")]
    public async Task<IActionResult> Portrait(int accountId, int photoId, bool approve, CancellationToken ct) =>
        Back(await verification.ReviewPortraitAsync(Actor, accountId, photoId, approve, ct), nameof(Index));

    [HttpPost("/admin/verification/{id:int}/evidence/{documentId:int}")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Evidence(int id, int documentId, int page = 1, CancellationToken ct = default)
    {
        var result = await verification.PreviewEvidenceAsync(Actor, id, documentId, page, ct);
        if (result.IsFailure) return Back(result, nameof(Index));
        Response.Headers.XContentTypeOptions = "nosniff";
        return View("Evidence", (result.Value!, id, documentId, page));
    }

    [Authorize(Policy = Policies.SuperAdmin), HttpPost("/admin/verification/{id:int}/evidence/{documentId:int}/hold")]
    public async Task<IActionResult> Hold(int id, int documentId, bool hold, string reason, CancellationToken ct) =>
        Back(await verification.SetEvidenceHoldAsync(Actor, id, documentId, hold, reason, ct), nameof(Index));

    [HttpPost("/admin/verification/{id:int}/decide")]
    public async Task<IActionResult> Decide(int id, bool approve, string note, DateOnly? earliestEvidenceExpiry, CancellationToken ct) =>
        Back(approve && !ModelState.IsValid ? RiseUp.Framework.Results.Result.Failure(RiseUp.Framework.Results.ErrorCodes.Validation, "Check the decision note and evidence expiry date.") :
            approve ? await verification.ApproveAsync(Actor, id, note ?? "", earliestEvidenceExpiry, ct) : await verification.RejectAsync(Actor, id, note ?? "", ct), nameof(Index));

    [HttpPost("/admin/verification/expire")]
    public async Task<IActionResult> Expire(int applicationId, bool confirmed, string reason, CancellationToken ct)
    {
        if (!ModelState.IsValid || !confirmed || string.IsNullOrWhiteSpace(reason) || reason.Trim().Length is < 5 or > 500)
            return Back(Result.Failure(ErrorCodes.Validation, "Confirm expiry and give a reason of 5–500 characters."), nameof(Index));
        var current = (await verification.ListQueueAsync(Actor, ct)).SingleOrDefault(a => a.Id == applicationId && a.CanExpire);
        if (current is null)
            return Back(Result.Failure(ErrorCodes.Conflict, "This verification is no longer eligible for expiry. Review the current application."), nameof(Index));
        return Back(await verification.ExpireAsync(Actor, current.Subject, current.SubjectId, reason.Trim(), ct), nameof(Index));
    }

    [HttpPost("/admin/transfers/{id:int}/decide")]
    public async Task<IActionResult> DecideTransfer(int id, bool approve, string note, [FromServices] IWebHostEnvironment environment, CancellationToken ct) =>
        !environment.IsDevelopment() ? NotFound() : Back(await verification.DecideTransferAsync(Actor, id, approve, note ?? "", ct), nameof(Index));
}

/// <summary>Display-name changes on verified accounts are checked against the ID on file before they go live.</summary>
[Area("Admin"), Authorize(Policy = Policies.VerificationAdmin)]
public sealed class ProfileChangesController(IProfileFacade profiles) : AppController
{
    [HttpGet("/admin/profile-changes")]
    public async Task<IActionResult> Index(CancellationToken ct) => View(new NameChangesViewModel(await profiles.ListNameChangesAsync(Actor, ct)));

    [HttpPost("/admin/profile-changes/{id:int}/decide")]
    public async Task<IActionResult> Decide(int id, bool approve, string? reason, CancellationToken ct) =>
        Back(await profiles.DecideNameChangeAsync(Actor, id, approve, reason, ct), nameof(Index));
}

[Area("Admin"), Authorize(Policy = Policies.Moderator)]
public sealed class ReportsController(IModerationFacade moderation, IStartupFacade startups) : AppController
{
    [HttpGet("/admin/reports")]
    public async Task<IActionResult> Index(CancellationToken ct, int page = 1, bool history = false)
    {
        page = Math.Clamp(page, 1, int.MaxValue / 50);
        ViewData["Page"] = page;
        ViewData["History"] = history;
        return View(await moderation.ListReportsAsync(Actor, page, history, ct));
    }

    [HttpPost("/admin/reports/{id:int}/inspect")]
    public async Task<IActionResult> Inspect(int id, string reason, CancellationToken ct)
    {
        var result = await moderation.InspectReportedMessageAsync(Actor, id, reason ?? "", ct);
        if (result.IsSuccess) TempData[$"inspected:{id}"] = result.Value;
        return Back(result, nameof(Index));
    }

    [HttpPost("/admin/reports/{id:int}/resolve")]
    public async Task<IActionResult> Resolve(int id, bool actioned, string note, CancellationToken ct) =>
        Back(await moderation.ResolveAsync(Actor, id, actioned, note ?? "", ct), nameof(Index));

    [HttpPost("/admin/startups/{id:int}/suspend")]
    public async Task<IActionResult> Suspend(int id, int reportId, bool? suspend, bool confirmed, string reason, CancellationToken ct)
    {
        if (!ModelState.IsValid || !confirmed || suspend is null || string.IsNullOrWhiteSpace(reason))
            return Back(Result.Failure(ErrorCodes.Validation, "Confirm the account action and record a reason."), nameof(Index));
        var report = await moderation.GetReportAsync(Actor, reportId, ct);
        if (report?.Startup is not { } target || target.Id != id || target.Suspended == suspend
            || (suspend.Value && report.Status != ReportStatus.Open))
            return Back(Result.Failure(ErrorCodes.Conflict, "Review the latest account and report status before taking action."), nameof(Index));
        return Back(suspend.Value ? await startups.SuspendAsync(Actor, id, reason, ct)
            : await startups.LiftSuspensionAsync(Actor, id, reason, ct), nameof(Index));
    }
}

[Area("Admin"), Authorize(Policy = Policies.FinanceAdmin)]
public sealed class FinanceController(IPaymentFacade payments, IWalletFacade wallets) : AppController
{
    [HttpGet("/admin/finance")]
    public async Task<IActionResult> Index(string? q, PaymentStatus? status, CancellationToken ct)
    {
        var query = q?.Trim() ?? "";
        var orders = await payments.ListOrdersAsync(Actor, query, status, ct);
        return View(new FinanceOrdersViewModel(orders, query, status, payments.Mode == RiseUp.Entities.Abstractions.PaymentMode.Simulator));
    }

    [HttpPost("/admin/finance/reconcile")]
    public async Task<IActionResult> Reconcile(string orderNumber, string providerTransactionId, string reason, CancellationToken ct) =>
        Back(await payments.ReconcileAsync(Actor, orderNumber, providerTransactionId, reason ?? "", ct), nameof(Index));

    [HttpPost("/admin/finance/adjust")]
    public async Task<IActionResult> Adjust(int startupId, TokenBucket bucket, int amount, string reason, Guid adjustmentId, CancellationToken ct) =>
        Back(await wallets.AdjustAsync(Actor, startupId, bucket, amount, reason ?? "", adjustmentId, ct), nameof(Index));
}

[Area("Admin"), Authorize(Policy = Policies.SuperAdmin)]
public sealed class AuditController(IModerationFacade moderation) : AppController
{
    [HttpGet("/admin/audit")]
    public async Task<IActionResult> Index(CancellationToken ct) => View(await moderation.ListAuditAsync(Actor, ct));
}
