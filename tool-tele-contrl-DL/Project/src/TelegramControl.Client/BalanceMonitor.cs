using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using TelegramControl.Personal;

namespace TelegramControl.Client;

public sealed record BalanceMonitorSettings(bool Enabled,long ChatId);
public sealed record BalanceDeliveryState(string State,string EventId,int? MessageId,string Fingerprint,int Count,DateTime LastSent,string RowKey,long? OwnerId,DateTime? AcknowledgedAt=null,string AcknowledgedBy="",bool ButtonUpdated=false,string AcknowledgedIn="");

public sealed class BalanceMonitor(PrivateFiles files,AdminStore store)
{
    public static string? AlertType(decimal? balance,decimal? limit)=>balance switch{null=>null,<0=>"NEGATIVE_BALANCE",0=>"ZERO_BALANCE",_ when limit.HasValue&&balance<limit=>"BELOW_LIMIT",_ when limit.HasValue&&balance==limit=>"AT_LIMIT",_=>null};
    private static string Hash(string value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..20];
    public static string Fingerprint(SheetBalance row)=>$"{AlertType(row.Balance,row.Limit)}|{row.Balance?.ToString("G29",CultureInfo.InvariantCulture)}|{row.Limit?.ToString("G29",CultureInfo.InvariantCulture)}";
    public static bool Due(BalanceDeliveryState? state,DateTime now)=>state==null||state.State=="sent"&&now-(state.AcknowledgedAt is {} ack&&ack>state.LastSent?ack:state.LastSent)>=TimeSpan.FromMinutes(state.AcknowledgedAt.HasValue||state.Count>=3?120:2);
    // Same identity as GAS. The source has no stable customer ID; moving a row can start a new cycle.
    public static string RowKey(SheetsSetup source,SheetBalance row)=>Hash($"{source.SpreadsheetId}:{source.WorksheetId}:{row.SourceRow}");
    internal const string GlobalTopicName="global_balance";
    internal static int ResolveTopic(AdminTopic[] topics,string name)
    {
        var matches=topics.Where(t=>t.TopicId>1&&t.Title.Equals(name,StringComparison.OrdinalIgnoreCase)).ToArray();
        if(matches.Length!=1)throw new ArgumentException("Cần đúng một Topic đã lấy từ Telegram: "+name);
        return matches[0].TopicId;
    }
    private static object Keyboard(BalanceDeliveryState state)=>new{inline_keyboard=new[]{new[]{new{text=state.AcknowledgedAt is {} at?$"✅ {state.AcknowledgedBy} · {state.AcknowledgedIn} · {at.ToLocalTime():dd/MM HH:mm}":"✅ Xác nhận thông tin",callback_data="bal:"+state.RowKey+":"+Hash(state.Fingerprint)}}}};
    public async Task<int> Send(BalanceMonitorSettings settings,(SheetsSetup Source,SheetBalance[] Rows)[] snapshots,TelegramBotConnection bot,long adminId,CancellationToken token)
    {
        if(!settings.Enabled)return 0;
        if(settings.ChatId>=0||snapshots.Select(x=>x.Source.SourceName).Any(string.IsNullOrWhiteSpace))throw new ArgumentException("Chọn nhóm nhận và đặt tên từng nguồn trong BOT-CONTROL trước khi bật Balance.");
        var topics=store.Topics(settings.ChatId);
        var global=ResolveTopic(topics,GlobalTopicName);
        var routes=snapshots.Select(x=>ResolveTopic(topics,x.Source.SourceName+"_balance")).ToArray();
        var stateFile=$"balance-deliveries-{bot.Id}-{settings.ChatId}.bin";
        var checkpointFile=$"balance-callback-{bot.Id}-{settings.ChatId}.bin";
        var states=files.ReadJson<Dictionary<string,BalanceDeliveryState>>(stateFile)??[];
        var current=snapshots.SelectMany(s=>s.Rows.Select(r=>(Key:RowKey(s.Source,r),Row:r,OwnerId:s.Source.SourceOwnerId))).ToDictionary(x=>x.Key);
        foreach(var key in states.Keys.ToArray())
        {
            var state=states[key];
            if(key.EndsWith(":1",StringComparison.Ordinal)||!current.TryGetValue(state.RowKey,out var value)||!value.Row.Follow||value.Row.Balance.HasValue&&(AlertType(value.Row.Balance,value.Row.Limit)==null||state.Fingerprint!=Fingerprint(value.Row)))states.Remove(key);
        }
        files.WriteJson(stateFile,states);
        var checkpoint=files.ReadJson<long?>(checkpointFile);
        foreach(var update in (await bot.BalanceUpdates(checkpoint,token)).EnumerateArray())
        {
            var updateId=update.GetProperty("update_id").GetInt64();
            if(update.TryGetProperty("callback_query",out var query)&&query.TryGetProperty("data",out var data)&&data.GetString() is {} callback&&callback.StartsWith("bal:",StringComparison.Ordinal))
            {
                var parts=callback.Split(':');var accepted=false;
                if(parts.Length==3&&current.TryGetValue(parts[1],out var value)&&value.Row.Follow&&value.Row.Balance.HasValue&&Hash(Fingerprint(value.Row))==parts[2]&&query.TryGetProperty("message",out var message)&&message.GetProperty("chat").GetProperty("id").GetInt64()==settings.ChatId&&message.TryGetProperty("message_thread_id",out var thread)&&thread.GetInt32()>1)
                {
                    var user=query.GetProperty("from");var userId=user.GetProperty("id").GetInt64();
                    var related=states.Where(s=>s.Value.RowKey==parts[1]&&Hash(s.Value.Fingerprint)==parts[2]).ToArray();
                    if((userId==adminId||userId==value.OwnerId)&&related.Length>0&&message.TryGetProperty("from",out var sender)&&sender.GetProperty("id").GetInt64()==bot.Id)
                    {
                        var threadId=thread.GetInt32();
                        var location=topics.FirstOrDefault(t=>t.TopicId==threadId)?.Title??"Topic "+threadId;
                        foreach(var pair in related)if(pair.Value.AcknowledgedAt==null)states[pair.Key]=pair.Value with{AcknowledgedAt=DateTime.UtcNow,AcknowledgedBy=(user.TryGetProperty("first_name",out var name)?name.GetString():null)??userId.ToString(CultureInfo.InvariantCulture),AcknowledgedIn=location};
                        files.WriteJson(stateFile,states);accepted=true;
                    }
                }
                try{await bot.AnswerBalanceCallback(query.GetProperty("id").GetString()!,accepted?"Đã xác nhận thông tin":"Không có quyền hoặc cảnh báo đã thay đổi",token);}
                catch(BotApiException ex) when(ex.Code==400&&ex.Message.Contains("query is too old",StringComparison.OrdinalIgnoreCase)){}
            }
            files.WriteJson(checkpointFile,updateId);
        }
        var sent=0;
        for(var i=0;i<snapshots.Length;i++)
        {
            var (source,rows)=snapshots[i];
            foreach(var row in rows)
            {
                token.ThrowIfCancellationRequested();
                var key=RowKey(source,row);
                // Missing values are not proof of recovery. Only a valid healthy balance rearms an alert.
                if(!row.Follow||row.Balance is null)continue;
                if(AlertType(row.Balance,row.Limit) is not {} type)
                {
                    states.Remove(key+":"+settings.ChatId+":"+routes[i]);states.Remove(key+":"+settings.ChatId+":"+global);
                    continue;
                }
                var title=type switch{"NEGATIVE_BALANCE"=>"🔴 SỐ DƯ KHÁCH HÀNG ĐANG BỊ ÂM","ZERO_BALANCE"=>"❌ SỐ DƯ KHÁCH HÀNG KHÔNG ĐỦ","BELOW_LIMIT"=>"⚠️ SỐ DƯ KHÁCH HÀNG DƯỚI GIỚI HẠN",_=>"🎯 SỐ DƯ KHÁCH HÀNG ĐÃ ĐẠT GIỚI HẠN"};
                var checkedAt=DateTime.Now;
                const string amountFormat="0.############################";
                var balance=row.Balance.Value.ToString(amountFormat,CultureInfo.InvariantCulture);
                var limit=row.Limit?.ToString(amountFormat,CultureInfo.InvariantCulture);
                var content=$"{title}\nKhách: {row.Customer}\nNguồn: {source.SourceName}\nSố dư: {balance}\nLimit: {limit??"Chưa thiết lập"}\n{source.Url}\nHàng: {row.SourceRow}\n{checkedAt:dd/MM/yyyy HH:mm:ss}";
                var message=$"{title}\n{SpendReport.Divider}\n👤 Khách hàng: {row.Customer}\n📂 Nguồn: {source.SourceName}\n🔢 Dòng dữ liệu: {row.SourceRow}\n💰 Số dư còn lại: {SpendReport.Money(row.Balance.Value)}\n🎯 Limit: {(row.Limit is {} threshold?SpendReport.Money(threshold):"Chưa thiết lập")}\n{SpendReport.Divider}\n🕐 Thời gian kiểm tra: {checkedAt:dd/MM/yyyy HH:mm:ss}";
                if(message.Length>4096)throw new ArgumentException("Tên khách hoặc nguồn quá dài để gửi Telegram.");
                foreach(var topic in new[]{routes[i],global}.Distinct())
                {
                    var deliveryKey=key+":"+settings.ChatId+":"+topic;
                    states.TryGetValue(deliveryKey,out var previous);
                    if(!Due(previous,DateTime.UtcNow))continue;
                    var eventId=Guid.NewGuid().ToString();
                    var sharedAck=states.Values.FirstOrDefault(s=>s.RowKey==key&&s.Fingerprint==Fingerprint(row)&&s.AcknowledgedAt.HasValue);
                    var pending=new BalanceDeliveryState("pending",eventId,null,Fingerprint(row),previous?.Count??0,previous?.LastSent??DateTime.MinValue,key,source.SourceOwnerId,sharedAck?.AcknowledgedAt,sharedAck?.AcknowledgedBy??"",false,sharedAck?.AcknowledgedIn??"");
                    store.RecordBalanceDelivery(eventId,row.Customer,content,settings.ChatId,topic,"pending");
                    states[deliveryKey]=pending;files.WriteJson(stateFile,states);
                    try
                    {
                        var id=await bot.SendMessage(settings.ChatId,topic,message,Keyboard(pending),token);
                        states[deliveryKey]=pending with{State="sent",MessageId=id,LastSent=DateTime.UtcNow,Count=pending.Count+1,ButtonUpdated=pending.AcknowledgedAt.HasValue};files.WriteJson(stateFile,states);
                        store.RecordBalanceDelivery(eventId,row.Customer,content,settings.ChatId,topic,"sent",id);sent++;
                    }
                    catch
                    {
                        states[deliveryKey]=pending with{State="unknown"};files.WriteJson(stateFile,states);
                        store.RecordBalanceDelivery(eventId,row.Customer,content,settings.ChatId,topic,"unknown");
                        throw;
                    }
                    await Task.Delay(1100,token);
                }
            }
        }
        foreach(var pair in states.Where(s=>s.Value.AcknowledgedAt.HasValue&&s.Value.MessageId.HasValue&&!s.Value.ButtonUpdated).ToArray())
        {
            var state=pair.Value;
            try{await bot.EditBalanceKeyboard(settings.ChatId,state.MessageId!.Value,Keyboard(state),token);}
            catch(BotApiException ex) when(ex.Code==400&&ex.Message.Contains("message is not modified",StringComparison.OrdinalIgnoreCase)){}
            states[pair.Key]=state with{ButtonUpdated=true};files.WriteJson(stateFile,states);
        }
        files.WriteJson(stateFile,states);return sent;
    }
}
