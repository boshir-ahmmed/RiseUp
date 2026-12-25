using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Web.UI.ViewModels;
using RiseUp.Facade.Verification;
using RiseUp.Framework.Constants;
using RiseUp.Framework.Results;
using RiseUp.Web.UI.Infrastructure;
namespace RiseUp.Web.UI.Controllers;

[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ProfileEvidenceController(IProfileEvidenceFacade evidence, IFileStorage storage, RiseUp.Facade.Startups.IStartupFacade startups) : AppController
{
    [HttpGet("/profile-evidence/business/{id:int}")]
    public async Task<IActionResult> Business(int id, CancellationToken ct)
    {
        var business = await evidence.BusinessCaseAsync(Actor, id, ct);
        return business is null ? NotFound() : View(new BusinessPage(business));
    }

    [Authorize(Policy = Policies.Founder), HttpPost("/profile-evidence/business/{id:int}"), RequestSizeLimit(11 * 1024 * 1024)]
    public async Task<IActionResult> Entry(int id, [FromForm] Guid version, [FromForm] Dictionary<string, string> fields,
        string intent, IFormFile? file, CancellationToken ct)
    {
        if (!Actor.IsFounder) return Forbid();
        if (intent is not ("draft" or "submit") || version == Guid.Empty) return BadRequest();
        var business = await evidence.BusinessCaseAsync(Actor, id, ct);
        if (business is null) return NotFound();
        IActionResult Invalid(string error) => View("Business", new BusinessPage(business, fields, Error: error));
        if (business.Item.Version != version) return Conflict("This check changed. Reload the checklist.");
        RiseUp.Facade.Media.UploadedFile? upload = null;
        try
        {
            if (file != null)
            {
                var saved = await UploadSaver.SaveAsync(file, [".pdf", ".jpg", ".jpeg", ".png"], storage, null, ct);
                if (saved.File is null) return Invalid(saved.Error!);
                upload = saved.File;
            }
            var result = await evidence.SaveBusinessAsync(Actor, id, new(version, fields, intent == "draft", upload), ct);
            if (result.IsFailure) return Invalid(result.Error.Message);
            upload = null;
            Flash(result);
            return RedirectToAction(nameof(Index));
        }
        finally { if (upload != null) await storage.DeleteAsync(upload.StorageKey, CancellationToken.None); }
    }

    [Authorize(Policy = Policies.VerificationAdmin), HttpPost("/profile-evidence/business/{id:int}/decision")]
    public async Task<IActionResult> Decision(int id, Guid version, BusinessDecision decision, string note,
        string? source, bool nameMatches, string[] checkedFields, DateOnly? expires, CancellationToken ct)
    {
        if (!ModelState.IsValid || version == Guid.Empty) return BadRequest();
        var review = new BusinessReview(version, decision, note, source, nameMatches, checkedFields, expires);
        var result = await evidence.DecideBusinessAsync(Actor, id, review, ct);
        if (result.IsFailure)
        {
            if (result.Error.Code != ErrorCodes.Validation) return StatusCode(ResultHttp.StatusFor(result.Error.Code));
            var business = await evidence.BusinessCaseAsync(Actor, id, ct);
            if (business is null || business.Item.Version != version) return Conflict();
            return View("Business", new BusinessPage(business, Review: review, Error: result.Error.Message));
        }
        Flash(result);
        return RedirectToAction(nameof(Business), new { id });
    }

    [HttpPost("/profile-evidence/vat")]
    public async Task<IActionResult> Vat(int startupId, CancellationToken ct)
    {
        Flash(await evidence.RequireVatAsync(Actor, startupId, ct));
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("/profile-evidence")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var items = await evidence.ListAsync(Actor, ct);
        var owner = Actor.IsFounder ? (await startups.GetDetailAsync(Actor, Actor.StartupId!.Value, Actor.ViewerKey, ct)).Value : null;
        return View(new RiseUp.Web.UI.ViewModels.EvidencePageViewModel(items, await evidence.StartupNamesAsync(Actor, ct),
            owner is null ? null : await evidence.BusinessStatusAsync(owner.Id, ct), owner?.LegalStructure));
    }

    [Authorize(Policy = Policies.ChatParticipant), HttpPost("/profile-evidence"), RequestSizeLimit(11 * 1024 * 1024)]
    public async Task<IActionResult> Submit(int? id, int? pitch, string label, string? referenceUrl, IFormFile? file, CancellationToken ct)
    {
        if (Actor.IsFounder && id.HasValue && (await evidence.ListAsync(Actor, ct)).Any(r => r.Id == id && r.Required))
            return BadRequest("Use the business verification form for this check.");
        RiseUp.Facade.Media.UploadedFile? uploaded = null;
        try
        {
            if (file is not null)
            {
                var saved = await UploadSaver.SaveAsync(file, Actor.IsTeamMember && label == "Selfie" ? [".jpg", ".jpeg", ".png"] : [".pdf", ".jpg", ".jpeg", ".png"], storage, null, ct);
                if (saved.File is null) { Flash(Result.Failure(ErrorCodes.Validation, saved.Error!)); return RedirectToAction(nameof(Index), new { pitch }); }
                uploaded = saved.File;
            }
            var result = await evidence.SubmitAsync(Actor, id, label, referenceUrl, uploaded, ct);
            if (result.IsSuccess) uploaded = null;
            Flash(result);
            return RedirectToAction(nameof(Index), new { pitch });
        }
        finally { if (uploaded is not null) await storage.DeleteAsync(uploaded.StorageKey, CancellationToken.None); }
    }

    [Authorize(Policy = Policies.VerificationAdmin), HttpPost("/profile-evidence/requirement")]
    public async Task<IActionResult> Requirement(int startupId, string label, CancellationToken ct)
    {
        Flash(await evidence.AddRequirementAsync(Actor, startupId, label, ct));
        return RedirectToAction(nameof(Index));
    }

    [Authorize(Policy = Policies.VerificationAdmin), HttpPost("/profile-evidence/{id:int}/retire")]
    public async Task<IActionResult> Retire(int id, string reason, CancellationToken ct)
    {
        Flash(await evidence.RetireRequirementAsync(Actor, id, reason ?? "", ct));
        return RedirectToAction(nameof(Index));
    }

    [Authorize(Policy = Policies.VerificationAdmin), HttpPost("/profile-evidence/checklist")]
    public async Task<IActionResult> Checklist(int startupId, string? note, bool confirm, string? scopeFingerprint, CancellationToken ct)
    {
        Flash(confirm ? await evidence.ConfirmChecklistAsync(Actor, startupId, note ?? "", scopeFingerprint ?? "", ct) : await evidence.EnsureChecklistAsync(Actor, startupId, ct));
        return RedirectToAction(nameof(Index));
    }

    [Authorize(Policy = Policies.VerificationAdmin), HttpPost("/profile-evidence/{id:int}/preview")]
    public async Task<IActionResult> Preview(int id, int page = 1, CancellationToken ct = default)
    {
        var result = await evidence.PreviewAsync(Actor, id, page, ct);
        if (result.IsFailure) { Flash(result); return RedirectToAction(nameof(Index)); }
        ViewData["BusinessCheck"] = await evidence.BusinessCaseAsync(Actor, id, ct) is { Item.SubmittedDetails: not null };
        return View("Preview", (result.Value!, id, page));
    }

    [Authorize(Policy = Policies.VerificationAdmin), HttpPost("/profile-evidence/{id:int}/review")]
    public async Task<IActionResult> Review(int id, bool approve, bool required, DateOnly? expires, string note, bool nameMatches, string? sourceChecked, Guid version, CancellationToken ct)
    {
        if (!ModelState.IsValid) return BadRequest();
        Flash(await evidence.ReviewAsync(Actor, id, approve, required, expires, note, ct, new BusinessReviewInput(nameMatches, sourceChecked ?? ""), version));
        return RedirectToAction(nameof(Index));
    }
}
