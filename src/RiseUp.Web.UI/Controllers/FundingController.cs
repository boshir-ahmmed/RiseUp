using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RiseUp.Facade.Investments;
using RiseUp.Framework.Constants;
using RiseUp.Framework.Results;
using RiseUp.Web.UI.Infrastructure;

namespace RiseUp.Web.UI.Controllers;

[Authorize, Route("funding"), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class FundingController(IFundingFacade funding, IInvestmentFacade investments) : AppController
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct, string? order = null)
    {
        var result = await funding.DashboardAsync(Actor, ct);
        if (!string.IsNullOrEmpty(order) && result.Value?.Entries.FirstOrDefault(e => e.Case.Attempts.Any(a => a.OrderNumber == order)) is { } entry)
            return Redirect($"/funding/{entry.Case.Id}");
        return result.IsSuccess ? View(result.Value) : Forbid();
    }

    [Authorize(Policy = Policies.Investor), HttpGet("start/{startup:int}/{investor:int}")]
    public async Task<IActionResult> Start(int startup, int investor, CancellationToken ct)
    {
        if (!funding.Enabled) return NotFound();
        var room = await investments.GetAsync(Actor, startup, investor, ct);
        if (room.Value == null) return Forbid();
        var pending = (await funding.ListAsync(Actor, ct)).Value?.FirstOrDefault(x =>
            x.Pair.StartupId == startup && x.Pair.InvestorId == investor &&
            (x.Case.Active || x.Case.GatewayFlag || x.Case.Stage is Entities.Connections.FundingStatus.Disputed or Entities.Connections.FundingStatus.Appealed));
        return pending != null ? Redirect($"/funding/{pending.Case.Id}") : View(room.Value);
    }

    [Authorize(Policy = Policies.Investor), HttpPost("start/{startup:int}/{investor:int}"), RequestSizeLimit(5 * 1024 * 1024 + 128 * 1024)]
    public async Task<IActionResult> Start(int startup, int investor, [FromForm] FundingTerms terms, IFormFile? agreementPdf, CancellationToken ct)
    {
        if (!ModelState.IsValid) return BadRequest();
        byte[]? pdf = null;
        if (agreementPdf != null)
        {
            if (agreementPdf.Length > 5242880 || !await FileSignatures.LooksLikeAsync(agreementPdf, [".pdf"]))
            {
                Flash(Result.Failure(ErrorCodes.Validation, "Choose an agreement PDF up to 5 MB."));
                ViewData["Draft"] = terms;
                return await Start(startup, investor, ct);
            }
            using var stream = new MemoryStream();
            await agreementPdf.CopyToAsync(stream, ct);
            pdf = stream.ToArray();
        }
        var result = await funding.StartAsync(Actor, startup, investor, terms, ct, pdf);
        if (result.Error.Code == ErrorCodes.Forbidden) return Forbid();
        Flash(result);
        if (result.IsSuccess) return Redirect($"/funding/{result.Value}");
        if (result.Error.Code == ErrorCodes.Conflict) return Redirect("/funding");
        ViewData["Draft"] = terms;
        return await Start(startup, investor, ct);
    }

    [Authorize(Policy = Policies.Investor), HttpPost("{id:int}/installment")]
    public async Task<IActionResult> Installment(int id, decimal amount, Guid key, bool declared, CancellationToken ct)
    {
        if (!ModelState.IsValid) return BadRequest();
        var result = await funding.InstallmentAsync(Actor, id, amount, key, declared, ct);
        if (result.Error.Code == ErrorCodes.Forbidden) return Forbid();
        Flash(result);
        return Redirect(result.IsSuccess ? $"/funding/{result.Value}" : $"/funding/{id}");
    }

    [HttpGet("statement.xlsx")]
    public async Task<IActionResult> Workbook(CancellationToken ct)
    {
        if (!Actor.IsFounder && !Actor.IsInvestor) return Forbid();
        var result = await funding.ListAsync(Actor, ct);
        return result.Value is { } rows
            ? File(FundingWorkbook.Create(rows), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "RiseUp-demo-funding.xlsx")
            : Forbid();
    }

    [HttpGet("statement")]
    public async Task<IActionResult> Statement(CancellationToken ct)
    {
        if (!Actor.IsFounder && !Actor.IsInvestor) return Forbid();
        var result = await funding.ListAsync(Actor, ct);
        return result.IsSuccess ? View(result.Value) : Forbid();
    }

    [HttpGet("{id:int}/receipt")]
    public async Task<IActionResult> Receipt(int id, CancellationToken ct)
    {
        var room = (await funding.GetAsync(Actor, id, ct)).Value;
        if (room == null || room.Finance && !room.Assigned ||
            room.Case.Stage is not (Entities.Connections.FundingStatus.Confirmed or Entities.Connections.FundingStatus.TestValidated
                or Entities.Connections.FundingStatus.Refunded or Entities.Connections.FundingStatus.Reversed)) return NotFound();
        return View(room);
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Room(int id, CancellationToken ct)
    {
        var result = await funding.GetAsync(Actor, id, ct);
        if (result.Value is { IsInvestor: true, GatewayAllowed: true } room &&
            room.Case.Stage is Entities.Connections.FundingStatus.Choose or Entities.Connections.FundingStatus.GatewayFailed)
            HttpContext.Items["FundingSandboxCheckout"] = true;
        return result.IsSuccess ? View(result.Value) : NotFound();
    }

    [HttpPost("{id:int}/act"), RequestSizeLimit(5 * 1024 * 1024 + 128 * 1024)]
    public async Task<IActionResult> Act(int id, [FromForm] FundingAction input, IFormFile? evidence, CancellationToken ct)
    {
        if (!ModelState.IsValid || input.Version == Guid.Empty) return BadRequest();
        byte[]? pdf = null;
        if (evidence != null)
        {
            if (input.Command is not ("receipt" or "deposit") || evidence.Length > 5242880 ||
                !await FileSignatures.LooksLikeAsync(evidence, [".pdf"]))
            {
                Flash(Result.Failure(ErrorCodes.Validation, "Choose one PDF up to 5 MB."));
                return Redirect($"/funding/{id}");
            }
            using var stream = new MemoryStream();
            await evidence.CopyToAsync(stream, ct);
            pdf = stream.ToArray();
        }
        var result = await funding.ActAsync(Actor, id, input, pdf, ct);
        if (result.Error.Code == ErrorCodes.Forbidden) return Forbid();
        if (result.Error.Code == ErrorCodes.NotFound) return NotFound();
        Flash(result);
        if (result.Error.Code == ErrorCodes.Validation)
        {
            ViewData["Draft"] = input;
            var room = await funding.GetAsync(Actor, id, ct);
            return room.IsSuccess ? View("Room", room.Value) : NotFound();
        }
        if (Actor.IsAnyAdmin && result.IsSuccess && !(await funding.GetAsync(Actor, id, ct)).IsSuccess)
            return Redirect("/funding");
        return Redirect($"/funding/{id}");
    }

    [HttpGet("{id:int}/file/{eventId:int}")]
    public async Task<IActionResult> FileForReview(int id, int eventId, CancellationToken ct)
    {
        var result = await funding.OpenAsync(Actor, id, eventId, ct);
        return result.Value is { } bytes ? File(bytes, "application/pdf", $"RF-{id}-proof.pdf") : NotFound();
    }

    [Authorize(Policy = Policies.Investor), HttpPost("{id:int}/checkout"), EnableRateLimiting("requests")]
    public async Task<IActionResult> Checkout(int id, Guid version, CancellationToken ct)
    {
        Uri? origin = Request.Host.Host is "localhost" or "127.0.0.1" or "[::1]" ? new Uri($"{Request.Scheme}://{Request.Host}") : null;
        var result = await funding.CheckoutAsync(Actor, id, version, origin, ct);
        if (result.Error.Code == ErrorCodes.Forbidden) return Forbid();
        if (result.Value is { } url) return Redirect(url);
        Flash(result);
        return Redirect($"/funding/{id}");
    }

    [Authorize(Policy = Policies.Investor), HttpPost("{id:int}/check"), EnableRateLimiting("requests")]
    public async Task<IActionResult> Check(int id, CancellationToken ct, [FromForm] string? order = null)
    {
        var room = await funding.GetAsync(Actor, id, ct);
        order ??= room.Value?.Case.OrderNumber;
        if (order is null || room.Value?.Case.Attempts.Any(a => a.OrderNumber == order) != true) return NotFound();
        Flash(await funding.ReconcileAsync(order, ct));
        return Redirect($"/funding/{id}");
    }

    [AllowAnonymous, IgnoreAntiforgeryToken, EnableRateLimiting("requests"), RequestSizeLimit(32768)]
    [HttpPost("sslcommerz/ipn")]
    public async Task<IActionResult> Ipn([FromForm(Name = "tran_id")] string? order, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(order)) return BadRequest();
        var result = await funding.ReconcileAsync(order, ct);
        return result.IsSuccess ? Ok() : StatusCode(ResultHttp.StatusFor(result.Error.Code));
    }

    [AllowAnonymous, IgnoreAntiforgeryToken, EnableRateLimiting("requests"), RequestSizeLimit(32768)]
    [HttpPost("return")]
    public async Task<IActionResult> Return([FromForm(Name = "tran_id")] string? order, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(order)) await funding.ReconcileAsync(order, ct);
        return RedirectToAction(nameof(Index), new { order = order?.Length == 29 ? order : null });
    }

    [AllowAnonymous, HttpGet("return")]
    public IActionResult Return() => Redirect("/funding");
}
