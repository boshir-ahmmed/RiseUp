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
public sealed class ProfileEvidenceController(IProfileEvidenceFacade evidence, IFileStorage storage) : AppController
{
    [HttpGet("/profile-evidence")]
    public async Task<IActionResult> Index(CancellationToken ct) => View(await evidence.ListAsync(Actor, ct));

    [Authorize(Policy = Policies.ChatParticipant), HttpPost("/profile-evidence"), RequestSizeLimit(11 * 1024 * 1024)]
    public async Task<IActionResult> Submit(int? id, string label, string? referenceUrl, IFormFile? file, CancellationToken ct)
    {
        RiseUp.Facade.Media.UploadedFile? uploaded = null;
        try
        {
            if (file is not null)
            {
                var saved = await UploadSaver.SaveAsync(file, Actor.IsTeamMember && label == "Selfie" ? [".jpg", ".jpeg", ".png"] : [".pdf", ".jpg", ".jpeg", ".png"], storage, null, ct);
                if (saved.File is null) { Flash(Result.Failure(ErrorCodes.Validation, saved.Error!)); return RedirectToAction(nameof(Index)); }
                uploaded = saved.File;
            }
            var result = await evidence.SubmitAsync(Actor, id, label, referenceUrl, uploaded, ct);
            if (result.IsSuccess) uploaded = null;
            Flash(result);
            return RedirectToAction(nameof(Index));
        }
        finally { if (uploaded is not null) await storage.DeleteAsync(uploaded.StorageKey, CancellationToken.None); }
    }

    [Authorize(Policy = Policies.VerificationAdmin), HttpPost("/profile-evidence/requirement")]
    public async Task<IActionResult> Requirement(int startupId, string label, CancellationToken ct)
    {
        Flash(await evidence.AddRequirementAsync(Actor, startupId, label, ct));
        return RedirectToAction(nameof(Index));
    }

    [Authorize(Policy = Policies.VerificationAdmin), HttpGet("/profile-evidence/{id:int}/file")]
    public async Task<IActionResult> File(int id, CancellationToken ct)
    {
        var result = await evidence.OpenAsync(Actor, id, ct);
        return result.IsSuccess ? base.File(result.Value!, "application/octet-stream", "review-evidence") : NotFound();
    }

    [Authorize(Policy = Policies.VerificationAdmin), HttpPost("/profile-evidence/{id:int}/review")]
    public async Task<IActionResult> Review(int id, bool approve, bool required, DateOnly? expires, string note, CancellationToken ct)
    {
        if (!ModelState.IsValid) return BadRequest();
        Flash(await evidence.ReviewAsync(Actor, id, approve, required, expires, note, ct));
        return RedirectToAction(nameof(Index));
    }
}
