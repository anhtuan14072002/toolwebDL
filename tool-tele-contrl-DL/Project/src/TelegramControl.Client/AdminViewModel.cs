using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using TelegramControl.Personal;

namespace TelegramControl.Client;

public sealed class AdminViewModel : INotifyPropertyChanged, IDisposable
{
    public AdminStore Store { get; }
    public PrivateFiles Files { get; }
    public PrivateFiles ReaderFiles { get; }
    public TelegramConnection? Reader { get; set; }
    public TelegramBotConnection? Bot { get; private set; }
    public SheetsBridgeConnection SheetsBridge { get; }
    public string SheetsStatus { get; private set; }="Chưa kiểm tra";
    public void SetSheetsStatus(string status){SheetsStatus=status;RefreshConnections();}
    public ObservableCollection<AdminEmployee> Employees { get; } = [];
    public ObservableCollection<AdminEmployee> OverviewEmployees { get; } = [];
    public ObservableCollection<AdminAlert> RecentAlerts { get; } = [];
    public ObservableCollection<AdminAlert> Alerts { get; } = [];
    public ObservableCollection<AdminEvent> Events { get; } = [];
    public ObservableCollection<AdminDelivery> Deliveries { get; } = [];
    private string employeeSearch="";
    private string alertSearch="";
    private string eventSearch="";
    public string EmployeeSearch { get=>employeeSearch; set{employeeSearch=value;Changed();} }
    public string AlertSearch { get=>alertSearch; set{alertSearch=value;Changed();} }
    public string EventSearch { get=>eventSearch; set{eventSearch=value;Changed();} }
    public int EmployeePage { get; set; } = 1;
    public int EventPage { get; set; } = 1;
    public int EmployeeTotal { get; private set; }
    public int TopicTotal { get; private set; }
    public int PreviewTotal { get; private set; }
    public int SentTotal { get; private set; }
    public string Summary => $"{EmployeeTotal} nhân viên · Balance GAS chạy riêng · Sheets: {SheetsStatus}";
    private string readerState="Chưa kết nối Telegram";
    private string? botState;
    public string ReaderStatus => Reader==null?readerState:Reader.Online?$"Telegram đã kết nối · User ID {Reader.Me!.id}":"Telegram chưa online · đang đăng nhập hoặc chờ kết nối lại";
    public string BotStatus => botState ?? (Files.Read("notification-bot.bin") == null ? "Chưa cấu hình" : "Đã lưu token · chưa kết nối");
    public string ConnectionSummary => $"{ReaderStatus}   |   Bot: {BotStatus}   |   Sheets: {SheetsStatus}   |   SQLite: cục bộ";
    public bool ReaderConnected => Reader is {Online:true};
    public string ReaderShortStatus => ReaderConnected?"Đã kết nối":"Chưa kết nối";
    public string BotShortStatus => Bot?.LastCheckedUtc is {} at?"Kiểm tra "+at.ToLocalTime().ToString("HH:mm"):"Chưa xác minh";
    public string Status { get; private set; } = "Google Sheets: thiết lập Apps Script, lưu ba link rồi kiểm tra/đồng bộ.";
    public event PropertyChangedEventHandler? PropertyChanged;
    public AdminViewModel(string? directory = null)
    {
        Files=new PrivateFiles(directory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"TelegramControl","AdminV3"));
        ReaderFiles=new PrivateFiles(Path.Combine(Files.DirectoryPath,"reader"));
        SheetsBridge=new SheetsBridgeConnection(Files);
        Store=new AdminStore(Path.Combine(Files.DirectoryPath,"admin-v3.db")); Refresh();
    }
    public void Refresh()
    {
        Replace(Employees,Store.Employees(EmployeeSearch,EmployeePage)); Replace(OverviewEmployees,Store.Employees().Take(10));
        Replace(Alerts,Store.Alerts(AlertSearch)); Replace(Events,Store.Events(EventSearch,EventPage));
        Replace(Deliveries,Store.Deliveries());
        Replace(RecentAlerts,Store.Alerts().Take(5));
        (EmployeeTotal,TopicTotal,PreviewTotal,SentTotal)=Store.OverviewCounts();
        Changed(nameof(EmployeeTotal));Changed(nameof(TopicTotal));Changed(nameof(PreviewTotal));Changed(nameof(SentTotal));
        Changed(nameof(Summary)); RefreshConnections();
    }
    public void RefreshConnections(){Changed(nameof(BotStatus));Changed(nameof(ReaderStatus));Changed(nameof(ConnectionSummary));Changed(nameof(ReaderShortStatus));Changed(nameof(ReaderConnected));Changed(nameof(BotShortStatus));}
    public void SetReaderStatus(string status){readerState=status;RefreshConnections();}
    public void SetStatus(string message) {Status=message; Changed(nameof(Status));}
    public void SaveBot(string token)
    {
        token=token.Trim();
        if(Bot!=null)throw new InvalidOperationException("Ngắt kết nối Bot trước khi thay token.");
        TelegramBotConnection.ValidateToken(token);
        Files.Write("notification-bot.bin",System.Text.Encoding.UTF8.GetBytes(token));botState=null; Store.RecordBotConfiguration(true); Refresh();
    }
    public async Task ConnectBot(CancellationToken cancellationToken,System.Net.Http.HttpMessageHandler? handler=null)
    {
        var bytes=Files.Read("notification-bot.bin")??throw new ArgumentException("Lưu Bot Token trước.");
        var candidate=new TelegramBotConnection(System.Text.Encoding.UTF8.GetString(bytes),handler);
        try{await candidate.Verify(cancellationToken);}
        catch{candidate.Dispose();botState="Kiểm tra Bot thất bại · chưa xác minh kết nối hiện tại";RefreshConnections();throw;}
        Bot?.Dispose();Bot=candidate;
        botState=$"Đã xác minh @{candidate.Username} · {candidate.LastCheckedUtc:HH:mm:ss} UTC · "+(candidate.UsesWebhook?"có webhook (không polling)":"không webhook");RefreshConnections();
    }
    public void DisconnectBot(){Bot?.Dispose();Bot=null;botState="Đã ngắt Bot";RefreshConnections();}
    public void DeleteBot(){if(Bot!=null)throw new InvalidOperationException("Ngắt Bot trước khi xóa token.");Files.Delete("notification-bot.bin");botState=null;Store.RecordBotConfiguration(false);Refresh();}
    public async Task NotifyCustomerMessage(LocalMessage message,CancellationToken cancellationToken)
    {
        if(message.IsBot||message.IsEdit||message.Kind is not ("channel" or "chat"))return;
        var sourceChat=TelegramGroupIds.ToBotId(message.Kind,message.ChatId);
        var recipients=Store.CustomerMessageRecipients(sourceChat,message.TopicId);
        if(recipients.Length==0)return;
        if(message.ReplyToId>0&&message.ReplyInSameChat)
        {
            var employee=recipients.FirstOrDefault(r=>r.UserId==message.SenderId);
            if(employee.UserId>0&&await UpdateCustomerReply(sourceChat,message,employee.Name,recipients,cancellationToken))return;
        }
        var destinations=recipients.GroupBy(r=>(r.ChatId,r.TopicId)).ToArray();
        if(Bot==null)await ConnectBot(cancellationToken);
        var bot=Bot!;
        cancellationToken.ThrowIfCancellationRequested();
        if(!Store.ClaimCustomerMessage(sourceChat,message.MessageId))return;

        var (group,topic)=(recipients[0].Group,recipients[0].Topic);
        var location=System.Net.WebUtility.HtmlEncode(message.TopicId>0?$"{group} / {topic}":group);
        var sender=System.Net.WebUtility.HtmlEncode(message.Sender);
        var text=message.Text.Trim();
        if(text.Length>1000)text=text[..(char.IsHighSurrogate(text[999])?999:1000)]+"…";
        var preview=System.Net.WebUtility.HtmlEncode(text.Length==0?"[Không có nội dung văn bản]":text);
        var link=ReplyRules.MessageLink(message.Kind,message.ChatId,message.MessageId,message.TopicId,null);
        var open=link==null?"":$"<a href=\"{link}\">Đi tới</a>";
        var failures=new List<string>();
        foreach(var destination in destinations)
        {
            var targetChat=destination.Key.ChatId??Files.ReadJson<BalanceMonitorSettings>("balance-monitor.bin")?.ChatId??0;
            int? targetTopic=destination.Key.ChatId.HasValue?destination.Key.TopicId:null;
            try
            {
                targetTopic??=BalanceMonitor.ResolveTopic(Store.Topics(targetChat),"CSKH - Chung");
                if(sourceChat==targetChat&&message.TopicId==targetTopic)continue;
                foreach(var batch in destination.Chunk(20))
                {
                    var mentions=string.Join(", ",batch.Select(r=>$"<a href=\"tg://user?id={r.UserId}\">{System.Net.WebUtility.HtmlEncode(r.Name)}</a>"));
                    var html=$"<b>{CustomerTime(message.AtUtc)}</b> · {mentions}\n\n<b>Tin nhắn mới trong {location}</b>\n\n<b>Tên khách:</b> {sender}\n<b>Tin nhắn của khách:</b>\n{preview}\n\n{open}";
                    var sent=await bot.SendMessage(targetChat,targetTopic.Value,html,null,cancellationToken,"HTML");
                    cancellationToken.ThrowIfCancellationRequested();
                    Store.RecordCustomerNotification(sourceChat,message.MessageId,targetChat,sent,bot.Id,html);
                    await Task.Delay(1100,cancellationToken);
                }
            }
            catch(Exception ex) when(ex is BotApiException or ArgumentException or InvalidOperationException)
            {
                var names=string.Join(", ",destination.Select(r=>r.Name));
                failures.Add($"{names}: {CustomerDeliveryError(bot,targetChat,targetTopic,ex)}");
            }
        }
        if(failures.Count>0)throw new InvalidOperationException(string.Join("\n",failures));
    }
    private static string CustomerDeliveryError(TelegramBotConnection bot,long chatId,int? topicId,Exception error)
    {
        var destination=topicId switch
        {
            null=>$"Chat {chatId}",
            0=>$"Chat {chatId} / Toàn nhóm",
            _=>$"Chat {chatId} / Topic {topicId}"
        };
        if(error is BotApiException {Code:400}&&error.Message.Contains("chat not found",StringComparison.OrdinalIgnoreCase))
            return $"{destination}: @{bot.Username} không truy cập được nhóm. Kiểm tra Chat ID và thêm bot vào đúng nhóm với quyền gửi tin.";
        return $"{destination}: {error.Message}";
    }
    private static string CustomerTime(DateTime utc)=>utc.AddHours(7).ToString("dd/MM/yyyy HH:mm:ss",System.Globalization.CultureInfo.InvariantCulture);

    private async Task<bool> UpdateCustomerReply(long sourceChat,LocalMessage reply,string employeeName,
        (long UserId,string Name,string Group,string Topic,long? ChatId,int TopicId)[] recipients,CancellationToken token)
    {
        var notifications=Store.CustomerNotifications(sourceChat,reply.ReplyToId);
        if(notifications.Length==0)return false;
        if(Bot==null)await ConnectBot(token);
        var bot=Bot!;
        foreach(var legacyId in notifications.Where(n=>n.BotId==bot.Id&&n.LegacyReplyId>0).Select(n=>n.LegacyReplyId).Distinct())
        {
            var earlier=legacyId==reply.MessageId?reply:Reader==null?null:await Reader.ReadGroupMessage(reply,legacyId,token);
            if(earlier is not {SenderId:>0}||earlier.ReplyToId!=reply.ReplyToId)
                throw new InvalidOperationException("Không đọc được lượt trả lời trước đó trong Telegram để ghép trạng thái.");
            var previousName=recipients.FirstOrDefault(r=>r.UserId==earlier.SenderId).Name??earlier.Sender;
            token.ThrowIfCancellationRequested();
            Store.SaveCustomerReply(sourceChat,reply.ReplyToId,earlier.SenderId,earlier.MessageId,previousName,earlier.AtUtc);
        }
        token.ThrowIfCancellationRequested();
        Store.SaveCustomerReply(sourceChat,reply.ReplyToId,reply.SenderId,reply.MessageId,employeeName,reply.AtUtc);
        // Large teams can exceed Telegram's message limit. Split the reply history into a follow-up if needed.
        var summary=string.Join(" · ",Store.CustomerReplies(sourceChat,reply.ReplyToId)
            .Select(r=>$"<b>{System.Net.WebUtility.HtmlEncode(r.Name)} đã trả lời</b> ({CustomerTime(r.AtUtc)})"));
        foreach(var note in notifications)
        {
            if(note.BotId!=bot.Id||note.ReplySummary==summary)continue;
            var separator=note.Html.EndsWith('\n')?"":" · ";
            try{await bot.EditCustomerNotification(note.ChatId,note.MessageId,$"{note.Html}{separator}{summary}",token);}
            catch(BotApiException ex) when(ex.Code==400&&ex.Message.Contains("message is not modified",StringComparison.OrdinalIgnoreCase)){}
            catch(BotApiException ex){throw new InvalidOperationException(CustomerDeliveryError(bot,note.ChatId,null,ex),ex);}
            token.ThrowIfCancellationRequested();
            Store.RecordCustomerReplySummary(sourceChat,reply.ReplyToId,note.ChatId,note.MessageId,summary);
        }
        return true;
    }
    public async Task<int> SendAssignedTest(string eventId,long employeeId,AdminTopic target,string content,bool allowReal,bool confirmed,CancellationToken cancellationToken)
    {
        if(!allowReal||!confirmed)throw new ArgumentException("Gửi thử thật cần bật riêng và xác nhận đích/nội dung.");
        var bot=Bot??throw new InvalidOperationException("Kết nối Bot trước khi gửi thử thật.");
        if(string.IsNullOrWhiteSpace(content)||content.Length>4096)throw new ArgumentException("Nội dung thử từ 1–4096 ký tự.");
        cancellationToken.ThrowIfCancellationRequested();
        Store.PrepareTestDelivery(eventId,bot.Id,employeeId,target.ChatId,target.TopicId,content);
        int messageId;
        try{messageId=await bot.SendTest(target.ChatId,target.TopicId,content,cancellationToken);}
        catch(BotApiException ex){Store.CompleteTestDelivery(eventId,ex.Code>=500||ex.Code==408?"unknown":"failed",outcome:"Telegram trả lỗi · mã "+ex.Code+" · không tự gửi lại");throw;}
        catch{Store.CompleteTestDelivery(eventId,"unknown",outcome:"Chưa xác định kết quả. Kiểm tra Telegram, không tự gửi lại.");throw;}
        Store.CompleteTestDelivery(eventId,"sent",messageId,"Telegram đã trả Message ID đúng đích");Refresh();return messageId;
    }
    private static void Replace<T>(ObservableCollection<T> list,IEnumerable<T> rows) { list.Clear(); foreach(var row in rows)list.Add(row); }
    private void Changed([CallerMemberName]string? name=null)=>PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(name));
    public void Dispose(){SheetsBridge.Dispose();Bot?.Dispose();Store.Dispose();}
}
