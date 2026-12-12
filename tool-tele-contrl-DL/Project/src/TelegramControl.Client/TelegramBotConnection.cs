using System.Net.Http;
using System.Text.Json;
using TelegramControl.Personal;

namespace TelegramControl.Client;

public sealed class BotApiException(int code,string message,int retryAfter=0) : Exception(message)
{
    public int Code { get; }=code;
    public int RetryAfter { get; }=retryAfter;
}
public sealed record BotDiscovery(AdminGroup[] Groups,AdminTopic[] Topics,long? LastUpdateId);

public sealed class TelegramBotConnection : IDisposable
{
    private readonly HttpClient http;
    private readonly string token;
    private DateTime retryUntilUtc;
    public long Id { get; private set; }
    public string Username { get; private set; }="";
    public bool UsesWebhook { get; private set; }
    public DateTime? LastCheckedUtc { get; private set; }
    public TelegramBotConnection(string token,HttpMessageHandler? handler=null)
    {
        ValidateToken(token);this.token=token;
        http=handler==null?new HttpClient(new HttpClientHandler {AllowAutoRedirect=false}):new HttpClient(handler);
        http.Timeout=TimeSpan.FromSeconds(30);
    }
    public static void ValidateToken(string token)
    {
        if(!System.Text.RegularExpressions.Regex.IsMatch(token,@"^[0-9]{5,20}:[A-Za-z0-9_-]{20,200}$"))throw new ArgumentException("Bot Token không đúng định dạng.");
    }
    public async Task Verify(CancellationToken cancellationToken)
    {
        var me=await Call("getMe",[],cancellationToken);
        if(!me.GetProperty("is_bot").GetBoolean()||me.GetProperty("id").GetInt64()<=0)throw new InvalidOperationException("Telegram không xác nhận được danh tính Bot.");
        var webhook=await Call("getWebhookInfo",[],cancellationToken);
        Id=me.GetProperty("id").GetInt64();Username=me.TryGetProperty("username",out var username)?username.GetString()??"":"";
        UsesWebhook=!string.IsNullOrEmpty(webhook.GetProperty("url").GetString());LastCheckedUtc=DateTime.UtcNow;
    }
    public async Task<AdminGroup> Group(long chatId,CancellationToken cancellationToken)
    {
        if(Id<=0)throw new InvalidOperationException("Kết nối Bot trước.");
        var chat=await Call("getChat",new(){["chat_id"]=chatId.ToString(System.Globalization.CultureInfo.InvariantCulture)},cancellationToken);
        var member=await Call("getChatMember",new(){["chat_id"]=chatId.ToString(System.Globalization.CultureInfo.InvariantCulture),["user_id"]=Id.ToString(System.Globalization.CultureInfo.InvariantCulture)},cancellationToken);
        var status=member.GetProperty("status").GetString();
        if(status is "left" or "kicked" || status=="restricted" && (!Flag(member,"is_member")||!Flag(member,"can_send_messages")))throw new InvalidOperationException("Bot chưa là thành viên hoặc bị hạn chế gửi trong nhóm này.");
        if(status is not ("creator" or "administrator" or "member" or "restricted"))throw new InvalidOperationException("Không xác minh được quyền Bot trong nhóm.");
        if(status=="member" && chat.TryGetProperty("permissions",out var permissions) && permissions.TryGetProperty("can_send_messages",out var send) && !send.GetBoolean())throw new InvalidOperationException("Nhóm đang chặn quyền gửi tin của thành viên Bot.");
        if(!TryGroup(chat,out var group)||group.ChatId!=chatId)throw new InvalidOperationException("Đích cần là nhóm/supergroup mà Bot truy cập được.");
        return group;
    }
    public async Task<BotDiscovery> Observe(long? checkpoint,CancellationToken cancellationToken)
    {
        if(Id<=0)throw new InvalidOperationException("Kết nối Bot trước.");
        var webhook=await Call("getWebhookInfo",[],cancellationToken);
        UsesWebhook=!string.IsNullOrEmpty(webhook.GetProperty("url").GetString());
        if(UsesWebhook)throw new InvalidOperationException("Bot đang có webhook. Giữ nguyên webhook GAS; không được dùng getUpdates cho token này. Dùng tài khoản Telegram hoặc bot riêng để tìm nhóm.");
        var args=new Dictionary<string,string>{["limit"]="100",["timeout"]="0"};
        if(checkpoint.HasValue)args["offset"]=checked(checkpoint.Value+1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var updates=await Call("getUpdates",args,cancellationToken);return ParseUpdates(updates);
    }
    public async Task<int> SendTest(long chatId,int topicId,string content,CancellationToken cancellationToken)
        =>await SendMessage(chatId,topicId,content,null,cancellationToken);
    public async Task<int> SendMessage(long chatId,int topicId,string content,object? keyboard,CancellationToken cancellationToken)
        =>await SendMessage(chatId,topicId,content,keyboard,cancellationToken,null);
    internal async Task<int> SendMessage(long chatId,int topicId,string content,object? keyboard,CancellationToken cancellationToken,string? parseMode)
    {
        if(string.IsNullOrWhiteSpace(content)||parseMode==null&&content.Length>4096)throw new ArgumentException("Nội dung thử từ 1–4096 ký tự.");
        var group=await Group(chatId,cancellationToken);
        if(topicId<0||group.Forum!=(topicId>0))throw new ArgumentException("Topic đích không phù hợp loại nhóm. Forum cần Topic ID, nhóm thường dùng toàn nhóm.");
        var args=new Dictionary<string,string>{["chat_id"]=chatId.ToString(System.Globalization.CultureInfo.InvariantCulture),["text"]=content};
        if(keyboard!=null)args["reply_markup"]=JsonSerializer.Serialize(keyboard);
        if(parseMode!=null)args["parse_mode"]=parseMode;
        // General is the default forum thread. Other topics require message_thread_id.
        if(topicId>1)args["message_thread_id"]=topicId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var result=await Call("sendMessage",args,cancellationToken);
        var messageId=result.GetProperty("message_id").GetInt32();
        var returnedThread=result.TryGetProperty("message_thread_id",out var thread)?thread.GetInt32():1;
        if(messageId<=0||result.GetProperty("chat").GetProperty("id").GetInt64()!=chatId||topicId>0&&returnedThread!=topicId)throw new InvalidOperationException("Telegram trả kết quả không khớp đích. Không tự gửi lại; kiểm tra tin trong Telegram.");
        return messageId;
    }
    public Task<JsonElement> BalanceUpdates(long? checkpoint,CancellationToken token)
    {
        if(UsesWebhook)throw new InvalidOperationException("Bot Balance riêng không được có webhook; không sửa webhook bot dự phòng.");
        var args=new Dictionary<string,string>{["limit"]="100",["timeout"]="0",["allowed_updates"]="[\"callback_query\"]"};
        if(checkpoint.HasValue)args["offset"]=(checkpoint.Value+1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Call("getUpdates",args,token);
    }
    public async Task AnswerBalanceCallback(string id,string text,CancellationToken token)=>await Call("answerCallbackQuery",new(){["callback_query_id"]=id,["text"]=text},token);
    public async Task EditBalanceKeyboard(long chatId,int messageId,object keyboard,CancellationToken token)=>await Call("editMessageReplyMarkup",new(){["chat_id"]=chatId.ToString(System.Globalization.CultureInfo.InvariantCulture),["message_id"]=messageId.ToString(System.Globalization.CultureInfo.InvariantCulture),["reply_markup"]=JsonSerializer.Serialize(keyboard)},token);
    internal async Task EditCustomerNotification(long chatId,int messageId,string html,CancellationToken token)
        => await Call("editMessageText",new(){["chat_id"]=chatId.ToString(System.Globalization.CultureInfo.InvariantCulture),["message_id"]=messageId.ToString(System.Globalization.CultureInfo.InvariantCulture),["text"]=html,["parse_mode"]="HTML"},token);
    private async Task<JsonElement> Call(string method,Dictionary<string,string> args,CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if(DateTime.UtcNow<retryUntilUtc)throw new BotApiException(429,"Telegram đang giới hạn tần suất; chờ trước khi gọi lại.",(int)Math.Ceiling((retryUntilUtc-DateTime.UtcNow).TotalSeconds));
        try
        {
            using var form=new FormUrlEncodedContent(args);
            using var response=await http.PostAsync("https://api.telegram.org/bot"+token+"/"+method,form,cancellationToken);
            using var document=JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));var root=document.RootElement;
            if(!root.GetProperty("ok").GetBoolean())
            {
                var code=root.TryGetProperty("error_code",out var error)?error.GetInt32():(int)response.StatusCode;
                var description=(root.TryGetProperty("description",out var text)?text.GetString():null)??"Telegram từ chối yêu cầu.";
                description=description.Replace(token,"[redacted]",StringComparison.Ordinal);
                var retry=root.TryGetProperty("parameters",out var parameters)&&parameters.TryGetProperty("retry_after",out var seconds)?seconds.GetInt32():0;
                if(code==429&&retry>0)retryUntilUtc=DateTime.UtcNow.AddSeconds(retry);
                throw new BotApiException(code,$"Telegram {code}: {description}"+(retry>0?$" · chờ {retry} giây trước khi thử lại.":""),retry);
            }
            if(!response.IsSuccessStatusCode)throw new InvalidOperationException("Telegram trả mã HTTP không thành công.");
            return root.GetProperty("result").Clone();
        }
        catch(HttpRequestException){throw new InvalidOperationException("Không kết nối được Telegram Bot API. Kiểm tra mạng; token không được ghi vào lỗi.");}
        catch(OperationCanceledException) when(!cancellationToken.IsCancellationRequested){throw new InvalidOperationException("Telegram Bot API hết thời gian chờ. Với gửi tin, kiểm tra Telegram trước khi gửi lại.");}
        catch(Exception ex) when(ex is JsonException or KeyNotFoundException or FormatException){throw new InvalidOperationException("Telegram Bot API trả dữ liệu không hợp lệ. Không tự gửi lại yêu cầu gửi tin.");}
    }
    private static bool Flag(JsonElement value,string name)=>value.TryGetProperty(name,out var field)&&field.ValueKind==JsonValueKind.True;
    private static bool TryGroup(JsonElement chat,out AdminGroup group)
    {
        group=null!;
        if(!chat.TryGetProperty("type",out var type)||type.GetString() is not ("group" or "supergroup"))return false;
        var id=chat.GetProperty("id").GetInt64();if(id>=0)throw new InvalidOperationException("Telegram trả Chat ID nhóm không hợp lệ.");
        var title=chat.TryGetProperty("title",out var name)?name.GetString():null;
        group=new(id,string.IsNullOrWhiteSpace(title)?"Nhóm "+id:title,Flag(chat,"is_forum"),"Telegram Bot",DateTime.UtcNow.ToString("O"));return true;
    }
    public static BotDiscovery ParseUpdates(JsonElement updates)
    {
        var groups=new Dictionary<long,AdminGroup>();var topics=new Dictionary<(long,int),AdminTopic>();long? last=null;
        foreach(var update in updates.EnumerateArray())
        {
            var id=update.GetProperty("update_id").GetInt64();if(id<0)throw new InvalidOperationException("Update ID không hợp lệ.");last=Math.Max(last??id,id);
            JsonElement payload=default;
            foreach(var key in new[]{"message","edited_message","my_chat_member"})if(update.TryGetProperty(key,out payload))break;
            if(payload.ValueKind!=JsonValueKind.Object||!payload.TryGetProperty("chat",out var chat)||!TryGroup(chat,out var group))continue;
            if(Flag(payload,"is_topic_message"))group=group with{Forum=true};groups[group.ChatId]=group;
            if(!group.Forum||!payload.TryGetProperty("message_id",out _))continue;
            var topicId=payload.TryGetProperty("message_thread_id",out var thread)?thread.GetInt32():1;
            if(topicId<=0)continue;
            string? title=null;
            foreach(var key in new[]{"forum_topic_created","forum_topic_edited"})if(payload.TryGetProperty(key,out var changed)&&changed.TryGetProperty("name",out var topicName))title=topicName.GetString();
            var source=string.IsNullOrWhiteSpace(title)?"Bot quan sát":"Bot sự kiện";
            var topic=new AdminTopic(group.ChatId,topicId,string.IsNullOrWhiteSpace(title)?"Topic "+topicId:title,source,group.LastSeenAt);
            if(!topics.TryGetValue((group.ChatId,topicId),out var previous)||source!="Bot quan sát")topics[(group.ChatId,topicId)]=topic;
        }
        return new(groups.Values.ToArray(),topics.Values.ToArray(),last);
    }
    public void Dispose()=>http.Dispose();
}
