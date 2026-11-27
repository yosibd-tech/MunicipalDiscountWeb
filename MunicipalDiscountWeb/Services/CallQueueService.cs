using System.Data;
using Microsoft.Data.SqlClient;
using MunicipalDiscountWeb.Classes;

namespace MunicipalDiscountWeb.Services;

public sealed record CallRow(
    int Id, int ClientNumber, string Name, string CallType, DateTime? CreatedDate,
    decimal CurrentDebt, decimal PrevDebt, string Phone1, string Phone2,
    bool Answered, int? RemarkId, DateTime? AnsweredDate);

public sealed record RemarkOption(int Id, string Description);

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
                   Phone1, Phone2, Status, RemarkId, AnsweredDate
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
                Phone1: r.IsDBNull(7) ? "" : r.GetString(7),
                Phone2: r.IsDBNull(8) ? "" : r.GetString(8),
                Answered: r.GetString(9) == AnsweredStatus,
                RemarkId: r.IsDBNull(10) ? null : r.GetInt32(10),
                AnsweredDate: r.IsDBNull(11) ? null : r.GetDateTime(11)));
        }
        return rows;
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
