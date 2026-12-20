using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using MeOwVERsE.Tower.Domain.Bootstrap;
using MeOwVERsE.Tower.Domain.Front;
using MeOwVERsE.Tower.Domain.Time;
using MeOwVERsE.Tower.Infrastructure.Persistence;

namespace MeOwVERsE.Tower.Infrastructure.Front;

/// <summary>
/// The store of the local accounts of the front and of their sessions (spec 5.5).
/// The store is the local provider's own persistence. It is not part of the authentication
/// provider boundary: a provider that talks to an identity provider of the company keeps its
/// accounts and its sessions there, and the tower holds nothing.
/// The store holds the hash of the password and never the password itself. A session holds the
/// hash of its token and never the token itself, exactly like the actor tokens of the nodes do
/// (spec 5.2).
/// The store is also the store the registration of the first administrator writes through
/// (TOWER-M2 design 3.2.1): the registration of the first administrator is the one that writes
/// the account whose role is `boss`.
/// </summary>
public sealed class LocalAccountStore : IBootstrapAccountStore, IUserAccountStore
{
    private readonly TowerDatabase _database;

    /// <summary>
    /// Creates the store.
    /// </summary>
    /// <param name="database">The database of the tower.</param>
    public LocalAccountStore(TowerDatabase database)
    {
        _database = database;
    }

    /// <summary>
    /// The accounts of the tower, keyed by their user name.
    /// </summary>
    public IReadOnlyDictionary<string, LocalAccount> All()
    {
        using var command = Command("""
            SELECT * FROM front_accounts ORDER BY user_name
            """);
        var accounts = new Dictionary<string, LocalAccount>(StringComparer.Ordinal);
        using var reader = command.ExecuteReader();
        // The columns of the profile are added to the accounts by the migration of the database
        // (TOWER-M2 design 5.2). A table of the old shape is read the same way: the column that
        // is not there is the value that is not there.
        var columns = ColumnsOf(reader);
        while (reader.Read())
        {
            var account = new LocalAccount(
                reader.GetString(reader.GetOrdinal("user_id")),
                reader.GetString(reader.GetOrdinal("user_name")),
                reader.GetString(reader.GetOrdinal("password_hash")),
                reader.GetString(reader.GetOrdinal("display_name")),
                reader.GetString(reader.GetOrdinal("role")),
                SqliteLedgerRepository.DecodeList(reader.GetString(reader.GetOrdinal("domain_ids"))),
                StageOf(reader, columns),
                BioOf(reader, columns),
                IconIdOf(reader, columns),
                LocaleOf(reader, columns),
                CreatedAtOf(reader, columns));
            accounts[account.UserName] = account;
        }
        return accounts;
    }

    /// <summary>
    /// The names of the columns the table carries.
    /// </summary>
    /// <param name="reader">The reader of the rows of the accounts.</param>
    private static HashSet<string> ColumnsOf(SqliteDataReader reader)
    {
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < reader.FieldCount; index++)
        {
            columns.Add(reader.GetName(index));
        }
        return columns;
    }

    /// <summary>
    /// The account of a user name, or null when the tower does not hold it.
    /// </summary>
    /// <param name="userName">The name the user logs in with.</param>
    public LocalAccount? Find(string userName)
    {
        var accounts = All();
        return accounts.TryGetValue(userName, out var account) ? account : null;
    }

    /// <summary>
    /// Adds an account, or replaces the one that carries the same user name.
    /// </summary>
    /// <param name="account">The account.</param>
    public void Save(LocalAccount account)
    {
        using var command = Command("""
            INSERT INTO front_accounts
                (user_id, user_name, password_hash, display_name, role, domain_ids, stage,
                 bio, icon_id, locale, created_at)
            VALUES (@user_id, @user_name, @password_hash, @display_name, @role, @domain_ids, @stage,
                @bio, @icon_id, @locale, @created_at)
            ON CONFLICT (user_name) DO UPDATE SET
                user_id = excluded.user_id,
                password_hash = excluded.password_hash,
                display_name = excluded.display_name,
                role = excluded.role,
                domain_ids = excluded.domain_ids,
                stage = excluded.stage,
                bio = excluded.bio,
                icon_id = excluded.icon_id,
                locale = excluded.locale
            """);
        command.Parameters.AddWithValue("@user_id", account.UserId);
        command.Parameters.AddWithValue("@user_name", account.UserName);
        command.Parameters.AddWithValue("@password_hash", account.PasswordHash);
        command.Parameters.AddWithValue("@display_name", account.DisplayName);
        command.Parameters.AddWithValue("@role", account.Role);
        command.Parameters.AddWithValue("@domain_ids", JsonSerializer.Serialize(account.DomainIds));
        command.Parameters.AddWithValue("@stage", (object?)account.Stage ?? DBNull.Value);
        command.Parameters.AddWithValue("@bio", account.Bio);
        command.Parameters.AddWithValue("@icon_id", (object?)account.IconId ?? DBNull.Value);
        command.Parameters.AddWithValue("@locale", account.Locale);
        command.Parameters.AddWithValue("@created_at", (object?)account.CreatedAt ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Deletes an account and takes its sessions away with it.
    ///
    /// The sessions of a deleted user are all lost: the rows of the sessions of the user are
    /// deleted, and there is no way back. A user that is registered again is a different user
    /// (TOWER-M2 design 3.3.5 and 8.7).
    /// </summary>
    /// <param name="userId">The identity of the user.</param>
    public void Delete(string userId)
    {
        using (var command = Command("DELETE FROM front_sessions WHERE user_id = @user_id"))
        {
            command.Parameters.AddWithValue("@user_id", userId);
            command.ExecuteNonQuery();
        }
        using (var command = Command("DELETE FROM front_accounts WHERE user_id = @user_id"))
        {
            command.Parameters.AddWithValue("@user_id", userId);
            command.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// Opens a session for a user and returns the token of the session.
    /// The token is a random value of 32 bytes. The store keeps only its hash, so that a leak of
    /// the table does not hand the sessions over. The value is returned once, to the caller that
    /// opened the session.
    /// </summary>
    /// <param name="userId">The identity of the user.</param>
    /// <param name="now">The instant the session starts at.</param>
    /// <param name="lifetimeSeconds">How long the session stays valid.</param>
    public string OpenSession(string userId, DateTimeOffset now, int lifetimeSeconds)
    {
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        SaveSession(userId, token, now, lifetimeSeconds);
        return token;
    }

    /// <summary>
    /// Opens a session for a user with a token the caller names.
    /// The seeding of the tower uses it, so that the conformance harness can drive the front
    /// without a sign in of its own. The tower still keeps only the hash of the token.
    /// </summary>
    /// <param name="userId">The identity of the user.</param>
    /// <param name="token">The token of the session.</param>
    /// <param name="now">The instant the session starts at.</param>
    /// <param name="lifetimeSeconds">How long the session stays valid.</param>
    public void OpenSessionWithToken(string userId, string token, DateTimeOffset now, int lifetimeSeconds)
    {
        SaveSession(userId, token, now, lifetimeSeconds);
    }

    /// <summary>Writes the hash of a session token into the table of the sessions.</summary>
    private void SaveSession(string userId, string token, DateTimeOffset now, int lifetimeSeconds)
    {
        using var command = Command("""
            INSERT INTO front_sessions (token_hash, user_id, expires_at)
            VALUES (@token_hash, @user_id, @expires_at)
            ON CONFLICT (token_hash) DO UPDATE SET
                user_id = excluded.user_id,
                expires_at = excluded.expires_at
            """);
        command.Parameters.AddWithValue("@token_hash", HashToken(token));
        command.Parameters.AddWithValue("@user_id", userId);
        command.Parameters.AddWithValue("@expires_at", Timestamps.Format(now.AddSeconds(lifetimeSeconds)));
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// The identity of the user a session token belongs to, or null when the token is unknown or
    /// expired.
    /// </summary>
    /// <param name="token">The token of the session.</param>
    /// <param name="now">The instant the session is judged at.</param>
    public string? UserOfSession(string token, DateTimeOffset now)
    {
        using var command = Command("""
            SELECT user_id FROM front_sessions WHERE token_hash = @hash AND expires_at > @now
            """);
        command.Parameters.AddWithValue("@hash", HashToken(token));
        command.Parameters.AddWithValue("@now", Timestamps.Format(now));
        var value = command.ExecuteScalar();
        return value is null or DBNull ? null : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The hash of a session token, in the form the store keeps.</summary>
    private static string HashToken(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>
    /// Whether an administrator is in the tower right now.
    /// The administrator is the account whose role is `boss` (TOWER-M2 design 2.2).
    /// </summary>
    public bool AdministratorExists()
    {
        foreach (var account in All().Values)
        {
            if (account.Role == FrontUser.RoleBoss) return true;
        }
        return false;
    }

    /// <summary>
    /// Whether the user name is taken already.
    /// </summary>
    /// <param name="userName">The name the administrator wants to use.</param>
    public bool UserNameTaken(string userName) => Find(userName) is not null;

    /// <summary>
    /// Writes the account of the first administrator.
    /// The store hashes the password and keeps the hash, never the password itself.
    /// </summary>
    /// <param name="userId">The identity of the administrator inside the tower.</param>
    /// <param name="userName">The name the administrator logs in with.</param>
    /// <param name="password">The password of the administrator.</param>
    /// <param name="displayName">The name the front shows for the administrator.</param>
    /// <param name="role">The role of the administrator.</param>
    /// <param name="domainIds">The domains the administrator is responsible for.</param>
    public void SaveAdministrator(string userId, string userName, string password, string displayName,
        string role, IReadOnlyList<string> domainIds)
    {
        Save(new LocalAccount(userId, userName, LocalAccount.HashPassword(password), displayName, role,
            domainIds));
    }

    /// <summary>Creates a command on the connection of the tower.</summary>
    private SqliteCommand Command(string sql)
    {
        var command = _database.Connection().CreateCommand();
        command.CommandText = sql;
        return command;
    }

    /// <summary>
    /// The stage of a row of the accounts, or null when the row carries none.
    ///
    /// The stage is a text column, and a row that was written before the stage existed has none:
    /// the account without a stage is the stage 1 (TOWER-11-DISCLOSURE-STAGES). A table that
    /// carries no stage column at all is read the same way: the column that is not there is the
    /// stage that is not there.
    /// </summary>
    /// <param name="reader">The reader of the row.</param>
    /// <param name="columns">The columns the table carries.</param>
    private static string? StageOf(SqliteDataReader reader, HashSet<string> columns)
    {
        var value = TextOf(reader, columns, "stage");
        if (value is null) return null;
        return value.Trim().Length == 0 ? null : value;
    }

    /// <summary>
    /// The bio of a row of the accounts, or the empty string when the row carries none.
    ///
    /// The bio is a text column, and a row that was written before the bio existed has none: the
    /// user without a bio is the empty string (TOWER-M2 design 5.2). A table that carries no bio
    /// column at all is read the same way.
    /// </summary>
    /// <param name="reader">The reader of the row.</param>
    /// <param name="columns">The columns the table carries.</param>
    private static string BioOf(SqliteDataReader reader, HashSet<string> columns) =>
        TextOf(reader, columns, "bio") ?? string.Empty;

    /// <summary>
    /// The icon of a row of the accounts, or null when the row carries none.
    ///
    /// The icon is a text column, and a row that was written before the icon existed has none: the
    /// user without an icon is null (TOWER-M2 design 5.2). A table that carries no icon column at
    /// all is read the same way.
    /// </summary>
    /// <param name="reader">The reader of the row.</param>
    /// <param name="columns">The columns the table carries.</param>
    private static string? IconIdOf(SqliteDataReader reader, HashSet<string> columns) =>
        TextOf(reader, columns, "icon_id");

    /// <summary>
    /// The locale of a row of the accounts, or the default language when the row carries none.
    ///
    /// The locale is a text column, and a row that was written before the locale existed has none:
    /// the user reads the front in Japanese until the user changes the locale (TOWER-M2 design
    /// 5.2). A table that carries no locale column at all is read the same way.
    /// </summary>
    /// <param name="reader">The reader of the row.</param>
    /// <param name="columns">The columns the table carries.</param>
    private static string LocaleOf(SqliteDataReader reader, HashSet<string> columns)
    {
        var value = TextOf(reader, columns, "locale");
        return string.IsNullOrEmpty(value) ? "ja" : value;
    }

    /// <summary>
    /// The registration time of a row of the accounts, or null when the row carries none.
    ///
    /// The registration time is a text column, and a row that was written before it was kept has
    /// none (TOWER-M2 design 5.2). A table that carries no registration time column at all is read
    /// the same way.
    /// </summary>
    /// <param name="reader">The reader of the row.</param>
    /// <param name="columns">The columns the table carries.</param>
    private static string? CreatedAtOf(SqliteDataReader reader, HashSet<string> columns) =>
        TextOf(reader, columns, "created_at");

    /// <summary>
    /// The text of a column of the row, or null when the row carries none.
    ///
    /// A column that the table does not carry reads as null, exactly like a column that the row
    /// carries as null: the columns of the profile are added to the accounts by the migration of
    /// the database, and a store that reads a table of the old shape does not fail on it.
    /// </summary>
    /// <param name="reader">The reader of the row.</param>
    /// <param name="columns">The columns the table carries.</param>
    /// <param name="name">The name of the column.</param>
    private static string? TextOf(SqliteDataReader reader, HashSet<string> columns, string name)
    {
        if (!columns.Contains(name)) return null;
        var ordinal = reader.GetOrdinal(name);
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }
}
