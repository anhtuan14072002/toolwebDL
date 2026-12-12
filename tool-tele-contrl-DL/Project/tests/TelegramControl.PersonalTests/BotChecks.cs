using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using TelegramControl.Client;
using TelegramControl.Personal;

internal static class BotChecks
{
    private const string Token="123456789:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const long ChatId=-1000000000123;
    private sealed class FakeBot(Func<string,Dictionary<string,string>,HttpResponseMessage> respond):HttpMessageHandler
    {
        public List<(string Method,Dictionary<string,string> Args)> Calls {get;}=[];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();var method=request.RequestUri!.AbsolutePath.Split('/').Last();
            var text=await request.Content!.ReadAsStringAsync(cancellationToken);var args=new Dictionary<string,string>();
            foreach(var part in text.Split('&',StringSplitOptions.RemoveEmptyEntries)){var pair=part.Split('=',2);args[Uri.UnescapeDataString(pair[0])]=Uri.UnescapeDataString(pair.Length>1?pair[1].Replace('+',' '):"");}
            Calls.Add((method,args));return respond(method,args);
        }
    }
    private static HttpResponseMessage Ok(object value)=>new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(new{ok=true,result=value}))};
    private static HttpResponseMessage Error(int code,string description,int retry=0)=>new((HttpStatusCode)code){Content=new StringContent(JsonSerializer.Serialize(new{ok=false,error_code=code,description,parameters=new{retry_after=retry}}))};
    private static HttpResponseMessage Standard(string method,Dictionary<string,string> args)=>method switch
    {
        "getMe"=>Ok(new{id=123456789L,is_bot=true,username="synthetic_bot"}),
        "getWebhookInfo"=>Ok(new{url=""}),
        "getChat"=>Ok(new{id=ChatId,type="supergroup",title="Nhóm test",is_forum=true}),
        "getChatMember"=>Ok(new{status="administrator"}),
        "sendMessage"=>Ok(new{message_id=55,chat=new{id=ChatId},message_thread_id=args.TryGetValue("message_thread_id",out var id)?int.Parse(id):1}),
        "getUpdates"=>Ok(Array.Empty<object>()),
        "answerCallbackQuery" or "editMessageReplyMarkup" or "editMessageText"=>Ok(true),
        _=>throw new Exception("Unexpected method: "+method)
    };
    public static async Task Run(string directory,Action<bool,string> check)
    {
        var now=DateTime.UtcNow;
        using(var customerVm=new AdminViewModel(Path.Combine(directory,"customer-tags")))
        {
            const long sourceChat=-1000000000456;
            var store=customerVm.Store;
            store.SaveGroup(new(ChatId,"Monitor",true));store.SaveTopic(new(ChatId,132,"CSKH - Chung"));
            store.SaveGroup(new(sourceChat,"Khách hàng <A>",true));store.SaveTopic(new(sourceChat,10,"Hỗ trợ"));store.SaveTopic(new(sourceChat,11,"Khác"));
            store.SetTopicFollowed(ChatId,132,true);
            store.SetTopicsFollowed([(sourceChat,10,true),(ChatId,132,false)]);
            check(store.Topics(sourceChat).Single(t=>t.TopicId==10).Followed
                &&!store.Topics(sourceChat).Single(t=>t.TopicId==11).Followed
                &&!store.Topics(ChatId).Single().Followed,"bulk follow saves changes across groups and leaves other topics untouched");
            var active=store.SaveEmployee(new AdminEmployee{Name="An & Bình",TelegramUserId=55});
            store.SaveAssignment(new(active,sourceChat,10,"Thủ công",true));
            var second=store.SaveEmployee(new AdminEmployee{Name="Dương",TelegramUserId=66});
            store.SaveAssignment(new(second,sourceChat,10,"Thủ công",true));
            customerVm.Files.WriteJson("balance-monitor.bin",new BalanceMonitorSettings(false,ChatId));
            var fake=new FakeBot(Standard);customerVm.SaveBot(Token);await customerVm.ConnectBot(default,fake);
            var at=new DateTime(2026,11,27,18,0,0,DateTimeKind.Utc);
            var message=new LocalMessage("channel",456,123,10,999,"Khách <A>","Chào anh & chị",at,at,false,false,false);
            await customerVm.NotifyCustomerMessage(message,default);
            await customerVm.NotifyCustomerMessage(message,default);
            await customerVm.NotifyCustomerMessage(message with {MessageId=124,TopicId=11},default);
            await customerVm.NotifyCustomerMessage(message with {MessageId=125,IsBot=true},default);
            var reply=message with {MessageId=126,SenderId=55,ReplyToId=123,AtUtc=at.AddMinutes(1)};
            await customerVm.NotifyCustomerMessage(reply,default);
            await customerVm.NotifyCustomerMessage(reply,default);
            await customerVm.NotifyCustomerMessage(reply with {MessageId=127,SenderId=66,AtUtc=at.AddMinutes(2)},default);
            await customerVm.NotifyCustomerMessage(reply with {MessageId=128,AtUtc=at.AddMinutes(3)},default);
            var sends=fake.Calls.Where(c=>c.Method=="sendMessage").ToArray();
            var updates=fake.Calls.Where(c=>c.Method=="editMessageText").ToArray();
            var html=sends[0].Args["text"];
            check(typeof(TL.UpdateNewMessage).IsAssignableFrom(typeof(TL.UpdateNewChannelMessage))&&sends.Length==1
                &&sends[0].Args["message_thread_id"]=="132"&&sends[0].Args["parse_mode"]=="HTML"
                &&html.StartsWith($"<b>28/11/2026 01:00:00</b> · <a href=\"tg://user?id=55\">{WebUtility.HtmlEncode("An & Bình")}</a>, <a href=\"tg://user?id=66\">{WebUtility.HtmlEncode("Dương")}</a>\n\n")
                &&html.Contains($"<b>Tin nhắn mới trong {WebUtility.HtmlEncode("Khách hàng <A> / Hỗ trợ")}</b>\n\n<b>Tên khách:</b> {WebUtility.HtmlEncode(message.Sender)}\n<b>Tin nhắn của khách:</b>\n{WebUtility.HtmlEncode(message.Text)}\n\n<a href=\"https://t.me/c/456/10/123\">Đi tới</a>")
                &&updates.Length==2&&updates.All(c=>c.Args["message_id"]=="55")
                &&updates[0].Args["text"]==$"{html} · <b>{WebUtility.HtmlEncode("An & Bình")} đã trả lời</b> (28/11/2026 01:01:00)"
                &&updates[1].Args["text"]==$"{updates[0].Args["text"]} · <b>{WebUtility.HtmlEncode("Dương")} đã trả lời</b> (28/11/2026 01:02:00)",
                "CSKH dates the tags and retains the first reply timestamp for every assigned responder");

            var firstRoute=TelegramGroupIds.NotificationDestination("","t.me/c/789/21/400");
            var secondRoute=TelegramGroupIds.NotificationDestination("-1000000000987","22");
            store.SaveEmployee(store.Employees().Single(e=>e.Id==active) with
                {NotificationChatId=firstRoute.ChatId,NotificationTopicId=firstRoute.TopicId});
            store.SaveEmployee(store.Employees().Single(e=>e.Id==second) with
                {NotificationChatId=secondRoute.ChatId,NotificationTopicId=secondRoute.TopicId});
            customerVm.Files.Delete("balance-monitor.bin");
            var privateBot=new FakeBot((method,args)=>method switch
            {
                "getChat"=>Ok(new{id=long.Parse(args["chat_id"]),type="supergroup",is_forum=true}),
                "sendMessage"=>Ok(new{message_id=56,chat=new{id=long.Parse(args["chat_id"])},message_thread_id=int.Parse(args["message_thread_id"])}),
                _=>Standard(method,args)
            });
            await customerVm.ConnectBot(default,privateBot);
            await customerVm.NotifyCustomerMessage(message with {MessageId=129},default);
            var routed=privateBot.Calls.Where(c=>c.Method=="sendMessage").Select(c=>c.Args).ToArray();
            check(routed.Length==2
                &&routed[0]["chat_id"]=="-1000000000789"&&routed[0]["message_thread_id"]=="21"
                &&routed[0]["text"].Contains("tg://user?id=55")&&!routed[0]["text"].Contains("tg://user?id=66")
                &&routed[1]["chat_id"]=="-1000000000987"&&routed[1]["message_thread_id"]=="22"
                &&routed[1]["text"].Contains("tg://user?id=66")&&!routed[1]["text"].Contains("tg://user?id=55"),
                "CSKH sends each employee's mention to their saved private group and topic without a shared destination");

            var inaccessible=new FakeBot((method,args)=>method switch
            {
                "getChat" when args["chat_id"]=="-1000000000987"=>Error(400,"Bad Request: chat not found"),
                "getChat"=>Ok(new{id=long.Parse(args["chat_id"]),type="supergroup",is_forum=true}),
                "sendMessage"=>Ok(new{message_id=57,chat=new{id=long.Parse(args["chat_id"])},message_thread_id=int.Parse(args["message_thread_id"])}),
                _=>Standard(method,args)
            });
            await customerVm.ConnectBot(default,inaccessible);
            string? routeError=null;
            try{await customerVm.NotifyCustomerMessage(message with {MessageId=130},default);}
            catch(InvalidOperationException ex){routeError=ex.Message;}
            check(routeError is not null&&routeError.Contains("Dương")&&routeError.Contains("Chat -1000000000987 / Topic 22")
                &&routeError.Contains("@synthetic_bot")&&inaccessible.Calls.Single(c=>c.Method=="sendMessage").Args["chat_id"]=="-1000000000789",
                "CSKH names the inaccessible private route and sends only to the reachable employee");
        }
        using var reportValues=JsonDocument.Parse("""
            [["","Total spend","Balance"],["Tổng",999999,999999],
             ["Đúng ngưỡng",1000,569,"","","",500],
             ["Vượt ngưỡng",2345.125,7124.49,"","","",922.75]]
            """);
        var report=SpendReport.Build([("Dương",[]),("Kiều",GoogleSheetsConnection.ParseBalance(reportValues.RootElement,true))],
            new DateTimeOffset(2026,11,23,18,5,0,TimeSpan.Zero));
        check(report.Contains("24/11/2026 01:05:00")&&report.Contains("Chi tiêu hôm nay: $1,423\n")&&report.Contains("Tổng chi tiêu tháng: $3,345\n")
            &&report.Contains("Số dư còn lại: $7,693\n")&&report.Contains("Chi tiêu hôm nay: $923\n")
            &&report.Contains("Top 0\nKhông có")&&report.Contains("Top 1\n1. Vượt ngưỡng")&&!report.Contains("Đúng ngưỡng")
            &&SpendReport.Split(report).SequenceEqual(new[]{report}),"Spend report reads B/G, uses local report time, and filters strictly above $500");
        var firstSlot=new DateTimeOffset(2026,11,24,1,5,0,TimeSpan.FromHours(7));
        check(Enumerable.Range(0,4).All(index=>
        {
            var slot=firstSlot.AddMinutes(index*15);
            return SpendReport.PendingSlot(slot.AddSeconds(-1),null)==null
                &&SpendReport.PendingSlot(slot,null)==slot
                &&SpendReport.PendingSlot(slot.AddMinutes(10).AddSeconds(-1),null)==slot
                &&SpendReport.PendingSlot(slot.AddMinutes(10),null)==null
                &&SpendReport.PendingSlot(slot.AddMinutes(1),slot.ToUniversalTime())==null;
        }),"Scheduled reports use the four GAS slots, catch up within ten minutes, and skip slots already attempted");
        check(BalanceMonitor.AlertType(-1,null)=="NEGATIVE_BALANCE"&&BalanceMonitor.AlertType(0,null)=="ZERO_BALANCE"&&BalanceMonitor.AlertType(1,2)=="BELOW_LIMIT"&&BalanceMonitor.AlertType(2,2)=="AT_LIMIT"&&BalanceMonitor.AlertType(3,2)==null&&BalanceMonitor.AlertType(null,2)==null&&BalanceMonitor.AlertType(1,null)==null,"Balance classifications match GAS priority and never invent a limit");
        var sent=new BalanceDeliveryState("sent","event",55,"fingerprint",1,now,"row",123);
        check(!BalanceMonitor.Due(sent,now.AddSeconds(119))&&BalanceMonitor.Due(sent,now.AddMinutes(2)),"GAS quick reminder boundary is two minutes");
        check(!BalanceMonitor.Due(sent with{Count=3},now.AddMinutes(119))&&BalanceMonitor.Due(sent with{Count=3},now.AddMinutes(120)),"GAS switches to two-hour reminders after three sends");
        check(!BalanceMonitor.Due(sent with{AcknowledgedAt=now.AddMinutes(1)},now.AddMinutes(120))&&BalanceMonitor.Due(sent with{AcknowledgedAt=now.AddMinutes(1)},now.AddMinutes(121)),"ACK restarts the two-hour clock from latest activity");
        check(!BalanceMonitor.Due(sent with{State="unknown"},now.AddDays(1))&&!BalanceMonitor.Due(sent with{State="pending"},now.AddDays(1)),"pending and ambiguous Balance sends are never retried automatically");
        using(var monitorVm=new AdminViewModel(Path.Combine(directory,"balance-monitor")))
        {
            monitorVm.Store.SaveGroup(new(ChatId,"Monitor",true));monitorVm.Store.SaveTopic(new(ChatId,2,"global_balance"));monitorVm.Store.SaveTopic(new(ChatId,3,"Dương_balance"));
            var fake=new FakeBot(Standard);monitorVm.SaveBot(Token);await monitorVm.ConnectBot(default,fake);
            var source=SheetsSetup.FromLink("balance","https://docs.google.com/spreadsheets/d/balance/edit#gid=0") with{SourceName="Dương",SourceOwnerId=123};
            var row=new SheetBalance("Trùng tên",569.5m,true,5000.49m,3);var other=row with{SourceRow=4,Follow=false};
            var monitor=new BalanceMonitor(monitorVm.Files,monitorVm.Store);var config=new BalanceMonitorSettings(true,ChatId);
            check(await monitor.Send(config,[(source,[row,other])],monitorVm.Bot!,999,default)==2,"Balance sends followed low rows to source and global");
            var requests=fake.Calls.Where(c=>c.Method=="sendMessage").ToArray();
            check(requests.Select(c=>c.Args.GetValueOrDefault("message_thread_id")).SequenceEqual(new[]{"3","2"})&&requests.All(c=>c.Args.ContainsKey("reply_markup")),"Balance uses the exact two topics and both messages include ACK buttons");
            check(requests.All(c=>c.Args["text"].Contains("👤 Khách hàng: Trùng tên\n📂 Nguồn: Dương\n🔢 Dòng dữ liệu: 3\n💰 Số dư còn lại: $570\n🎯 Limit: $5,000\n━━━━━━━━━━━━━━\n🕐 Thời gian kiểm tra:",StringComparison.Ordinal)),"Balance message rounds amounts to whole dollars in every destination");
            var file=$"balance-deliveries-{monitorVm.Bot!.Id}-{ChatId}.bin";
            var states=monitorVm.Files.ReadJson<Dictionary<string,BalanceDeliveryState>>(file)!;
            var legacyGeneralKey=$"{BalanceMonitor.RowKey(source,row)}:{ChatId}:1";
            states[legacyGeneralKey]=states.Values.First() with{MessageId=999};
            monitorVm.Files.WriteJson(file,states);
            check(await new BalanceMonitor(monitorVm.Files,monitorVm.Store).Send(config,[(source,[row,other])],monitorVm.Bot!,999,default)==0,"restart preserves durable Balance deduplication");
            check(!monitorVm.Files.ReadJson<Dictionary<string,BalanceDeliveryState>>(file)!.ContainsKey(legacyGeneralKey),"legacy General message is retired without editing or resending it");
            var callback=JsonDocument.Parse(requests[0].Args["reply_markup"]).RootElement.GetProperty("inline_keyboard")[0][0].GetProperty("callback_data").GetString()!;
            monitorVm.DisconnectBot();long callbackUser=456;
            var ackHttp=new FakeBot((method,args)=>method=="getUpdates"?Ok(new[]{new{update_id=1L,callback_query=new{id="callback",data=callback,from=new{id=callbackUser,first_name="Owner"},message=new{message_id=55,from=new{id=123456789L},chat=new{id=ChatId},message_thread_id=3}}}}):Standard(method,args));
            await monitorVm.ConnectBot(default,ackHttp);await monitor.Send(config,[(source,[row,other])],monitorVm.Bot!,999,default);
            check(ackHttp.Calls.Any(c=>c.Method=="answerCallbackQuery"&&c.Args["text"].Contains("Không có quyền")),"unauthorized Telegram user cannot ACK a Balance episode");
            callbackUser=123;await monitor.Send(config,[(source,[row,other])],monitorVm.Bot!,999,default);
            check(ackHttp.Calls.Count(c=>c.Method=="editMessageReplyMarkup")==2,"owner ACK synchronizes both buttons without sending new messages");
            states=monitorVm.Files.ReadJson<Dictionary<string,BalanceDeliveryState>>(file)!;
            check(states.Values.All(s=>s.AcknowledgedAt.HasValue&&s.AcknowledgedBy=="Owner"),"ACK identity and time persist across all destinations");
            await monitor.Send(config,[(source,[row,other])],monitorVm.Bot!,999,default);
            check(ackHttp.Calls.Count(c=>c.Method=="editMessageReplyMarkup")==2,"ACK buttons are edited once rather than consuming quota every scan");
            check(BalanceMonitor.Fingerprint(row with{Balance=1.0m})==BalanceMonitor.Fingerprint(row with{Balance=1m}),"numeric formatting changes do not restart GAS alert cycle");
            check(states.Count==2&&monitorVm.Store.Alerts().All(a=>a.Status=="sent"),"actual Balance delivery statuses are stored in SQLite and DPAPI");
            check(BalanceMonitor.RowKey(source,row)!=BalanceMonitor.RowKey(source,other)&&BalanceMonitor.Fingerprint(row)!=BalanceMonitor.Fingerprint(row with{Limit=10}),"duplicate names remain distinct and limit changes reset fingerprint");
            await monitor.Send(config,[(source,[row with{Balance=20,Limit=10}])],monitorVm.Bot!,999,default);
            check(monitorVm.Files.ReadJson<Dictionary<string,BalanceDeliveryState>>(file)!.Count==0,"healthy snapshot clears the old Balance episode");
            monitorVm.DisconnectBot();var uncertain=new FakeBot((method,args)=>method=="sendMessage"&&args.GetValueOrDefault("message_thread_id")=="3"?throw new HttpRequestException("Lost response"):Standard(method,args));await monitorVm.ConnectBot(default,uncertain);
            try{await monitor.Send(config,[(source,[row])],monitorVm.Bot!,999,default);throw new Exception("Lost response accepted");}catch(InvalidOperationException){check(monitorVm.Files.ReadJson<Dictionary<string,BalanceDeliveryState>>(file)!.Values.Single().State=="unknown","ambiguous Balance failure persists unknown before returning");}
            await monitor.Send(config,[(source,[row])],monitorVm.Bot!,999,default);
            check(uncertain.Calls.Count(c=>c.Method=="sendMessage")==2,"unknown source send is not repeated and global receives its alert");
        }
        check(TelegramGroupIds.ToBotId("channel",123)==ChatId&&TelegramGroupIds.ToChannelId(ChatId)==123&&TelegramGroupIds.ToBotId("chat",123)==-123,"Reader converts MTProto IDs to Bot API IDs without ambiguous string prefixing");
        try{TelegramGroupIds.ToBotId("user",123);throw new Exception("Private peer accepted");}catch(ArgumentException){check(true,"Reader group conversion rejects private users");}
        var path=Path.Combine(directory,"admin-v1-migration.db");
        using(var db=new SqliteConnection("Data Source="+path))
        {
            db.Open();using var c=db.CreateCommand();c.CommandText="""
                CREATE TABLE Employees(Id INTEGER PRIMARY KEY,Active INTEGER,Deleted INTEGER);
                CREATE TABLE Assignments(EmployeeId INTEGER,ChatId INTEGER,TopicId INTEGER,Enabled INTEGER);
                INSERT INTO Employees VALUES(1,1,0);
                INSERT INTO Assignments VALUES(1,-1000000000123,10,1);
                CREATE TABLE TelegramGroups(ChatId INTEGER PRIMARY KEY,Title TEXT NOT NULL,Forum INTEGER NOT NULL);
                CREATE TABLE TelegramTopics(ChatId INTEGER NOT NULL,TopicId INTEGER NOT NULL,Title TEXT NOT NULL,DiscoverySource TEXT NOT NULL,PRIMARY KEY(ChatId,TopicId));
                INSERT INTO TelegramGroups VALUES(-1000000000123,'Nhóm cũ',1);
                INSERT INTO TelegramTopics VALUES(-1000000000123,10,'Topic cũ','Nhập thủ công');
                PRAGMA user_version=1;
                """;c.ExecuteNonQuery();
        }
        using(var migrated=new AdminStore(path))check(migrated.Groups().Single().Title=="Nhóm cũ"&&migrated.Topics(ChatId).Single().Title=="Topic cũ"&&migrated.Topics(ChatId).Single().Followed&&migrated.Groups().Single().LastSeenAt=="","Admin schema v1 upgrades to v6 without losing group/topic mappings");
        using(var store=new AdminStore(Path.Combine(directory,"discovery.db")))
        {
            var employee=store.SaveEmployee(new AdminEmployee{Name="DƯƠNG"});store.SaveGroup(new(ChatId,"Nhóm nhập",true));store.SaveTopic(new(ChatId,10,"Tên đã xác nhận"));store.SaveAssignment(new(employee,ChatId,10,"Balance",true));
            store.ImportDiscovery([new(ChatId,"Nhóm mới",true,"Telegram Reader","2026-11-16T00:00:00Z")],[new(ChatId,10,"Tên Reader","Telegram Reader","2026-11-16T00:00:00Z")]);
            store.ImportDiscovery([],[new(ChatId,10,"Topic 10","Bot quan sát","2026-11-16T01:00:00Z")],1,100);
            check(store.Topics(ChatId).Single().Title=="Tên Reader"&&store.Assignments(employee).Single().Enabled,"Bot placeholder never overwrites known topic name or employee assignment");
            check(store.BotCheckpoint(1)==100&&store.BotCheckpoint(2)==null,"Bot update checkpoint is scoped to verified numeric Bot ID");
            try{store.ImportDiscovery([new(-900,"Nhóm sẽ rollback",false)],[new(-999,10,"Sai nhóm")],1,101);throw new Exception("Broken discovery accepted");}catch(ArgumentException){check(!store.Groups().Any(g=>g.ChatId==-900)&&store.BotCheckpoint(1)==100,"discovery and checkpoint commit atomically; bad batch rolls back both");}
            store.ImportDiscovery([],[],1,99);check(store.BotCheckpoint(1)==100,"older Bot batch cannot move update checkpoint backward");
            using(var stale=new SqliteConnection("Data Source="+Path.Combine(directory,"discovery.db"))){stale.Open();using var c=stale.CreateCommand();c.CommandText="UPDATE BotCheckpoints SET UpdatedAt='2020-01-01T00:00:00Z' WHERE BotId=1";c.ExecuteNonQuery();}
            check(store.BotCheckpoint(1)==null,"stale Bot offset is omitted before Telegram can restart update IDs after idle week");
            store.ImportDiscovery([],[],1,5);check(store.BotCheckpoint(1)==5,"fresh sequence replaces expired Bot checkpoint instead of discarding lower update IDs");
        }
        using(var document=JsonDocument.Parse("""
            [{"update_id":5,"message":{"message_id":1,"chat":{"id":-1000000000123,"type":"supergroup","title":"A","is_forum":true},"message_thread_id":10,"forum_topic_created":{"name":"DƯƠNG"}}},
             {"update_id":6,"message":{"message_id":2,"chat":{"id":-1000000000123,"type":"supergroup","title":"A","is_forum":true},"message_thread_id":10,"is_topic_message":true}},
             {"update_id":7,"message":{"message_id":3,"chat":{"id":77,"type":"private"},"text":"secret ignored"}},
             {"update_id":8,"my_chat_member":{"chat":{"id":-456,"type":"group","title":"B"}}}]
            """))
        {
            var batch=TelegramBotConnection.ParseUpdates(document.RootElement);
            check(batch.Groups.Length==2&&batch.Topics.Single().Title=="DƯƠNG"&&batch.LastUpdateId==8,"Bot discovers observed groups/topics, ignores private content and keeps named topic across generic messages");
        }
        var handler=new FakeBot(Standard);using(var bot=new TelegramBotConnection(Token,handler))
        {
            await bot.Verify(default);check(bot.Id==123456789&&bot.LastCheckedUtc!=null&&!bot.UsesWebhook,"Bot status is verified by getMe and getWebhookInfo");
            var batch=await bot.Observe(50,default);check(batch.LastUpdateId==null&&handler.Calls.Last().Args["offset"]=="51","Bot observation resumes from persisted checkpoint plus one without dropping updates");
            await bot.SendTest(ChatId,10,"Kiểm tra",default);check(handler.Calls.Last().Args["message_thread_id"]=="10"&&handler.Calls.Last().Args["chat_id"]==ChatId.ToString(),"send test targets exact Bot API group and forum thread");
            await bot.SendTest(ChatId,1,"General",default);check(!handler.Calls.Last().Args.ContainsKey("message_thread_id"),"General forum test uses default thread rather than an invalid thread override");
            check(!handler.Calls.Any(c=>c.Method is "deleteWebhook" or "setWebhook"),"Bot operations never alter existing webhook configuration");
        }
        var webhookHandler=new FakeBot((method,args)=>method=="getWebhookInfo"?Ok(new{url="https://example.invalid/gas"}):Standard(method,args));
        using(var bot=new TelegramBotConnection(Token,webhookHandler))
        {
            await bot.Verify(default);try{await bot.Observe(null,default);throw new Exception("Webhook polling allowed");}catch(InvalidOperationException){check(webhookHandler.Calls.All(c=>c.Method!="getUpdates"),"GAS webhook blocks getUpdates before updates can be consumed");}
        }
        var errors=new FakeBot((_,_)=>Error(401,"Unauthorized "+Token));using(var bot=new TelegramBotConnection(Token,errors))
        {
            try{await bot.Verify(default);throw new Exception("Bad token accepted");}catch(BotApiException e){check(e.Code==401&&!e.ToString().Contains(Token),"Bot auth errors expose code while redacting token");}
        }
        var flood=new FakeBot((_,_)=>Error(429,"Too Many Requests",60));using(var bot=new TelegramBotConnection(Token,flood))
        {
            for(var i=0;i<2;i++)try{await bot.Verify(default);}catch(BotApiException e){check(e.Code==429&&e.RetryAfter>0,"Bot preserves retry_after without automatic request retry");}
            check(flood.Calls.Count==1,"flood cooldown prevents repeated outbound requests");
        }
        var transport=new FakeBot((_,_)=>throw new HttpRequestException("Request failed https://api.telegram.org/bot"+Token));using(var bot=new TelegramBotConnection(Token,transport))
        {
            try{await bot.Verify(default);throw new Exception("Network error ignored");}catch(InvalidOperationException e){check(!e.ToString().Contains(Token),"HTTP transport exception never leaks token-bearing request URI");}
        }
        using(var vm=new AdminViewModel(Path.Combine(directory,"m2-delivery")))
        {
            vm.SaveBot(Token);var fake=new FakeBot(Standard);await vm.ConnectBot(default,fake);var employee=vm.Store.SaveEmployee(new AdminEmployee{Name="HIẾU"});
            vm.Store.SaveGroup(new(ChatId,"Đích",true));vm.Store.SaveTopic(new(ChatId,10,"HIẾU"));vm.Store.SaveAssignment(new(employee,ChatId,10,"Balance",true));var topic=vm.Store.Topics(ChatId).Single();var id=Guid.NewGuid().ToString();
            try{await vm.SendAssignedTest(id,employee,topic,"TEST",false,true,default);throw new Exception("Live opt-in bypassed");}catch(ArgumentException){check(!fake.Calls.Any(c=>c.Method=="sendMessage")&&vm.Store.Deliveries().Length==0,"dry-run/disabled live send causes no request or pending delivery");}
            try{await vm.SendAssignedTest(id,employee,topic,"TEST",true,false,default);throw new Exception("Confirmation bypassed");}catch(ArgumentException){check(true,"real send also requires explicit confirmation");}
            await vm.SendAssignedTest(id,employee,topic,"TEST",true,true,default);check(vm.Store.Deliveries().Single().State=="sent"&&vm.Store.Deliveries().Single().MessageId==55,"real-send workflow records pending then sent with Telegram Message ID");
            try{await vm.SendAssignedTest(id,employee,topic,"TEST",true,true,default);throw new Exception("Duplicate send accepted");}catch(ArgumentException){check(fake.Calls.Count(c=>c.Method=="sendMessage")==1,"repeated button action with same Event ID cannot send twice");}
            foreach(var (name,threadId) in new[]{("DƯƠNG",20),("KIỀU",30)})
            {
                var assigned=vm.Store.SaveEmployee(new AdminEmployee{Name=name});vm.Store.SaveTopic(new(ChatId,threadId,name));vm.Store.SaveAssignment(new(assigned,ChatId,threadId,"Balance",true));
                await vm.SendAssignedTest(Guid.NewGuid().ToString(),assigned,vm.Store.Topics(ChatId).Single(t=>t.TopicId==threadId),"TEST "+name,true,true,default);
                check(fake.Calls.Last().Args["message_thread_id"]==threadId.ToString(),"employee "+name+" test is routed to assigned topic");
            }
            var sentBefore=fake.Calls.Count(c=>c.Method=="sendMessage");
            var other=vm.Store.SaveEmployee(new AdminEmployee{Name="Chưa gán"});try{await vm.SendAssignedTest(Guid.NewGuid().ToString(),other,topic,"TEST",true,true,default);throw new Exception("Ungrantable recipient accepted");}catch(ArgumentException){check(fake.Calls.Count(c=>c.Method=="sendMessage")==sentBefore,"send is blocked by business layer if employee is not assigned to topic");}
            vm.DisconnectBot();var ambiguous=new FakeBot((method,args)=>method=="sendMessage"?throw new HttpRequestException("Disconnected after upload"):Standard(method,args));await vm.ConnectBot(default,ambiguous);var uncertainId=Guid.NewGuid().ToString();
            try{await vm.SendAssignedTest(uncertainId,employee,topic,"TEST",true,true,default);throw new Exception("Transport failure accepted");}catch(InvalidOperationException){check(vm.Store.Deliveries().Single(d=>d.EventId==uncertainId).State=="unknown","ambiguous network failure is recorded unknown instead of falsely failed/sent");}
            try{await vm.SendAssignedTest(uncertainId,employee,topic,"TEST",true,true,default);throw new Exception("Uncertain send retried");}catch(ArgumentException){check(ambiguous.Calls.Count(c=>c.Method=="sendMessage")==1,"unknown delivery is never automatically resent");}
            vm.DisconnectBot();var denied=new FakeBot((method,args)=>method=="sendMessage"?Error(403,"Forbidden"):Standard(method,args));await vm.ConnectBot(default,denied);var failedId=Guid.NewGuid().ToString();
            try{await vm.SendAssignedTest(failedId,employee,topic,"TEST",true,true,default);throw new Exception("Denied send accepted");}catch(BotApiException){check(vm.Store.Deliveries().Single(d=>d.EventId==failedId).State=="failed","explicit Telegram rejection records failed and retains audit");}
            vm.DisconnectBot();var serverError=new FakeBot((method,args)=>method=="sendMessage"?Error(500,"Internal Error"):Standard(method,args));await vm.ConnectBot(default,serverError);var serverId=Guid.NewGuid().ToString();
            try{await vm.SendAssignedTest(serverId,employee,topic,"TEST",true,true,default);throw new Exception("Server error accepted");}catch(BotApiException){check(vm.Store.Deliveries().Single(d=>d.EventId==serverId).State=="unknown","server error after send remains uncertain instead of inviting unsafe resend");}
            check(!string.Join(' ',vm.Store.Events().Select(e=>e.After+e.Outcome)).Contains(Token),"discovery and delivery audit contain no token");
        }
    }
}
