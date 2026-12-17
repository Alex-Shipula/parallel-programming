using Microsoft.EntityFrameworkCore;

namespace Lab4.Api.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }
}