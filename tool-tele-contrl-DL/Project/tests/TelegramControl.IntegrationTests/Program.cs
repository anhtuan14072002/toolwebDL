using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Data.Sqlite;
using TelegramControl.Contracts;

var root = Path.GetFullPath(args.Length > 0 ? args[0] : ".");
var serverPath = Path.Combine(root, "src/TelegramControl.Server/bin/Release/net10.0/win-x64/TelegramControl.Server.exe");
var dataDir = Path.Combine(root, "test-results", DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6]);
Directory.CreateDirectory(dataDir);
const string address = "https://localhost:7343";
using var key = RSA.Create(2048);
var certificateRequest = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
var names = new SubjectAlternativeNameBuilder();
names.AddDnsName("localhost");
certificateRequest.CertificateExtensions.Add(names.Build());
using var certificate = certificateRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(1));
var certificatePath = Path.Combine(dataDir, "localhost.pfx");
var certificatePassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

bool ValidateCertificate(X509Certificate? presented, SslPolicyErrors errors) =>
    (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) == SslPolicyErrors.None &&
    presented is not null && certificate.RawData.AsSpan().SequenceEqual(presented.GetRawCertData());

HttpClientHandler HttpHandler() => new()
{
    ServerCertificateCustomValidationCallback = (_, cert, _, errors) => ValidateCertificate(cert, errors)
};
var output = new System.Text.StringBuilder();
Process? server = null;
var count = 0;
void Check(bool value, string name) { if (!value) throw new Exception("FAIL: " + name); count++; Console.WriteLine("  OK " + name); }
async Task StartServer()
{
    var info = new ProcessStartInfo(serverPath) { WorkingDirectory = Path.Combine(root, "src/TelegramControl.Server"), UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
    foreach (var arg in new[] { "--urls", address, "--DataDir", dataDir, "--Demo", "true" }) info.ArgumentList.Add(arg);
    info.Environment["Kestrel__Certificates__Default__Path"] = certificatePath;
    info.Environment["Kestrel__Certificates__Default__Password"] = certificatePassword;
    info.Environment["Logging__EventLog__LogLevel__Default"] = "None";
    server = Process.Start(info)!;
    server.OutputDataReceived += (_, e) => { lock (output) output.AppendLine(e.Data); }; server.ErrorDataReceived += (_, e) => { lock (output) output.AppendLine(e.Data); };
    server.BeginOutputReadLine(); server.BeginErrorReadLine();
    using var probe = new HttpClient(HttpHandler()) { Timeout = TimeSpan.FromSeconds(2) };
    for (var i = 0; i < 60; i++)
    {
        if (server.HasExited) throw new Exception("Server exited: " + output);
        try { using var response = await probe.GetAsync(address + "/health"); if (response.IsSuccessStatusCode) return; }
        catch (HttpRequestException) { } catch (TaskCanceledException) { }
        await Task.Delay(250);
    }
    throw new Exception("Server HTTPS not ready. " + output);
}
async Task StopServer() { if (server is { HasExited: false }) { server.Kill(true); await server.WaitForExitAsync(); } server?.Dispose(); }
HttpClient Client(string? token = null)
{
    var client = new HttpClient(HttpHandler()) { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(10) };
    if (token != null) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    return client;
}
async Task<T> Read<T>(HttpClient client, string path) => (await client.GetFromJsonAsync<T>(path))!;
async Task Expect(HttpClient client, HttpMethod method, string path, object? body, HttpStatusCode expected, string name)
{
    using var request = new HttpRequestMessage(method, path); if (body != null) request.Content = JsonContent.Create(body, body.GetType());
    using var response = await client.SendAsync(request);
    Check(response.StatusCode == expected, $"{name} [{(int)response.StatusCode}]");
    if (response.StatusCode != expected) throw new Exception(await response.Content.ReadAsStringAsync());
}
async Task<LoginResponse> Login(string username, string password)
{
    using var anon = Client(); using var response = await anon.PostAsJsonAsync("/api/auth/login", new LoginRequest(username, password));
    if (!response.IsSuccessStatusCode) throw new Exception($"Login {username}: {response.StatusCode}");
    return (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
}
try
{
    File.WriteAllBytes(certificatePath, certificate.Export(X509ContentType.Pfx, certificatePassword));
    await StartServer();
    using var anonymous = Client();
    await Expect(anonymous, HttpMethod.Get, "/api/reply-tasks", null, HttpStatusCode.Unauthorized, "anonymous denied");
    var adminLogin = await Login("admin", "DemoAdmin!2026"); using var admin = Client(adminLogin.Token);
    Check(adminLogin.User.MustChangePassword, "admin forced password change");
    await Expect(admin, HttpMethod.Get, "/api/admin/users", null, HttpStatusCode.Forbidden, "temporary password blocked");
    await Expect(admin, HttpMethod.Post, "/api/auth/password", new PasswordRequest("DemoAdmin!2026", "AdminChanged!2026"), HttpStatusCode.NoContent, "admin change password");
    var duongLogin = await Login("duong", "DemoStaff!2026"); using var duong = Client(duongLogin.Token);
    await Expect(duong, HttpMethod.Post, "/api/auth/password", new PasswordRequest("DemoStaff!2026", "DuongChanged!2026"), HttpStatusCode.NoContent, "staff change password");
    var me = await Read<UserDto>(duong, "/api/auth/me"); var original = me.Access;
    Check(!me.MustChangePassword, "password flag cleared");
    var tasks = await Read<TaskDto[]>(duong, "/api/reply-tasks");
    Check(tasks.Length == 1 && tasks.All(t => t.SourceId == 1), "source filtered list");
    var allTasks = await Read<TaskDto[]>(admin, "/api/reply-tasks"); var ownId = tasks[0].Id; var otherId = allTasks.First(t => t.SourceId == 2).Id;
    await Expect(duong, HttpMethod.Get, "/api/reply-tasks?sourceId=2", null, HttpStatusCode.Forbidden, "cross-source filter denied");
    foreach (var action in new[] { "resolve", "ignore", "assign", "snooze" })
    {
        object? body = action == "snooze" ? new SnoozeRequest(5) : action == "assign" ? new AssignRequest(me.Id) : null;
        await Expect(duong, HttpMethod.Post, $"/api/reply-tasks/{otherId}/{action}", body, HttpStatusCode.Forbidden, "cross-source " + action);
    }
    await Expect(duong, HttpMethod.Get, $"/api/reply-tasks/{otherId}/open-link", null, HttpStatusCode.Forbidden, "cross-source link denied");
    await Expect(duong, HttpMethod.Get, "/api/admin/users", null, HttpStatusCode.Forbidden, "admin API denied");
    await Expect(duong, HttpMethod.Put, $"/api/admin/users/{me.Id}/access", new AccessDto([1, 2, 3], Rights.All, []), HttpStatusCode.Forbidden, "self escalation denied");
    await Expect(admin, HttpMethod.Put, $"/api/admin/users/{me.Id}/access", new AccessDto([1], ["user.manage"], []), HttpStatusCode.BadRequest, "superadmin rights cannot delegate");
    await Expect(admin, HttpMethod.Put, $"/api/admin/users/{me.Id}/access", new { SourceIds = (int[]?)null, Permissions = Rights.Demo, Overrides = Array.Empty<OverrideDto>() }, HttpStatusCode.BadRequest, "malformed access rejected");
    await Expect(admin, HttpMethod.Post, "/api/admin/users", new { Username = (string?)null, DisplayName = "bad", Password = "ValidPassword2026" }, HttpStatusCode.BadRequest, "null username rejected");
    await Expect(duong, HttpMethod.Get, $"/api/reply-tasks/{ownId}/open-link", null, HttpStatusCode.BadRequest, "missing link clear error");
    await Expect(admin, HttpMethod.Put, $"/api/admin/reply-tasks/{ownId}/link", new LinkRequest("https://evil.com/"), HttpStatusCode.BadRequest, "arbitrary URL rejected");
    await Expect(admin, HttpMethod.Put, $"/api/admin/reply-tasks/{ownId}/link", new LinkRequest("https://t.me/c/123456789/12/456"), HttpStatusCode.NoContent, "manual private topic link stored");
    var link = await Read<LinkDto>(duong, $"/api/reply-tasks/{ownId}/open-link"); Check(link.Link.EndsWith("/12/456"), "exact manual link returned");
    Check((await Read<TaskDto[]>(duong, "/api/reply-tasks")).Single().Status == "in_progress", "open never means replied");
    await Expect(duong, HttpMethod.Post, $"/api/reply-tasks/{ownId}/snooze", new SnoozeRequest(0), HttpStatusCode.BadRequest, "invalid snooze denied");
    await Expect(duong, HttpMethod.Post, $"/api/reply-tasks/{ownId}/snooze", new SnoozeRequest(1), HttpStatusCode.NoContent, "snooze stored");
    Check((await Read<TaskDto[]>(duong, "/api/reply-tasks")).Single().SnoozedUntil > DateTime.UtcNow, "snooze deadline persisted");
    var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    await using var hub = new HubConnectionBuilder().WithUrl(address + "/hubs/notifications", o =>
    {
        o.AccessTokenProvider = () => Task.FromResult<string?>(duongLogin.Token);
        o.HttpMessageHandlerFactory = handler =>
        {
            ((HttpClientHandler)handler).ServerCertificateCustomValidationCallback =
                (_, cert, _, errors) => ValidateCertificate(cert, errors);
            return handler;
        };
        o.WebSocketConfiguration = options => options.RemoteCertificateValidationCallback =
            (_, cert, _, errors) => ValidateCertificate(cert, errors);
    }).Build();
    hub.On("Changed", () => changed.TrySetResult()); await hub.StartAsync();
    var grant = original with { SourceIds = [1, 3] };
    await Expect(admin, HttpMethod.Put, $"/api/admin/users/{me.Id}/access", grant, HttpStatusCode.OK, "grant second source");
    await changed.Task.WaitAsync(TimeSpan.FromSeconds(5)); Check(changed.Task.IsCompletedSuccessfully, "SignalR invalidation delivered");
    Check((await Read<TaskDto[]>(duong, "/api/reply-tasks")).Any(t => t.SourceId == 3), "grant visible next request");
    await Expect(admin, HttpMethod.Put, $"/api/admin/users/{me.Id}/access", grant with { Overrides = [new OverrideDto(1, "ai.resolve", false)] }, HttpStatusCode.OK, "deny override stored");
    await Expect(duong, HttpMethod.Post, $"/api/reply-tasks/{ownId}/resolve", null, HttpStatusCode.Forbidden, "deny override enforced");
    await Expect(admin, HttpMethod.Put, $"/api/admin/users/{me.Id}/access", original with { SourceIds = [] }, HttpStatusCode.OK, "revoke all sources");
    Check((await Read<TaskDto[]>(duong, "/api/reply-tasks")).Length == 0, "revocation removes list data");
    await Expect(duong, HttpMethod.Post, $"/api/reply-tasks/{ownId}/resolve", null, HttpStatusCode.Forbidden, "revocation blocks next request");
    await Expect(admin, HttpMethod.Put, $"/api/admin/users/{me.Id}/access", original, HttpStatusCode.OK, "restore source");
    await Expect(admin, HttpMethod.Post, "/api/admin/reply-tasks", new CreateTaskRequest(1, "Khách DEMO realtime", "Topic DEMO", "Tin thử qua API", null), HttpStatusCode.OK, "create task for authorized source");
    Check((await Read<TaskDto[]>(duong, "/api/reply-tasks")).Length == 2, "new task appears through API");
    await Expect(admin, HttpMethod.Post, "/api/admin/reply-tasks", new CreateTaskRequest(999, "bad", "bad", "bad", null), HttpStatusCode.BadRequest, "unknown source rejected");
    await hub.StopAsync();
    await StopServer(); await StartServer();
    var afterRestart = (await Read<TaskDto[]>(duong, "/api/reply-tasks")).Single(t => t.Id == ownId);
    Check(afterRestart.Status == "snoozed", "restart retains task state + session");
    // Controlled test fixture: bring this persisted deadline forward without waiting a minute.
    await using (var db = new SqliteConnection($"Data Source={Path.Combine(dataDir, "telegram-control.db")}"))
    {
        await db.OpenAsync(); using var command = db.CreateCommand(); command.CommandText = "UPDATE Tasks SET SnoozedUntil=$at WHERE Id=$id";
        command.Parameters.AddWithValue("$at", DateTime.UtcNow.AddMinutes(-1)); command.Parameters.AddWithValue("$id", ownId); await command.ExecuteNonQueryAsync();
    }
    for (var i = 0; i < 30; i++) { if ((await Read<TaskDto[]>(duong, "/api/reply-tasks")).Single(t => t.Id == ownId).Status == "new") break; await Task.Delay(250); }
    Check((await Read<TaskDto[]>(duong, "/api/reply-tasks")).Single(t => t.Id == ownId).Status == "new", "worker wakes persisted due snooze");
    await Expect(duong, HttpMethod.Post, $"/api/reply-tasks/{ownId}/resolve", null, HttpStatusCode.NoContent, "Done persists");
    await Expect(duong, HttpMethod.Post, $"/api/reply-tasks/{ownId}/snooze", new SnoozeRequest(1), HttpStatusCode.Conflict, "cannot snooze resolved task");
    await Expect(admin, HttpMethod.Post, "/api/admin/users", new CreateUserRequest("tester", "Nhân viên test", "TesterStart!2026"), HttpStatusCode.OK, "create employee");
    var tester = (await Read<UserDto[]>(admin, "/api/admin/users")).Single(u => u.Username == "tester");
    var testerLogin = await Login("tester", "TesterStart!2026"); using var testerClient = Client(testerLogin.Token);
    await Expect(testerClient, HttpMethod.Get, "/api/reply-tasks", null, HttpStatusCode.Forbidden, "new employee must change password");
    await Expect(testerClient, HttpMethod.Post, "/api/auth/password", new PasswordRequest("TesterStart!2026", "TesterChanged!2026"), HttpStatusCode.NoContent, "new employee change password");
    Check((await Read<TaskDto[]>(testerClient, "/api/reply-tasks")).Length == 0, "new employee has no access");
    await Expect(admin, HttpMethod.Patch, $"/api/admin/users/{tester.Id}", new UpdateUserRequest("Đã khóa", true), HttpStatusCode.NoContent, "lock employee");
    await Expect(testerClient, HttpMethod.Get, "/api/auth/me", null, HttpStatusCode.Unauthorized, "lock revokes existing session");
    await Expect(admin, HttpMethod.Patch, $"/api/admin/users/{tester.Id}", new UpdateUserRequest("Đã mở", false), HttpStatusCode.NoContent, "unlock employee");
    await Expect(testerClient, HttpMethod.Get, "/api/auth/me", null, HttpStatusCode.Unauthorized, "unlock does not revive revoked session");
    await Expect(admin, HttpMethod.Post, $"/api/admin/users/{tester.Id}/reset-password", new ResetPasswordRequest("TesterReset!2026"), HttpStatusCode.NoContent, "reset employee password");
    Check((await Login("tester", "TesterReset!2026")).User.MustChangePassword, "reset forces password change");
    await Expect(admin, HttpMethod.Post, $"/api/admin/users/{me.Id}/revoke-sessions", null, HttpStatusCode.NoContent, "revoke sessions");
    await Expect(duong, HttpMethod.Get, "/api/auth/me", null, HttpStatusCode.Unauthorized, "revoked bearer fails");
    var logs = await Read<AuditDto[]>(admin, "/api/admin/audit");
    Check(logs.Any(a => a.Action == "user.access" && a.Detail.Contains("→")), "audit includes before/after permissions");
    Check(logs.Any(a => a.Action == "task.reminder") && logs.Any(a => a.Action == "ai.resolve"), "task events audited");
    Check(!JsonSerializer.Serialize(logs).Contains("TesterReset!2026"), "audit excludes passwords");
    Check((await Read<HealthDto>(admin, "/api/admin/health")).Telegram.Contains("Chưa kết nối"), "integrations honestly offline");
    await Expect(admin, HttpMethod.Post, "/api/auth/logout", null, HttpStatusCode.NoContent, "logout");
    await Expect(admin, HttpMethod.Get, "/api/auth/me", null, HttpStatusCode.Unauthorized, "logout revokes token");
    Console.WriteLine($"PASS: {count} integration checks; database: {dataDir}");
}
finally
{
    await StopServer();
    File.Delete(certificatePath);
    await File.WriteAllTextAsync(Path.Combine(dataDir, "server.log"), output.ToString());
}
