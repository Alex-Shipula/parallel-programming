using Lab4.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace Lab4.Api.Controllers;

[ApiController]
[Route("diag")]
public class DiagController : ControllerBase
{
    private readonly DiagnosticsService _diag;

    public DiagController(DiagnosticsService diag) => _diag = diag;

    /// <summary>Сесії, хто кого блокує, утримувані й очікувані замки.</summary>
    [HttpGet("activity")]
    public async Task<IActionResult> Activity(CancellationToken ct)
        => Ok(await _diag.GetActivityAsync(ct));

    /// <summary>Службові атрибути кортежів сторінки "Accounts" (pageinspect) + xmin/xmax/ctid.</summary>
    [HttpGet("row-versions")]
    public async Task<IActionResult> RowVersions(
        [FromQuery] int page = 0, [FromQuery] int? accountId = null, CancellationToken ct = default)
    {
        if (page < 0) return BadRequest(new { error = "page must be >= 0" });
        try
        {
            return Ok(await _diag.GetRowVersionsAsync(page, accountId, ct));
        }
        catch (PostgresException ex)
        {
            return BadRequest(new { error = ex.MessageText });
        }
    }

    /// <summary>UPDATE без зміни даних: показує, як створюється нова версія рядка.</summary>
    [HttpPost("mvcc-demo/{accountId:int}")]
    public async Task<IActionResult> MvccDemo(int accountId, CancellationToken ct)
    {
        var result = await _diag.RunMvccDemoAsync(accountId, ct);
        return result is null ? NotFound(new { error = "Account not found" }) : Ok(result);
    }

    /// <summary>n_dead_tup, n_tup_hot_upd та лічильник deadlocks.</summary>
    [HttpGet("stats")]
    public async Task<IActionResult> Stats(CancellationToken ct)
        => Ok(await _diag.GetStatsAsync(ct));

    /// <summary>VACUUM "Accounts": прибирає мертві версії рядків.</summary>
    [HttpPost("vacuum/accounts")]
    public async Task<IActionResult> Vacuum(CancellationToken ct)
    {
        await _diag.VacuumAccountsAsync(ct);
        return Ok(new { message = "VACUUM \"Accounts\" completed" });
    }
}