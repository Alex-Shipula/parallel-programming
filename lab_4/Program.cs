using Lab4.Api.Data;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContextFactory<AppDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Default")));

// Scoped AppDbContext для решти коду створюється через фабрику
builder.Services.AddScoped(sp =>
    sp.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContext());

builder.Services.AddScoped<Lab4.Api.Services.DiagnosticsService>();
builder.Services.AddScoped<Lab4.Api.Services.TokenService>();

builder.Services.AddScoped<Lab4.Api.Services.SafeTokenService>();

builder.Services.AddScoped<Lab4.Api.Services.AccountService>();
builder.Services.AddScoped<Lab4.Api.Services.VulnerableTransferService>();
builder.Services.AddScoped<Lab4.Api.Services.SafeTransferService>();

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapControllers();

app.Run();