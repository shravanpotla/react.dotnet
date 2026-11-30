using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using AuthApi;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Npgsql;

// Keep JWT claim names exactly as they appear in the token. Without this,
// .NET rewrites "sub" into a long ClaimTypes URI and lookups quietly return null.
JwtSecurityTokenHandler.DefaultInboundClaimTypeMap.Clear();

var builder = WebApplication.CreateBuilder(args);

// ---------------------------------------------------------------- settings
// Local development only. Both of these come from dotnet user-secrets, which
// live outside the project folder and so cannot be committed by accident.
var connectionString = builder.Configuration.GetConnectionString("Neon")
    ?? throw new InvalidOperationException(
        "ConnectionStrings:Neon is not set. Run: dotnet user-secrets set \"ConnectionStrings:Neon\" \"<your Neon connection string>\"");

var jwtKey = builder.Configuration["Jwt:SigningKey"]
    ?? throw new InvalidOperationException(
        "Jwt:SigningKey is not set. Run: dotnet user-secrets set \"Jwt:SigningKey\" \"$(openssl rand -base64 48)\"");

if (jwtKey.Length < 32)
    throw new InvalidOperationException("Jwt:SigningKey must be at least 32 characters.");

const string Issuer = "authapi";
const string Audience = "authapi-client";
var tokenLifetime = TimeSpan.FromHours(8);
var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey));

// ---------------------------------------------------------------- database
// One NpgsqlDataSource for the whole application. It owns the connection pool,
// so never create NpgsqlConnection objects by hand alongside it.
builder.Services.AddSingleton(_ => new NpgsqlDataSourceBuilder(connectionString).Build());
builder.Services.AddSingleton<AuthStore>();
builder.Services.AddSwaggerGen();
builder.Services.AddEndpointsApiExplorer();
// ---------------------------------------------------------------- auth
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = Issuer,
            ValidAudience = Audience,
            IssuerSigningKey = signingKey,
            ClockSkew = TimeSpan.FromSeconds(30)
        };

        // A signed token alone is not enough here. Every request also checks that
        // the session row still exists, which is what gives logout real effect.
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var store = context.HttpContext.RequestServices.GetRequiredService<AuthStore>();
                var sid = context.Principal?.FindFirstValue("sid");

                if (!Guid.TryParse(sid, out var sessionId) ||
                    !await store.IsSessionActiveAsync(sessionId, context.HttpContext.RequestAborted))
                {
                    context.Fail("The session is no longer active.");
                }
            }
        };
    });

builder.Services.AddAuthorization();

// ---------------------------------------------------------------- cors
// The browser blocks the call unless the API names the front end's exact origin.
// Vite serves on 5173 by default.
const string FrontendPolicy = "frontend";
builder.Services.AddCors(options => options.AddPolicy(FrontendPolicy, policy => policy
    .WithOrigins("http://localhost:5173", "http://127.0.0.1:5173")
    .AllowAnyHeader()
    .AllowAnyMethod()));

var app = builder.Build();

app.UseCors(FrontendPolicy);
app.UseAuthentication();
app.UseAuthorization();
app.UseSwagger();
app.UseSwaggerUI();

// ---------------------------------------------------------------- helpers
AuthResponse IssueToken(UserDto user, Guid sessionId)
{
    var expires = DateTime.UtcNow.Add(tokenLifetime);

    Claim[] claims =
    [
        new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
        new(JwtRegisteredClaimNames.Email, user.Email),
        new("sid", sessionId.ToString())
    ];

    var token = new JwtSecurityToken(
        issuer: Issuer,
        audience: Audience,
        claims: claims,
        expires: expires,
        signingCredentials: new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256));

    return new AuthResponse(new JwtSecurityTokenHandler().WriteToken(token), expires, user);
}

static string? ValidationProblem(string email, string password) => (email, password) switch
{
    _ when string.IsNullOrWhiteSpace(email) || !email.Contains('@') => "Enter a valid email address.",
    _ when password.Length < 8 => "The password must be at least 8 characters.",
    _ => null
};

// ---------------------------------------------------------------- endpoints
app.MapGet("/health", async (AuthStore store, CancellationToken ct) =>
    await store.CanConnectAsync(ct)
        ? Results.Ok(new { status = "healthy", database = "reachable" })
        : Results.Json(new { status = "unhealthy", database = "unreachable" }, statusCode: 503));

// 1 -------------------------------------------------------------- sign up
app.MapPost("/api/auth/signup", async (
    SignUpRequest request, AuthStore store, CancellationToken ct) =>
{
    var email = request.Email?.Trim().ToLowerInvariant() ?? string.Empty;
    var problem = ValidationProblem(email, request.Password ?? string.Empty);
    if (problem is not null)
        return Results.BadRequest(new ApiError("INVALID_INPUT", problem));

    if (await store.EmailExistsAsync(email, ct))
        return Results.Conflict(new ApiError("EMAIL_TAKEN", "That email is already registered."));

    var user = await store.CreateUserAsync(email, PasswordHasher.Hash(request.Password!), ct);
    var sessionId = await store.CreateSessionAsync(user.Id, DateTime.UtcNow.Add(tokenLifetime), ct);

    return Results.Created($"/api/users/{user.Id}", IssueToken(user, sessionId));
});
// 2 -------------------------------------------------------------- sign in
app.MapPost("/api/auth/signin", async (
    SignInRequest request, AuthStore store, CancellationToken ct) =>
{
    var email = request.Email?.Trim().ToLowerInvariant() ?? string.Empty;
    var found = await store.FindByEmailAsync(email, ct);

    // One message for both failures. Saying "no such user" tells an attacker
    // which email addresses are registered.
    if (found is null || !PasswordHasher.Verify(request.Password ?? string.Empty, found.Value.PasswordHash))
        return Results.Json(
            new ApiError("INVALID_CREDENTIALS", "Email or password is incorrect."),
            statusCode: StatusCodes.Status401Unauthorized);

    var sessionId = await store.CreateSessionAsync(found.Value.User.Id, DateTime.UtcNow.Add(tokenLifetime), ct);
    return Results.Ok(IssueToken(found.Value.User, sessionId));
});

// 3 --------------------------------------------------------------- logout
app.MapPost("/api/auth/logout", async (
    ClaimsPrincipal principal, AuthStore store, CancellationToken ct) =>
{
    // The session comes from the token, never from the request body. Otherwise
    // anyone could sign anyone else out by guessing an id.
    var sid = principal.FindFirstValue("sid");
    if (!Guid.TryParse(sid, out var sessionId))
        return Results.BadRequest(new ApiError("NO_SESSION", "The token carries no session."));

    await store.RevokeSessionAsync(sessionId, ct);
    return Results.NoContent();
}).RequireAuthorization();

// A protected endpoint, so the front end can prove the token works.
app.MapGet("/api/auth/me", (ClaimsPrincipal principal) => Results.Ok(new UserDto(
    Guid.Parse(principal.FindFirstValue(JwtRegisteredClaimNames.Sub)!),
    principal.FindFirstValue(JwtRegisteredClaimNames.Email)!)))
   .RequireAuthorization();

app.Run();
