using System.Globalization;
using System.Text;

namespace TelegramControl.Personal;

public sealed record PersonalSettings
{
    public int ApiId { get; init; }
    public string ApiHash { get; init; } = "";
    public string Phone { get; init; } = "";
    public long AccountId { get; init; }
    public int DelayMinutes { get; init; } = 5;
    public int RepeatMinutes { get; init; } = 15;
    public string Keywords { get; init; } = "kiểm tra giúp;hỗ trợ;cho em xin;nhờ anh;nhờ chị;giúp em;giúp mình;check giúp;cập nhật giúp;vui lòng;please;can you;could you";
    public bool AutoConnect { get; init; } = true;
    public void Validate()
    {
        new TelegramAppKeys(ApiId, ApiHash).Validate();
        if (Phone.Length != 0 && (Phone.Length is < 7 or > 20 || Phone[0] != '+' || !Phone[1..].All(char.IsAsciiDigit)))
            throw new ArgumentException("Số điện thoại đã lưu không hợp lệ.");
        if (DelayMinutes is < 1 or > 1440 || RepeatMinutes is < 1 or > 1440 || Keywords.Length > 4000)
            throw new ArgumentException("Thời gian từ 1–1440 phút; từ khóa tối đa 4000 ký tự.");
    }
    public static string ValidatePhone(string value)
    {
        var phone = value.Trim();
        if (phone.Length is < 7 or > 20 || phone[0] != '+' || !phone[1..].All(char.IsAsciiDigit))
            throw new ArgumentException("Nhập số điện thoại quốc tế, ví dụ +84…, chỉ gồm dấu + và chữ số.");
        return phone;
    }
}
public sealed record TelegramAppKeys(int ApiId, string ApiHash)
{
    public static TelegramAppKeys? LoadApplication(System.Reflection.Assembly assembly)
    {
        using var stream = assembly.GetManifestResourceStream("TelegramAppConfig");
        var keys = stream == null ? Load(Path.Combine(AppContext.BaseDirectory, "telegram-app.json"))
            : System.Text.Json.JsonSerializer.Deserialize<TelegramAppKeys>(stream);
        keys?.Validate(); return keys;
    }
    public void Validate()
    {
        if (ApiId <= 0 || ApiHash is not { Length: 32 } || !ApiHash.All(Uri.IsHexDigit))
            throw new ArgumentException("Bản phát hành chưa có cấu hình ứng dụng Telegram hợp lệ. Vui lòng liên hệ người cung cấp app; bạn không cần nhập API ID/Hash.");
    }
    public static TelegramAppKeys? Load(string path)
    {
        if (!File.Exists(path)) return null;
        if (new FileInfo(path).Length > 4096) throw new ArgumentException("File cấu hình ứng dụng Telegram không hợp lệ.");
        var keys = System.Text.Json.JsonSerializer.Deserialize<TelegramAppKeys>(File.ReadAllText(path))
            ?? throw new ArgumentException("File cấu hình ứng dụng Telegram trống.");
        keys.Validate(); return keys;
    }
}
public sealed class WatchChat
{
    public string Kind { get; set; } = "channel";
    public long ChatId { get; set; }
    public string Title { get; set; } = "";
    public string? Username { get; set; }
    public bool Enabled { get; set; }
    public string TopicIds { get; set; } = "";
    public DateTime SinceUtc { get; set; }
    public string Key => $"{Kind}:{ChatId}";
    public bool Accepts(int topic) => string.IsNullOrWhiteSpace(TopicIds) || ParseTopics(TopicIds).Contains(topic);
    public static int[] ParseTopics(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var values = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (values.Length > 200 || values.Any(v => !int.TryParse(v, out var id) || id <= 0)) throw new ArgumentException("Topic ID phải là số dương, ngăn bằng dấu phẩy; để trống để theo dõi toàn bộ chat.");
        return values.Select(int.Parse).Distinct().ToArray();
    }
}
public sealed record LocalMessage(string Kind, long ChatId, int MessageId, int TopicId, long SenderId, string Sender,
    string Text, DateTime AtUtc, DateTime UpdatedUtc, bool IsOwn, bool IsBot, bool MentionsMe, int ReplyToId = 0, bool ReplyInSameChat = true, bool IsEdit = false);
public sealed record PersonalTask(long Id, string Kind, long ChatId, string Chat, int MessageId, int TopicId, string Sender,
    string Preview, string Reason, string Status, DateTime CreatedUtc, DateTime NextReminderUtc, string? Link, int ReminderCount)
{
    public string StatusText => Status switch { "waiting" => "Chờ phản hồi", "open" => "Cần trả lời", "in_progress" => "Đang xử lý", "snoozed" => "Nhắc sau", "done" => "Đã xử lý", "ignored" => "Bỏ qua", "deleted" => "Tin đã xóa", _ => Status };
    public string LocalTime => CreatedUtc.ToLocalTime().ToString("dd/MM HH:mm");
    public string ReminderTime => NextReminderUtc.ToLocalTime().ToString("dd/MM HH:mm");
    public bool IsActive => Status is "waiting" or "open" or "in_progress" or "snoozed";
    public bool HasLink => TelegramControl.Contracts.TelegramLinks.IsValid(Link);
    public string ContextText => $"{Chat}{(TopicId > 0 ? $" · Topic {TopicId}" : "")} · {LocalTime}";
}
public static class ReplyRules
{
    public static string? Classify(LocalMessage message, string keywords)
    {
        if (message.IsOwn || message.IsBot || string.IsNullOrWhiteSpace(message.Text)) return null;
        if (message.MentionsMe) return "Nhắc trực tiếp tài khoản của bạn";
        if (message.Text.Contains('?') || message.Text.Contains('？')) return "Có câu hỏi";
        var text = Normalize(message.Text);
        foreach (var keyword in keywords.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            if (text.Contains(Normalize(keyword), StringComparison.Ordinal)) return "Từ khóa yêu cầu: " + keyword;
        return null;
    }
    public static string Normalize(string value)
    {
        var text = value.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var result = new StringBuilder(text.Length);
        foreach (var c in text) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) result.Append(c == 'đ' ? 'd' : c);
        return result.ToString().Normalize(NormalizationForm.FormC);
    }
    public static string? MessageLink(string kind, long chatId, int messageId, int topicId, string? username)
    {
        if (kind != "channel" || chatId <= 0 || messageId <= 0) return null;
        var path = string.IsNullOrEmpty(username) ? $"c/{chatId}" : username;
        var link = topicId > 1 ? $"https://t.me/{path}/{topicId}/{messageId}" : $"https://t.me/{path}/{messageId}";
        return TelegramControl.Contracts.TelegramLinks.IsValid(link) ? link : null;
    }
}
