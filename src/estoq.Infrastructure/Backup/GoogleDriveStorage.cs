using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Estoq.Core.Catalog;
using Estoq.Infrastructure.Catalog;

namespace Estoq.Infrastructure.Backup;

/// <summary>
/// Google Drive over its REST API. Backups use only the hidden app data folder (<c>drive.appdata</c>). The optional product catalog (CPT61) adds
/// <c>drive.file</c>, asked only when the owner turns the catalog on: estoq then sees only the files and folders it created itself, never any other file of the owner.
/// Sign-in is the installed-app flow: the default browser opens Google's page, which returns to a loopback address on this computer; PKCE protects
/// the code. Only the refresh token is kept (DPAPI). Nothing is logged and no token is ever shown.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class GoogleDriveStorage : IDriveStorage, ICatalogDriveStorage
{
    private const string AuthorizeUrl = "https://accounts.google.com/o/oauth2/v2/auth";
    private const string TokenUrl = "https://oauth2.googleapis.com/token";
    private const string FilesUrl = "https://www.googleapis.com/drive/v3/files";
    private const string UploadUrl = "https://www.googleapis.com/upload/drive/v3/files?uploadType=resumable";
    private const string Scope = "https://www.googleapis.com/auth/drive.appdata openid email";
    private const string CatalogScope = "https://www.googleapis.com/auth/drive.appdata https://www.googleapis.com/auth/drive.file openid email";
    private const string CatalogScopeName = "auth/drive.file";
    private const string FolderMime = "application/vnd.google-apps.folder";
    private const string UploadFilesUrl = "https://www.googleapis.com/upload/drive/v3/files";
    private const string SaltProperty = "salt";

    private readonly HttpClient _http;
    private readonly GoogleOAuthConfig _config;
    private readonly DriveTokenStore _tokens;
    private readonly Lock _gate = new();
    private string? _accessToken;
    private DateTime _accessExpiresUtc;
    private string? _email;

    public GoogleDriveStorage(HttpClient http, GoogleOAuthConfig config, DriveTokenStore tokens)
    {
        _http = http;
        _config = config;
        _tokens = tokens;
        _email = tokens.Load()?.Email;
    }

    public bool IsConfigured => _config.IsConfigured;

    public bool IsConnected => _tokens.Exists;

    public string? AccountEmail => IsConnected ? _email : null;

    public bool HasCatalogAccess => IsConnected && _tokens.CatalogGranted;

    public Task ConnectAsync(Action<Uri> openBrowser, CancellationToken cancellationToken) => SignInAsync(openBrowser, Scope, cancellationToken);

    public Task GrantCatalogAccessAsync(Action<Uri> openBrowser, CancellationToken cancellationToken) => SignInAsync(openBrowser, CatalogScope, cancellationToken);

    private async Task SignInAsync(Action<Uri> openBrowser, string scope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(openBrowser);
        if (!IsConfigured)
        {
            throw new DriveAuthException("This build has no Google client id.");
        }

        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = Base64Url(RandomNumberGenerator.GetBytes(16));

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var redirect = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
        var url = AuthorizeUrl + "?" + Query(
            ("client_id", _config.ClientId),
            ("redirect_uri", redirect),
            ("response_type", "code"),
            ("scope", scope),
            ("code_challenge", challenge),
            ("code_challenge_method", "S256"),
            ("state", state),
            ("access_type", "offline"),
            ("prompt", "consent"));
        openBrowser(new Uri(url));

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        var code = await WaitForCodeAsync(listener, state, timeout.Token);

        var form = new List<KeyValuePair<string, string>>
        {
            new("code", code),
            new("client_id", _config.ClientId),
            new("redirect_uri", redirect),
            new("grant_type", "authorization_code"),
            new("code_verifier", verifier),
        };
        if (_config.ClientSecret.Length > 0)
        {
            form.Add(new("client_secret", _config.ClientSecret));
        }

        var token = await PostTokenAsync(form, cancellationToken);
        var refresh = token["refresh_token"]?.GetValue<string>();
        if (string.IsNullOrEmpty(refresh))
        {
            throw new DriveAuthException("Google did not return a refresh token.");
        }

        _email = EmailFromIdToken(token["id_token"]?.GetValue<string>());
        _tokens.Save(refresh, _email, token["scope"]?.GetValue<string>()?.Contains(CatalogScopeName, StringComparison.Ordinal) == true);
        Remember(token);
    }

    public void Disconnect()
    {
        lock (_gate)
        {
            _tokens.Delete();
            _accessToken = null;
            _email = null;
        }
    }

    public async Task<IReadOnlyList<DriveBackup>> ListAsync(CancellationToken cancellationToken)
    {
        var result = new List<DriveBackup>();
        string? page = null;
        do
        {
            var query = Query(
                ("spaces", "appDataFolder"),
                ("pageSize", "100"),
                ("q", "trashed = false"),
                ("fields", "nextPageToken,files(id,name,size,createdTime,appProperties)"),
                ("pageToken", page));
            using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, FilesUrl + "?" + query), cancellationToken);
            var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken))!;
            foreach (var file in json["files"]?.AsArray() ?? [])
            {
                var name = file!["name"]!.GetValue<string>();
                var created = DateTime.Parse(file["createdTime"]!.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
                var size = long.TryParse(file["size"]?.GetValue<string>(), CultureInfo.InvariantCulture, out var bytes) ? bytes : 0;
                var salt = file["appProperties"]?[SaltProperty]?.GetValue<string>();
                result.Add(new DriveBackup(file["id"]!.GetValue<string>(), name, created, size, salt));
            }

            page = json["nextPageToken"]?.GetValue<string>();
        }
        while (page is not null);

        return result;
    }

    public async Task UploadAsync(string localPath, string name, string saltBase64, CancellationToken cancellationToken, IProgress<double>? progress = null)
    {
        var length = new FileInfo(localPath).Length;
        var metadata = new JsonObject
        {
            ["name"] = name,
            ["parents"] = new JsonArray("appDataFolder"),
            ["appProperties"] = new JsonObject { [SaltProperty] = saltBase64 },
        }.ToJsonString();

        using var start = await SendAsync(() =>
        {
            var request = new HttpRequestMessage(HttpMethod.Post, UploadUrl) { Content = new StringContent(metadata, Encoding.UTF8, "application/json") };
            request.Headers.Add("X-Upload-Content-Type", "application/octet-stream");
            request.Headers.Add("X-Upload-Content-Length", length.ToString(CultureInfo.InvariantCulture));
            return request;
        }, cancellationToken);
        var location = start.Headers.Location ?? throw new DriveUnavailableException("Google Drive did not start the upload.");

        using var upload = await SendAsync(() =>
        {
            // A fresh stream per attempt: the request owns and disposes it.
            var content = new StreamContent(new ProgressStream(File.OpenRead(localPath), progress));
            content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            content.Headers.ContentLength = length;
            return new HttpRequestMessage(HttpMethod.Put, location) { Content = content };
        }, cancellationToken);
    }

    public async Task DownloadAsync(string id, string destinationPath, CancellationToken cancellationToken, IProgress<double>? progress = null)
    {
        using var response = await SendAsync(
            () => new HttpRequestMessage(HttpMethod.Get, $"{FilesUrl}/{Uri.EscapeDataString(id)}?alt=media"), cancellationToken, HttpCompletionOption.ResponseHeadersRead);
        var total = response.Content.Headers.ContentLength;
        await using var file = File.Create(destinationPath);
        if (progress is null || total is not > 0)
        {
            await response.Content.CopyToAsync(file, cancellationToken);
            return;
        }

        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
        var buffer = new byte[1 << 20];
        long done = 0;
        int read;
        while ((read = await body.ReadAsync(buffer, cancellationToken)) > 0)
        {
            await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            done += read;
            progress.Report((double)done / total.Value);
        }
    }

    public async Task DeleteAsync(string id, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
            () => new HttpRequestMessage(HttpMethod.Delete, $"{FilesUrl}/{Uri.EscapeDataString(id)}"), cancellationToken);
    }

    // Product catalog (CPT61): visible folders and files created by the app, found again through private properties. ---------------------------------

    private const string CatalogMarker = "estoq";
    private const string CatalogValue = "catalog";
    private const string KeyProperty = "key";
    private const string FingerprintProperty = "fp";

    public async Task<IReadOnlyList<CatalogRemote>> ListCatalogAsync(CancellationToken cancellationToken)
    {
        var result = new List<CatalogRemote>();
        string? page = null;
        do
        {
            var query = Query(
                ("spaces", "drive"),
                ("pageSize", "1000"),
                ("q", $"appProperties has {{ key='{CatalogMarker}' and value='{CatalogValue}' }} and trashed = false"),
                ("fields", "nextPageToken,files(id,name,parents,appProperties)"),
                ("pageToken", page));
            using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, FilesUrl + "?" + query), cancellationToken);
            var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken))!;
            foreach (var file in json["files"]?.AsArray() ?? [])
            {
                var key = file!["appProperties"]?[KeyProperty]?.GetValue<string>();
                if (string.IsNullOrEmpty(key))
                {
                    continue;
                }

                result.Add(new CatalogRemote(
                    file["id"]!.GetValue<string>(),
                    key,
                    file["parents"]?.AsArray().FirstOrDefault()?.GetValue<string>(),
                    file["name"]!.GetValue<string>(),
                    file["appProperties"]?[FingerprintProperty]?.GetValue<string>() ?? string.Empty));
            }

            page = json["nextPageToken"]?.GetValue<string>();
        }
        while (page is not null);

        return result;
    }

    public async Task<string> CreateCatalogFolderAsync(string name, string? parentId, string key, CancellationToken cancellationToken)
    {
        var metadata = CatalogMetadata(name, key, string.Empty, parentId, FolderMime).ToJsonString();
        using var response = await SendAsync(
            () => new HttpRequestMessage(HttpMethod.Post, FilesUrl + "?fields=id") { Content = new StringContent(metadata, Encoding.UTF8, "application/json") }, cancellationToken);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken))!["id"]!.GetValue<string>();
    }

    public async Task<string> CreateCatalogFileAsync(string name, string parentId, string key, CatalogContent content, CancellationToken cancellationToken)
    {
        var metadata = CatalogMetadata(name, key, content.Fingerprint, parentId, content.MimeType).ToJsonString();
        using var response = await SendAsync(
            () => new HttpRequestMessage(HttpMethod.Post, UploadFilesUrl + "?uploadType=multipart&fields=id") { Content = Multipart(metadata, content) }, cancellationToken);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken))!["id"]!.GetValue<string>();
    }

    public async Task UpdateCatalogItemAsync(string id, string? newName, string? addParentId, string? removeParentId, CatalogContent? content, CancellationToken cancellationToken)
    {
        var metadata = new JsonObject();
        if (newName is not null)
        {
            metadata["name"] = newName;
        }

        if (content is not null)
        {
            metadata["appProperties"] = new JsonObject { [FingerprintProperty] = content.Fingerprint };
        }

        var move = addParentId is null ? string.Empty : "&addParents=" + Uri.EscapeDataString(addParentId) + (removeParentId is null ? string.Empty : "&removeParents=" + Uri.EscapeDataString(removeParentId));
        var json = metadata.ToJsonString();
        var escaped = Uri.EscapeDataString(id);
        using var response = content is null
            ? await SendAsync(() => new HttpRequestMessage(HttpMethod.Patch, $"{FilesUrl}/{escaped}?fields=id{move}") { Content = new StringContent(json, Encoding.UTF8, "application/json") }, cancellationToken)
            : await SendAsync(() => new HttpRequestMessage(HttpMethod.Patch, $"{UploadFilesUrl}/{escaped}?uploadType=multipart&fields=id{move}") { Content = Multipart(json, content) }, cancellationToken);
    }

    public async Task DeleteCatalogItemAsync(string id, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
            () => new HttpRequestMessage(HttpMethod.Delete, $"{FilesUrl}/{Uri.EscapeDataString(id)}"), cancellationToken);
    }

    private static JsonObject CatalogMetadata(string name, string key, string fingerprint, string? parentId, string mimeType)
    {
        var metadata = new JsonObject
        {
            ["name"] = name,
            ["mimeType"] = mimeType,
            ["appProperties"] = new JsonObject { [CatalogMarker] = CatalogValue, [KeyProperty] = key, [FingerprintProperty] = fingerprint },
        };
        if (parentId is not null)
        {
            metadata["parents"] = new JsonArray(parentId);
        }

        return metadata;
    }

    // multipart/related: the JSON metadata, then the bytes.
    private static MultipartContent Multipart(string metadataJson, CatalogContent content)
    {
        var multipart = new MultipartContent("related", "estoq-" + Guid.NewGuid().ToString("N"));
        multipart.Add(new StringContent(metadataJson, Encoding.UTF8, "application/json"));
        var media = new ByteArrayContent(content.Bytes);
        media.Headers.ContentType = new MediaTypeHeaderValue(content.MimeType);
        multipart.Add(media);
        return multipart;
    }

    // One request with the current access token; a 401 refreshes the token once and tries again.
    private async Task<HttpResponseMessage> SendAsync(
        Func<HttpRequestMessage> build, CancellationToken cancellationToken, HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead)
    {
        for (var attempt = 0; ; attempt++)
        {
            var token = await AccessTokenAsync(forceRefresh: attempt > 0, cancellationToken);
            using var request = build();
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            HttpResponseMessage response;
            try
            {
                response = await _http.SendAsync(request, completion, cancellationToken);
            }
            catch (HttpRequestException error)
            {
                throw new DriveUnavailableException("Google Drive could not be reached.", error);
            }
            catch (TaskCanceledException error) when (!cancellationToken.IsCancellationRequested)
            {
                throw new DriveUnavailableException("Google Drive did not answer in time.", error);
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
            {
                response.Dispose();
                continue;
            }

            if (response.IsSuccessStatusCode)
            {
                return response;
            }

            var status = response.StatusCode;
            response.Dispose();
            throw status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                ? new DriveAuthException("Google Drive refused the request. Connect again.")
                : new DriveUnavailableException($"Google Drive answered {(int)status}.");
        }
    }

    private async Task<string> AccessTokenAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!forceRefresh && _accessToken is not null && DateTime.UtcNow < _accessExpiresUtc)
            {
                return _accessToken;
            }
        }

        var stored = _tokens.Load() ?? throw new DriveAuthException("Google Drive is not connected.");
        var form = new List<KeyValuePair<string, string>>
        {
            new("client_id", _config.ClientId),
            new("grant_type", "refresh_token"),
            new("refresh_token", stored.RefreshToken),
        };
        if (_config.ClientSecret.Length > 0)
        {
            form.Add(new("client_secret", _config.ClientSecret));
        }

        var token = await PostTokenAsync(form, cancellationToken);
        Remember(token);
        return _accessToken!;
    }

    private void Remember(JsonNode token)
    {
        var seconds = token["expires_in"]?.GetValue<int>() ?? 3600;
        lock (_gate)
        {
            _accessToken = token["access_token"]!.GetValue<string>();
            _accessExpiresUtc = DateTime.UtcNow.AddSeconds(seconds - 60);
        }
    }

    private async Task<JsonNode> PostTokenAsync(List<KeyValuePair<string, string>> form, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _http.PostAsync(TokenUrl, new FormUrlEncodedContent(form), cancellationToken);
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return JsonNode.Parse(text)!;
            }

            if ((int)response.StatusCode is >= 400 and < 500)
            {
                // invalid_grant: the owner revoked access or the token expired. Forget it so the screen offers Connect again.
                if (text.Contains("invalid_grant", StringComparison.Ordinal))
                {
                    Disconnect();
                }

                throw new DriveAuthException("Google refused the sign-in.");
            }

            throw new DriveUnavailableException($"Google answered {(int)response.StatusCode}.");
        }
        catch (HttpRequestException error)
        {
            throw new DriveUnavailableException("Google could not be reached.", error);
        }
        catch (TaskCanceledException error) when (!cancellationToken.IsCancellationRequested)
        {
            throw new DriveUnavailableException("Google did not answer in time.", error);
        }
    }

    // Waits for the browser to come back to the loopback address; ignores stray requests (a favicon, a pre-connect).
    private static async Task<string> WaitForCodeAsync(TcpListener listener, string expectedState, CancellationToken cancellationToken)
    {
        while (true)
        {
            using var client = await listener.AcceptTcpClientAsync(cancellationToken);
            await using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, false, 4096, leaveOpen: true);
            var line = await reader.ReadLineAsync(cancellationToken) ?? string.Empty;
            var parts = line.Split(' ');
            var target = parts.Length > 1 ? parts[1] : string.Empty;
            var queryStart = target.IndexOf('?', StringComparison.Ordinal);
            var values = queryStart < 0 ? [] : ParseQuery(target[(queryStart + 1)..]);

            if (values.TryGetValue("error", out var error))
            {
                await RespondAsync(stream, "Sign-in was cancelled. You can close this window and return to estoq.", cancellationToken);
                throw new DriveAuthException($"Google sign-in was not completed ({error}).");
            }

            if (values.TryGetValue("code", out var code) && values.TryGetValue("state", out var state) && state == expectedState)
            {
                await RespondAsync(stream, "estoq is connected to Google Drive. You can close this window and return to estoq.", cancellationToken);
                return code;
            }

            await RespondAsync(stream, "Waiting for sign-in.", cancellationToken);
        }
    }

    private static async Task RespondAsync(Stream stream, string message, CancellationToken cancellationToken)
    {
        var html = $"<!doctype html><meta charset=\"utf-8\"><title>estoq</title><body style=\"font-family:Segoe UI,sans-serif;margin:3em\"><p>{WebUtility.HtmlEncode(message)}</p></body>";
        var body = Encoding.UTF8.GetBytes(html);
        var head = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(head, cancellationToken);
        await stream.WriteAsync(body, cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var index = pair.IndexOf('=', StringComparison.Ordinal);
            var key = Uri.UnescapeDataString(index < 0 ? pair : pair[..index]);
            var value = index < 0 ? string.Empty : Uri.UnescapeDataString(pair[(index + 1)..].Replace('+', ' '));
            values[key] = value;
        }

        return values;
    }

    private static string Query(params (string Key, string? Value)[] pairs) =>
        string.Join('&', pairs.Where(p => p.Value is not null).Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value!)}"));

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    // The id token comes straight from Google over TLS in exchange for the code, so its email is read for display without checking the signature.
    private static string? EmailFromIdToken(string? idToken)
    {
        var parts = idToken?.Split('.');
        if (parts is not { Length: 3 })
        {
            return null;
        }

        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=');
            using var document = JsonDocument.Parse(Convert.FromBase64String(payload));
            return document.RootElement.TryGetProperty("email", out var email) ? email.GetString() : null;
        }
        catch (Exception error) when (error is FormatException or JsonException)
        {
            return null;
        }
    }
}
