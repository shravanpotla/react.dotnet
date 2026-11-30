using Npgsql;

namespace AuthApi;

/// <summary>
/// All database access for authentication. Plain Npgsql, no ORM, every value
/// passed as a parameter so nothing a caller types can become part of the SQL.
/// </summary>
public sealed class AuthStore(NpgsqlDataSource dataSource, ILogger<AuthStore> logger)
{
    private readonly NpgsqlDataSource _db = dataSource;
    private readonly ILogger<AuthStore> _logger = logger;

    // ---------------------------------------------------------------- users

    public async Task<bool> EmailExistsAsync(string email, CancellationToken ct)
    {
        const string sql = "SELECT 1 FROM users WHERE email = @email;";

        await using var command = _db.CreateCommand(sql);
        command.Parameters.AddWithValue("email", email);
        return await command.ExecuteScalarAsync(ct) is not null;
    }

    public async Task<UserDto> CreateUserAsync(string email, string passwordHash, CancellationToken ct)
    {
        const string sql = """
            INSERT INTO users (email, password_hash)
            VALUES (@email, @hash)
            RETURNING id, email;
            """;

        await using var command = _db.CreateCommand(sql);
        command.Parameters.AddWithValue("email", email);
        command.Parameters.AddWithValue("hash", passwordHash);

        await using var reader = await command.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);

        var user = new UserDto(reader.GetGuid(0), reader.GetString(1));
        _logger.LogInformation("Created user {UserId}", user.Id);
        return user;
    }

    /// <summary>
    /// Returns the user and the stored hash, or null when the email is unknown.
    /// The caller decides what to do; this method never compares passwords.
    /// </summary>
    public async Task<(UserDto User, string PasswordHash)?> FindByEmailAsync(string email, CancellationToken ct)
    {
        const string sql = "SELECT id, email, password_hash FROM users WHERE email = @email;";

        await using var command = _db.CreateCommand(sql);
        command.Parameters.AddWithValue("email", email);

        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;

        return (new UserDto(reader.GetGuid(0), reader.GetString(1)), reader.GetString(2));
    }

    // ------------------------------------------------------------- sessions

    public async Task<Guid> CreateSessionAsync(Guid userId, DateTime expiresAtUtc, CancellationToken ct)
    {
        const string sql = """
            INSERT INTO sessions (user_id, expires_at)
            VALUES (@userId, @expiresAt)
            RETURNING id;
            """;

        await using var command = _db.CreateCommand(sql);
        command.Parameters.AddWithValue("userId", userId);
        command.Parameters.AddWithValue("expiresAt", expiresAtUtc);

        return (Guid)(await command.ExecuteScalarAsync(ct))!;
    }

    /// <summary>
    /// A token is only good while its session row is alive. This is what makes
    /// logout mean something: delete the row and the token stops working.
    /// </summary>
    public async Task<bool> IsSessionActiveAsync(Guid sessionId, CancellationToken ct)
    {
        const string sql = """
            SELECT 1 FROM sessions
            WHERE id = @id AND revoked_at IS NULL AND expires_at > now();
            """;

        await using var command = _db.CreateCommand(sql);
        command.Parameters.AddWithValue("id", sessionId);
        return await command.ExecuteScalarAsync(ct) is not null;
    }

    public async Task<bool> RevokeSessionAsync(Guid sessionId, CancellationToken ct)
    {
        const string sql = """
            UPDATE sessions SET revoked_at = now()
            WHERE id = @id AND revoked_at IS NULL;
            """;

        await using var command = _db.CreateCommand(sql);
        command.Parameters.AddWithValue("id", sessionId);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<bool> CanConnectAsync(CancellationToken ct)
    {
        try
        {
            await using var command = _db.CreateCommand("SELECT 1;");
            await command.ExecuteScalarAsync(ct);
            return true;
        }
        catch (NpgsqlException ex)
        {
            _logger.LogError(ex, "Cannot reach the database");
            return false;
        }
    }
}
