using Microsoft.AspNetCore.Mvc;
using RiseUp.Facade.Common;
using RiseUp.Facade.Profiles;
using RiseUp.Web.UI.Infrastructure;

namespace RiseUp.Web.UI.Components;

public sealed record NavItem(string Group, string Href, string Label, int Badge = 0);
public sealed record TopItem(string Href, string Label, string Icon, int Badge = 0);
public sealed record ShellModel(Actor Actor, ShellDto Shell, string Path, IReadOnlyList<TopItem> Top, IReadOnlyList<NavItem> Nav, bool HasSidebar)
{
    public bool IsOn(string href) => href == "/" ? Path == "/" : href == "/admin" ? Path == "/admin"
        : Path.StartsWith("/pitch-room", StringComparison.OrdinalIgnoreCase) ? href == (Actor.IsInvestor ? "/requests" : "/pitches")
        : Path.Equals(href, StringComparison.OrdinalIgnoreCase) || Path.StartsWith(href + "/", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Shared top bar and sidebar for public browsing and member workspaces.
/// The shell data is loaded once per request and shared by both parts.
/// </summary>
public sealed class ShellViewComponent(WorkspaceSession workspace) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync(string part, bool hasSidebar = false)
    {
        var actor = CurrentActor.From(HttpContext.User);
        var shell = await workspace.ReadAsync(HttpContext);
        var path = HttpContext.Request.Path.Value ?? "/";
        return View(part, new ShellModel(actor, shell, path, TopItems(actor, shell), NavItems(actor, shell), hasSidebar));
    }

    private static List<TopItem> TopItems(Actor a, ShellDto s)
    {
        var list = new List<TopItem> { new("/", "Feed", "home") };
        if (!a.IsAuthenticated) list.AddRange([new("/startups", "Startups", "building"), new("/investors", "Investors", "compass"), new("/reels", "Reels", "play")]);
        else if (a.IsFounder) list.AddRange([new("/discover", "Investors", "compass"), new("/pitches", "Pitch Studio", "pitch"), new("/requests", "Requests", "inbox", s.PendingBadge), new("/verification", "Verification", "shield"),
            new("/conversations", "Messages", "msg", s.UnreadMessages), new("/notifications", "Alerts", "bell", s.UnreadNotifications)]);
        else if (a.IsInvestor) list.AddRange([new("/discover", "Discover", "compass"), new("/requests", "Pitches", "pitch", s.PendingBadge), new("/shortlist", "Shortlist", "star"), new("/verification", "Verification", "shield"),
            new("/conversations", "Messages", "msg", s.UnreadMessages), new("/notifications", "Alerts", "bell", s.UnreadNotifications)]);
        else if (a.IsTeamMember) list.AddRange([new("/profile-evidence", "Verification", "shield"), new("/me/edit", "Profile", "profile"), new("/conversations", "Messages", "msg", s.UnreadMessages), new("/notifications", "Alerts", "bell", s.UnreadNotifications)]);
        else if (a.IsAnyAdmin) list.Add(new("/admin", "Admin", "shield"));
        return list;
    }

    private static List<NavItem> NavItems(Actor a, ShellDto s)
    {
        var n = new List<NavItem>();
        if (!a.IsAuthenticated)
            n.AddRange([
                new("Explore", "/", "Home feed"),
                new("Explore", "/startups", "Discover startups"),
                new("Explore", "/investors", "Discover investors"),
                new("Explore", "/reels", "Reels"),
                new("About RiseUp", "/how-it-works", "How it works"),
                new("About RiseUp", "/pricing", "Pricing"),
                new("About RiseUp", "/faq", "FAQ")]);
        else if (a.IsFounder)
            n.AddRange([
                new("Workspace", "/dashboard", "Dashboard"),
                new("Workspace", "/discover", "Discover"),
                new("Workspace", "/pitches", "Pitch Studio"),
                new("Workspace", "/requests", "Requests", s.PendingBadge),
                new("Startup", "/my-posts", "Post & Reels"),
                new("Startup", "/team", "Team accounts"),
                new("Startup", "/library", "Confidential library"),
                new("Startup", "/settings", "Startup profile"),
                new("Startup", "/verification", "Verification"),
                new("Startup", "/wallet", "Wallet")]);
        else if (a.IsInvestor)
            n.AddRange([
                new("Workspace", "/dashboard", "Dashboard"),
                new("Workspace", "/discover", "Discover"),
                new("Workspace", "/requests", "Pitches & invitations", s.PendingBadge),
                new("Workspace", "/shortlist", "Shortlist"),
                new("Workspace", "/library", "Shared documents"),
                new("Workspace", "/my-posts", "Post & Reels"),
                new("Account", "/settings", "Preferences"),
                new("Account", "/verification", "Verification")]);
        else if (a.IsTeamMember)
            n.AddRange([new("Workspace", "/", "Home feed"), new("Workspace", "/conversations", "Conversations", s.UnreadMessages), new("Workspace", "/notifications", "Notifications", s.UnreadNotifications),
                new("Account", "/me", "My profile"), new("Account", "/me/edit", "Edit profile photo")]);
        else if (a.IsAnyAdmin)
        {
            n.Add(new("Administration", "/admin", "Overview"));
            if (a.AdminRole is Entities.Common.AdminRole.VerificationAdmin or Entities.Common.AdminRole.SuperAdmin)
            { n.Add(new("Administration", "/admin/verification", "Verification queue")); n.Add(new("Administration", "/profile-evidence", "Business and affiliation checks")); n.Add(new("Administration", "/admin/profile-changes", "Profile name changes")); }
            if (a.AdminRole == Entities.Common.AdminRole.Moderator) n.Add(new("Administration", "/admin/reports", "Reports"));
            if (a.AdminRole == Entities.Common.AdminRole.FinanceAdmin) n.Add(new("Administration", "/admin/finance", "Payments & ledger"));
            if (a.AdminRole == Entities.Common.AdminRole.SuperAdmin) n.Add(new("Administration", "/admin/audit", "Audit log"));
            n.AddRange([new("Account", "/", "Home feed"), new("Account", "/me", "My profile"), new("Account", "/me/edit", "Edit profile")]);
        }
        if (a.IsTeamMember || a.IsAnyAdmin)
            n.AddRange([new("More", "/reels", "Reels"), new("More", "/startups", "Browse all startups")]);
        if (a.IsFounder || a.IsInvestor)
        {
            n.InsertRange(0, [new("Network", "/", "Feed"), new("Network", "/startups", "Startups"),
                new("Network", "/investors", "Investors"), new("Network", "/discover/connected", "Connections"),
                new("Network", "/reels", "Reels"), new("Network", "/?tab=saved", "Saved")]);
            n.AddRange([new("Account", "/me", "My profile"), new("Account", "/me/edit", "Edit profile"),
                new("Account", "/profile-evidence", a.IsFounder ? "Business documents" : "Affiliation")]);
            if (a.IsFounder) n.Add(new("Account", "/me/phone", "Phone verification"));
        }
        if (a.IsTeamMember) n.Add(new("Account", "/profile-evidence", "Identity checks"));
        return n;
    }
}
