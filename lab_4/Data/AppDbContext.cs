using Lab4.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Lab4.Api.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<User> Users => Set<User>();
    public DbSet<ApiToken> ApiTokens => Set<ApiToken>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<SecurityAuditLog> SecurityAuditLogs => Set<SecurityAuditLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(e =>
        {
            e.Property(x => x.Username).HasMaxLength(100).IsRequired();
            e.HasIndex(x => x.Username).IsUnique();
            e.HasData(SeedData.Users);
        });

        modelBuilder.Entity<ApiToken>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Value).HasMaxLength(200).IsRequired();
            e.HasIndex(x => x.Value).IsUnique();
            e.HasIndex(x => x.UserId);
            e.HasOne(x => x.User)
             .WithMany(u => u.Tokens)
             .HasForeignKey(x => x.UserId)
             .OnDelete(DeleteBehavior.Cascade);
            e.HasData(SeedData.Tokens);
        });

        modelBuilder.Entity<Account>(e =>
        {
            e.Property(x => x.OwnerName).HasMaxLength(100).IsRequired();
            e.Property(x => x.Balance).HasPrecision(18, 2);
            e.ToTable(t => t.HasCheckConstraint(
                "CK_Accounts_Balance_NonNegative", "\"Balance\" >= 0"));
            e.HasData(SeedData.Accounts);
        });

        modelBuilder.Entity<SecurityAuditLog>(e =>
        {
            e.Property(x => x.EventType).HasMaxLength(100).IsRequired();
            e.HasIndex(x => x.AccountId);
            e.HasOne(x => x.Account)
             .WithMany(a => a.AuditLogs)
             .HasForeignKey(x => x.AccountId)
             .OnDelete(DeleteBehavior.Restrict);
        });
    }
}