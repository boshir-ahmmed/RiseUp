using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Facade.Profiles;
using RiseUp.Framework.Constants;
using RiseUp.Framework.Results;
using RiseUp.Web.UI.Infrastructure;

namespace RiseUp.Web.UI.Controllers;

/// <summary>Personal profile (everyone signed in) and startup branding images (Main Startup Owner). Rules live in the Facade.</summary>
[Authorize]
public sealed class ProfileController(IProfileFacade profiles, IFileStorage storage, RiseUp.Facade.Posts.IPostFacade posts, RiseUp.Facade.Pitching.IPitchPackageFacade packages) : AppController
{
    [AllowAnonymous, HttpGet("/founders/{startupId:int}"), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Founder(int startupId, CancellationToken ct)
    {
        var result = await profiles.GetFounderAsync(Actor, startupId, ct);
        return result.IsSuccess ? View(result.Value) : NotFound();
    }
    [AllowAnonymous, HttpGet("/team-members/{id:int}"), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> TeamMember(int id, CancellationToken ct)
    {
        var result = await profiles.GetTeamMemberAsync(Actor, id, ct);
        return result.IsSuccess ? View(result.Value) : NotFound();
    }
    [Authorize(Policy = Policies.FounderOrInvestor), HttpPost("/me/contact-sharing")]
    public async Task<IActionResult> ContactSharing(bool share, CancellationToken ct) =>
        EditStep(await profiles.SetPhoneSharingAsync(Actor, share, ct), "identity");

    [HttpGet("/" + UrlRewrite.Me)]
    public async Task<IActionResult> Me(string? tab, CancellationToken ct)
    {
        var r = await profiles.GetMineAsync(Actor, ct);
        if (r.IsFailure) return Forbid();
        var publications = Actor.IsFounder && Actor.StartupId is int id
            ? new ViewModels.ProfilePublications(await posts.ListForStartupAsync(Actor, id, ct), await packages.GetPublicTeaserAsync(id, ct), tab == "reels", "/me")
            : Actor.IsInvestor && Actor.InvestorId is int iid
                ? new ViewModels.ProfilePublications(await posts.ListForInvestorAsync(Actor, iid, ct), null, tab == "reels", "/me") : null;
        return View(new ViewModels.PersonalProfileViewModel(r.Value!, publications));
    }

    [HttpGet("/" + UrlRewrite.EditProfile)]
    public Task<IActionResult> Edit(CancellationToken ct) => EditViewAsync(ct);

    private async Task<IActionResult> EditViewAsync(CancellationToken ct, ProfessionalProfile? submitted = null, string? step = null)
    {
        var r = await profiles.GetMineAsync(Actor, ct);
        if (r.IsFailure) return Forbid();
        var profile = r.Value!;
        if (Actor.IsFounder || Actor.IsTeamMember)
        {
            var career = submitted ?? (await profiles.ProfessionalAsync(Actor, ct)).Value;
            profile = profile with { Career = career };
        }
        ViewData["ProfileStep"] = step;
        return View("Edit", profile);
    }

    private RedirectResult EditStep(Result result, string step)
    {
        Flash(result);
        return Redirect($"/me/edit#{step}");
    }

    [HttpPost("/" + UrlRewrite.EditProfile)]
    public async Task<IActionResult> Save(UpdateProfileRequest request, CancellationToken ct)
    {
        Flash(await profiles.UpdateAsync(Actor, request, ct));
        return Redirect("/me/edit");
    }

    [Authorize(Policy = Policies.Founder), HttpPost("/me/legal-name")]
    public async Task<IActionResult> LegalName(string name, CancellationToken ct) =>
        EditStep(await profiles.UpdateFounderLegalNameAsync(Actor, name, ct), "identity");

    [Authorize(Policy = Policies.Founder), HttpPost("/me/public-name")]
    public async Task<IActionResult> PublicName(string? publicName, CancellationToken ct) =>
        EditStep(await profiles.SetPublicNameAsync(Actor, publicName, ct), "identity");

    [Authorize(Policy = Policies.Founder), HttpGet("/me/phone")]
    public async Task<IActionResult> Phone(CancellationToken ct)
    {
        var result = await profiles.PhoneAsync(Actor, ct);
        return result.IsSuccess ? View(result.Value) : Forbid();
    }

    [Authorize(Policy = Policies.Founder), HttpPost("/me/phone/request")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("phone")]
    public async Task<IActionResult> RequestCode(string? number, CancellationToken ct)
    {
        Flash(await profiles.RequestCodeAsync(Actor, number, ct));
        return RedirectToAction(nameof(Phone));
    }

    [Authorize(Policy = Policies.Founder), HttpPost("/me/phone/confirm")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("phone")]
    public async Task<IActionResult> ConfirmCode(string? code, CancellationToken ct)
    {
        Flash(await profiles.ConfirmCodeAsync(Actor, code, ct));
        return RedirectToAction(nameof(Phone));
    }

    [HttpGet("/me/professional")]
    public IActionResult Professional() => Actor.IsFounder || Actor.IsTeamMember
        ? Redirect("/me/edit#about") : Forbid();

    [HttpPost("/me/professional")]
    public async Task<IActionResult> Professional(ProfessionalProfile model, string? returnStep, CancellationToken ct)
    {
        if (!Actor.IsFounder && !Actor.IsTeamMember) return Forbid();
        var step = returnStep is "education" or "experience" or "links" ? returnStep : "about";
        if (ModelState.IsValid)
        {
            // Validation removes empty rows. Keep the submitted rows and their binding keys on failure.
            var details = System.Text.Json.JsonSerializer.Deserialize<ProfessionalProfile>(System.Text.Json.JsonSerializer.Serialize(model))!;
            var result = await profiles.SaveProfessionalAsync(Actor, details, ct);
            if (result.IsSuccess) return EditStep(result, step);
            ModelState.AddModelError("", result.Error.Message);
        }
        return await EditViewAsync(ct, model, step);
    }

    [HttpPost("/me/name/cancel")]
    public async Task<IActionResult> CancelName(CancellationToken ct) { Flash(await profiles.CancelNameChangeAsync(Actor, ct)); return Redirect("/me/edit#identity"); }

    // Cropped images arrive from cropper.js as JPEG blobs; the server re-validates everything.
    [HttpPost("/me/photo"), RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> Photo(IFormFile? file, CancellationToken ct) =>
        await ImageAsync(file, f => profiles.SetPhotoAsync(Actor, f, ct), ct);

    [HttpPost("/me/logo"), RequestSizeLimit(3 * 1024 * 1024)]
    public async Task<IActionResult> PersonalLogo(IFormFile? file, CancellationToken ct) =>
        await ImageAsync(file, f => profiles.SetLogoAsync(Actor, f, ct), ct);

    [HttpPost("/me/logo/remove")]
    public async Task<IActionResult> RemoveLogo(CancellationToken ct) => EditStep(await profiles.RemoveLogoAsync(Actor, ct), "photos");

    [HttpPost("/me/photo/remove")]
    public async Task<IActionResult> RemovePhoto(CancellationToken ct) => EditStep(await profiles.RemovePhotoAsync(Actor, ct), "photos");

    [HttpPost("/me/cover"), RequestSizeLimit(9 * 1024 * 1024)]
    public async Task<IActionResult> Cover(IFormFile? file, CancellationToken ct) =>
        await ImageAsync(file, f => profiles.SetCoverAsync(Actor, f, ct), ct);

    [HttpPost("/me/cover/remove")]
    public async Task<IActionResult> RemoveCover(CancellationToken ct) => EditStep(await profiles.RemoveCoverAsync(Actor, ct), "photos");

    [Authorize(Policy = Policies.Founder), HttpPost("/settings/startup/logo"), RequestSizeLimit(3 * 1024 * 1024)]
    public async Task<IActionResult> Logo(IFormFile? file, CancellationToken ct) =>
        await ImageAsync(file, f => profiles.SetStartupImageAsync(Actor, MediaKind.StartupLogo, f, ct), ct);

    [Authorize(Policy = Policies.Founder), HttpPost("/settings/startup/cover"), RequestSizeLimit(9 * 1024 * 1024)]
    public async Task<IActionResult> StartupCover(IFormFile? file, CancellationToken ct) =>
        await ImageAsync(file, f => profiles.SetStartupImageAsync(Actor, MediaKind.StartupCover, f, ct), ct);

    [Authorize(Policy = Policies.Founder), HttpPost("/settings/startup/{kind}/remove")]
    public async Task<IActionResult> RemoveStartupImage(string kind, CancellationToken ct) =>
        Back(await profiles.RemoveStartupImageAsync(Actor, kind == "logo" ? MediaKind.StartupLogo : MediaKind.StartupCover, ct), "Settings");

    private async Task<IActionResult> ImageAsync(IFormFile? file, Func<Facade.Media.UploadedFile, Task<Result>> apply, CancellationToken ct)
    {
        var (saved, error) = await UploadSaver.SaveAsync(file, UploadSaver.ImageExtensions, storage, null, ct);
        if (saved is null) return Json(Result.Failure(ErrorCodes.InvalidMedia, error!));
        return Json(await apply(saved));
    }
}
