using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using BambuPulse.Infrastructure.Lan;
using BambuPulse.Infrastructure.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace BambuPulse.App;

public sealed class LocalWorkspace : IDisposable
{
    private readonly ILogger<LocalWorkspace> log;
    private int historyRevision;
    private int historyError;

    public LocalWorkspace(LanPrinterService lan, ILogger<LocalWorkspace> log, string? directory = null)
    {
        Lan = lan;
        this.log = log;
        DirectoryPath = directory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BambuPulse");
        Profiles = new LanProfileStore(DirectoryPath);
        var database = new LocalDatabase(DirectoryPath);
        Inventory = new InventoryStore(database);
        History = new HistoryStore(database);
        Lan.ReportReceived += RecordHistory;
    }

    public string DirectoryPath { get; }
    public LanPrinterService Lan { get; }
    public LanProfileStore Profiles { get; }
    public InventoryStore Inventory { get; }
    public HistoryStore History { get; }
    public bool ProfileError { get; private set; }
    public bool HistoryError => Volatile.Read(ref historyError) != 0;
    public int HistoryRevision => Volatile.Read(ref historyRevision);

    public bool Restore()
    {
        try
        {
            if (Profiles.Load() is not { } profile) return false;
            Lan.Start(profile);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
               InvalidDataException or JsonException or ArgumentException)
        {
            ProfileError = true;
            log.LogWarning("Could not load the LAN profile ({Type})", exception.GetType().Name);
            return false;
        }
    }

    public void Configure(LanProfile profile)
    {
        Profiles.Save(profile);
        ProfileError = false;
        Lan.Start(profile);
    }

    internal PrinterEndpoint? ReadSavedPrinter()
    {
        try { return Profiles.Load()?.Endpoint; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
               InvalidDataException or JsonException or ArgumentException)
        {
            log.LogWarning("Could not load the saved printer ({Type})", error.GetType().Name);
            return null;
        }
    }

    internal void SavePrinterSettings(LanProfile profile, bool connect)
    {
        Profiles.Save(profile);
        ProfileError = false;
        if (connect && !Lan.TryUpdateSettings(profile)) Lan.Start(profile);
    }

    public void Forget()
    {
        Profiles.Forget();
        ProfileError = false;
        Lan.Stop();
    }

    private void RecordHistory(BambuPulse.Core.PrinterSnapshot snapshot, DateTimeOffset time)
    {
        try
        {
            if (History.Observe(snapshot, time)) Interlocked.Increment(ref historyRevision);
            Volatile.Write(ref historyError, 0);
        }
        catch (Exception error) when (error is SqliteException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (Interlocked.Exchange(ref historyError, 1) == 0)
                log.LogWarning("Could not record LAN print history ({Type})", error.GetType().Name);
        }
    }

    public void Dispose() => Lan.ReportReceived -= RecordHistory;
}
