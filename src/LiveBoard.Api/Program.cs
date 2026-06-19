using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using LiveBoard.Api.Auth;
using LiveBoard.Api.Hubs;
using LiveBoard.Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptions<JwtOptions>()
    .Bind(builder.Configuration.GetSection(JwtOptions.SectionName))
    .Validate(options => Encoding.UTF8.GetByteCount(options.SigningKey) >= 32, "JWT signing key must be at least 32 bytes.")
    .ValidateOnStart();
builder.Services.AddOptions<RedisOptions>().Bind(builder.Configuration.GetSection(RedisOptions.SectionName));
builder.Services.AddOptions<CaseFlowOptions>().Bind(builder.Configuration.GetSection(CaseFlowOptions.SectionName));

var redisConnectionString = builder.Configuration.GetSection(RedisOptions.SectionName).Get<RedisOptions>()?.ConnectionString;
var signalR = builder.Services.AddSignalR();
if (!string.IsNullOrWhiteSpace(redisConnectionString))
{
    signalR.AddStackExchangeRedis(redisConnectionString, options =>
    {
        options.Configuration.ChannelPrefix = RedisChannel.Literal("liveboard");
    });
    builder.Services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redisConnectionString));
    builder.Services.AddSingleton<IPresenceTracker, RedisPresenceTracker>();
    builder.Services.AddSingleton<IRecoveryStore, RedisRecoveryStore>();
    builder.Services.AddSingleton<ICaseSnapshotStore, RedisCaseSnapshotStore>();
}
else
{
    builder.Services.AddSingleton<IPresenceTracker, InMemoryPresenceTracker>();
    builder.Services.AddSingleton<IRecoveryStore>(_ => new InMemoryRecoveryStore());
    builder.Services.AddSingleton<ICaseSnapshotStore, InMemoryCaseSnapshotStore>();
}

builder.Services.AddSingleton<ICaseAccessService, CaseAccessService>();
builder.Services.AddSingleton<FakeCaseEventSource>();
builder.Services.AddHttpClient<HttpCaseEventSource>();
builder.Services.AddSingleton<ICaseEventSource>(services =>
{
    var options = services.GetRequiredService<Microsoft.Extensions.Options.IOptions<CaseFlowOptions>>().Value;
    return string.Equals(options.SourceMode, "Http", StringComparison.OrdinalIgnoreCase)
        ? services.GetRequiredService<HttpCaseEventSource>()
        : services.GetRequiredService<FakeCaseEventSource>();
});
builder.Services.AddSingleton<ICaseEventConsumer, CaseEventConsumer>();
builder.Services.AddHostedService<FakeCaseEventHostedService>();
builder.Services.AddCors(options =>
{
    var origins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];

    options.AddDefaultPolicy(policy =>
    {
        policy.WithOrigins(origins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});
builder.Services.AddAuthorization();
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        var jwt = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();
        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey));

        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwt.Issuer,
            ValidateAudience = true,
            ValidAudience = jwt.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = signingKey,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30)
        };

        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var accessToken = context.Request.Query["access_token"];
                var path = context.HttpContext.Request.Path;

                if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs"))
                {
                    context.Token = accessToken;
                }

                return Task.CompletedTask;
            }
        };
    });

var app = builder.Build();

app.MapGet("/", () => Results.Redirect("/health"));
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapPost("/auth/demo-token", (DemoTokenRequest request, IConfiguration configuration) =>
{
    var jwt = configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();
    var now = DateTimeOffset.UtcNow;
    var expires = now.AddMinutes(jwt.DemoTokenMinutes);
    var claims = new[]
    {
        new Claim(JwtRegisteredClaimNames.Sub, request.UserId),
        new Claim("org", request.OrgId),
        new Claim(ClaimTypes.NameIdentifier, request.UserId),
        new Claim(ClaimTypes.Name, request.DisplayName)
    };

    var credentials = new SigningCredentials(
        new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
        SecurityAlgorithms.HmacSha256);
    var token = new JwtSecurityToken(
        issuer: jwt.Issuer,
        audience: jwt.Audience,
        claims: claims,
        notBefore: now.UtcDateTime,
        expires: expires.UtcDateTime,
        signingCredentials: credentials);
    var tokenValue = new JwtSecurityTokenHandler().WriteToken(token);

    return Results.Ok(new DemoTokenResponse(tokenValue, expires));
}).AllowAnonymous();
app.MapPost("/cases/simulate", async (
    ICaseEventSource source,
    ICaseEventConsumer consumer,
    CancellationToken cancellationToken) =>
{
    var sourceEvent = await source.SimulateActivityAsync(cancellationToken);
    var realtimeEvent = await consumer.PublishAsync(sourceEvent, cancellationToken);

    return Results.Ok(realtimeEvent);
}).RequireAuthorization();

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

app.MapHub<CaseHub>("/hubs/cases").RequireAuthorization();

app.Run();

public partial class Program;
