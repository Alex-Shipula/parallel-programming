using Lab4.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Lab4.Api.Controllers;

[ApiController]
[Route("audit")]
public class AuditController : ControllerBase
{
    private readonly AccountService _accounts;
    public AuditController(AccountService accounts) => _accounts = accounts;

    /// <summary>Додає запис у журнал аудиту рахунку й повертає час виконання INSERT.</summary>
    [HttpPost("{accountId:int}")]
    public async Task<IActionResult> Add(
        int accountId, [FromQuery] string eventType = "LOGIN_FAILED", CancellationToken ct = default)
    {
        if (eventType.Length > 100) eventType = eventType[..100];

        var r = await _accounts.AddAuditAsync(accountId, eventType, ct);
        return r.Id is null
            ? NotFound(new { error = "Account not found", elapsedMs = r.ElapsedMs })
            : Ok(new { auditId = r.Id, accountId, elapsedMs = r.ElapsedMs });
    }
}