using System.Data;
using Microsoft.Data.SqlClient;
using MunicipalDiscountWeb.Classes;

namespace MunicipalDiscountWeb.Services;

public sealed record CallRow(
    int Id, int ClientNumber, string Name, string CallType, DateTime? CreatedDate,
    decimal CurrentDebt, decimal PrevDebt, decimal OlderDebt, string Phone1, string Phone2,
    bool Answered, int? RemarkId, DateTime? AnsweredDate);

public sealed record RemarkOption(int Id, string Description);

/// <summary>
/// One row of the client's debt: an asset held in a given year, with the
/// balance still open. The client holds several assets, each of which may
/// carry open years, so GetClientAssetsAsync returns a list.
/// </summary>
public sealed record AssetDetail(
    int OriginalYear, decimal ServiceBalance, long AssetNumber,
    int AssetType, decimal? AssetSize, string KindName);

/// <summary>
/// Everything the details dialog needs for one client, in a single round-trip:
/// the name as it should appear in the dialog (LastName FirstName — surname
/// first, as the manager reads it in the files), and the per-asset × year rows.
/// </summary>
public sealed record ClientDetails(string ClientName, List<AssetDetail> Rows);

public enum SaveResult { Answered, Resolved, NotFound }

/// <summary>
/// A worker's collection-call list, read from and answered straight into
/// tbGCallQueue. This replaces the per-worker HTML pages in a shared folder and
/// the JSON files the manager loaded in frPhoneCallReview: an answer is in the
/// database the moment the worker picks it.
///
/// The rules are the ones the JSON load used:
///   - a remark containing "שילם" (paid / settled) removes the client from the
///     list - not logged, not shown to the manager;
///   - any other remark sets the row to נענה with the time.
/// Rows are matched by client number, not by Id: the 17:00 refresh deletes the
/// pending rows and inserts them again with new Ids (and may deal a client to
/// another worker), so a page opened in the morning must still find its row.
/// A worker only ever changes rows assigned to them.
///
/// A row leaves the list when the manager acts on it in frPhoneCallReview; until
/// then the worker can change the answer.
/// </summary>
public class CallQueueService
{
    private const string Pending = "ממתין";
    private const string AnsweredStatus = "נענה";
    private const string ResolvedRemarkText = "שילם";   // same rule as frPhoneCallReview

    public async Task<List<CallRow>> GetRowsAsync(int userId)
    {
        await using var conn = new SqlConnection(DatabaseConfig.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new SqlCommand(@"
            SELECT Id, ClientNumber, Name, CallType, CreatedDate, CurrentDebt, OldDebt,
                   Phone1, Phone2, Status, RemarkId, AnsweredDate, VeryOldDebt
            FROM   tbGCallQueue
            WHERE  UserId = @u AND Status IN (@pending, @answered)
            -- Newest first: rows the manager moved to this worker (inserted
            -- latest) come on top, then the daily batch, highest debt first.
            ORDER  BY CreatedDate DESC, (CurrentDebt + OldDebt + VeryOldDebt) DESC;", conn);
        cmd.Parameters.Add("@u", SqlDbType.Int).Value = userId;
        cmd.Parameters.Add("@pending", SqlDbType.NVarChar, 50).Value = Pending;
        cmd.Parameters.Add("@answered", SqlDbType.NVarChar, 50).Value = AnsweredStatus;

        var rows = new List<CallRow>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            rows.Add(new CallRow(
                Id: r.GetInt32(0),
                ClientNumber: r.GetInt32(1),
                Name: r.IsDBNull(2) ? "" : r.GetString(2),
                CallType: r.IsDBNull(3) ? "" : r.GetString(3),
                CreatedDate: r.IsDBNull(4) ? null : r.GetDateTime(4),
                CurrentDebt: r.GetDecimal(5),
                PrevDebt: r.GetDecimal(6),
                OlderDebt: r.GetDecimal(12),   // every year before the previous one
                Phone1: r.IsDBNull(7) ? "" : r.GetString(7),
                Phone2: r.IsDBNull(8) ? "" : r.GetString(8),
                Answered: r.GetString(9) == AnsweredStatus,
                RemarkId: r.IsDBNull(10) ? null : r.GetInt32(10),
                AnsweredDate: r.IsDBNull(11) ? null : r.GetDateTime(11)));
        }
        return rows;
    }

    /// <summary>
    /// The client's name (surname first, as the manager reads it) together
    /// with the open balances, one row per asset × year. Feeds the read-only
    /// details dialog on the collection-calls page; the kind name is looked up
    /// from tbGAssetKinds so the worker sees "מגורים" rather than a bare code.
    ///
    /// Two queries on one open connection, not a JOIN: a plain join would
    /// repeat the client name on every asset row and still need a MAX() to
    /// collapse a company/private mismatch across balances.
    /// </summary>
    public async Task<ClientDetails> GetClientAssetsAsync(int clientNumber)
    {
        await using var conn = new SqlConnection(DatabaseConfig.ConnectionString);
        await conn.OpenAsync();

        // CompanyName wins when present (it is the whole name for a business);
        // otherwise LastName then FirstName — surname first, which is how the
        // files and the printed lists read.
        string clientName = "";
        await using (var nameCmd = new SqlCommand(@"
            SELECT CASE
                       WHEN LTRIM(RTRIM(ISNULL(MAX(CompanyName), N''))) <> N''
                            THEN MAX(CompanyName)
                       ELSE LTRIM(RTRIM(
                                ISNULL(MAX(LastName),  N'') + N' ' +
                                ISNULL(MAX(FirstName), N'')))
                   END
            FROM   tbGOutstandingBalances
            WHERE  ClientNumber = @cn;", conn))
        {
            nameCmd.Parameters.Add("@cn", SqlDbType.Int).Value = clientNumber;
            object? n = await nameCmd.ExecuteScalarAsync();
            clientName = n is null or DBNull ? "" : n.ToString() ?? "";
        }

        var rows = new List<AssetDetail>();
        await using (var cmd = new SqlCommand(@"
            SELECT ob.OriginalYear, ob.ServiceBalance, ob.AssetNumber, ob.AssetType,
                   ob.AssetSize, k.Name
            FROM        tbGOutstandingBalances ob
            LEFT   JOIN tbGAssetKinds          k ON k.Code = ob.AssetType
            WHERE  ob.ClientNumber = @cn
            ORDER  BY ob.AssetNumber, ob.OriginalYear;", conn))
        {
            cmd.Parameters.Add("@cn", SqlDbType.Int).Value = clientNumber;
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
            {
                rows.Add(new AssetDetail(
                    OriginalYear:   r.GetInt32(0),
                    ServiceBalance: r.GetDecimal(1),
                    AssetNumber:    r.GetInt64(2),
                    AssetType:      r.GetInt32(3),
                    AssetSize:      r.IsDBNull(4) ? null : r.GetDecimal(4),
                    KindName:       r.IsDBNull(5) ? "" : r.GetString(5)));
            }
        }

        return new ClientDetails(clientName, rows);
    }

    public async Task<List<RemarkOption>> GetRemarksAsync()
    {
        await using var conn = new SqlConnection(DatabaseConfig.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new SqlCommand("SELECT Id, RemarkDescription FROM tbRemark ORDER BY Id", conn);
        var list = new List<RemarkOption>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
            list.Add(new RemarkOption(r.GetInt32(0), r.IsDBNull(1) ? "" : r.GetString(1)));
        return list;
    }

    public async Task<SaveResult> SaveAnswerAsync(int userId, int clientNumber, int remarkId)
    {
        await using var conn = new SqlConnection(DatabaseConfig.ConnectionString);
        await conn.OpenAsync();

        string? remark;
        await using (var q = new SqlCommand("SELECT RemarkDescription FROM tbRemark WHERE Id = @rid", conn))
        {
            q.Parameters.Add("@rid", SqlDbType.Int).Value = remarkId;
            remark = await q.ExecuteScalarAsync() as string;
        }
        if (remark is null) return SaveResult.NotFound;

        bool resolved = remark.Contains(ResolvedRemarkText);
        await using var cmd = new SqlCommand(resolved
            ? @"DELETE FROM tbGCallQueue
                WHERE ClientNumber = @cn AND UserId = @u AND Status IN (@pending, @answered);"
            : @"UPDATE tbGCallQueue
                SET    RemarkId = @rid, Status = @answered, AnsweredDate = GETDATE()
                WHERE  ClientNumber = @cn AND UserId = @u AND Status IN (@pending, @answered);", conn);
        cmd.Parameters.Add("@cn", SqlDbType.Int).Value = clientNumber;
        cmd.Parameters.Add("@u", SqlDbType.Int).Value = userId;
        cmd.Parameters.Add("@rid", SqlDbType.Int).Value = remarkId;
        cmd.Parameters.Add("@pending", SqlDbType.NVarChar, 50).Value = Pending;
        cmd.Parameters.Add("@answered", SqlDbType.NVarChar, 50).Value = AnsweredStatus;

        int n = await cmd.ExecuteNonQueryAsync();
        if (n == 0) return SaveResult.NotFound;
        return resolved ? SaveResult.Resolved : SaveResult.Answered;
    }
}
