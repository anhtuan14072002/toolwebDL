namespace TelegramControl.Contracts;

public static class Rights
{
    public static readonly string[] All = ["customer.view", "balance.view", "customer.edit", "customer.follow.toggle",
        "alert.view", "alert.ack", "alert.history.view", "report.today.view", "report.export",
        "ai.notification.view", "ai.message.open", "ai.snooze", "ai.resolve", "ai.ignore", "ai.assign",
        "source.config.view", "source.config.edit", "user.manage", "permission.manage", "system.manage"];
    public static readonly string[] AdminOnly = ["source.config.view", "source.config.edit", "user.manage", "permission.manage", "system.manage"];
    public static readonly string[] Demo = ["ai.notification.view", "ai.message.open", "ai.snooze", "ai.resolve"];
}
public record SourceDto(int Id, string Name);
public record OverrideDto(int SourceId, string Permission, bool Allowed);
public record AccessDto(int[] SourceIds, string[] Permissions, OverrideDto[] Overrides);
public record UserDto(int Id, string Username, string DisplayName, bool IsAdmin, bool Locked, bool MustChangePassword, AccessDto Access)
{
    public bool Can(int source, string action) => IsAdmin || Access.SourceIds.Contains(source) &&
        (Access.Overrides.FirstOrDefault(x => x.SourceId == source && x.Permission == action)?.Allowed ?? Access.Permissions.Contains(action));
}
public record LoginRequest(string Username, string Password);
public record LoginResponse(string Token, DateTime ExpiresAt, UserDto User);
public record PasswordRequest(string CurrentPassword, string NewPassword);
public record CreateUserRequest(string Username, string DisplayName, string Password);
public record UpdateUserRequest(string DisplayName, bool Locked);
public record ResetPasswordRequest(string Password);
public record TaskDto(int Id, int SourceId, string Source, string Customer, string Topic, string Preview, string Status,
    DateTime CreatedAt, DateTime? SnoozedUntil, int? AssignedTo);
public record CreateTaskRequest(int SourceId, string Customer, string Topic, string Preview, string? Link,
    long? ChatId = null, int? MessageId = null, int? TopicId = null, string? PeerType = null, string? Username = null);
public record LinkRequest(string? Link);
public record LinkDto(string Link);
public record SnoozeRequest(int Minutes);
public record AssignRequest(int? UserId);
public record AuditDto(int Id, DateTime At, string Actor, string Action, string Target, string Detail, string Device);
public record HealthDto(string Api, string Database, string ReminderWorker, string Telegram, string GoogleSheets, string Ai, int OpenTasks);

public static class TelegramLinks
{
    public static bool IsValid(string? link)
    {
        if (string.IsNullOrWhiteSpace(link) || link.Length > 2048 || link.Any(char.IsWhiteSpace) || link.Contains('\\')) return false;
        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.UserInfo.Length != 0 || !uri.IsDefaultPort || uri.Fragment.Length != 0) return false;
        if (uri.Scheme == "https" && uri.Host == "t.me")
        {
            var parts = uri.AbsolutePath.Trim('/').Split('/');
            var offset = parts[0] == "c" ? 2 : 1;
            if (parts.Length != offset + 1 && parts.Length != offset + 2) return false;
            if (offset == 2 && (!long.TryParse(parts[1], out var chat) || chat <= 0)) return false;
            if (offset == 1 && (parts[0].Length < 5 || !parts[0].All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))) return false;
            if (!parts.Skip(offset).All(p => int.TryParse(p, out var id) && id > 0)) return false;
            return uri.Query.Length == 0 || System.Text.RegularExpressions.Regex.IsMatch(uri.Query, @"^\?(thread|topic)=\d+$");
        }
        if (uri.Scheme != "tg" || uri.AbsolutePath.Trim('/').Length != 0) return false;
        var query = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries);
        var pairs = query.Select(p => p.Split('=', 2)).ToArray();
        if (pairs.Any(p => p.Length != 2) || pairs.Select(p => p[0]).Distinct().Count() != pairs.Length) return false;
        var values = pairs.ToDictionary(p => p[0], p => p[1]);
        bool Positive(string key) => values.TryGetValue(key, out var value) && long.TryParse(value, out var number) && number > 0;
        if (values.Keys.Any(k => k is not ("domain" or "channel" or "post" or "thread" or "topic"))) return false;
        if (values.ContainsKey("thread") && !Positive("thread") || values.ContainsKey("topic") && !Positive("topic")) return false;
        return Positive("post") && (uri.Host == "privatepost" && Positive("channel") && !values.ContainsKey("domain") ||
            uri.Host == "resolve" && !values.ContainsKey("channel") && values.TryGetValue("domain", out var domain) &&
            domain.Length >= 5 && domain.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'));
    }
}
