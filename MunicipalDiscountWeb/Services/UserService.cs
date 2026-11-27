using System.Data;
using Microsoft.Data.SqlClient;
using MunicipalDiscountWeb.Classes;

namespace MunicipalDiscountWeb.Services;

public record AuthenticatedUser(
    int Id,
    string Username,
    string FullName,
    string IdentityCard,
    bool IsAdmin,
    IReadOnlyCollection<string> Permissions);

/// <summary>
/// Authenticates against tbUsers and loads tbUserPermissions — the same tables
/// and the same query the desktop LoginForm uses, so workers keep their
/// existing credentials.
///
/// Note: unlike the desktop LoginForm this does NOT create tables if missing.
/// Schema creation stays the manager's job via the desktop app.
/// </summary>
public class UserService
{
    /// <summary>Permission key guarding the "add new client" button.</summary>
    public const string AddNewClient = "AddNewClient";

    private readonly ILogger<UserService> _log;

    public UserService(ILogger<UserService> log) => _log = log;

    public async Task<AuthenticatedUser?> AuthenticateAsync(string username, string password)
    {
        try
        {
            await using var conn = new SqlConnection(DatabaseConfig.ConnectionString);
            await conn.OpenAsync();

            const string sql = @"SELECT ID, IdentityCard, FullName, IsAdmin
                                 FROM tbUsers
                                 WHERE Username = @username AND Password = @password AND IsActive = 1";

            await using var cmd = new SqlCommand(sql, conn);
            cmd.Parameters.Add("@username", SqlDbType.NVarChar, 50).Value = username.Trim();
            cmd.Parameters.Add("@password", SqlDbType.NVarChar, 100).Value = password.Trim();

            int id;
            string fullName, identityCard;
            bool isAdmin;

            await using (var reader = await cmd.ExecuteReaderAsync())
            {
                if (!await reader.ReadAsync()) return null;

                id           = Convert.ToInt32(reader["ID"]);
                identityCard = reader["IdentityCard"]?.ToString() ?? "";
                fullName     = reader["FullName"]?.ToString() ?? "";
                isAdmin      = reader["IsAdmin"] != DBNull.Value && Convert.ToBoolean(reader["IsAdmin"]);
            }

            var permissions = isAdmin
                ? Array.Empty<string>()          // admin bypasses the permission list
                : await LoadPermissionsAsync(conn, id);

            return new AuthenticatedUser(id, username.Trim(), fullName, identityCard, isAdmin, permissions);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Login failed for user {User}", username);
            throw;
        }
    }

    /// <summary>
    /// The worker changes their own password (user, 2026-11-27). The current
    /// password must match, so a computer left signed in can't be used to take
    /// over the account. Trimmed like every login (site and both desktop apps),
    /// so the new password works everywhere. False = the current password is wrong.
    /// </summary>
    public async Task<bool> ChangePasswordAsync(int userId, string currentPassword, string newPassword)
    {
        await using var conn = new SqlConnection(DatabaseConfig.ConnectionString);
        await conn.OpenAsync();

        const string sql = @"UPDATE tbUsers SET Password = @new
                             WHERE ID = @id AND Password = @current AND IsActive = 1";

        await using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.Add("@id", SqlDbType.Int).Value = userId;
        cmd.Parameters.Add("@current", SqlDbType.NVarChar, 100).Value = currentPassword.Trim();
        cmd.Parameters.Add("@new", SqlDbType.NVarChar, 100).Value = newPassword.Trim();

        bool changed = await cmd.ExecuteNonQueryAsync() == 1;
        if (changed) _log.LogInformation("User {UserId} changed their password", userId);
        return changed;
    }

    private static async Task<string[]> LoadPermissionsAsync(SqlConnection conn, int userId)
    {
        var keys = new List<string>();
        await using var cmd = new SqlCommand(
            "SELECT PermissionKey FROM tbUserPermissions WHERE UserId = @userId", conn);
        cmd.Parameters.Add("@userId", SqlDbType.Int).Value = userId;

        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            string? k = reader["PermissionKey"]?.ToString();
            if (!string.IsNullOrWhiteSpace(k)) keys.Add(k);
        }
        return keys.ToArray();
    }
}
