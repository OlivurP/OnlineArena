using AuthService.Domain;
using AuthService.Services;
using Scalar.AspNetCore;
using Shared.Auth;
using Shared.Hosting;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddGameJwtAuthentication(builder.Configuration);
if (builder.Environment.IsEnvironment("Testing"))
    builder.Services.AddSingleton<IUserRepository, InMemoryUserRepository>();
else
{
    builder.Services.AddSqlServer(builder.Configuration);
    builder.Services.AddSingleton<SqlServerUserRepository>();
    builder.Services.AddSingleton<IUserRepository>(sp => sp.GetRequiredService<SqlServerUserRepository>());
}
builder.Services.AddSingleton<TokenService>();
builder.Services.AddScoped<IAccountService, AccountService>();
builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddGameHealthChecks();

var app = builder.Build();

if (!app.Environment.IsEnvironment("Testing"))
{
    await app.Services.InitializeSqlServerAsync("auth", SqlServerUserRepository.Schema);
    await app.Services.GetRequiredService<SqlServerUserRepository>().SeedAdminAsync(app.Configuration);
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.UseCorrelationId();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapGameHealthEndpoints();

app.Run();
