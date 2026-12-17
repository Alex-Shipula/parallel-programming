using System.Data;
using Lab4.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Lab4.Api.Controllers;

[ApiController]
[Route("tokens")]
public class TokensController : ControllerBase
{
    private readonly TokenService _tokens;

    public TokensController(TokenService tokens) => _tokens = tokens;

    /// <summary>
    /// Вразливий випуск токена. isolation: ReadCommitted | RepeatableRead.
    /// </summary>
    [HttpPost("vulnerable/{userId:int}")]
    public async Task<IActionResult> IssueVulnerable(
        int userId,
        [FromQuery] string isolation = "ReadCommitted",
        [FromQuery] int delayMs = 2000,
        CancellationToken ct = default)
    {
        IsolationLevel level;
        switch (isolation)
        {
            case "ReadCommitted": level = IsolationLevel.ReadCommitted; break;
            case "RepeatableRead": level = IsolationLevel.RepeatableRead; break;
            default:
                return BadRequest(new { error = "isolation must be ReadCommitted or RepeatableRead" });
        }

        delayMs = Math.Clamp(delayMs, 0, 10_000);

        var result = await _tokens.IssueVulnerableAsync(userId, level, delayMs, ct);

        return result.Status switch
        {
            IssueStatus.Issued => Ok(new
            {
                message = "Token issued",
                tokenId = result.TokenId,
                isolation,
                activeTokensSeenBeforeInsert = result.ActiveSeen
            }),
            IssueStatus.QuotaExceeded => BadRequest(new
            {
                error = "Active token quota exceeded",
                activeTokens = result.ActiveSeen
            }),
            _ => NotFound(new { error = "User not found" })
        };
    }

    [HttpGet("{userId:int}/active-count")]
    public async Task<IActionResult> ActiveCount(int userId, CancellationToken ct)
        => Ok(new { userId, activeTokens = await _tokens.CountActiveAsync(userId, ct) });

    /// <summary>Скидання експерименту: лишається тільки початковий токен.</summary>
    [HttpPost("{userId:int}/reset")]
    public async Task<IActionResult> Reset(int userId, CancellationToken ct)
    {
        await _tokens.ResetAsync(userId, ct);
        return Ok(new { userId, activeTokens = await _tokens.CountActiveAsync(userId, ct) });
    }
}