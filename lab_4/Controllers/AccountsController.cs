using Lab4.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Lab4.Api.Controllers;

[ApiController]
[Route("accounts")]
public class AccountsController : ControllerBase
{
    private readonly AccountService _accounts;
    public AccountsController(AccountService accounts) => _accounts = accounts;

    /// <summary>Баланси рахунків та їх сума.</summary>
    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken ct)
    {
        var (accounts, total) = await _accounts.GetAllAsync(ct);
        return Ok(new { accounts, total, expectedTotal = 3 * AccountService.InitialBalance });
    }

    /// <summary>Скидання: усі баланси = 1000, журнал аудиту очищено.</summary>
    [HttpPost("reset")]
    public async Task<IActionResult> Reset(CancellationToken ct)
    {
        await _accounts.ResetAsync(ct);
        return await GetAll(ct);
    }
}