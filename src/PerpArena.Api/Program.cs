using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Serilog;
using PerpArena.Api.Hubs;
using PerpArena.Api.Middleware;
using PerpArena.Api.Realtime;
using PerpArena.Api.Security;
using PerpArena.Application;
using PerpArena.Application.Abstractions;
using PerpArena.Application.Options;
using PerpArena.Infrastructure;
using PerpArena.Infrastructure.Persistence.Seeding;

var builder = WebApplication.CreateBuilder(args);

var port = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrWhiteSpace(port))
{
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
}

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Host.UseSerilog((context, services, loggerConfiguration) =>
    loggerConfiguration
        .ReadFrom.Configuration(context.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext());

builder.Services.AddControllers()
    .AddJsonOptions(options =>
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();

var corsOptions = builder.Configuration.GetSection(CorsOptions.SectionName).Get<CorsOptions>() ?? new CorsOptions();
builder.Services.AddCors(options =>
{
    options.AddPolicy(CorsOptions.PolicyName, policy =>
    {
        if (corsOptions.AllowedOrigins.Length > 0)
        {
            policy.WithOrigins(corsOptions.AllowedOrigins)
                .AllowAnyHeader()
                .AllowAnyMethod()
                .AllowCredentials()
                .WithExposedHeaders(CorrelationIdMiddleware.HeaderName, "Idempotency-Replayed", "Retry-After");
        }
        else
        {
            policy.SetIsOriginAllowed(_ => false);
        }
    });
});

builder.Services.Configure<RateLimitingOptions>(builder.Configuration.GetSection(RateLimitingOptions.SectionName));
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, cancellationToken) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.HttpContext.Response.Headers.RetryAfter =
                Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        }

        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status429TooManyRequests,
            Title = "Too Many Requests",
            Type = "https://tools.ietf.org/html/rfc9110#section-15.5.29",
            Detail = "Rate limit exceeded. Please retry after the indicated delay.",
            Instance = context.HttpContext.Request.Path
        };
        problem.Extensions["code"] = "rate_limit.exceeded";
        problem.Extensions["traceId"] = Activity.Current?.Id ?? context.HttpContext.TraceIdentifier;
        if (context.HttpContext.Items.TryGetValue(CorrelationIdMiddleware.ItemKey, out var cid) && cid is string correlationId)
        {
            problem.Extensions["correlationId"] = correlationId;
        }

        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        await context.HttpContext.Response.WriteAsJsonAsync(
            problem,
            options: null,
            contentType: "application/problem+json",
            cancellationToken: cancellationToken);
    };

    options.AddPolicy(RateLimitPolicies.Auth, httpContext =>
    {
        var rateLimitOptions = httpContext.RequestServices.GetRequiredService<IOptions<RateLimitingOptions>>().Value;
        if (!rateLimitOptions.Enabled)
        {
            return RateLimitPartition.GetNoLimiter("disabled");
        }

        var key = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(
            key,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = Math.Max(1, rateLimitOptions.AuthPermitLimit),
                Window = TimeSpan.FromSeconds(Math.Max(1, rateLimitOptions.AuthWindowSeconds)),
                QueueLimit = 0,
                AutoReplenishment = true
            });
    });

    options.AddPolicy(RateLimitPolicies.Trading, httpContext =>
    {
        var rateLimitOptions = httpContext.RequestServices.GetRequiredService<IOptions<RateLimitingOptions>>().Value;
        if (!rateLimitOptions.Enabled)
        {
            return RateLimitPartition.GetNoLimiter("disabled");
        }

        var accountId = httpContext.User.FindFirst("account_id")?.Value;
        var key = !string.IsNullOrEmpty(accountId)
            ? $"acct:{accountId}"
            : $"ip:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";

        return RateLimitPartition.GetTokenBucketLimiter(
            key,
            _ => new TokenBucketRateLimiterOptions
            {
                TokenLimit = Math.Max(1, rateLimitOptions.TradingTokenLimit),
                TokensPerPeriod = Math.Max(1, rateLimitOptions.TradingReplenishPerPeriod),
                ReplenishmentPeriod = TimeSpan.FromSeconds(Math.Max(1, rateLimitOptions.TradingReplenishmentPeriodSeconds)),
                QueueLimit = 0,
                AutoReplenishment = true
            });
    });
});

var jwtOptions = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.SigningKey)),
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

builder.Services.AddAuthorization();
builder.Services.AddSignalR()
    .AddJsonProtocol(options =>
        options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "PerpArena — Paper Perpetual Futures API",
        Version = "v1",
        Description = """
            PerpArena Paper Perpetual Futures & Order Matching Engine API (Long/Short, 1x–20x Cross Margin).

            - **Market Data vs Execution:** Live prices, mark prices, and candles stream from Binance USD-M Futures; matching, slippage, partial fills, 0.04% fees, and liquidations are simulated by PerpArena.
            - **Authentication:** Bearer JWT access tokens (15m TTL) with rotating refresh tokens.
            - **Idempotency:** Mutating endpoints (`POST /api/v1/orders`, `DELETE /api/v1/orders/{id}`, `POST /api/v1/portfolio/positions/{symbol}/close`) require an `Idempotency-Key` header.
            - **Real-Time Hubs:** `/hubs/market` (public live quotes) and `/hubs/trading` (JWT-authenticated post-commit outbox events & live leaderboard).
            """
    });

    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "Enter your JWT access token."
    });

    options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer", document)] = []
    });
});

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddSingleton<IRealtimeEventPublisher, SignalRRealtimeEventPublisher>();

var app = builder.Build();

var databaseOptions = builder.Configuration.GetSection(DatabaseOptions.SectionName).Get<DatabaseOptions>()
    ?? new DatabaseOptions();
if (databaseOptions.AutoMigrateAndSeedOnStartup)
{
    await using var scope = app.Services.CreateAsyncScope();
    var initializer = scope.ServiceProvider.GetRequiredService<DatabaseInitializer>();
    await initializer.MigrateAndSeedAsync();
}

app.UseForwardedHeaders();
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseExceptionHandler();
app.UseSerilogRequestLogging();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "PerpArena API v1");
    });
}

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseCors(CorsOptions.PolicyName);
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapControllers();
app.MapHub<MarketHub>("/hubs/market");
app.MapHub<TradingHub>("/hubs/trading");

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false
});

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = registration => registration.Tags.Contains("ready")
});

var webRoot = app.Environment.WebRootPath;
if (!string.IsNullOrWhiteSpace(webRoot) && File.Exists(Path.Combine(webRoot, "index.html")))
{
    app.MapFallbackToFile("index.html");
}

app.Run();

public partial class Program;
