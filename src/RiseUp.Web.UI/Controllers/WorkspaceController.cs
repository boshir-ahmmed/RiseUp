using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Facade.ConfidentialDocuments;
using RiseUp.Facade.ConnectionRequests;
using RiseUp.Facade.Conversations;
using RiseUp.Facade.Discovery;
using RiseUp.Facade.Investors;
using RiseUp.Facade.Notifications;
using RiseUp.Facade.Media;
using RiseUp.Facade.Payments;
using RiseUp.Facade.Posts;
using RiseUp.Facade.Pitching;
using RiseUp.Facade.Promotions;
using RiseUp.Facade.Startups;
using RiseUp.Facade.TeamAccounts;
using RiseUp.Facade.Verification;
using RiseUp.Facade.Wallets;
using RiseUp.Framework.Constants;
using RiseUp.Framework.Results;
using RiseUp.Web.UI.Infrastructure;
using RiseUp.Web.UI.ViewModels;

namespace RiseUp.Web.UI.Controllers;

/// <summary>Signed-in workspace for founders, investors and team members. Every action is policy-protected AND re-authorised in the Facade.</summary>
[Authorize]
public sealed class WorkspaceController(IConnectionRequestFacade requests, IMatchingFacade matching, IConversationFacade conversations,
    ITeamAccountFacade team, IDocumentFacade documents, IPostFacade posts, IPromotionFacade promotions, IWalletFacade wallets,
    IDataProtectionProvider protection, IPaymentFacade payments, IStartupFacade startups, IInvestorFacade investors, IVerificationFacade verification,
    INotificationFacade notifications, IHubContext<Hubs.ChatHub> chatHub, ILogger<WorkspaceController> logger, IFileStorage storage, IMeetingFacade meetings, IPitchPackageFacade pitchPackage, RiseUp.Facade.Profiles.IProfileFacade profiles) : AppController
{
    [HttpGet("/" + UrlRewrite.Dashboard)]
    public async Task<IActionResult> Dashboard(CancellationToken ct)
    {
        var a = Actor;
        if (a.IsTeamMember) return Redirect("/conversations");
        if (a.IsAnyAdmin) return Redirect("/admin");
        var privateProfile = (await profiles.GetMineAsync(a, ct)).Value;
        var vm = new DashboardViewModel
        {
            PrivateGreetingName = privateProfile?.FounderLegalName ?? privateProfile?.Name ?? a.Name,
            Requests = await requests.ListForActorAsync(a, ct),
            Conversations = await conversations.ListAsync(a, ct),
            Matches = a.IsInvestor ? await matching.RecommendStartupsForInvestorAsync(a, 5, ct) : await matching.RecommendInvestorsForStartupAsync(a, 5, ct),
        };
        if (a.IsFounder)
        {
            vm.Wallet = (await wallets.GetAsync(a, ct)).Value;
            vm.Promotions = await promotions.ListForStartupAsync(a, ct);
            vm.Team = await team.ListAsync(a, ct);
            vm.Startup = (await startups.GetDetailAsync(a, a.StartupId!.Value, a.ViewerKey, ct)).Value;
        }
        if (a.IsInvestor)
        {
            vm.Investor = (await investors.GetDetailAsync(a, a.InvestorId!.Value, ct)).Value;
            vm.InvitationsUsedToday = await requests.InvitationsUsedTodayAsync(a.InvestorId!.Value, ct);
        }
        return View(vm);
    }

    // ------------------------------------------------------------ discovery
    [Authorize(Policy = Policies.FounderOrInvestor), HttpGet("/discover")]
    public async Task<IActionResult> Discover(string? q, [FromServices] RiseUp.Facade.Pitching.IShortlistFacade shortlist, CancellationToken ct)
    {
        var matches = Actor.IsInvestor ? await matching.RecommendStartupsForInvestorAsync(Actor, 50, ct)
            : await matching.RecommendInvestorsForStartupAsync(Actor, 50, ct);
        var query = q?.Trim() ?? "";
        var items = matches.Items.Where(m => m.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
            || m.Subtitle.Contains(query, StringComparison.OrdinalIgnoreCase)
            || m.Reasons.Any(r => r.Contains(query, StringComparison.OrdinalIgnoreCase))).ToList();
        HashSet<int> saved = Actor.IsInvestor ? (await shortlist.ListAsync(Actor, ct)).Select(s => s.StartupId).ToHashSet() : [];
        return View(new DiscoverViewModel(query, matches.UsedFallback, items, saved, matches.Items));
    }

    [Authorize(Policy = Policies.FounderOrInvestor), HttpGet("/discover/connected")]
    public async Task<IActionResult> Connected(CancellationToken ct) =>
        View(Actor.IsFounder ? await requests.ListConnectedInvestorsAsync(Actor, ct) : await requests.ListConnectedStartupsAsync(Actor, ct));

    // Pitch Studio (package, send, sent, checklist) lives in PitchStudioController.

    // ------------------------------------------------------------ requests
    [Authorize(Policy = Policies.FounderOrInvestor), HttpGet("/" + UrlRewrite.Requests)]
    public async Task<IActionResult> Requests(CancellationToken ct) => View(new RequestsViewModel
    {
        Items = await requests.ListForActorAsync(Actor, ct),
        InvitationsUsedToday = Actor.IsInvestor ? await requests.InvitationsUsedTodayAsync(Actor.InvestorId!.Value, ct) : 0,
        ReceivePitches = Actor.IsInvestor && (await investors.GetDetailAsync(Actor, Actor.InvestorId!.Value, ct)).Value?.Card.ReceivePitches == true,
    });

    [Authorize(Policy = Policies.FounderOrInvestor), HttpPost("/requests/{id:int}/respond")]
    public async Task<IActionResult> Respond(int id, bool? accept, string? note, CancellationToken ct)
    {
        var result = accept is bool decision && ModelState.IsValid
            ? await requests.RespondAsync(Actor, id, decision, note, ct)
            : Result.Failure(ErrorCodes.Validation, "Choose Accept or Decline. The request was left unchanged.");
        if (result.IsSuccess && accept == true && await requests.ConversationForRequestAsync(Actor, id, ct) is int conversationId)
        { Flash(result); return Redirect($"/conversations/{conversationId}"); }
        return Back(result, nameof(Requests));
    }

    // ------------------------------------------------------------ conversations
    [Authorize(Policy = Policies.ChatParticipant), HttpGet("/" + UrlRewrite.Conversations + "/{id:int?}")]
    public async Task<IActionResult> Conversations(int? id, int? before, bool archived, CancellationToken ct)
    {
        var list = await conversations.ListAsync(Actor, ct);
        var inbox = await notifications.GetInboxAsync(Actor, ct);
        var unread = inbox.UnreadConversations.ToDictionary(entry => entry.Key, entry => entry.Value.Count);
        var folder = list.Where(c => c.Archived == archived).ToList();
        var selected = id ?? folder.FirstOrDefault(c => unread.ContainsKey(c.Id))?.Id ?? folder.FirstOrDefault()?.Id;
        var detail = selected is int sid ? (await conversations.RecentAsync(Actor, sid, before, ct)) : null;
        if (detail is { IsFailure: true }) return Forbid();
        if (before == null && selected is int opened && unread.Remove(opened))
            await notifications.MarkMessagesReadAsync(Actor, opened, inbox.UnreadConversations[opened].LatestId, ct);
        return View(new ConversationsViewModel(list, unread, detail?.Value, Actor.IsFounder ? await team.ListAsync(Actor, ct) : [],
            selected is int msid ? await meetings.ListAsync(Actor, msid, ct) : []));
    }

    [Authorize(Policy = Policies.ChatParticipant), HttpGet("/conversations/{id:int}/messages")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> LatestMessages(int id, CancellationToken ct)
    {
        var throughId = await notifications.UnreadMessageWatermarkAsync(Actor, id, ct);
        var detail = await conversations.RecentAsync(Actor, id, null, ct);
        if (detail.IsFailure) return Forbid();
        Response.Headers["X-Chat-Notice"] = throughId.ToString();
        return PartialView("_Messages", detail.Value);
    }

    [Authorize(Policy = Policies.ChatParticipant), HttpPost("/conversations/{id:int}/read")]
    public async Task<IActionResult> ReadMessages(int id, int throughId, CancellationToken ct)
    {
        if (!await conversations.CanAccessAsync(Actor, id, ct)) return Forbid();
        await notifications.MarkMessagesReadAsync(Actor, id, throughId, ct);
        return NoContent();
    }

    [Authorize(Policy = Policies.ChatParticipant), HttpPost("/conversations/{id:int}/messages")]
    [RequestSizeLimit(BusinessRules.PitchDocumentMaxBytes + 128 * 1024)]
    public async Task<IActionResult> SendMessage(int id, string? body, IFormFile? file, CancellationToken ct)
    {
        UploadedFile? staged = null;
        if (file is not null)
        {
            if (!await conversations.CanAccessAsync(Actor, id, ct)) return Forbid();
            if (file.Length > BusinessRules.PitchDocumentMaxBytes)
                return ChatResponse(id, Result.Failure(ErrorCodes.Validation, "Choose a file up to 10 MB."));
            var upload = await UploadSaver.SaveAsync(file, [.. UploadSaver.DocumentExtensions, .. UploadSaver.ImageExtensions], storage, null, ct);
            if (upload.File is null) return ChatResponse(id, Result.Failure(ErrorCodes.Validation, upload.Error!));
            staged = upload.File;
        }
        try
        {
            var result = await conversations.SendAsync(Actor, id, body ?? "", staged, ct);
            if (result.IsSuccess)
            {
                staged = null;
                await NotifyChatAsync(id);
            }
            return ChatResponse(id, result);
        }
        finally
        {
            if (staged is not null) await storage.DeleteAsync(staged.StorageKey, CancellationToken.None);
        }
    }

    private IActionResult ChatResponse(int id, Result result)
    {
        if (Request.Headers.Accept.ToString().Contains("application/json")) return Json(result);
        if (result.IsFailure) Flash(result);
        return Redirect($"/conversations/{id}");
    }

    private async Task NotifyChatAsync(int id)
    {
        try { await chatHub.Clients.Group(Hubs.ChatHub.Group(id)).SendAsync("changed", id); }
        catch (Exception ex) { logger.LogWarning(ex, "Live chat update could not be delivered after saving."); }
    }

    [Authorize(Policy = Policies.ChatParticipant), HttpPost("/messages/{id:int}/edit")]
    public async Task<IActionResult> EditMessage(int id, string? body, int conversationId, CancellationToken ct)
    {
        var result = await conversations.EditAsync(Actor, id, body ?? "", conversationId, ct);
        if (result.IsSuccess) await NotifyChatAsync(conversationId);
        return ChatResponse(conversationId, result);
    }

    [Authorize(Policy = Policies.ChatParticipant), HttpPost("/messages/{id:int}/delete")]
    public async Task<IActionResult> DeleteMessage(int id, int conversationId, CancellationToken ct)
    {
        var result = await conversations.DeleteAsync(Actor, id, conversationId, ct);
        if (result.IsSuccess) await NotifyChatAsync(conversationId);
        return ChatResponse(conversationId, result);
    }

    [Authorize(Policy = Policies.Founder), HttpPost("/conversations/{id:int}/members")]
    public async Task<IActionResult> Members(int id, int[] teamIds, CancellationToken ct) { Flash(await conversations.SetTeamMembersAsync(Actor, id, teamIds, ct)); return Redirect($"/conversations/{id}"); }

    [Authorize(Policy = Policies.FounderOrInvestor), HttpPost("/conversations/{id:int}/block")]
    public async Task<IActionResult> Block(int id, bool? blocked, CancellationToken ct)
    {
        if (!ModelState.IsValid || blocked is null) return BadRequest();
        Flash(await conversations.SetBlockedAsync(Actor, id, blocked.Value, ct));
        return Redirect($"/conversations/{id}");
    }

    [Authorize(Policy = Policies.ChatParticipant), HttpPost("/conversations/{id:int}/archive")]
    public async Task<IActionResult> Archive(int id, bool? archived, CancellationToken ct)
    {
        if (!ModelState.IsValid || archived is null) return BadRequest();
        var result = await conversations.SetArchivedAsync(Actor, id, archived.Value, ct);
        if (result.IsFailure) return Forbid();
        Flash(result);
        return Redirect($"/conversations/{id}");
    }

    [Authorize(Policy = Policies.ChatParticipant), HttpPost("/conversations/{id:int}/mute")]
    public async Task<IActionResult> Mute(int id, bool? muted, CancellationToken ct)
    {
        if (!ModelState.IsValid || muted is null) return BadRequest();
        Flash(await conversations.SetMutedAsync(Actor, id, muted.Value, ct));
        return Redirect($"/conversations/{id}");
    }

    // ------------------------------------------------------------ team accounts (owner)
    [Authorize(Policy = Policies.Founder), HttpPost("/team/{id:int}/visibility")]
    public async Task<IActionResult> TeamVisibility(int id, bool show, bool fromStartup, CancellationToken ct)
    {
        Flash(await team.SetVisibilityAsync(Actor, id, show, ct));
        return Redirect(fromStartup ? $"/startups/{Actor.StartupId}#startup-team" : "/team");
    }

    [Authorize(Policy = Policies.ChatParticipant), HttpPost("/team/listing-consent")]
    public async Task<IActionResult> TeamListingConsent(bool approve, CancellationToken ct)
    {
        Flash(await team.ApproveListingAsync(Actor, approve, ct));
        return Redirect("/me/edit#identity");
    }

    [Authorize(Policy = Policies.Founder), HttpGet("/" + UrlRewrite.Team)]
    public Task<IActionResult> Team(int? edit, CancellationToken ct) => TeamPageAsync(edit, null, ct);

    private async Task<IActionResult> TeamPageAsync(int? id, CreateTeamAccountRequest? input, CancellationToken ct)
    {
        var members = await team.ListAsync(Actor, ct);
        var member = members.FirstOrDefault(m => m.Id == id);
        if (id.HasValue && member is null) return NotFound();
        ViewData["ReenterPassword"] = !string.IsNullOrEmpty(input?.Password);
        var form = input is not null ? input with { Password = null } : new CreateTeamAccountRequest(
            member?.FullName ?? "", member?.Designation ?? "", member?.Username ?? "", member?.Email ?? "", member?.LinkedInUrl,
            GroupMode: member?.GroupMode ?? TeamGroupMode.Selected, GroupIds: member?.GroupIds.ToArray(), IsCofounder: member?.IsCofounder ?? false, ShowOnStartupPage: member?.ShowOnStartupPage ?? true);
        return View("Team", new TeamPageViewModel(members, (await conversations.ListAsync(Actor, ct)).Where(c => !c.Closed).ToList(), id, form));
    }

    [Authorize(Policy = Policies.Founder), HttpPost("/team")]
    public async Task<IActionResult> CreateTeam(CreateTeamAccountRequest request, CancellationToken ct)
    {
        if (!ModelState.IsValid) return await InvalidTeamFormAsync(null, request, ct);
        var result = await team.CreateAsync(Actor, request, ct);
        Flash(result);
        if (result.IsFailure) return await TeamPageAsync(null, request, ct);
        if (result.Value?.TemporaryPassword is string generated) TempData["oneTime"] = $"{result.Value.Username}|{generated}";
        return RedirectToAction(nameof(Team));
    }

    [Authorize(Policy = Policies.Founder), HttpPost("/team/{id:int}/edit")]
    public async Task<IActionResult> EditTeam(int id, CreateTeamAccountRequest request, CancellationToken ct)
    {
        if (!ModelState.IsValid) return await InvalidTeamFormAsync(id, request, ct);
        var result = await team.UpdateAsync(Actor, id, request, ct);
        Flash(result);
        return result.IsSuccess ? RedirectToAction(nameof(Team)) : await TeamPageAsync(id, request, ct);
    }

    private Task<IActionResult> InvalidTeamFormAsync(int? id, CreateTeamAccountRequest request, CancellationToken ct)
    {
        Flash(Result.Failure(ErrorCodes.Validation, "Check the required member details and group selection. Re-enter any new password."));
        return TeamPageAsync(id, request, ct);
    }

    [Authorize(Policy = Policies.Founder), HttpPost("/team/{id:int}/{op}")]
    public async Task<IActionResult> TeamOp(int id, string op, bool restore, CancellationToken ct)
    {
        if (op == "reset")
        {
            var r = await team.ResetPasswordAsync(Actor, id, ct);
            Flash(r);
            if (r.IsSuccess) TempData["oneTime"] = $"{r.Value!.Username}|{r.Value.TemporaryPassword}";
            return RedirectToAction(nameof(Team));
        }
        Result result = op switch
        {
            "deactivate" => await team.DeactivateAsync(Actor, id, ct),
            "reactivate" => await team.ReactivateAsync(Actor, id, restore, ct),
            "delete" => await team.DeleteAsync(Actor, id, ct),
            _ => Result.Failure(ErrorCodes.NotFound, "Unknown operation."),
        };
        Flash(result);
        return RedirectToAction(nameof(Team));
    }

    // ------------------------------------------------------------ confidential library
    [Authorize(Policy = Policies.FounderOrInvestor), HttpGet("/" + UrlRewrite.Library)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Library(CancellationToken ct) => View(new LibraryViewModel(
        Actor.IsFounder ? await documents.ListOwnAsync(Actor, ct) : await documents.ListSharedWithMeAsync(Actor, ct),
        Actor.IsFounder ? (await conversations.ListAsync(Actor, ct)).Where(c => !c.Closed && c.BlockedBy is null).Select(c => (c.InvestorId, c.Title)).ToList() : []));

    [Authorize(Policy = Policies.Founder), HttpGet("/library/scan-status")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> ScanStatus(CancellationToken ct) =>
        Json((await documents.ListOwnAsync(Actor, ct)).Select(d => new { d.Id, Scan = d.Scan.ToString() }));

    [Authorize(Policy = Policies.Founder), HttpPost("/library/upload"), RequestSizeLimit(21 * 1024 * 1024)]
    public async Task<IActionResult> Upload(IFormFile? file, [FromForm] DocumentKind? kind, CancellationToken ct)
    {
        if (!ModelState.IsValid || kind is null || !Enum.IsDefined(kind.Value)) return BadRequest();
        if (file is null || file.Length == 0) { Flash(Result.Failure(ErrorCodes.Validation, "Choose a file.")); return RedirectToAction(nameof(Library)); }
        if (!await FileSignatures.LooksLikeAsync(file, [".pdf", ".pptx"]))
        { Flash(Result.Failure(ErrorCodes.Validation, "The file content does not match an allowed PDF/PPTX signature.")); return RedirectToAction(nameof(Library)); }
        await using var stream = file.OpenReadStream();
        var key = await storage.SaveAsync(stream, file.FileName, ct);
        var registered = false;
        try
        {
            var result = await documents.RegisterUploadAsync(Actor, file.FileName, kind.Value, file.Length, key, ct);
            registered = result.IsSuccess;
            Flash(result);
        }
        finally
        {
            if (!registered) await storage.DeleteAsync(key, CancellationToken.None);
        }
        return RedirectToAction(nameof(Library));
    }

    [Authorize(Policy = Policies.Founder), HttpPost("/library/{id:int}/delete")]
    public async Task<IActionResult> DeleteDocument(int id, [FromForm] bool confirmed, CancellationToken ct)
    {
        if (!ModelState.IsValid || !confirmed) return BadRequest();
        Flash(await documents.DeleteAsync(Actor, id, ct));
        return RedirectToAction(nameof(Library));
    }

    [Authorize(Policy = Policies.Founder), HttpPost("/library/{id:int}/category")]
    public async Task<IActionResult> DocumentCategory(int id, [FromForm] DocumentKind? kind, CancellationToken ct)
    {
        if (!ModelState.IsValid || kind is null || !Enum.IsDefined(kind.Value)) return BadRequest();
        Flash(await documents.SetKindAsync(Actor, id, kind.Value, ct));
        return RedirectToAction(nameof(Library));
    }

    [Authorize(Policy = Policies.Founder), HttpPost("/library/{id:int}/grant")]
    public async Task<IActionResult> Grant(int id, [FromForm] int investorId, [FromForm] bool? grant, CancellationToken ct)
    {
        if (!ModelState.IsValid || investorId <= 0 || grant is null) return BadRequest();
        Flash(grant.Value ? await documents.GrantAsync(Actor, id, investorId, ct) : await documents.RevokeAsync(Actor, id, investorId, ct));
        return RedirectToAction(nameof(Library));
    }

    [Authorize(Policy = Policies.FounderOrInvestor), HttpGet("/library/{id:int}/download")]
    [HttpGet("/library/{id:int}/preview")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Download(int id, CancellationToken ct)
    {
        var result = await documents.OpenAsync(Actor, id, ct);
        if (result.IsFailure)
        {
            if (result.Error.Code == "nda_required")
            {
                var prompt = await documents.NdaPromptAsync(Actor, id, ct);
                ViewData["Preview"] = Request.Path.Value!.EndsWith("/preview", StringComparison.Ordinal);
                return prompt.IsSuccess ? View("Nda", prompt.Value) : NotFound();
            }
            Flash(Result.Failure(result.Error));
            return RedirectToAction(nameof(Library));
        }
        if (Request.Path.Value!.EndsWith("/preview", StringComparison.Ordinal) && Path.GetExtension(result.Value.FileName).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            return File(result.Value.Content, "application/pdf");
        return File(result.Value.Content, "application/octet-stream", result.Value.FileName);
    }

    [Authorize(Policy = Policies.Investor), HttpPost("/library/{id:int}/nda")]
    public async Task<IActionResult> AcceptNda(int id, [FromForm] string version, [FromForm] bool accepted, [FromForm] bool preview, CancellationToken ct)
    {
        if (!ModelState.IsValid || !accepted || version != NdaAgreement.Version) return BadRequest();
        var result = await documents.AcceptNdaAsync(Actor, id, version, ct);
        Flash(result);
        if (result.IsFailure) return RedirectToAction(nameof(Library));
        return Redirect($"/library/{id}/{(preview ? "preview" : "download")}");
    }

    // ------------------------------------------------------------ posts & promotions (owner)
    [Authorize(Policy = Policies.Founder), HttpGet("/campaigns")]
    public async Task<IActionResult> Campaigns(PromotionStatus? status, CancellationToken ct)
    {
        if (!ModelState.IsValid || status.HasValue && !Enum.IsDefined(status.Value)) return BadRequest();
        var wallet = await wallets.GetAsync(Actor, ct);
        if (wallet.IsFailure) return Forbid();
        return View(new CampaignsViewModel(await promotions.ListForStartupAsync(Actor, ct), status, wallet.Value!.PurchasedBalance));
    }

    [Authorize(Policy = Policies.FounderOrInvestor), HttpGet("/my-posts")]
    public async Task<IActionResult> MyPosts(int? edit, string? tab, CancellationToken ct)
    {
        var library = await posts.ListOwnAsync(Actor, ct);
        var editing = library.FirstOrDefault(p => p.Id == edit);
        var reels = editing is null ? tab == "reels" : editing.Category == PostCategory.Reel;
        if (Actor.IsInvestor)
        {
            var author = await investors.GetDetailAsync(Actor, Actor.InvestorId!.Value, ct);
            if (author.IsFailure) return Forbid();
            var card = author.Value!.Card;
            return View(new MyPostsViewModel(library, [], null, editing?.Id, reels ? "reels" : "posts", card.Name, null, false, [], card.PhotoUrl));
        }
        var startup = await startups.GetDetailAsync(Actor, Actor.StartupId!.Value, Actor.ViewerKey, ct);
        var settings = await pitchPackage.GetTeaserSettingsAsync(Actor, ct);
        return View(new MyPostsViewModel(library, await promotions.ListForStartupAsync(Actor, ct), (await wallets.GetAsync(Actor, ct)).Value,
            editing?.Id, reels ? "reels" : "posts", settings.Name, settings.Teaser, settings.Public,
            await promotions.ListPackagesAsync(ct), settings.LogoUrl, startup.Value?.PublicationStatus == PublicationStatus.Published));
    }

    [Authorize(Policy = Policies.FounderOrInvestor), HttpPost("/my-posts"), RequestSizeLimit(110 * 1024 * 1024), RequestFormLimits(MultipartBodyLengthLimit = 110 * 1024 * 1024)]
    public async Task<IActionResult> SubmitPost(int? postId, PostCategory category, string? title, string? body, string? intent,
        IFormFile? attachment, double? clientDuration, CancellationToken ct)
    {
        if (!ModelState.IsValid || intent is not ("publish" or "draft") || !Enum.IsDefined(category) || postId is <= 0)
            return BadRequest();
        var request = new SubmitPostRequest(postId, category, title ?? "", body ?? "");
        var tab = category == PostCategory.Reel ? "reels" : "posts";
        if (postId is not int existingId || !await posts.IsPublishedByOwnerAsync(Actor, existingId, ct))
        {
            var draft = await posts.SaveDraftAsync(Actor, request, ct);
            if (draft.IsFailure) { Flash(draft); return RedirectToAction(nameof(MyPosts), new { tab, edit = postId }); }
            postId = draft.Value;
            request = request with { PostId = draft.Value };
            if (attachment is { Length: > 0 })
            {
                var image = category != PostCategory.Reel && UploadSaver.ImageExtensions.Contains(Path.GetExtension(attachment.FileName), StringComparer.OrdinalIgnoreCase);
                var (file, error) = await UploadSaver.SaveAsync(attachment, image ? UploadSaver.ImageExtensions : UploadSaver.VideoExtensions, storage, clientDuration, ct);
                var attached = file is null ? Result.Failure(ErrorCodes.InvalidMedia, error!)
                    : image ? await posts.AttachImageAsync(Actor, draft.Value, file, ct)
                    : await posts.AttachVideoAsync(Actor, draft.Value, file, null, ct);
                if (attached.IsFailure)
                {
                    if (file is not null) await storage.DeleteAsync(file.StorageKey, ct);
                    Flash(attached);
                    return RedirectToAction(nameof(MyPosts), new { tab, edit = draft.Value });
                }
            }
            if (intent == "draft") { Flash(draft); return RedirectToAction(nameof(MyPosts), new { tab, edit = draft.Value }); }
        }
        else if (intent != "publish" || attachment is { Length: > 0 })
        {
            return BadRequest();
        }
        var result = await posts.SubmitAsync(Actor, request, ct);
        Flash(result);
        return RedirectToAction(nameof(MyPosts), new { tab, edit = result.IsFailure ? postId : null });
    }

    [Authorize(Policy = Policies.FounderOrInvestor), HttpPost("/my-posts/{id:int}/remove")]
    public async Task<IActionResult> RemovePost(int id, [FromForm] bool confirmed, string? tab, CancellationToken ct)
    {
        if (!ModelState.IsValid || !confirmed) return BadRequest();
        Flash(await posts.RemoveAsync(Actor, id, ct));
        return RedirectToAction(nameof(MyPosts), new { tab });
    }

    [Authorize(Policy = Policies.Founder), HttpPost("/my-posts/teaser/draft")]
    public async Task<IActionResult> MoveTeaser(CancellationToken ct)
    {
        var result = await pitchPackage.MoveTeaserToDraftAsync(Actor, ct);
        Flash(result);
        return RedirectToAction(nameof(MyPosts), new { tab = "reels", edit = result.Value });
    }

    [Authorize(Policy = Policies.Founder), HttpPost("/my-posts/teaser/visibility")]
    public async Task<IActionResult> TeaserVisibility(bool visible, CancellationToken ct)
    {
        Flash(await pitchPackage.SetVisibilityAsync(Actor, visible, null, null, ct));
        return RedirectToAction(nameof(MyPosts), new { tab = "reels" });
    }

    /// <summary>Adds a ≤90 s video to a post (AJAX upload from the post editor; poster frame captured in the browser).</summary>
    [Authorize(Policy = Policies.FounderOrInvestor), HttpPost("/my-posts/{id:int}/video"), RequestSizeLimit(110 * 1024 * 1024), RequestFormLimits(MultipartBodyLengthLimit = 110 * 1024 * 1024)]
    public async Task<IActionResult> PostVideo(int id, IFormFile? video, IFormFile? poster, double? clientDuration, CancellationToken ct)
    {
        var (file, error) = await UploadSaver.SaveAsync(video, UploadSaver.VideoExtensions, storage, clientDuration, ct);
        if (file is null) return Json(Result.Failure(ErrorCodes.InvalidMedia, error!));
        var (posterFile, posterError) = poster is null ? (null, null) : await UploadSaver.SaveAsync(poster, UploadSaver.ImageExtensions, storage, null, ct);
        if (posterError is not null)
        {
            await storage.DeleteAsync(file.StorageKey, CancellationToken.None);
            return Json(Result.Failure(ErrorCodes.InvalidMedia, posterError));
        }
        var result = await posts.AttachVideoAsync(Actor, id, file, posterFile, ct);
        if (result.IsFailure)
        {
            await storage.DeleteAsync(file.StorageKey, ct);
            if (posterFile is not null) await storage.DeleteAsync(posterFile.StorageKey, ct);
        }
        return Json(result);
    }

    [Authorize(Policy = Policies.Founder), HttpPost("/my-posts/{id:int}/promote")]
    public async Task<IActionResult> Promote(int id, [FromForm] string? package, [FromForm] Guid requestId, string? tab, CancellationToken ct)
    {
        if (!ModelState.IsValid || requestId == Guid.Empty || package?.Split(':') is not [var duration, var price] ||
            !int.TryParse(duration, out var days) || !int.TryParse(price, out var cost) || cost <= 0)
            return BadRequest();
        var purchase = await promotions.PurchaseAsync(Actor, id, days, cost, requestId, ct);
        Flash(purchase);
        return purchase.IsSuccess
            ? RedirectToAction(nameof(Campaigns), null, $"campaign-{purchase.Value}")
            : RedirectToAction(nameof(MyPosts), new { tab });
    }

    // ------------------------------------------------------------ wallet & payments (owner)
    [Authorize(Policy = Policies.Founder), HttpGet("/" + UrlRewrite.Wallet)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Wallet(string? order, CancellationToken ct)
    {
        var w = await wallets.GetAsync(Actor, ct);
        if (w.IsFailure) return Forbid();
        if (!string.IsNullOrWhiteSpace(order))
        {
            var own = await payments.GetOwnOrderAsync(Actor, order, ct);
            if (own == null) return NotFound();
            return View("Receipt", new ReceiptViewModel(w.Value!, own, payments.Mode));
        }
        return View(new WalletViewModel(w.Value!, await payments.ListPackagesAsync(ct), await payments.ListOrdersAsync(Actor, ct: ct), payments.Mode));
    }

    private ITimeLimitedDataProtector ReviewProtector => protection
        .CreateProtector($"RiseUp.Checkout.v1/{Actor.AccountId}/{Actor.StartupId}/{payments.Mode}")
        .ToTimeLimitedDataProtector();

    [Authorize(Policy = Policies.Founder), HttpGet("/wallet/checkout")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Checkout(int packageId, CancellationToken ct)
    {
        if (payments.Mode is not (PaymentMode.HostedTest or PaymentMode.Live)) return NotFound();
        var result = await payments.ReviewAsync(Actor, packageId, ct);
        if (result.IsFailure) { Flash(result); return RedirectToAction(nameof(Wallet)); }
        var review = ReviewProtector.Protect(JsonSerializer.Serialize(result.Value), TimeSpan.FromMinutes(20));
        return await CheckoutPage(result.Value!.Package, review, null, ct);
    }

    private async Task<IActionResult> CheckoutPage(PackageDto package, string review, BillingAddress? billing, CancellationToken ct)
    {
        var wallet = await wallets.GetAsync(Actor, ct);
        if (wallet.IsFailure) return Forbid();
        return View("Checkout", new CheckoutViewModel(wallet.Value!, package, review, payments.Mode == PaymentMode.HostedTest, billing));
    }

    [Authorize(Policy = Policies.Founder), HttpPost("/wallet/buy")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Buy([FromForm] int packageId, [FromForm] string? review, BillingAddress? billing, CancellationToken ct)
    {
        CheckoutReview? confirmed = null;
        if (payments.Mode is PaymentMode.HostedTest or PaymentMode.Live)
        {
            if (string.IsNullOrEmpty(review) || review.Length > 2048) return BadRequest();
            try { confirmed = JsonSerializer.Deserialize<CheckoutReview>(ReviewProtector.Unprotect(review)); }
            catch (CryptographicException)
            {
                Flash(Result.Failure(ErrorCodes.Validation, "This checkout is no longer valid. Choose a package to review it again."));
                return RedirectToAction(nameof(Wallet));
            }
            if (confirmed == null || confirmed.Package.Id != packageId) return BadRequest();
            if (await payments.GetOwnOrderAsync(Actor, confirmed.OrderNumber, ct) != null)
                return RedirectToAction(nameof(Wallet), new { order = confirmed.OrderNumber });
        }
        Uri? localOrigin = null;
        if (payments.Mode == PaymentMode.HostedTest && Request.Host.Host is "localhost" or "127.0.0.1" or "[::1]")
            localOrigin = new Uri($"{Request.Scheme}://{Request.Host}");
        var result = await payments.CreateOrderAsync(Actor, packageId, billing, localOrigin, confirmed, ct);
        if (result.IsFailure)
        {
            Flash(result);
            if (confirmed != null && result.Error.Code == ErrorCodes.Validation)
                return await CheckoutPage(confirmed.Package, review!, billing, ct);
            if (confirmed != null && await payments.GetOwnOrderAsync(Actor, confirmed.OrderNumber, ct) != null)
                return RedirectToAction(nameof(Wallet), new { order = confirmed.OrderNumber });
            return RedirectToAction(nameof(Wallet));
        }
        return payments.Mode == PaymentMode.Simulator ? LocalRedirect(result.Value!.RedirectUrl) : Redirect(result.Value!.RedirectUrl);
    }

    // ------------------------------------------------------------ profile, verification, settings, notifications
    [Authorize(Policy = Policies.FounderOrInvestor), HttpGet("/settings")]
    public async Task<IActionResult> Settings(CancellationToken ct) => View(new SettingsViewModel
    {
        Startup = Actor.IsFounder ? (await startups.GetDetailAsync(Actor, Actor.StartupId!.Value, Actor.ViewerKey, ct)).Value : null,
        Investor = Actor.IsInvestor ? (await investors.GetDetailAsync(Actor, Actor.InvestorId!.Value, ct)).Value : null,
    });

    [Authorize(Policy = Policies.Founder), HttpPost("/settings/metrics")]
    public async Task<IActionResult> Metric(int? id, string name, string value, DateOnly period, bool remove, CancellationToken ct)
    {
        if (!ModelState.IsValid && !remove) return BadRequest();
        Flash(await startups.SaveMetricAsync(Actor, id, name, value, period, remove, ct));
        return Redirect("/settings");
    }

    [Authorize(Policy = Policies.Founder), HttpPost("/settings/startup")]
    public async Task<IActionResult> UpdateStartup(UpdateStartupRequest request, CancellationToken ct) {
        if (!ModelState.IsValid || !ModelState.ContainsKey(nameof(request.FundingGoalBdt)))
            Flash(Result.Failure(ErrorCodes.Validation, "Review your profile and enter the funding goal in BDT."));
        else
            Flash(await startups.UpdateProfileAsync(Actor, request, ct));
        return RedirectToAction(nameof(Settings));
    }

    [Authorize(Policy = Policies.Investor), HttpPost("/settings/investment-preferences")]
    public async Task<IActionResult> InvestmentPreferences(InvestmentPreferences preferences, CancellationToken ct)
    {
        Flash(ModelState.IsValid ? await investors.UpdatePreferencesAsync(Actor, preferences, ct)
            : Result.Failure(ErrorCodes.Validation, "Review your investment preferences and BDT amounts."));
        return Redirect("/settings#investment-preferences");
    }

    [Authorize(Policy = Policies.Investor), HttpPost("/settings/receive-pitches")]
    public async Task<IActionResult> ReceivePitches(bool receive, CancellationToken ct) => Back(await investors.SetReceivePitchesAsync(Actor, receive, ct), nameof(Settings));

    [Authorize(Policy = Policies.FounderOrInvestor), HttpGet("/verification")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Verification([FromServices] IProfileEvidenceFacade evidence, CancellationToken ct)
    {
        var actor = Actor;
        var status = await verification.GetApplicantStatusAsync(actor, ct);
        if (status.IsFailure || status.Value is null) return Forbid();
        var founder = actor.IsFounder ? await evidence.ForFounderAsync(actor, startups, ct) : null;
        if (actor.IsFounder && founder is null) return Forbid();
        return View(new VerificationPageViewModel(status.Value, founder));
    }

    [Authorize(Policy = Policies.FounderOrInvestor), HttpPost("/verification")]
    [RequestSizeLimit(32 * 1024 * 1024)]
    public async Task<IActionResult> SubmitVerification(LicenceHolderType? licenceHolderType, string? licenceHolderName,
        string identityKind, IFormFile? identity, IFormFile? selfie,
        [FromServices] IMalwareScanner scanner, [FromServices] IVerificationUploadStorage intake, CancellationToken ct)
    {
        var files = new List<(string Kind, IFormFile? File)> { (identityKind, identity), ("Selfie", selfie) };
        foreach (var (kind, file) in files)
        {
            if (file is null || file.Length is <= 0 or > 10 * 1024 * 1024 ||
                !await FileSignatures.LooksLikeAsync(file, kind == "Selfie" ? [".jpg", ".jpeg", ".png"] : [".pdf", ".jpg", ".jpeg", ".png"]))
                return Back(Result.Failure(ErrorCodes.Validation, "Identity must be a PDF, JPEG or PNG. The selfie must be a JPEG or PNG. Each file is limited to 10 MB."), nameof(Verification));
            await using var content = file.OpenReadStream();
            if (await scanner.ScanAsync(content, ct) != ScanVerdict.Clean)
                return Back(Result.Failure(ErrorCodes.UploadPendingScan, "Evidence could not be cleared by the scanner. Please check the file and try again."), nameof(Verification));
        }
        var saved = new List<(string Kind, string StorageKey)>();
        var rejected = false;
        try
        {
            foreach (var (kind, file) in files)
            {
                await using var content = file!.OpenReadStream();
                saved.Add((kind, await intake.StageAsync(content, ct)));
            }
            var result = await verification.SubmitAsync(Actor, new(licenceHolderType, licenceHolderName, saved), ct);
            rejected = result.IsFailure;
            if (result.IsSuccess)
                foreach (var item in saved) intake.Complete(item.StorageKey);
            return Back(result, nameof(Verification));
        }
        finally
        {
            // On an ambiguous commit the receipt stays for the worker to reconcile against the database.
            if (rejected)
                foreach (var item in saved)
                {
                    await storage.DeleteAsync(item.StorageKey, CancellationToken.None);
                    intake.Complete(item.StorageKey);
                }
        }
    }

    [Authorize(Policy = Policies.Founder), HttpPost("/settings/ownership-transfer")]
    public async Task<IActionResult> Transfer(string incomingName, string incomingEmail, [FromServices] IWebHostEnvironment environment, CancellationToken ct) =>
        !environment.IsDevelopment() ? NotFound() : Back(await verification.RequestOwnershipTransferAsync(Actor, incomingName, incomingEmail, ct), nameof(Settings));

    [Authorize, HttpGet("/notifications/latest")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> LatestNotificationIds(CancellationToken ct)
    {
        var inbox = await notifications.GetInboxAsync(Actor, ct);
        return Ok(new { owner = Actor.ViewerKey, alert = inbox.LatestAlertId, message = inbox.LatestMessageId,
            inbox.UnreadAlerts, inbox.UnreadMessages, conversations = inbox.UnreadConversations.ToDictionary(x => x.Key, x => x.Value.Count) });
    }

    [HttpGet("/notifications")]
    public async Task<IActionResult> Notifications(CancellationToken ct, int page = 1)
    {
        page = Math.Clamp(page, 1, int.MaxValue / 100);
        ViewData["Page"] = page;
        var list = await notifications.ListAsync(Actor, page, ct);
        var unread = list.Where(n => !n.IsRead).Select(n => n.Id).ToArray();
        if (unread.Length > 0) await notifications.MarkAlertsReadAsync(Actor, unread, ct);
        return View(list);
    }
}
