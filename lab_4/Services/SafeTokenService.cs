using System.Data;
using System.Security.Cryptography;
using Lab4.Api.Data;
using Lab4.Api.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Lab4.Api.Services;

public class SafeTokenService
{
    private const int MaxAttempts = 6;
    private static readonly TimeSpan TokenLifetime = TimeSpan.FromDays(30);

    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly ILogger<SafeTokenService> _logger;

    public SafeTokenService(IDbContextFactory<AppDbContext> factory, ILogger<SafeTokenService> logger)
    {
        _factory = factory;
        _logger = logger;
    }

    public async Task<IssueResult> IssueAsync(int userId, int delayMs, CancellationToken ct)
    {
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            try
            {
                // Новий контекст на кожну спробу: порожній ChangeTracker,
                // жодних Added-сутностей і згенерованих значень з минулої спроби.
                await using var db = await _factory.CreateDbContextAsync(ct);

                if (!await db.Users.AnyAsync(u => u.Id == userId, ct))
                    return new IssueResult(IssueStatus.UserNotFound, null, 0, attempt);

                await using var tx = await db.Database
                    .BeginTransactionAsync(IsolationLevel.Serializable, ct);

                var now = DateTime.UtcNow;
                var active = await db.ApiTokens.CountAsync(
                    t => t.UserId == userId && !t.IsRevoked && t.ExpiresAt > now, ct);

                if (active >= TokenService.MaxActiveTokens)
                {
                    await tx.RollbackAsync(ct);
                    return new IssueResult(IssueStatus.QuotaExceeded, null, active, attempt);
                }

                // Та сама імітація бізнес-логіки, що й у вразливому методі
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

                db.ApiTokens.Add(token);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct); // 40001 може прийти і тут, під час фіксації

                return new IssueResult(IssueStatus.Issued, token.Id, active, attempt);
            }
            catch (Exception ex) when (IsSerializationFailure(ex))
            {
                _logger.LogWarning(
                    "Serialization failure (40001) for user {UserId}, attempt {Attempt}/{Max}",
                    userId, attempt, MaxAttempts);

                // Транзакція вже відкочена (using). Невелика пауза з jitter,
                // щоб конкуруючі повтори не стартували синхронно.
                await Task.Delay(Random.Shared.Next(20, 120) * attempt, ct);
            }
        }

        _logger.LogError("User {UserId}: retries exhausted", userId);
        return new IssueResult(IssueStatus.Busy, null, 0, MaxAttempts);
    }

    // 40001 може бути кинутий напряму (Count, Commit) або загорнутий у DbUpdateException (SaveChanges)
    private static bool IsSerializationFailure(Exception ex)
    {
        for (var e = ex; e != null; e = e.InnerException)
            if (e is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure })
                return true;
        return false;
    }
}