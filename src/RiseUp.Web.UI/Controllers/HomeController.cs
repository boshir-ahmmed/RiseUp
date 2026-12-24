using Microsoft.AspNetCore.Mvc;
using RiseUp.Entities.Common;
using RiseUp.Facade.Discovery;
using RiseUp.Facade.Investors;
using RiseUp.Facade.Payments;
using RiseUp.Facade.Pitching;
using RiseUp.Facade.Posts;
using RiseUp.Facade.Startups;
using RiseUp.Web.UI.Infrastructure;
using RiseUp.Web.UI.ViewModels;

namespace RiseUp.Web.UI.Controllers;

public sealed class HomeController(IPostFacade posts, IStartupFacade startups, IInvestorFacade investors, IMatchingFacade matching, IPaymentFacade payments,
    IPitchPackageFacade packages) : AppController
{
    [HttpGet("/tools")]
    public IActionResult Tools() => View();

    [HttpGet("/")]
    public async Task<IActionResult> Index(string tab = "foryou", PostCategory? category = null, int take = 10, int page = 1, CancellationToken ct = default)
    {
        var actor = Actor;
        if (tab == "reels") return Redirect("/reels");
        if (tab == "saved" && !(actor.IsFounder || actor.IsInvestor)) tab = "foryou";
        if (tab is not ("foryou" or "latest" or "saved" or "pitches")) tab = "foryou";
        take = Math.Clamp(take, 1, 50);
        var mixed = tab == "foryou" && category is null;
        page = Math.Clamp(page, 1, int.MaxValue / 50);
        var feed = tab == "pitches" ? [] : tab == "saved"
            ? await posts.SavedPageAsync(actor, category, page, 51, ct)
            : await posts.GetFeedAsync(actor, tab, category, take, ct);
        ViewData["SavedPage"] = page;
        ViewData["MoreSaved"] = feed.Count > 50;
        if (feed.Count > 50) feed = feed.Take(50).ToList();
        MatchList? matches = null;
        if (mixed && actor.IsFounder) matches = await matching.RecommendInvestorsForStartupAsync(actor, 3, ct);
        if (mixed && actor.IsInvestor) matches = await matching.RecommendStartupsForInvestorAsync(actor, 3, ct);

        return View(new FeedViewModel(feed, await startups.TrendingAsync(ct),
            await investors.SearchAsync(actor, null, 4, ct), matches, tab, category, take,
            mixed || tab == "pitches" ? await packages.ListSpotlightAsync(actor, tab == "pitches" ? 30 : 3, ct) : [],
            mixed ? await posts.GetFeedAsync(actor, "foryou", PostCategory.Reel, 3, ct) : []));
    }

    [HttpGet("/about")] public IActionResult About() => View();
    [HttpGet("/how-it-works")] public IActionResult HowItWorks() => View();
    [HttpGet("/faq")] public IActionResult Faq() => View();
    [HttpGet("/pricing")] public async Task<IActionResult> Pricing(CancellationToken ct) => View(await payments.ListPackagesAsync(ct));
    [HttpGet("/legal/{page}")] public IActionResult Legal(string page) => View(model: page);

    [Route("/error/{code:int?}"), IgnoreAntiforgeryToken]
    public IActionResult Error(int? code) => View("Error", code ?? 500);
}
