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
    [Authorize(Policy = Policies.FounderOrInvestor), HttpPost("/me/contact-sharing")]
    public async Task<IActionResult> ContactSharing(bool share, CancellationToken ct) =>
        Back(await profiles.SetPhoneSharingAsync(Actor, share, ct), nameof(Edit));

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
    public async Task<IActionResult> Edit(CancellationToken ct)
    {
        var r = await profiles.GetMineAsync(Actor, ct);
        return r.IsFailure ? Forbid() : View(r.Value);
    }

    [HttpPost("/" + UrlRewrite.EditProfile)]
    public async Task<IActionResult> Save(UpdateProfileRequest request, CancellationToken ct)
    {
        Flash(await profiles.UpdateAsync(Actor, request, ct));
        return Redirect("/me/edit");
    }

    [Authorize(Policy = Policies.Founder), HttpPost("/me/legal-name")]
    public async Task<IActionResult> LegalName(string name, CancellationToken ct) =>
        Back(await profiles.UpdateFounderLegalNameAsync(Actor, name, ct), nameof(Edit));

    [Authorize(Policy = Policies.Founder), HttpPost("/me/public-name")]
    public async Task<IActionResult> PublicName(string? publicName, CancellationToken ct) =>
        Back(await profiles.SetPublicNameAsync(Actor, publicName, ct), nameof(Edit));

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
    public async Task<IActionResult> Professional(CancellationToken ct)
    {
        var result = await profiles.ProfessionalAsync(Actor, ct);
        return result.IsSuccess ? View(result.Value) : Forbid();
    }

    [HttpPost("/me/professional")]
    public async Task<IActionResult> Professional(ProfessionalProfile model, CancellationToken ct)
    {
        if (!Actor.IsFounder && !Actor.IsTeamMember) return Forbid();
        if (ModelState.IsValid)
        {
            var result = await profiles.SaveProfessionalAsync(Actor, model, ct);
            if (result.IsSuccess) { Flash(result); return Redirect("/me"); }
            ModelState.AddModelError("", result.Error.Message);
        }
        return View(model);
    }

    [HttpPost("/me/name/cancel")]
    public async Task<IActionResult> CancelName(CancellationToken ct) { Flash(await profiles.CancelNameChangeAsync(Actor, ct)); return Redirect("/me/edit"); }

    // Cropped images arrive from cropper.js as JPEG blobs; the server re-validates everything.
    [HttpPost("/me/photo"), RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> Photo(IFormFile? file, CancellationToken ct) =>
        await ImageAsync(file, f => profiles.SetPhotoAsync(Actor, f, ct), ct);

    [HttpPost("/me/logo"), RequestSizeLimit(3 * 1024 * 1024)]
    public async Task<IActionResult> PersonalLogo(IFormFile? file, CancellationToken ct) =>
        await ImageAsync(file, f => profiles.SetLogoAsync(Actor, f, ct), ct);

    [HttpPost("/me/logo/remove")]
    public async Task<IActionResult> RemoveLogo(CancellationToken ct) => Back(await profiles.RemoveLogoAsync(Actor, ct), nameof(Edit));

    [HttpPost("/me/photo/remove")]
    public async Task<IActionResult> RemovePhoto(CancellationToken ct) => Back(await profiles.RemovePhotoAsync(Actor, ct), nameof(Edit));

    [HttpPost("/me/cover"), RequestSizeLimit(9 * 1024 * 1024)]
    public async Task<IActionResult> Cover(IFormFile? file, CancellationToken ct) =>
        await ImageAsync(file, f => profiles.SetCoverAsync(Actor, f, ct), ct);

    [HttpPost("/me/cover/remove")]
    public async Task<IActionResult> RemoveCover(CancellationToken ct) => Back(await profiles.RemoveCoverAsync(Actor, ct), nameof(Edit));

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
