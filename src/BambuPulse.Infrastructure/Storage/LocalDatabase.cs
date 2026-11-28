using Microsoft.Data.Sqlite;

namespace BambuPulse.Infrastructure.Storage;

public sealed class LocalDatabase(string directory)
{
    private readonly object gate = new();
    private readonly string path = Path.Combine(directory, "workshop.sqlite");
    private bool ready;

    internal SqliteConnection Open()
    {
        Directory.CreateDirectory(directory);
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            DefaultTimeout = 5,
            ForeignKeys = true,
            Pooling = false
        }.ToString());

        try
        {
            connection.Open();
            lock (gate)
            {
                if (!ready)
                {
                    Migrate(connection);
                    ready = true;
                }
            }
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static void Migrate(SqliteConnection connection)
    {
        using var transaction = connection.BeginTransaction();
        using var version = Command(connection, transaction, "PRAGMA user_version;");
        var schema = (long)version.ExecuteScalar()!;
        if (schema > 1) throw new InvalidDataException("The local database uses a newer schema.");
        if (schema == 0)
        {
            using var migration = Command(connection, transaction, """
                CREATE TABLE IF NOT EXISTS spools(
                    id TEXT PRIMARY KEY, payload TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS consumption(
                    id INTEGER PRIMARY KEY, spool TEXT NOT NULL REFERENCES spools(id) ON DELETE CASCADE,
                    at TEXT NOT NULL, grams REAL NOT NULL, note TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS jobs(
                    id TEXT PRIMARY KEY, printer TEXT NOT NULL, printer_name TEXT NOT NULL, device_job TEXT, name TEXT, material TEXT,
                    first_seen TEXT NOT NULL, last_seen TEXT NOT NULL, outcome INTEGER NOT NULL
                );
                CREATE INDEX IF NOT EXISTS jobs_printer ON jobs(printer, outcome, last_seen);
                CREATE UNIQUE INDEX IF NOT EXISTS jobs_device_identity ON jobs(printer, device_job) WHERE device_job IS NOT NULL;
                PRAGMA user_version = 1;
                """);
            migration.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    internal static SqliteCommand Command(SqliteConnection connection, SqliteTransaction? transaction,
        string sql, params (string Key, object? Value)[] args)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (key, value) in args) command.Parameters.AddWithValue(key, value ?? DBNull.Value);
        return command;
    }
}
