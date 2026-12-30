using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RiseUp.Entities.Abstractions;
using RiseUp.Facade.Investments;
using RiseUp.Facade.Media;
using RiseUp.Framework.Constants;
using RiseUp.Framework.Results;
using RiseUp.Web.UI.Infrastructure;

namespace RiseUp.Web.UI.Controllers;

[Authorize(Policy = Policies.FounderOrInvestor)]
[Route("investments/{startupId:int}/{investorId:int}")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class InvestmentsController(IInvestmentFacade investments, IFileStorage storage) : AppController
{
    [HttpGet]
    public async Task<IActionResult> Index(int startupId, int investorId, CancellationToken ct)
    {
        var room = await investments.GetAsync(Actor, startupId, investorId, ct);
        return room.IsSuccess ? View(room.Value) : Forbid();
    }

    [HttpPost("propose"), RequestSizeLimit(5 * 1024 * 1024 + 128 * 1024)]
    public async Task<IActionResult> Propose(int startupId, int investorId, int previousId, decimal amount, DateOnly asOf, IFormFile? evidence, CancellationToken ct)
    {
        var url = $"/investments/{startupId}/{investorId}";
        if (!ModelState.IsValid || evidence?.Length > 5 * 1024 * 1024)
        {
            Flash(Result.Failure(ErrorCodes.Validation, "Check the amount, date and 5 MB file limit."));
            return Redirect(url);
        }
        UploadedFile? staged = null;
        try
        {
            if (evidence is not null)
            {
                var upload = await UploadSaver.SaveAsync(evidence, [".pdf"], storage, null, ct);
                if (upload.File is null) { Flash(Result.Failure(ErrorCodes.Validation, upload.Error!)); return Redirect(url); }
                staged = upload.File;
            }
            var result = await investments.ProposeAsync(Actor, startupId, investorId, previousId, amount, asOf, staged, ct);
            if (result.IsSuccess) staged = null;
            Flash(result);
            return Redirect(url);
        }
        finally
        {
            if (staged is not null) await storage.DeleteAsync(staged.StorageKey, CancellationToken.None);
        }
    }

    [HttpPost("{revisionId:int}/decide")]
    public async Task<IActionResult> Decide(int startupId, int investorId, int revisionId, bool? publish, bool reviewed, CancellationToken ct)
    {
        if (!ModelState.IsValid || publish is null) return BadRequest();
        Flash(await investments.DecideAsync(Actor, startupId, investorId, revisionId, publish.Value, reviewed, ct));
        return Redirect($"/investments/{startupId}/{investorId}");
    }

    [HttpPost("{revisionId:int}/publication")]
    public async Task<IActionResult> Publication(int startupId, int investorId, int revisionId, bool publish, bool showAmount, CancellationToken ct)
    {
        if (!ModelState.IsValid) return BadRequest();
        Flash(await investments.PublicationConsentAsync(Actor, startupId, investorId, revisionId, publish, showAmount, ct));
        return Redirect($"/investments/{startupId}/{investorId}");
    }

    [HttpGet("{revisionId:int}/evidence")]
    public async Task<IActionResult> Evidence(int startupId, int investorId, int revisionId, CancellationToken ct)
    {
        var result = await investments.OpenEvidenceAsync(Actor, startupId, investorId, revisionId, ct);
        if (result.IsSuccess) return File(result.Value!, "application/pdf", "investment-evidence.pdf");
        if (result.Error.Code == ErrorCodes.Conflict) return Conflict(result.Error.Message);
        return NotFound();
    }
}
