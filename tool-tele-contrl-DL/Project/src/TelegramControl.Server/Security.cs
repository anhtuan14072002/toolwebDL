using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace TelegramControl.Server;

public static class Tokens
{
    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
public class SessionAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, AppDb db)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.Ordinal)) return AuthenticateResult.NoResult();
        var hash = Tokens.Hash(header[7..]);
        var session = await db.Sessions.AsNoTracking().SingleOrDefaultAsync(x => x.Hash == hash && x.ExpiresAt > DateTime.UtcNow);
        var user = session == null ? null : await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == session.UserId);
        if (user == null || user.Locked) return AuthenticateResult.Fail("Phiên không hợp lệ hoặc tài khoản bị khóa.");
        Context.Items["user"] = user;
        Context.Items["session"] = hash;
        var claims = new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()), new Claim(ClaimTypes.Name, user.Username),
            new Claim(ClaimTypes.Expiration, session!.ExpiresAt.ToString("O")) };
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name)), Scheme.Name));
    }
}
[Authorize]
public class NotificationsHub : Hub
{
    public override Task OnConnectedAsync()
    {
        var user = (User)Context.GetHttpContext()!.Items["user"]!;
        if (user.MustChangePassword) { Context.Abort(); return Task.CompletedTask; }
        return base.OnConnectedAsync();
    }
}
public class Changes(IHubContext<NotificationsHub> hub, AppDb db)
{
    public async Task User(int id)
    {
        // Invalidation only: no customer content or permissions travel on an existing socket.
        await hub.Clients.User(id.ToString()).SendAsync("Changed");
    }
    public async Task Source(int sourceId)
    {
        var now = DateTime.UtcNow;
        var ids = await db.Sessions.Where(s => s.ExpiresAt > now).Select(s => s.UserId).Distinct().ToArrayAsync();
        var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id) && !u.Locked && !u.MustChangePassword).ToArrayAsync();
        foreach (var user in users)
            if (user.Dto().Can(sourceId, "ai.notification.view")) await User(user.Id);
    }
}
public class ReminderWorker(IServiceScopeFactory scopes, ILogger<ReminderWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<AppDb>();
                    var now = DateTime.UtcNow;
                    var due = await db.Tasks.Where(t => t.Status == "snoozed" && t.SnoozedUntil <= now).ToArrayAsync(stoppingToken);
                    foreach (var task in due)
                    {
                        // Conditional update prevents a concurrent Done from being overwritten by this timer.
                        var changed = await db.Tasks.Where(t => t.Id == task.Id && t.Status == "snoozed" && t.SnoozedUntil <= now)
                            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, "new").SetProperty(t => t.SnoozedUntil, (DateTime?)null), stoppingToken);
                        if (changed == 0) continue;
                        db.Audits.Add(new Audit { Actor = "worker", Action = "task.reminder", Target = task.Id.ToString(), Detail = "snoozed → new", Device = "server" });
                        await db.SaveChangesAsync(stoppingToken);
                        await scope.ServiceProvider.GetRequiredService<Changes>().Source(task.SourceId);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogError(ex, "Reminder worker iteration failed; retrying next tick"); }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
