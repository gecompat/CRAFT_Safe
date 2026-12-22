using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using static Safe.Probe.Program;

namespace Safe.Probe;

internal sealed class ProbeApi(HttpClient http, string clientToken, string adminToken) : IDisposable
{
    internal static ProbeApi FromEnvironment()
    {
        Require(Environment.GetEnvironmentVariable("SAFE_SYNTHETIC_ONLY") == "1");
        string clientToken = ReadToken("SAFE_TEST_TOKEN");
        string adminToken = ReadToken("SAFE_TEST_ADMIN_TOKEN");
        Require(clientToken != adminToken);

        var url = new Uri(Environment.GetEnvironmentVariable("SAFE_TEST_BASE_URL") ?? "", UriKind.Absolute);
        Require(url.Scheme == "http" && url.Host == "safe-service" && url.Port == 8080);
        Require(url.UserInfo.Length == 0 && url.AbsolutePath == "/" && url.Query.Length == 0 && url.Fragment.Length == 0);

        var http = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false
        })
        {
            BaseAddress = url,
            Timeout = TimeSpan.FromSeconds(15),
            MaxResponseContentBufferSize = 1024 * 1024
        };
        return new ProbeApi(http, clientToken, adminToken);
    }

    private static string ReadToken(string variable)
    {
        string token = Environment.GetEnvironmentVariable(variable) ?? "";
        Require(token.Length is >= 32 and <= 256 && token.All(static value => char.IsAsciiLetterOrDigit(value) || value is '-' or '_' or '+' or '/' or '='));
        return token;
    }

    public Task ReadyAsync() =>
        ExpectAsync(HttpMethod.Get, "health/ready", HttpStatusCode.OK, Role.None);

    public Task AdmitAsync(Guid device) =>
        ExpectAsync(HttpMethod.Post, $"v1/devices/{device}/admit", HttpStatusCode.NoContent, Role.Admin);

    public Task RevokeAsync(Guid device) =>
        ExpectAsync(HttpMethod.Post, $"v1/devices/{device}/revoke", HttpStatusCode.NoContent, Role.Admin);

    public Task WitnessAsync(bool available) =>
        ExpectAsync(HttpMethod.Post, "v1/witness/available", HttpStatusCode.NoContent, Role.Admin, body: new { available });

    public Task<RevisionResult> PutAsync(Guid device, Guid record, PutOperation operation) =>
        ReadAsync<RevisionResult>(HttpMethod.Put, $"v1/records/{record}", Role.Client, device, operation);

    public Task RejectPutAsync(Guid device, Guid record, PutOperation operation, HttpStatusCode status, Role role = Role.Client) =>
        ExpectAsync(HttpMethod.Put, $"v1/records/{record}", status, role, device, operation);

    public Task DeleteAsync(Guid device, Guid record, int expectedRevision) =>
        ExpectAsync(HttpMethod.Delete,
            FormattableString.Invariant($"v1/records/{record}?expectedRevision={expectedRevision}"),
            HttpStatusCode.NoContent, Role.Client, device);

    public async Task<Guid> RequestAsync(Guid device, Guid record, bool restored = false)
    {
        var request = await ReadAsync<RequestResult>(HttpMethod.Post, $"v1/records/{record}/request", Role.Client, device, new { restored });
        Require(request.RequestId != Guid.Empty);
        return request.RequestId;
    }

    public Task RejectRequestAsync(Guid device, Guid record, HttpStatusCode status, bool restored = false) =>
        ExpectAsync(HttpMethod.Post, $"v1/records/{record}/request", status, Role.Client, device, new { restored });

    public Task ApproveAsync(Guid device, Guid request, HttpStatusCode status = HttpStatusCode.NoContent) =>
        ExpectAsync(HttpMethod.Post, $"v1/requests/{request}/approve", status, Role.Client, device);

    public Task<EntryResult> ConsumeAsync(Guid device, Guid request) =>
        ReadAsync<EntryResult>(HttpMethod.Post, $"v1/requests/{request}/consume", Role.Client, device);

    public Task RejectConsumeAsync(Guid device, Guid request, HttpStatusCode status) =>
        ExpectAsync(HttpMethod.Post, $"v1/requests/{request}/consume", status, Role.Client, device);

    public Task<Backup> BackupAsync() => ReadAsync<Backup>(HttpMethod.Get, "v1/backup", Role.Admin);

    public Task RejectBackupAsync() =>
        ExpectAsync(HttpMethod.Get, "v1/backup", HttpStatusCode.Unauthorized, Role.Client);

    public Task RestoreAsync(Backup backup, HttpStatusCode status = HttpStatusCode.NoContent) =>
        ExpectAsync(HttpMethod.Post, "v1/restore", status, Role.Admin, body: backup);

    public void Dispose() => http.Dispose();

    private async Task<T> ReadAsync<T>(HttpMethod method, string path, Role role, Guid? device = null, object? body = null) where T : class
    {
        using HttpResponseMessage response = await SendAsync(method, path, role, device, body);
        Require(response.StatusCode == HttpStatusCode.OK);
        return await response.Content.ReadFromJsonAsync<T>() ?? throw new InvalidOperationException();
    }

    private async Task ExpectAsync(HttpMethod method, string path, HttpStatusCode status, Role role, Guid? device = null, object? body = null)
    {
        using HttpResponseMessage response = await SendAsync(method, path, role, device, body);
        Require(response.StatusCode == status);
        if (status is HttpStatusCode.NoContent or HttpStatusCode.Conflict or HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
        {
            Require((await response.Content.ReadAsByteArrayAsync()).Length == 0);
        }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, Role role, Guid? device, object? body)
    {
        using var request = new HttpRequestMessage(method, path);
        if (role != Role.None)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", role == Role.Admin ? adminToken : clientToken);
        }
        if (device.HasValue)
        {
            request.Headers.Add("X-Safe-Device", device.Value.ToString());
        }
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await http.SendAsync(request);
    }

    internal enum Role { None, Client, Admin }
}

internal sealed record PutOperation(Guid OperationId, int ExpectedRevision, string Ciphertext);

internal sealed record RevisionResult([property: JsonRequired] int Revision);

internal sealed record RequestResult([property: JsonRequired] Guid RequestId);

internal sealed record EntryResult([property: JsonRequired] int Revision, [property: JsonRequired] string Ciphertext);

internal sealed record BackupEntry(
    [property: JsonRequired] Guid Id,
    [property: JsonRequired] int Revision,
    [property: JsonRequired] string Ciphertext);

internal sealed record Backup([property: JsonRequired] BackupEntry[] Entries);
