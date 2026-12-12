namespace TelegramControl.Personal;

public sealed record AdminEmployee : System.ComponentModel.INotifyPropertyChanged
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public long? TelegramUserId { get; init; }
    public string Username { get; init; } = "";
    public string Shift { get; init; } = "";
    public string Notes { get; init; } = "";
    public bool Active { get; init; } = true;
    public bool CanUseBot { get; init; }
    public bool CanChangeLimit { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string Status { get; private set; }="Không thể xác minh";
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    public void SetPresence(string status)
    {
        if(Status==status)return;
        Status=status;PropertyChanged?.Invoke(this,new(nameof(Status)));
    }
    public long? NotificationChatId { get; init; }
    public int NotificationTopicId { get; init; }
    public string Topic { get; init; } = "Chưa gán";
}
public sealed record AdminGroup(long ChatId, string Title, bool Forum, string DiscoverySource = "Nhập thủ công", string LastSeenAt = "");
public sealed record AdminTopic(long ChatId, int TopicId, string Title, string DiscoverySource = "Nhập thủ công", string LastSeenAt = "",bool Followed=false);
public sealed record AdminAssignment(long EmployeeId, long ChatId, int TopicId, string NotificationTypes, bool Enabled);
public sealed record AdminDelivery(string EventId, long BotId, long EmployeeId, long ChatId, int TopicId, string State, int? MessageId, string UpdatedAt);
public static class TelegramGroupIds
{
    public static (long? ChatId,int TopicId) NotificationDestination(string chatInput,string topicInput)
    {
        chatInput=chatInput.Trim();
        topicInput=topicInput.Trim();
        long? chatId=null;
        if(chatInput.Length>0)
        {
            if(!long.TryParse(chatInput,out var parsed)||parsed>=0)throw new ArgumentException("Chat ID nhóm phải là số âm.");
            chatId=parsed;
        }
        if(topicInput.Length==0)return (chatId,0);
        if(topicInput.StartsWith("t.me/",StringComparison.OrdinalIgnoreCase))topicInput="https://"+topicInput;
        if(Uri.TryCreate(topicInput,UriKind.Absolute,out var uri))
        {
            var parts=uri.AbsolutePath.Trim('/').Split('/');
            if(uri.Scheme!="https"||uri.Host!="t.me"||!uri.IsDefaultPort||uri.UserInfo.Length>0
                ||parts.Length is not (3 or 4)||parts[0]!="c"
                ||!long.TryParse(parts[1],out var channel)||channel is <=0 or >=1_000_000_000_000L)
                throw new ArgumentException("Dán link Topic riêng dạng https://t.me/c/<nhóm>/<Topic>.");
            var linkedChat=ToBotId("channel",channel);
            if(chatId.HasValue&&chatId!=linkedChat)throw new ArgumentException("Chat ID và link Topic phải cùng nhóm.");
            chatId=linkedChat;
            topicInput=parts[2];
            foreach(var parameter in uri.Query.TrimStart('?').Split('&'))
            {
                if(parameter.StartsWith("thread=",StringComparison.Ordinal))topicInput=parameter[7..];
            }
        }
        if(!int.TryParse(topicInput,out var topicId)||topicId<=0)throw new ArgumentException("Topic ID phải là số dương, hoặc để trống với nhóm thường.");
        if(!chatId.HasValue)throw new ArgumentException("Điền Chat ID nhóm khi nhập Topic ID.");
        return (chatId,topicId);
    }

    public static long ToBotId(string kind, long id) => kind switch
    {
        "channel" when id > 0 => checked(-1_000_000_000_000L-id),
        "chat" when id > 0 => -id,
        _ => throw new ArgumentException("Không phải định danh nhóm Telegram hợp lệ.")
    };
    public static long ToChannelId(long botId) => botId < -1_000_000_000_000L
        ? checked(-botId-1_000_000_000_000L) : throw new ArgumentException("Chat ID không phải supergroup.");
}
public sealed record SheetsSetup
{
    public string Role { get; init; } = "balance";
    public string SpreadsheetId { get; init; } = "";
    public string Worksheet { get; init; } = "";
    public string SourceName { get; init; } = "";
    public long? SourceOwnerId { get; init; }
    public int? WorksheetId { get; init; }
    public bool FixedTemplate { get; init; }
    public string Url => SpreadsheetId.Length==0?"":$"https://docs.google.com/spreadsheets/d/{SpreadsheetId}/edit#gid={WorksheetId??0}";
    public string CustomerIdColumn { get; init; } = "";
    public string NameColumn { get; init; } = "";
    public string WatchColumn { get; init; } = "";
    public string BalanceColumn { get; init; } = "";
    public string LimitColumn { get; init; } = "";
    public string EventIdColumn { get; init; } = "";
    public int IntervalSeconds { get; init; } = 60;
    public bool Enabled { get; init; }
    public string Status => Enabled ? "Đã lưu link · chưa kiểm tra kết nối" : "Chưa thiết lập";
    public static SheetsSetup FromLink(string role,string link)
    {
        if(string.IsNullOrWhiteSpace(link))return new SheetsSetup{Role=role,FixedTemplate=true};
        if(!Uri.TryCreate(link.Trim(),UriKind.Absolute,out var uri)||uri.Scheme!="https"||uri.Host!="docs.google.com")throw new ArgumentException("Dán link Google Sheets đầy đủ, có tab cần dùng.");
        var gid=0;
        foreach(var part in (uri.Query.TrimStart('?')+"&"+uri.Fragment.TrimStart('#')).Split('&'))
            if(part.StartsWith("gid=",StringComparison.Ordinal))
                if(!int.TryParse(part[4..],System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out gid))throw new ArgumentException("gid của tab không hợp lệ.");
        return new SheetsSetup{Role=role,SpreadsheetId=link,WorksheetId=gid,FixedTemplate=true,Enabled=true}.Normalize();
    }
    public SheetsSetup Normalize()
    {
        var id = SpreadsheetId.Trim();
        if (Uri.TryCreate(id, UriKind.Absolute, out var uri))
        {
            if (uri.Scheme != "https" || uri.Host != "docs.google.com") throw new ArgumentException("Chỉ nhận URL Google Sheets chính thức.");
            var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3 || parts[0] != "spreadsheets" || parts[1] != "d") throw new ArgumentException("URL Spreadsheet không hợp lệ.");
            id = parts[2];
        }
        var result = this with { SpreadsheetId = id, Worksheet = Worksheet.Trim() };
        if (Role is not ("balance" or "activity" or "notifications")) throw new ArgumentException("Loại kết nối Sheets không hợp lệ.");
        if (IntervalSeconds is < 15 or > 86400) throw new ArgumentException("Chu kỳ đồng bộ từ 15–86400 giây.");
        if (id.Length > 200 || (id.Length > 0 && id.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-')))) throw new ArgumentException("Spreadsheet ID không hợp lệ.");
        if(FixedTemplate)
        {
            if(Enabled&&(id.Length==0||WorksheetId is null or <0))throw new ArgumentException("Link thiếu bảng hoặc tab hợp lệ.");
            return result with{CustomerIdColumn="",NameColumn=Role=="balance"?"A":"C",WatchColumn="H",BalanceColumn="C",LimitColumn="I",EventIdColumn=""};
        }
        if (Worksheet.Length > 100) throw new ArgumentException("Tên worksheet tối đa 100 ký tự.");
        var columns = Role == "balance" ? new[] { CustomerIdColumn, NameColumn, WatchColumn, BalanceColumn, LimitColumn } : new[] { EventIdColumn };
        if (columns.Any(c => c.Length > 100)) throw new ArgumentException("Tên cột tối đa 100 ký tự.");
        if (Enabled && (id.Length == 0 || result.Worksheet.Length == 0 || columns.Any(string.IsNullOrWhiteSpace))) throw new ArgumentException("Điền Spreadsheet, worksheet và mapping cột trước khi bật.");
        var assigned = columns.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim()).ToArray();
        if (assigned.Distinct(StringComparer.OrdinalIgnoreCase).Count() != assigned.Length) throw new ArgumentException("Các trường phải ánh xạ tới cột khác nhau.");
        return result;
    }
}
public sealed record AdminAlert(long Id, string Customer, string Content, long ChatId, int TopicId, string Status, string CreatedAt)
{
    public string EventId { get; init; } = "";
    public DateTime OccurredAt => DateTime.Parse(CreatedAt,System.Globalization.CultureInfo.InvariantCulture).ToUniversalTime();
    public decimal? Balance { get; init; }
    public decimal? Limit { get; init; }
}
public sealed record AdminEvent(long Id, string At, string Actor, string Action, string Before, string After, string Outcome)
{
    public DateTime OccurredAt => DateTime.Parse(At,System.Globalization.CultureInfo.InvariantCulture).ToUniversalTime();
    public string ActionText => Action switch
    {
        "employee.save"=>"Cập nhật nhân viên", "employee.soft_delete"=>"Xóa mềm nhân viên",
        "assignment.save"=>"Gán Topic nhân viên", "group.save"=>"Lưu nhóm Telegram", "topic.save"=>"Lưu Topic",
        "sheets.save"=>"Cập nhật cấu hình Sheets", "bot.configuration"=>"Cấu hình Bot", "telegram.discovery"=>"Lấy nhóm / Topic",
        "notification.preview"=>"Xem trước thông báo", "notification.test.pending"=>"Chuẩn bị gửi thử", "notification.test.sent"=>"Đã gửi thử",
        "notification.test.failed"=>"Gửi thử thất bại", "notification.test.unknown"=>"Chưa rõ kết quả gửi", _=>Action
    };
}
