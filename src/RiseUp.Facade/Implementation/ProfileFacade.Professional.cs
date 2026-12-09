using System.Text.Json;
using RiseUp.Entities.Abstractions;
using RiseUp.Facade.Common;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Profiles;

public sealed partial class ProfileFacade
{
    public async Task<Result<ProfessionalProfile>> ProfessionalAsync(Actor actor, CancellationToken ct)
    {
        if (!actor.IsFounder && !actor.IsTeamMember) return Guard.Forbidden();
        var p = await LoadAsync(actor, false, ct);
        if (actor.IsTeamMember)
        {
            var member = await team.GetByIdAsync(actor.TeamAccountId!.Value, ct);
            if (member is null) return Guard.Forbidden();
            var startup = await startups.GetByIdAsync(member.StartupId, ct);
            return Result.Success(TeamProfilePresentation.Details(member, p, startup?.Name ?? ""));
        }
        var details = ProfessionalProfile.Read(p?.ProfessionalJson) ?? new ProfessionalProfile();
        if (p?.ProfessionalJson is null) details.City = p?.Location;
        details.Headline = p?.Headline;
        details.Bio = p?.Bio;
        if (p?.ProfessionalJson is null && ProfessionalProfile.SafeLink(p?.LinkUrl))
            details.Links.Add(new ProfileLink { Platform = "Website", Url = p!.LinkUrl });
        return Result.Success(details);
    }

    public async Task<Result> SaveProfessionalAsync(Actor actor, ProfessionalProfile details, CancellationToken ct)
    {
        if (!actor.IsFounder && !actor.IsTeamMember) return Result.Failure(Guard.Forbidden());
        if (details.Validate(actor.IsFounder, clock.UtcNow.Year) is { } error) return Result.Failure(ErrorCodes.Validation, error);
        var p = (await LoadAsync(actor, true, ct))!;
        p.Headline = details.Headline?.Trim() ?? "";
        p.Location = details.City?.Trim() ?? "";
        p.Bio = details.Bio?.Trim() ?? "";
        p.ProfessionalJson = JsonSerializer.Serialize(details);
        p.LinkUrl = details.Links.FirstOrDefault()?.Url;
        try { await uow.SaveChangesAsync(ct); }
        catch (PersistenceConflictException) { return Result.Failure(ErrorCodes.Conflict, "Your profile changed. Reload and try again."); }
        return Result.Success("Your team card has been updated.");
    }
}
