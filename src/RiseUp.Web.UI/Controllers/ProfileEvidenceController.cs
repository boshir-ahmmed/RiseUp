using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RiseUp.Entities.Abstractions;
using RiseUp.Facade.Verification;
using RiseUp.Framework.Constants;
using RiseUp.Framework.Results;
using RiseUp.Web.UI.Infrastructure;
namespace RiseUp.Web.UI.Controllers;

[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ProfileEvidenceController(IProfileEvidenceFacade evidence, IFileStorage storage, RiseUp.Facade.Startups.IStartupFacade startups) : AppController
{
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
    public async Task<IActionResult> Checklist(int startupId, string? note, bool confirm, CancellationToken ct)
    {
        Flash(confirm ? await evidence.ConfirmChecklistAsync(Actor, startupId, note ?? "", ct) : await evidence.EnsureChecklistAsync(Actor, startupId, ct));
        return RedirectToAction(nameof(Index));
    }

    [Authorize(Policy = Policies.VerificationAdmin), HttpPost("/profile-evidence/{id:int}/preview")]
    public async Task<IActionResult> Preview(int id, int page = 1, CancellationToken ct = default)
    {
        var result = await evidence.PreviewAsync(Actor, id, page, ct);
        if (result.IsFailure) { Flash(result); return RedirectToAction(nameof(Index)); }
        return View("Preview", (result.Value!, id, page));
    }

    [Authorize(Policy = Policies.VerificationAdmin), HttpPost("/profile-evidence/{id:int}/review")]
    public async Task<IActionResult> Review(int id, bool approve, bool required, DateOnly? expires, string note, bool nameMatches, string? sourceChecked, CancellationToken ct)
    {
        if (!ModelState.IsValid) return BadRequest();
        Flash(await evidence.ReviewAsync(Actor, id, approve, required, expires, note, ct, new BusinessReviewInput(nameMatches, sourceChecked ?? "")));
        return RedirectToAction(nameof(Index));
    }
}
