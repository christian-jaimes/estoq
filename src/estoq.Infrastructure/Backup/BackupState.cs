using System.Text.Json;
using Estoq.Core.Backup;
using Estoq.Core.Catalog;

namespace Estoq.Infrastructure.Backup;

/// <summary>
/// What the backup feature remembers on this computer (<c>backup-state.json</c> in the data folder): the schedule, when the last backups succeeded,
/// which local backups reached Google Drive, and the last problem. Machine-local on purpose: the Drive sign-in is too, and a restore must not change it.
/// </summary>
public sealed class BackupState
{
    public BackupSchedule Schedule { get; set; } = BackupRules.Default;

    /// <summary>The owner's on/off switch for backups (Settings > Data). Off means no automatic backups, no upload retries and no "backup is old" notices.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>How many backups stay on this computer; older ones are deleted after each backup (Settings > Data).</summary>
    public int LocalKeep { get; set; } = BackupRules.LocalRetention;

    /// <summary>How many backups stay on Google Drive; older ones are deleted after each upload.</summary>
    public int CloudKeep { get; set; } = BackupRules.CloudRetention;

    /// <summary>When backup was set up (the recovery key created); the "backup is old" warning counts from here until the first backup.</summary>
    public DateTime? EnabledUtc { get; set; }

    public DateTime? LastLocalUtc { get; set; }

    public DateTime? LastCloudUtc { get; set; }

    /// <summary>When each successful backup was made (UTC), kept for about a year: the heat map in Settings > Data reads it, because the backups themselves are pruned to 7 and 30.</summary>
    public List<DateTime> History { get; set; } = [];

    /// <summary>When each backup that reached Google Drive was made (UTC, the time in its file name), so the heat map can tell online backups from offline ones.</summary>
    public List<DateTime> CloudHistory { get; set; } = [];

    /// <summary>How long each backup took, in seconds (the whole run: copy, check and upload), by backup file name. Shown in the list of backups.</summary>
    public Dictionary<string, double> Durations { get; set; } = [];

    /// <summary>Names of local backup files that are already on Google Drive.</summary>
    public List<string> Uploaded { get; set; } = [];

    /// <summary>The last problem, as a short code ("offline", "auth", "failed"); empty when the last run was fine.</summary>
    public string LastError { get; set; } = string.Empty;

    /// <summary>Where the last local backup failed ("copy", "check" or "save"); empty when it did not fail. Lets the screen say what was happening.</summary>
    public string LastErrorStep { get; set; } = string.Empty;

    /// <summary>The technical reason of the last problem (exception type and message, "disk_full" for a full disk), shown to the owner so a failure can be understood.</summary>
    public string LastErrorDetail { get; set; } = string.Empty;

    /// <summary>The owner's switch for the Google Drive product catalog (Settings > Data). Off by default; when on, each backup that reaches Drive also updates the catalog.</summary>
    public bool CatalogEnabled { get; set; }

    /// <summary>How often the catalog updates by itself (Settings > Store); independent of the backup schedule.</summary>
    public CatalogSchedule CatalogSchedule { get; set; } = CatalogScheduleRules.Default;

    /// <summary>"In stock only": leave out variants without stock, and products with none.</summary>
    public bool CatalogInStockOnly { get; set; }

    /// <summary>The optional folder levels (<c>ProductType</c>, <c>Brand</c>) from top to bottom, as the owner ordered them in Store settings.</summary>
    public List<string> CatalogOrder { get; set; } = ["ProductType", "Brand"];

    /// <summary>Levels in <see cref="CatalogOrder"/> that are switched off (no folder level for them). Product type is on by default, brand off.</summary>
    public List<string> CatalogLevelsOff { get; set; } = ["Brand"];

    /// <summary>When the catalog was last brought up to date, and how many products it held then.</summary>
    public DateTime? LastCatalogUtc { get; set; }

    public int CatalogProducts { get; set; }

    /// <summary>The last catalog problem ("access", "offline", "failed"); empty when the last sync was fine. A catalog problem never fails the backup.</summary>
    public string CatalogError { get; set; } = string.Empty;

    /// <summary>The day a "backup is old" notification was last raised, so it is raised once a day at most.</summary>
    public DateTime? StaleNoticeUtc { get; set; }

    /// <summary>The day a "backup failed" notification was last raised (a failing backup is retried every tick but announced once a day).</summary>
    public DateTime? FailedNoticeUtc { get; set; }
}

/// <summary>Reads and writes <see cref="BackupState"/> atomically. Thread safe.</summary>
public sealed class BackupStateStore(string directory)
{
    public const string FileName = "backup-state.json";

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private readonly Lock _gate = new();

    private string StatePath => Path.Combine(directory, FileName);

    public BackupState Load()
    {
        lock (_gate)
        {
            return Read();
        }
    }

    /// <summary>Applies <paramref name="change"/> to the stored state and saves it; returns the new state.</summary>
    public BackupState Update(Action<BackupState> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (_gate)
        {
            var state = Read();
            change(state);
            Directory.CreateDirectory(directory);
            var temporary = StatePath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(state, Options));
            File.Move(temporary, StatePath, overwrite: true);
            return state;
        }
    }

    private BackupState Read()
    {
        if (!File.Exists(StatePath))
        {
            return new BackupState();
        }

        try
        {
            return JsonSerializer.Deserialize<BackupState>(File.ReadAllText(StatePath)) ?? new BackupState();
        }
        catch (JsonException)
        {
            return new BackupState();
        }
    }
}
