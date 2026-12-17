namespace Lab4.Api.Models;

public class Account
{
    public int Id { get; set; }
    public string OwnerName { get; set; } = null!;
    public decimal Balance { get; set; }

    public List<SecurityAuditLog> AuditLogs { get; set; } = new();
}