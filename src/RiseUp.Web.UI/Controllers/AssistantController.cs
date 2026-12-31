using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RiseUp.Entities.Abstractions;
using RiseUp.Facade.Assistance;
using RiseUp.Facade.Investments;
using RiseUp.Web.UI.Infrastructure;

namespace RiseUp.Web.UI.Controllers;

public sealed record GuideTurn([Required, StringLength(500)] string Question, [Required, StringLength(800)] string Answer);
public sealed record GuideRequest([Required, StringLength(500)] string Question,
    [StringLength(32)] string? Topic = null, [StringLength(120)] string? Page = null, bool Quick = false, bool Choose = false,
    [RegularExpression("^(en|bn|bn-Latn)$")] string? Language = null,
    bool Write = false, [MaxLength(4)] GuideTurn[]? History = null);

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AssistantController(IAssistantFacade assistant, WorkspaceSession session, FundingOptions funding) : AppController
{
    [HttpPost("/assistant/ask"), EnableRateLimiting("assistant"), RequestSizeLimit(24576)]
    public async Task<IActionResult> Ask([FromBody] GuideRequest? request, CancellationToken ct)
    {
        if (!ModelState.IsValid || request == null || string.IsNullOrWhiteSpace(request.Question))
            return BadRequest(new { title = "Ask a question of up to 500 characters." });
        var shell = await session.ReadAsync(HttpContext);
        var checks = shell.Checks with { Funding = funding.Enabled };
        var reply = request.Write
            ? await assistant.WriteAsync(Actor, shell with { Checks = checks }, request.Question.Trim(), request.Topic, request.Page, request.Language,
                [.. (request.History ?? []).Select(h => new GuideExchange(h.Question, h.Answer))], ct)
            : await assistant.AskAsync(Actor, checks, request.Question.Trim(), request.Topic, request.Page, request.Language, request.Quick, ct, request.Choose);
        return Ok(new { ok = true, value = reply });
    }
}
