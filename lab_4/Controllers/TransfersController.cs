using Lab4.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Lab4.Api.Controllers;

[ApiController]
[Route("transfers")]
public class TransfersController : ControllerBase
{
    private readonly VulnerableTransferService _vulnerable;
    private readonly SafeTransferService _safe;

    public TransfersController(VulnerableTransferService vulnerable, SafeTransferService safe)
    {
        _vulnerable = vulnerable;
        _safe = safe;
    }

    /// <summary>
    /// Вразливий переказ. mode: race | forupdate | deadlock.
    /// delayMs: пауза всередині транзакції (race/deadlock) або час утримання замка (forupdate).
    /// </summary>
    [HttpPost("vulnerable")]
    public async Task<IActionResult> Vulnerable(
        [FromQuery] string mode = "race",
        [FromQuery(Name = "from")] int fromId = 1,
        [FromQuery(Name = "to")] int toId = 2,
        [FromQuery] decimal amount = 100,
        [FromQuery] int delayMs = 1500,
        CancellationToken ct = default)
    {
        var invalid = Validate(fromId, toId, amount);
        if (invalid is not null) return invalid;

        delayMs = Math.Clamp(delayMs, 0, 15_000);

        TransferResult result;
        switch (mode)
        {
            case "race": result = await _vulnerable.RaceAsync(fromId, toId, amount, delayMs, ct); break;
            case "forupdate": result = await _vulnerable.ForUpdateAsync(fromId, toId, amount, delayMs, ct); break;
            case "deadlock": result = await _vulnerable.DeadlockAsync(fromId, toId, amount, delayMs, ct); break;
            default: return BadRequest(new { error = "mode must be race, forupdate or deadlock" });
        }
        return ToResponse(result);
    }

    /// <summary>
    /// Захищений переказ. 200 - виконано, 400 - недостатньо коштів / некоректний запит,
    /// 404 - рахунок не знайдено, 503 - ресурс зайнятий довше за lock_timeout.
    /// holdMs - лише для тестів (утримання замків).
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> Transfer(
        [FromQuery(Name = "from")] int fromId = 1,
        [FromQuery(Name = "to")] int toId = 2,
        [FromQuery] decimal amount = 100,
        [FromQuery] int holdMs = 0,
        CancellationToken ct = default)
    {
        var invalid = Validate(fromId, toId, amount);
        if (invalid is not null) return invalid;

        holdMs = Math.Clamp(holdMs, 0, 15_000);
        return ToResponse(await _safe.TransferAsync(fromId, toId, amount, holdMs, ct));
    }

    private IActionResult? Validate(int fromId, int toId, decimal amount)
    {
        if (amount <= 0) return BadRequest(new { error = "amount must be positive" });
        if (fromId == toId) return BadRequest(new { error = "from and to must differ" });
        return null;
    }

    private IActionResult ToResponse(TransferResult r) => r.Status switch
    {
        TransferStatus.Ok => Ok(new { message = r.Message, fromBalanceAfter = r.FromBalance }),
        TransferStatus.InsufficientFunds => BadRequest(new { error = r.Message, balanceSeen = r.FromBalance }),
        TransferStatus.NotFound => NotFound(new { error = r.Message }),
        TransferStatus.Deadlock => Conflict(new { error = "Deadlock detected (40P01)", detail = r.Message }),
        _ => StatusCode(StatusCodes.Status500InternalServerError),
        TransferStatus.LockTimeout => LockTimeoutResponse(r),
        _ => StatusCode(StatusCodes.Status500InternalServerError)
    };

    private IActionResult LockTimeoutResponse(TransferResult r)
    {
        Response.Headers.RetryAfter = "1";
        return StatusCode(StatusCodes.Status503ServiceUnavailable,
            new { error = "Resource is busy, please retry", detail = r.Message });
    }
}