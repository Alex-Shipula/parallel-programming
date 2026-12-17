namespace Lab4.Api.Models;

public class SecurityAuditLog
{
    public long Id { get; set; }
    public int AccountId { get; set; }
    public string EventType { get; set; } = null!;
    public DateTime CreatedAt { get; set; }

    public Account Account { get; set; } = null!;
}