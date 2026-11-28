using BambuPulse.Core;
using Microsoft.Data.Sqlite;

namespace BambuPulse.Infrastructure.Storage;

public enum JobOutcome { InProgress, Completed, Failed, Unknown }

public sealed record JobEntry(string Id, string Printer, string PrinterName, string? DeviceJob, string? Name, string? Material,
    DateTimeOffset FirstSeen, DateTimeOffset LastSeen, JobOutcome Outcome);

public sealed class HistoryStore(LocalDatabase database)
{
    // The receiver calls Observe sequentially. Throttle updates to an unchanged job.
    private readonly Dictionary<string, (PrintState State, string? Id, string? Name, DateTimeOffset At)> observed = [];
    private readonly object gate = new();

    public bool Observe(PrinterSnapshot report, DateTimeOffset time)
    {
        if (report.State is PrintState.Offline or PrintState.Unknown) return false;
        lock (gate)
        {
            if (observed.TryGetValue(report.Id, out var previous) &&
                (previous.State, previous.Id, previous.Name) == (report.State, report.JobId, report.Job) &&
                (!report.JobActive || time - previous.At < TimeSpan.FromSeconds(30))) return false;

            var followed = previous.State is PrintState.Preparing or PrintState.Printing or PrintState.Paused &&
                           time - previous.At < TimeSpan.FromMinutes(3);
            Reconcile(report, time, followed);
            observed[report.Id] = (report.State, report.JobId, report.Job, time);
            return true;
        }
    }

    private void Reconcile(PrinterSnapshot report, DateTimeOffset time, bool followed)
    {
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction();
        var open = FindOpen(connection, transaction, report.Id);
        var matches = open is not null &&
            (report.JobActive || followed || report.JobId is not null || report.Job is not null) &&
            (report.JobId is not null && open.DeviceJob is not null ? report.JobId == open.DeviceJob :
                report.Job is null || open.Name is null || report.Job == open.Name);

        if (open is not null && (!matches || !report.JobActive))
        {
            var outcome = matches ? report.State switch
            {
                PrintState.Finished => JobOutcome.Completed,
                PrintState.Failed => JobOutcome.Failed,
                _ => JobOutcome.Unknown
            } : JobOutcome.Unknown;
            Update(connection, transaction, open with
            {
                LastSeen = outcome == JobOutcome.Unknown ? open.LastSeen : time,
                Outcome = outcome
            });
        }

        if (report.JobActive)
        {
            // Scrub device job placeholders in the parser. An already closed device ID is never debited or logged twice.
            var material = report.Slots.FirstOrDefault(slot => slot.Active)?.Material;
            if (matches && open is not null)
                Update(connection, transaction, open with
                {
                    DeviceJob = open.DeviceJob ?? report.JobId,
                    Name = report.Job ?? open.Name,
                    Material = string.IsNullOrWhiteSpace(material) ? open.Material : material,
                    LastSeen = time
                });
            else
            {
                using var add = LocalDatabase.Command(connection, transaction, """
                    INSERT OR IGNORE INTO jobs(id, printer, printer_name, device_job, name, material, first_seen, last_seen, outcome)
                    VALUES($id,$printer,$printerName,$device,$name,$material,$at,$at,$inProgress);
                    """, ("$id", Guid.NewGuid().ToString("N")), ("$printer", report.Id), ("$device", report.JobId),
                    ("$printerName", report.Name), ("$name", report.Job), ("$material", material), ("$at", time.ToString("O")),
                    ("$inProgress", (int)JobOutcome.InProgress));
                add.ExecuteNonQuery();
            }
        }

        transaction.Commit();
    }

    public IReadOnlyList<JobEntry> List()
    {
        using var connection = database.Open();
        using var command = LocalDatabase.Command(connection, null, """
            SELECT id,printer,printer_name,device_job,name,material,first_seen,last_seen,outcome FROM jobs ORDER BY last_seen DESC;
            """);
        using var rows = command.ExecuteReader();
        var result = new List<JobEntry>();
        while (rows.Read()) result.Add(Read(rows));
        return result;
    }

    public void Delete(string id)
    {
        using var connection = database.Open();
        using var command = LocalDatabase.Command(connection, null,
            "DELETE FROM jobs WHERE id=$id AND outcome<>$active;", ("$id", id), ("$active", (int)JobOutcome.InProgress));
        command.ExecuteNonQuery();
    }

    private static JobEntry? FindOpen(SqliteConnection connection, SqliteTransaction transaction, string printer)
    {
        using var command = LocalDatabase.Command(connection, transaction, """
            SELECT id,printer,printer_name,device_job,name,material,first_seen,last_seen,outcome FROM jobs
            WHERE printer=$printer AND outcome=$active ORDER BY first_seen DESC LIMIT 1;
            """, ("$printer", printer), ("$active", (int)JobOutcome.InProgress));
        using var row = command.ExecuteReader();
        return row.Read() ? Read(row) : null;
    }

    private static void Update(SqliteConnection connection, SqliteTransaction transaction, JobEntry entry)
    {
        using var command = LocalDatabase.Command(connection, transaction, """
            UPDATE jobs SET device_job=$device,name=$name,material=$material,last_seen=$last,outcome=$outcome WHERE id=$id;
            """, ("$id", entry.Id), ("$device", entry.DeviceJob), ("$name", entry.Name), ("$material", entry.Material),
            ("$last", entry.LastSeen.ToString("O")), ("$outcome", (int)entry.Outcome));
        command.ExecuteNonQuery();
    }

    private static JobEntry Read(SqliteDataReader row) =>
        new(row.GetString(0), row.GetString(1), row.GetString(2), Optional(row, 3), Optional(row, 4), Optional(row, 5),
            DateTimeOffset.Parse(row.GetString(6)), DateTimeOffset.Parse(row.GetString(7)), (JobOutcome)row.GetInt32(8));

    private static string? Optional(SqliteDataReader row, int column) => row.IsDBNull(column) ? null : row.GetString(column);
}
