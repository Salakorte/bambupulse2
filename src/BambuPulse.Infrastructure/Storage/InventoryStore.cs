using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace BambuPulse.Infrastructure.Storage;

public sealed record Spool(string Id, string Name, string Brand, string Material, string Color, double Diameter,
    double Capacity, double Remaining, DateOnly? Purchased, decimal? Price, string Source, string Location,
    string Assignment, string Notes)
{
    public bool Low => Remaining <= Capacity * 0.15;
    public bool Valid() => Guid.TryParse(Id, out _) && Name?.Trim().Length is >= 1 and <= 100 &&
        Material?.Trim().Length is >= 1 and <= 40 && Color is { Length: 7 } && Color[0] == '#' && Color[1..].All(Uri.IsHexDigit) &&
        Diameter is > 0 and <= 5 && Capacity is > 0 and <= 100_000 && Remaining >= 0 && Remaining <= Capacity &&
        Price is null or (>= 0 and <= 1_000_000) &&
        Brand?.Length <= 1000 && Source?.Length <= 1000 && Location?.Length <= 1000 &&
        Assignment?.Length <= 1000 && Notes?.Length <= 1000;
}

public sealed record UsageEntry(DateTimeOffset At, double Grams, string Note);

public sealed class InventoryStore(LocalDatabase database)
{
    public IReadOnlyList<Spool> List()
    {
        using var connection = database.Open();
        using var command = LocalDatabase.Command(connection, null, "SELECT payload FROM spools;");
        using var rows = command.ExecuteReader();
        var result = new List<Spool>();
        while (rows.Read())
            result.Add(JsonSerializer.Deserialize<Spool>(rows.GetString(0)) ?? throw new InvalidDataException());
        return result.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public void Save(Spool spool)
    {
        if (!spool.Valid()) throw new ArgumentException("Invalid spool.");
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction();
        var previous = Get(connection, transaction, spool.Id);
        Write(connection, transaction, spool);
        if (previous is not null && previous.Remaining != spool.Remaining)
            Journal(connection, transaction, spool.Id, previous.Remaining - spool.Remaining, "");
        transaction.Commit();
    }

    public void RecordUsage(string id, double grams, string note)
    {
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction();
        var spool = Get(connection, transaction, id);
        if (spool is null || !(grams > 0 && grams <= spool.Remaining))
            throw new ArgumentException("Invalid grams.");
        Write(connection, transaction, spool with { Remaining = spool.Remaining - grams });
        Journal(connection, transaction, id, grams, note);
        transaction.Commit();
    }

    public IReadOnlyList<UsageEntry> Usage(string id)
    {
        using var connection = database.Open();
        using var command = LocalDatabase.Command(connection, null,
            "SELECT at, grams, note FROM consumption WHERE spool=$id ORDER BY id DESC;", ("$id", id));
        using var rows = command.ExecuteReader();
        var result = new List<UsageEntry>();
        while (rows.Read()) result.Add(new(DateTimeOffset.Parse(rows.GetString(0)), rows.GetDouble(1), rows.GetString(2)));
        return result;
    }

    public void Delete(string id)
    {
        using var connection = database.Open();
        using var command = LocalDatabase.Command(connection, null, "DELETE FROM spools WHERE id=$id;", ("$id", id));
        command.ExecuteNonQuery();
    }

    public int Import(IEnumerable<Spool> spools)
    {
        var entries = spools.ToArray();
        if (entries.Length > 20000 || entries.Any(spool => spool is null || !spool.Valid()))
            throw new InvalidDataException("Invalid spool catalog.");
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction();
        var added = 0;
        foreach (var entry in entries)
        {
            if (Get(connection, transaction, entry.Id) is not null) continue;
            Write(connection, transaction, entry);
            added++;
        }
        transaction.Commit();
        return added;
    }

    private static Spool? Get(SqliteConnection connection, SqliteTransaction transaction, string id)
    {
        using var command = LocalDatabase.Command(connection, transaction, "SELECT payload FROM spools WHERE id=$id;", ("$id", id));
        return command.ExecuteScalar() is string payload ? JsonSerializer.Deserialize<Spool>(payload) : null;
    }

    private static void Write(SqliteConnection connection, SqliteTransaction transaction, Spool spool)
    {
        using var command = LocalDatabase.Command(connection, transaction, """
            INSERT INTO spools(id, payload) VALUES($id,$payload)
            ON CONFLICT(id) DO UPDATE SET payload=excluded.payload;
            """, ("$id", spool.Id), ("$payload", JsonSerializer.Serialize(spool)));
        command.ExecuteNonQuery();
    }

    private static void Journal(SqliteConnection connection, SqliteTransaction transaction, string id, double grams, string note)
    {
        using var command = LocalDatabase.Command(connection, transaction,
            "INSERT INTO consumption(spool, at, grams, note) VALUES($spool,$at,$grams,$note);",
            ("$spool", id), ("$at", DateTimeOffset.UtcNow.ToString("O")), ("$grams", grams), ("$note", note));
        command.ExecuteNonQuery();
    }
}
