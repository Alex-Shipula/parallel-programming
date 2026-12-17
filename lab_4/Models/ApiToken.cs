namespace Lab4.Api.Models;

public class ApiToken
{
    public Guid Id { get; set; }
    public int UserId { get; set; }
    public string Value { get; set; } = null!;
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public bool IsRevoked { get; set; }

    public User User { get; set; } = null!;
}