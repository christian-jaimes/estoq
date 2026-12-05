using System.Text.Json;

namespace Estoq.Infrastructure.Backup;

/// <summary>
/// The Google OAuth client of the build. Never stored in the repository: it is read from the environment (<c>ESTOQ_GOOGLE_CLIENT_ID</c> and
/// <c>ESTOQ_GOOGLE_CLIENT_SECRET</c>) or from <c>google-oauth.json</c> beside the app or in the data folder (ignored by git; see
/// <c>google-oauth.template.json</c>). Without a client id the Connect button is disabled and says so. Release builds get the file from CI.
/// A desktop client's "secret" is not confidential (Google's own guidance), which is why PKCE protects the sign-in; it is still kept out of git.
/// </summary>
public sealed record GoogleOAuthConfig(string ClientId, string ClientSecret)
{
    public const string FileName = "google-oauth.json";

    public static GoogleOAuthConfig None { get; } = new(string.Empty, string.Empty);

    public bool IsConfigured => ClientId.Length > 0;

    public static GoogleOAuthConfig Load(IEnumerable<string> folders)
    {
        ArgumentNullException.ThrowIfNull(folders);
        var id = Environment.GetEnvironmentVariable("ESTOQ_GOOGLE_CLIENT_ID")?.Trim() ?? string.Empty;
        var secret = Environment.GetEnvironmentVariable("ESTOQ_GOOGLE_CLIENT_SECRET")?.Trim() ?? string.Empty;
        if (id.Length > 0)
        {
            return new GoogleOAuthConfig(id, secret);
        }

        foreach (var folder in folders)
        {
            var path = Path.Combine(folder, FileName);
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(path));
                var root = document.RootElement;
                var fileId = root.TryGetProperty("clientId", out var a) ? a.GetString()?.Trim() ?? string.Empty : string.Empty;
                var fileSecret = root.TryGetProperty("clientSecret", out var b) ? b.GetString()?.Trim() ?? string.Empty : string.Empty;
                if (fileId.Length > 0)
                {
                    return new GoogleOAuthConfig(fileId, fileSecret);
                }
            }
            catch (JsonException)
            {
                // A broken file counts as not configured.
            }
            catch (IOException)
            {
            }
        }

        return None;
    }
}
