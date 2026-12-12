using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TelegramControl.Contracts;
using TelegramControl.Server;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.AddJsonConsole();
builder.Host.UseWindowsService(o => o.ServiceName = "TelegramControl");
var dataDir = Path.GetFullPath(builder.Configuration["DataDir"] ?? Path.Combine(builder.Environment.ContentRootPath, "data"));
Directory.CreateDirectory(dataDir);
builder.Services.AddDbContext<AppDb>(o => o.UseSqlite($"Data Source={Path.Combine(dataDir, "telegram-control.db")};Default Timeout=10"));
builder.Services.AddSingleton<PasswordHasher<User>>();
builder.Services.AddAuthentication("session").AddScheme<AuthenticationSchemeOptions, SessionAuth>("session", _ => { });
builder.Services.AddAuthorization();
builder.Services.AddSignalR();
builder.Services.AddScoped<Changes>();
builder.Services.AddHostedService<ReminderWorker>();
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "local",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});
var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDb>();
    await db.Database.MigrateAsync();
    await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
    if (builder.Configuration.GetValue<bool>("Demo") && !await db.Users.AnyAsync())
    {
        var hash = scope.ServiceProvider.GetRequiredService<PasswordHasher<User>>();
        db.Sources.AddRange(new Source { Id = 1, Name = "DƯƠNG" }, new Source { Id = 2, Name = "HIẾU" }, new Source { Id = 3, Name = "KIỀU" });
        var seedAdmin = new User { Username = "admin", DisplayName = "Super Admin DEMO", IsAdmin = true };
        seedAdmin.PasswordHash = hash.HashPassword(seedAdmin, "DemoAdmin!2026");
        db.Users.Add(seedAdmin);
        foreach (var (name, id) in new[] { ("duong", 1), ("hieu", 2), ("kieu", 3) })
        {
            var user = new User { Username = name, DisplayName = name.ToUpperInvariant(),
                AccessJson = JsonSerializer.Serialize(new AccessDto([id], Rights.Demo, [])) };
            user.PasswordHash = hash.HashPassword(user, "DemoStaff!2026");
            db.Users.Add(user);
            db.Tasks.Add(new ReplyTask { SourceId = id, Customer = $"Khách DEMO {id}", Topic = $"Hỗ trợ {name}",
                Preview = "Anh/chị kiểm tra giúp em yêu cầu này nhé. Đây là dữ liệu DEMO, chưa đọc từ Telegram." });
        }
        db.Audits.Add(new Audit { Actor = "setup", Action = "demo.seed", Target = "database", Detail = "DEMO M1", Device = "server" });
        await db.SaveChangesAsync();
    }
}
app.UseExceptionHandler(error => error.Run(async ctx =>
{
    ctx.Response.StatusCode = 500;
    await ctx.Response.WriteAsJsonAsync(new { message = "Lỗi server. Kiểm tra nhật ký; thao tác có thể chưa hoàn tất, hãy tải lại." });
}));
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.Use(async (ctx, next) =>
{
    if (ctx.Items["user"] is User { MustChangePassword: true } && ctx.Request.Path.StartsWithSegments("/api") &&
        ctx.Request.Path != "/api/auth/me" && ctx.Request.Path != "/api/auth/password" && ctx.Request.Path != "/api/auth/logout")
    { ctx.Response.StatusCode = 403; await ctx.Response.WriteAsJsonAsync(new { message = "Đổi mật khẩu tạm trước khi sử dụng." }); return; }
    await next();
});
app.MapGet("/health", () => Results.Ok(new { app = "TelegramControl", status = "ok", mode = "M1 - no live integrations" }));
app.MapPost("/api/auth/login", async (LoginRequest request, AppDb db, PasswordHasher<User> hasher, HttpContext ctx) =>
{
    if (string.IsNullOrWhiteSpace(request.Username) || request.Username.Length > 64 || request.Password == null || request.Password.Length > 256)
        return Results.BadRequest(new { message = "Tên đăng nhập hoặc mật khẩu không hợp lệ." });
    var name = request.Username.Trim().ToLowerInvariant();
    var user = await db.Users.SingleOrDefaultAsync(x => x.Username == name);
    if (user == null || user.Locked || user.LockoutUntil > DateTime.UtcNow) return Results.Unauthorized();
    if (hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password) == PasswordVerificationResult.Failed)
    {
        user.FailedLogins++;
        if (user.FailedLogins >= 5) { user.LockoutUntil = DateTime.UtcNow.AddMinutes(5); user.FailedLogins = 0; }
        Log(db, ctx, "auth.failed", user.Id.ToString());
        await db.SaveChangesAsync();
        return Results.Unauthorized();
    }
    user.FailedLogins = 0;
    user.LockoutUntil = null;
    var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    var expires = DateTime.UtcNow.AddHours(8);
    db.Sessions.Add(new Session { Hash = Tokens.Hash(token), UserId = user.Id, ExpiresAt = expires });
    Log(db, ctx, "auth.login", user.Id.ToString());
    await db.SaveChangesAsync();
    return Results.Ok(new LoginResponse(token, expires, user.Dto()));
}).RequireRateLimiting("login");
var api = app.MapGroup("/api").RequireAuthorization().AddEndpointFilter(async (context, next) =>
{
    foreach (var argument in context.Arguments)
    {
        var valid = argument switch
        {
            PasswordRequest r => r.CurrentPassword != null && r.NewPassword != null,
            CreateUserRequest r => r.Username != null && r.DisplayName != null && r.Password != null,
            AccessDto r => r.SourceIds != null && r.Permissions != null && r.Overrides != null && r.SourceIds.Length <= 1000 && r.Permissions.Length <= Rights.All.Length &&
                r.Overrides.Length <= 20000 && r.Overrides.All(o => o != null && o.Permission != null) && r.Permissions.All(p => p != null),
            CreateTaskRequest r => r.ChatId != 0 && r.MessageId is not <= 0 && r.TopicId is not <= 0 &&
                (r.PeerType == null || r.PeerType is "public_supergroup" or "private_supergroup" or "private_chat") && (r.Username == null || r.Username.Length <= 64),
            _ => true
        };
        if (!valid) return Bad("Dữ liệu request không hợp lệ.");
    }
    return await next(context);
});
api.MapGet("/auth/me", (HttpContext ctx) => Current(ctx).Dto());
api.MapPost("/auth/logout", async (HttpContext ctx, AppDb db, Changes changes) =>
{
    await db.Sessions.Where(s => s.Hash == (string)ctx.Items["session"]!).ExecuteDeleteAsync();
    Log(db, ctx, "auth.logout", Current(ctx).Id.ToString());
    await db.SaveChangesAsync();
    await changes.User(Current(ctx).Id);
    return Results.NoContent();
});
api.MapPost("/auth/password", async (PasswordRequest request, HttpContext ctx, AppDb db, PasswordHasher<User> hasher, Changes changes) =>
{
    var user = await db.Users.FindAsync(Current(ctx).Id);
    if (!PasswordValid(request.NewPassword) || request.NewPassword == request.CurrentPassword) return Bad("Mật khẩu mới cần 12–128 ký tự, có chữ hoa, thường và số; khác mật khẩu cũ.");
    if (hasher.VerifyHashedPassword(user!, user!.PasswordHash, request.CurrentPassword) == PasswordVerificationResult.Failed) return Results.Unauthorized();
    user.PasswordHash = hasher.HashPassword(user, request.NewPassword);
    user.MustChangePassword = false;
    await using var tx = await db.Database.BeginTransactionAsync();
    await db.Sessions.Where(s => s.UserId == user.Id && s.Hash != (string)ctx.Items["session"]!).ExecuteDeleteAsync();
    Log(db, ctx, "auth.password", user.Id.ToString());
    await db.SaveChangesAsync(); await tx.CommitAsync();
    await changes.User(user.Id);
    return Results.NoContent();
});
api.MapGet("/sources", async (HttpContext ctx, AppDb db) =>
{
    var user = Current(ctx).Dto();
    return await db.Sources.Where(s => user.IsAdmin || user.Access.SourceIds.Contains(s.Id)).Select(s => new SourceDto(s.Id, s.Name)).ToArrayAsync();
});
api.MapGet("/reply-tasks", async (HttpContext ctx, AppDb db, int? sourceId, string? status, int page = 1, int pageSize = 100) =>
{
    var user = Current(ctx).Dto();
    var ids = (await db.Sources.Select(s => s.Id).ToArrayAsync()).Where(id => user.Can(id, "ai.notification.view")).ToArray();
    if (sourceId.HasValue && !ids.Contains(sourceId.Value)) return Results.Forbid();
    if (page < 1 || pageSize is < 1 or > 200 || page > 100000) return Bad("Phân trang không hợp lệ.");
    var query = db.Tasks.AsNoTracking().Where(t => ids.Contains(t.SourceId));
    if (sourceId.HasValue) query = query.Where(t => t.SourceId == sourceId);
    if (!string.IsNullOrEmpty(status)) query = query.Where(t => t.Status == status);
    var tasks = await query.OrderByDescending(t => t.Id).Skip((page - 1) * pageSize).Take(pageSize).ToArrayAsync();
    var sources = await db.Sources.ToDictionaryAsync(s => s.Id, s => s.Name);
    return Results.Ok(tasks.Select(t => t.Dto(sources[t.SourceId])));
});
api.MapGet("/reply-tasks/{id:int}/open-link", async (int id, HttpContext ctx, AppDb db, Changes changes) =>
{
    var task = await db.Tasks.FindAsync(id);
    if (task == null) return Results.NotFound();
    if (!CanTask(ctx, task, "ai.message.open")) return Results.Forbid();
    if (!TelegramLinks.IsValid(task.Link)) return Bad("Chưa có link tin nhắn Telegram hợp lệ. Nhờ Admin gắn link thật.");
    // Opening is only in_progress, never a reply or a Done.
    await using var tx = await db.Database.BeginTransactionAsync();
    await db.Tasks.Where(t => t.Id == id && t.Status == "new").ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, "in_progress"));
    Log(db, ctx, "task.open", id.ToString());
    await db.SaveChangesAsync(); await tx.CommitAsync();
    await changes.Source(task.SourceId);
    return Results.Ok(new LinkDto(task.Link!));
});
api.MapPost("/reply-tasks/{id:int}/snooze", async (int id, SnoozeRequest request, HttpContext ctx, AppDb db, Changes changes) =>
{
    if (request.Minutes is < 1 or > 10080) return Bad("Nhắc sau từ 1 phút đến 7 ngày.");
    return await UpdateTask(id, "ai.snooze", "snoozed", request.Minutes, ctx, db, changes);
});
api.MapPost("/reply-tasks/{id:int}/resolve", (int id, HttpContext ctx, AppDb db, Changes changes) => UpdateTask(id, "ai.resolve", "done", null, ctx, db, changes));
api.MapPost("/reply-tasks/{id:int}/ignore", (int id, HttpContext ctx, AppDb db, Changes changes) => UpdateTask(id, "ai.ignore", "ignored", null, ctx, db, changes));
api.MapPost("/reply-tasks/{id:int}/assign", async (int id, AssignRequest request, HttpContext ctx, AppDb db, Changes changes) =>
{
    var task = await db.Tasks.FindAsync(id);
    if (task == null) return Results.NotFound();
    if (!CanTask(ctx, task, "ai.assign")) return Results.Forbid();
    if (request.UserId.HasValue)
    {
        var assignee = await db.Users.FindAsync(request.UserId.Value);
        if (assignee == null || assignee.Locked || !assignee.Dto().Can(task.SourceId, "ai.notification.view")) return Bad("Người nhận không có quyền xem nguồn.");
    }
    var before = task.AssignedTo;
    task.AssignedTo = request.UserId;
    Log(db, ctx, "task.assign", id.ToString(), $"{before} → {task.AssignedTo}");
    await db.SaveChangesAsync(); await changes.Source(task.SourceId);
    return Results.NoContent();
});
var admin = api.MapGroup("/admin").AddEndpointFilter(async (context, next) =>
    Current(context.HttpContext).IsAdmin ? await next(context) : Results.Forbid());
admin.MapGet("/users", async (AppDb db) => (await db.Users.AsNoTracking().OrderBy(u => u.Id).ToArrayAsync()).Select(u => u.Dto()));
admin.MapPost("/users", async (CreateUserRequest request, AppDb db, PasswordHasher<User> hasher, HttpContext ctx) =>
{
    var name = request.Username.Trim().ToLowerInvariant();
    if (name.Length is < 3 or > 40 || !name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-') ||
        !TextValid(request.DisplayName, 80) || !PasswordValid(request.Password)) return Bad("Tên đăng nhập 3–40 ký tự a-z, số, _ hoặc -. Mật khẩu 12–128 ký tự, có hoa, thường và số.");
    if (await db.Users.AnyAsync(u => u.Username == name)) return Results.Conflict(new { message = "Tên đăng nhập đã tồn tại." });
    var user = new User { Username = name, DisplayName = request.DisplayName.Trim() };
    user.PasswordHash = hasher.HashPassword(user, request.Password);
    db.Users.Add(user);
    Log(db, ctx, "user.create", name);
    await db.SaveChangesAsync();
    return Results.Ok(user.Dto());
});
admin.MapPut("/users/{id:int}/access", async (int id, AccessDto access, AppDb db, HttpContext ctx, Changes changes) =>
{
    var user = await db.Users.FindAsync(id);
    if (user == null) return Results.NotFound();
    if (user.IsAdmin) return Bad("Super Admin luôn toàn quyền.");
    var sourceIds = await db.Sources.Select(s => s.Id).ToArrayAsync();
    if (access.SourceIds.Any(s => !sourceIds.Contains(s)) || access.Permissions.Any(p => !Rights.All.Contains(p) || Rights.AdminOnly.Contains(p)) ||
        access.Overrides.Any(o => !access.SourceIds.Contains(o.SourceId) || !Rights.All.Contains(o.Permission) || Rights.AdminOnly.Contains(o.Permission)) ||
        access.Overrides.GroupBy(o => (o.SourceId, o.Permission)).Any(g => g.Count() > 1)) return Bad("Nguồn, quyền hoặc override không hợp lệ.");
    var before = user.AccessJson;
    user.AccessJson = JsonSerializer.Serialize(new AccessDto(access.SourceIds.Distinct().ToArray(), access.Permissions.Distinct().ToArray(), access.Overrides));
    Log(db, ctx, "user.access", id.ToString(), $"{before} → {user.AccessJson}");
    await db.SaveChangesAsync(); await changes.User(id);
    return Results.Ok(user.Dto());
});
admin.MapPatch("/users/{id:int}", async (int id, UpdateUserRequest request, AppDb db, HttpContext ctx, Changes changes) =>
{
    var user = await db.Users.FindAsync(id);
    if (user == null) return Results.NotFound();
    if (user.IsAdmin || !TextValid(request.DisplayName, 80)) return Bad("Không sửa Super Admin qua chức năng nhân viên; tên không được trống.");
    var before = $"{user.DisplayName}, locked={user.Locked}";
    user.DisplayName = request.DisplayName.Trim(); user.Locked = request.Locked;
    await using var tx = await db.Database.BeginTransactionAsync();
    if (user.Locked) await db.Sessions.Where(s => s.UserId == id).ExecuteDeleteAsync();
    Log(db, ctx, "user.update", id.ToString(), $"{before} → {user.DisplayName}, locked={user.Locked}");
    await db.SaveChangesAsync(); await tx.CommitAsync(); await changes.User(id);
    return Results.NoContent();
});
admin.MapPost("/users/{id:int}/reset-password", async (int id, ResetPasswordRequest request, AppDb db, PasswordHasher<User> hasher, HttpContext ctx, Changes changes) =>
{
    var user = await db.Users.FindAsync(id);
    if (user == null) return Results.NotFound();
    if (user.IsAdmin || !PasswordValid(request.Password)) return Bad("Chỉ reset nhân viên; mật khẩu 12–128 ký tự, có hoa, thường và số.");
    user.PasswordHash = hasher.HashPassword(user, request.Password); user.MustChangePassword = true; user.FailedLogins = 0; user.LockoutUntil = null;
    await using var tx = await db.Database.BeginTransactionAsync();
    await db.Sessions.Where(s => s.UserId == id).ExecuteDeleteAsync();
    Log(db, ctx, "user.reset-password", id.ToString());
    await db.SaveChangesAsync(); await tx.CommitAsync(); await changes.User(id);
    return Results.NoContent();
});
admin.MapPost("/users/{id:int}/revoke-sessions", async (int id, AppDb db, HttpContext ctx, Changes changes) =>
{
    if (!await db.Users.AnyAsync(u => u.Id == id && !u.IsAdmin)) return Bad("Chỉ thu hồi phiên nhân viên tại đây.");
    await db.Sessions.Where(s => s.UserId == id).ExecuteDeleteAsync();
    Log(db, ctx, "user.revoke-sessions", id.ToString()); await db.SaveChangesAsync(); await changes.User(id);
    return Results.NoContent();
});
admin.MapPost("/reply-tasks", async (CreateTaskRequest request, AppDb db, HttpContext ctx, Changes changes) =>
{
    if (!await db.Sources.AnyAsync(s => s.Id == request.SourceId) || !TextValid(request.Customer, 120) ||
        !TextValid(request.Topic, 120) || !TextValid(request.Preview, 2000) || (!string.IsNullOrEmpty(request.Link) && !TelegramLinks.IsValid(request.Link)))
        return Bad("Kiểm tra nguồn, khách, topic, nội dung (tối đa 2000 ký tự) và link Telegram.");
    var task = new ReplyTask { SourceId = request.SourceId, Customer = request.Customer.Trim(), Topic = request.Topic.Trim(), Preview = request.Preview,
        Link = request.Link, ChatId = request.ChatId, MessageId = request.MessageId, TopicId = request.TopicId, PeerType = request.PeerType, Username = request.Username };
    await using var tx = await db.Database.BeginTransactionAsync();
    db.Tasks.Add(task); await db.SaveChangesAsync();
    Log(db, ctx, "task.create", task.Id.ToString(), $"source={task.SourceId}"); await db.SaveChangesAsync();
    await tx.CommitAsync();
    await changes.Source(task.SourceId);
    return Results.Ok(new { task.Id });
});
admin.MapPut("/reply-tasks/{id:int}/link", async (int id, LinkRequest request, AppDb db, HttpContext ctx, Changes changes) =>
{
    if (!string.IsNullOrEmpty(request.Link) && !TelegramLinks.IsValid(request.Link)) return Bad("Chỉ nhận link tin nhắn https://t.me/... hoặc tg://resolve, tg://privatepost hợp lệ.");
    var task = await db.Tasks.FindAsync(id); if (task == null) return Results.NotFound();
    task.Link = request.Link; Log(db, ctx, "task.link", id.ToString(), "Updated manual message link");
    await db.SaveChangesAsync(); await changes.Source(task.SourceId); return Results.NoContent();
});
admin.MapGet("/audit", async (AppDb db, int page = 1) =>
    await db.Audits.OrderByDescending(a => a.Id).Skip((Math.Clamp(page, 1, 100000) - 1) * 100).Take(100)
        .Select(a => new AuditDto(a.Id, a.At, a.Actor, a.Action, a.Target, a.Detail, a.Device)).ToArrayAsync());
admin.MapGet("/health", async (AppDb db) => new HealthDto("Online / HTTPS", await db.Database.CanConnectAsync() ? "SQLite WAL / OK" : "Error",
    "Running / 5 seconds", "Chưa kết nối (M2/M3)", "Chưa kết nối (M2)", "Chưa kết nối (M3)", await db.Tasks.CountAsync(t => t.Status != "done" && t.Status != "ignored")));
app.MapHub<NotificationsHub>("/hubs/notifications", options => options.CloseOnAuthenticationExpiration = true);
await app.RunAsync();

static User Current(HttpContext ctx) => (User)ctx.Items["user"]!;
static bool CanTask(HttpContext ctx, ReplyTask task, string action) => Current(ctx).Dto().Can(task.SourceId, "ai.notification.view") && Current(ctx).Dto().Can(task.SourceId, action);
static IResult Bad(string message) => Results.BadRequest(new { message });
static bool TextValid(string? value, int max) => !string.IsNullOrWhiteSpace(value) && value.Length <= max;
static bool PasswordValid(string? value) => value is { Length: >= 12 and <= 128 } && value.Any(char.IsUpper) && value.Any(char.IsLower) && value.Any(char.IsDigit);
static void Log(AppDb db, HttpContext ctx, string action, string target, string detail = "") => db.Audits.Add(new Audit
{
    Actor = ctx.Items["user"] is User user ? user.Username : "anonymous", Action = action, Target = target, Detail = detail,
    Device = $"{ctx.Connection.RemoteIpAddress} / {ctx.Request.Headers.UserAgent.ToString()[..Math.Min(160, ctx.Request.Headers.UserAgent.ToString().Length)]}"
});
static async Task<IResult> UpdateTask(int id, string permission, string status, int? minutes, HttpContext ctx, AppDb db, Changes changes)
{
    var task = await db.Tasks.FindAsync(id);
    if (task == null) return Results.NotFound();
    if (!CanTask(ctx, task, permission)) return Results.Forbid();
    if (task.Status is "done" or "ignored") return Results.Conflict(new { message = "Tin đã kết thúc. Tải lại danh sách." });
    var before = $"{task.Status}, snooze={task.SnoozedUntil:O}";
    var until = minutes.HasValue ? DateTime.UtcNow.AddMinutes(minutes.Value) : (DateTime?)null;
    await using var tx = await db.Database.BeginTransactionAsync();
    var changed = await db.Tasks.Where(t => t.Id == id && t.Status != "done" && t.Status != "ignored")
        .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, status).SetProperty(t => t.SnoozedUntil, until));
    if (changed == 0) return Results.Conflict(new { message = "Tin đã kết thúc. Tải lại danh sách." });
    Log(db, ctx, permission, id.ToString(), $"{before} → {status}, snooze={until:O}");
    await db.SaveChangesAsync(); await tx.CommitAsync(); await changes.Source(task.SourceId);
    return Results.NoContent();
}
