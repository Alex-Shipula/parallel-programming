using System.Data;
using System.Security.Cryptography;
using Lab4.Api.Data;
using Lab4.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Lab4.Api.Services;

public enum IssueStatus { Issued, QuotaExceeded, UserNotFound, Busy }

public record IssueResult(IssueStatus Status, Guid? TokenId, int ActiveSeen, int Attempts = 1);

public class TokenService
{
    public const int MaxActiveTokens = 2;
    private static readonly TimeSpan TokenLifetime = TimeSpan.FromDays(30);

    private readonly AppDbContext _db;

    public TokenService(AppDbContext db) => _db = db;

    /// <summary>
    /// ВРАЗЛИВА реалізація: перевірка квоти і вставка розділені затримкою
    /// (імітація бізнес-логіки), а транзакція нічого не блокує.
    /// </summary>
    public async Task<IssueResult> IssueVulnerableAsync(
        int userId, IsolationLevel isolation, int delayMs, CancellationToken ct)
    {
        if (!await _db.Users.AnyAsync(u => u.Id == userId, ct))
            return new IssueResult(IssueStatus.UserNotFound, null, 0);

        await using var tx = await _db.Database.BeginTransactionAsync(isolation, ct);

        // Для Repeatable Read знімок фіксується саме цим першим запитом
        var now = DateTime.UtcNow;
        var active = await _db.ApiTokens.CountAsync(
            t => t.UserId == userId && !t.IsRevoked && t.ExpiresAt > now, ct);

        if (active >= MaxActiveTokens)
        {
            await tx.RollbackAsync(ct);
            return new IssueResult(IssueStatus.QuotaExceeded, null, active);
        }

        // Реалістична тривалість бізнес-логіки між перевіркою і збереженням
        await Task.Delay(delayMs, ct);

        var token = new ApiToken
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Value = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)),
            CreatedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.Add(TokenLifetime),
            IsRevoked = false
        };

        _db.ApiTokens.Add(token);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new IssueResult(IssueStatus.Issued, token.Id, active);
    }

    public async Task<int> CountActiveAsync(int userId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        return await _db.ApiTokens.CountAsync(
            t => t.UserId == userId && !t.IsRevoked && t.ExpiresAt > now, ct);
    }

    /// <summary>Повертає експеримент у початковий стан: лише seed-токен.</summary>
    public async Task ResetAsync(int userId, CancellationToken ct)
    {
        await _db.ApiTokens
            .Where(t => t.UserId == userId && t.Id != SeedData.InitialTokenId)
            .ExecuteDeleteAsync(ct);

        await _db.ApiTokens
            .Where(t => t.Id == SeedData.InitialTokenId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.IsRevoked, false)
                .SetProperty(t => t.ExpiresAt, SeedData.FarFuture), ct);
    }
}