namespace Estoq.Infrastructure.Backup;

/// <summary>One backup file in the app data folder of the owner's Google Drive.</summary>
public sealed record DriveBackup(string Id, string Name, DateTime CreatedUtc, long SizeBytes, string? SaltBase64);

/// <summary>Google Drive is not reachable (offline, timeout, server error). The backup stays local and is retried later.</summary>
public sealed class DriveUnavailableException : IOException
{
    public DriveUnavailableException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}

/// <summary>The sign-in is missing, expired or revoked; the owner must connect again.</summary>
public sealed class DriveAuthException : InvalidOperationException
{
    public DriveAuthException(string message) : base(message)
    {
    }
}

/// <summary>Where cloud backups go. Implemented over the Google Drive REST API (only the hidden app data folder); a fake stands in for tests.</summary>
public interface IDriveStorage
{
    /// <summary>False when this build has no Google client id (the Connect button is disabled).</summary>
    bool IsConfigured { get; }

    bool IsConnected { get; }

    /// <summary>The Google account that is connected, for display; null when none.</summary>
    string? AccountEmail { get; }

    /// <summary>Signs in through the browser. <paramref name="openBrowser"/> opens the given address.</summary>
    Task ConnectAsync(Action<Uri> openBrowser, CancellationToken cancellationToken);

    /// <summary>Forgets the sign-in on this computer. Backups already on Drive stay.</summary>
    void Disconnect();

    Task<IReadOnlyList<DriveBackup>> ListAsync(CancellationToken cancellationToken);

    Task UploadAsync(string localPath, string name, string saltBase64, CancellationToken cancellationToken, IProgress<double>? progress = null);

    Task DownloadAsync(string id, string destinationPath, CancellationToken cancellationToken, IProgress<double>? progress = null);

    Task DeleteAsync(string id, CancellationToken cancellationToken);
}
