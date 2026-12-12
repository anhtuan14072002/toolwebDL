using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using TelegramControl.Contracts;

namespace TelegramControl.Desktop;

public sealed class Api : IDisposable
{
    private readonly HttpClient http;
    public string? Token { get; private set; }
    public string Address { get; }
    public Api(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != "https") throw new ArgumentException("Server phải dùng HTTPS.");
        Address = address.TrimEnd('/');
        http = new HttpClient { BaseAddress = new Uri(Address), Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("TelegramControl-Windows/1.0");
    }
    public async Task<LoginResponse> Login(string user, string password)
    {
        var result = await Send<LoginResponse>(HttpMethod.Post, "/api/auth/login", new LoginRequest(user, password));
        Token = result.Token;
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        return result;
    }
    public Task<T> Get<T>(string path) => Send<T>(HttpMethod.Get, path);
    public async Task Send(HttpMethod method, string path, object? body = null) => await Send<JsonElement>(method, path, body);
    public async Task<T> Send<T>(HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body != null) request.Content = JsonContent.Create(body, body.GetType());
        using var response = await http.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            var message = response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => "Phiên hết hạn, sai mật khẩu hoặc tài khoản bị khóa. Hãy đăng nhập lại.",
                HttpStatusCode.Forbidden => "Bạn không có quyền thực hiện thao tác này.",
                (HttpStatusCode)429 => "Đăng nhập quá nhiều lần. Vui lòng đợi một phút.",
                _ => $"Server trả lỗi {(int)response.StatusCode}."
            };
            var content = await response.Content.ReadAsStringAsync();
            try { var error = JsonDocument.Parse(content); if (error.RootElement.TryGetProperty("message", out var m)) message = m.GetString() ?? message; }
            catch (JsonException) { }
            throw new ApiException(response.StatusCode, message);
        }
        if (response.StatusCode == HttpStatusCode.NoContent) return default!;
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
    public void Dispose() => http.Dispose();
}
public sealed class ApiException(HttpStatusCode status, string message) : Exception(message)
{
    public HttpStatusCode Status { get; } = status;
}
