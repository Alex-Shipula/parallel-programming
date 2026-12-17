using Lab4.Api.Models;

namespace Lab4.Api.Data;

public static class SeedData
{
    public const string Surname = "Shypula";

    public static readonly DateTime SeedTime = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    public static readonly DateTime FarFuture = new(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public static readonly Guid InitialTokenId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    public static User[] Users => new[]
    {
        new User { Id = 1, Username = $"{Surname}_User" }
    };

    public static ApiToken[] Tokens => new[]
    {
        new ApiToken
        {
            Id = InitialTokenId,
            UserId = 1,
            Value = $"seed-token-{Surname.ToLowerInvariant()}-1",
            CreatedAt = SeedTime,
            ExpiresAt = FarFuture,
            IsRevoked = false
        }
    };

    public static Account[] Accounts => new[]
    {
        new Account { Id = 1, OwnerName = $"{Surname}_AccA", Balance = 1000m },
        new Account { Id = 2, OwnerName = $"{Surname}_AccB", Balance = 1000m },
        new Account { Id = 3, OwnerName = $"{Surname}_AccC", Balance = 1000m }
    };
}