using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace TelegramControl.Personal;

public sealed class AdminStore : IDisposable
{
    private readonly SqliteConnection db;
    public AdminStore(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true, DefaultTimeout = 10 }.ToString());
        db.Open(); Execute("PRAGMA journal_mode=WAL;");
        db.CreateFunction<string,string,bool>("text_contains",(text,search)=>text.Contains(search,StringComparison.OrdinalIgnoreCase));
        using var command = Command("PRAGMA user_version;");
        var version = Convert.ToInt32(command.ExecuteScalar());
        if (version > 7) throw new InvalidOperationException("Database Admin mới hơn app. Cần cập nhật app.");
        if (version == 0)
        {
            using var tx = db.BeginTransaction();
            Execute("""
                CREATE TABLE Employees(Id INTEGER PRIMARY KEY, Name TEXT NOT NULL, TelegramUserId INTEGER, Username TEXT NOT NULL,
                    Shift TEXT NOT NULL, Notes TEXT NOT NULL, Active INTEGER NOT NULL, CanUseBot INTEGER NOT NULL, CanChangeLimit INTEGER NOT NULL, Deleted INTEGER NOT NULL DEFAULT 0);
                CREATE UNIQUE INDEX IX_Employee_User ON Employees(TelegramUserId) WHERE TelegramUserId IS NOT NULL AND Deleted=0;
                CREATE INDEX IX_Employees_Name ON Employees(Deleted,Name);
                CREATE TABLE TelegramGroups(ChatId INTEGER PRIMARY KEY, Title TEXT NOT NULL, Forum INTEGER NOT NULL);
                CREATE TABLE TelegramTopics(ChatId INTEGER NOT NULL REFERENCES TelegramGroups(ChatId), TopicId INTEGER NOT NULL, Title TEXT NOT NULL,
                    DiscoverySource TEXT NOT NULL, PRIMARY KEY(ChatId,TopicId));
                CREATE TABLE Assignments(EmployeeId INTEGER NOT NULL REFERENCES Employees(Id), ChatId INTEGER NOT NULL, TopicId INTEGER NOT NULL,
                    NotificationTypes TEXT NOT NULL, Enabled INTEGER NOT NULL, PRIMARY KEY(EmployeeId,ChatId,TopicId),
                    FOREIGN KEY(ChatId,TopicId) REFERENCES TelegramTopics(ChatId,TopicId));
                CREATE INDEX IX_Assignments_Topic ON Assignments(ChatId,TopicId);
                CREATE TABLE SheetsConnections(Role TEXT PRIMARY KEY, Config TEXT NOT NULL);
                CREATE TABLE BalanceAlerts(Id INTEGER PRIMARY KEY, Customer TEXT NOT NULL, Content TEXT NOT NULL, ChatId INTEGER NOT NULL,
                    TopicId INTEGER NOT NULL, Status TEXT NOT NULL, CreatedAt TEXT NOT NULL, EventId TEXT NOT NULL UNIQUE,
                    FOREIGN KEY(ChatId,TopicId) REFERENCES TelegramTopics(ChatId,TopicId));
                CREATE INDEX IX_Alerts_Status ON BalanceAlerts(Status,CreatedAt);
                CREATE TABLE AuditLog(Id INTEGER PRIMARY KEY, At TEXT NOT NULL, Actor TEXT NOT NULL, Action TEXT NOT NULL,
                    BeforeValue TEXT NOT NULL, AfterValue TEXT NOT NULL, Outcome TEXT NOT NULL);
                CREATE INDEX IX_Audit_At ON AuditLog(At);
                CREATE TRIGGER AuditNoUpdate BEFORE UPDATE ON AuditLog BEGIN SELECT RAISE(ABORT,'Audit is append-only'); END;
                CREATE TRIGGER AuditNoDelete BEFORE DELETE ON AuditLog BEGIN SELECT RAISE(ABORT,'Audit is append-only'); END;
                PRAGMA user_version=1;
                """);
            tx.Commit();
        }
        if(version<2)
        {
            using var tx=db.BeginTransaction();
            Execute("""
                ALTER TABLE TelegramGroups ADD COLUMN DiscoverySource TEXT NOT NULL DEFAULT 'Nhập thủ công';
                ALTER TABLE TelegramGroups ADD COLUMN LastSeenAt TEXT NOT NULL DEFAULT '';
                ALTER TABLE TelegramTopics ADD COLUMN LastSeenAt TEXT NOT NULL DEFAULT '';
                CREATE TABLE BotCheckpoints(BotId INTEGER PRIMARY KEY, LastUpdateId INTEGER NOT NULL, UpdatedAt TEXT NOT NULL);
                CREATE TABLE NotificationDeliveries(EventId TEXT PRIMARY KEY, BotId INTEGER NOT NULL, EmployeeId INTEGER NOT NULL REFERENCES Employees(Id),
                    ChatId INTEGER NOT NULL,TopicId INTEGER NOT NULL,State TEXT NOT NULL,MessageId INTEGER,UpdatedAt TEXT NOT NULL,
                    FOREIGN KEY(ChatId,TopicId) REFERENCES TelegramTopics(ChatId,TopicId));
                CREATE INDEX IX_Deliveries_State ON NotificationDeliveries(State,UpdatedAt);
                PRAGMA user_version=2;
                """);
            tx.Commit();
        }
        if(version<3)
        {
            using var tx=db.BeginTransaction();
            Execute("""
                ALTER TABLE TelegramTopics ADD COLUMN Followed INTEGER NOT NULL DEFAULT 0;
                UPDATE TelegramTopics SET Followed=1 WHERE EXISTS(
                    SELECT 1 FROM Assignments a JOIN Employees e ON e.Id=a.EmployeeId
                    WHERE a.ChatId=TelegramTopics.ChatId AND a.TopicId=TelegramTopics.TopicId AND a.Enabled=1 AND e.Active=1 AND e.Deleted=0);
                PRAGMA user_version=3;
                """);
            tx.Commit();
        }
        if(version<4)
        {
            using var tx=db.BeginTransaction();
            Execute("""
                CREATE TABLE CustomerMessageClaims(ChatId INTEGER NOT NULL, MessageId INTEGER NOT NULL, PRIMARY KEY(ChatId,MessageId));
                PRAGMA user_version=4;
                """);
            tx.Commit();
        }
        if(version<5)
        {
            using var tx=db.BeginTransaction();
            Execute("""
                CREATE TABLE CustomerNotifications(
                    SourceChatId INTEGER NOT NULL, SourceMessageId INTEGER NOT NULL,
                    TargetChatId INTEGER NOT NULL, TargetMessageId INTEGER NOT NULL, BotId INTEGER NOT NULL,
                    Html TEXT NOT NULL, ReplyMessageId INTEGER NOT NULL DEFAULT 0,
                    PRIMARY KEY(SourceChatId,SourceMessageId,TargetChatId,TargetMessageId));
                PRAGMA user_version=5;
                """);
            tx.Commit();
        }
        if(version<6)
        {
            using var tx=db.BeginTransaction();
            Execute("""
                ALTER TABLE CustomerNotifications ADD COLUMN ReplySummary TEXT NOT NULL DEFAULT '';
                CREATE TABLE CustomerReplies(
                    SourceChatId INTEGER NOT NULL, SourceMessageId INTEGER NOT NULL, UserId INTEGER NOT NULL,
                    ReplyMessageId INTEGER NOT NULL, Name TEXT NOT NULL, AtUtc TEXT NOT NULL,
                    PRIMARY KEY(SourceChatId,SourceMessageId,UserId));
                PRAGMA user_version=6;
                """);
            tx.Commit();
        }
        if(version<7)
        {
            using var tx=db.BeginTransaction();
            Execute("""
                ALTER TABLE Employees ADD COLUMN NotificationChatId INTEGER;
                ALTER TABLE Employees ADD COLUMN NotificationTopicId INTEGER NOT NULL DEFAULT 0;
                PRAGMA user_version=7;
                """);
            tx.Commit();
        }
    }
    public (long UserId,string Name,string Group,string Topic,long? ChatId,int TopicId)[] CustomerMessageRecipients(long chatId,int topicId)
    {
        using var command=Command("""
            SELECT e.TelegramUserId,e.Name,g.Title,t.Title,e.NotificationChatId,e.NotificationTopicId
            FROM TelegramTopics t JOIN TelegramGroups g ON g.ChatId=t.ChatId
            JOIN Assignments a ON a.ChatId=t.ChatId AND a.TopicId=t.TopicId
            JOIN Employees e ON e.Id=a.EmployeeId
            WHERE t.ChatId=$chat AND t.TopicId=$topic AND t.Followed=1
              AND g.Forum=(t.TopicId>0) AND a.Enabled=1 AND e.Active=1 AND e.Deleted=0 AND e.TelegramUserId>0
            ORDER BY e.Name,e.Id
            """,("$chat",chatId),("$topic",topicId));
        using var reader=command.ExecuteReader();
        var recipients=new List<(long,string,string,string,long?,int)>();
        while(reader.Read())recipients.Add((reader.GetInt64(0),reader.GetString(1),reader.GetString(2),reader.GetString(3),reader.IsDBNull(4)?null:reader.GetInt64(4),reader.GetInt32(5)));
        return recipients.ToArray();
    }
    public bool ClaimCustomerMessage(long chatId,int messageId)
        => Execute("INSERT OR IGNORE INTO CustomerMessageClaims VALUES($chat,$message)",("$chat",chatId),("$message",messageId))==1;
    public void RecordCustomerNotification(long sourceChat,int sourceMessage,long targetChat,int targetMessage,long botId,string html)
        => Execute("INSERT INTO CustomerNotifications(SourceChatId,SourceMessageId,TargetChatId,TargetMessageId,BotId,Html) VALUES($source,$message,$target,$sent,$bot,$html)",
            ("$source",sourceChat),("$message",sourceMessage),("$target",targetChat),("$sent",targetMessage),("$bot",botId),("$html",html));
    public (long ChatId,int MessageId,long BotId,string Html,int LegacyReplyId,string ReplySummary)[] CustomerNotifications(long sourceChat,int sourceMessage)
    {
        using var command=Command("""
            SELECT TargetChatId,TargetMessageId,BotId,Html,ReplyMessageId,ReplySummary
            FROM CustomerNotifications WHERE SourceChatId=$source AND SourceMessageId=$message
            """,("$source",sourceChat),("$message",sourceMessage));
        using var reader=command.ExecuteReader();
        var result=new List<(long,int,long,string,int,string)>();
        while(reader.Read())result.Add((reader.GetInt64(0),reader.GetInt32(1),reader.GetInt64(2),reader.GetString(3),reader.GetInt32(4),reader.GetString(5)));
        return result.ToArray();
    }
    public void SaveCustomerReply(long sourceChat,int sourceMessage,long userId,int replyId,string name,DateTime atUtc)
        => Execute("""
            INSERT INTO CustomerReplies VALUES($source,$message,$user,$reply,$name,$at)
            ON CONFLICT(SourceChatId,SourceMessageId,UserId) DO UPDATE
            SET ReplyMessageId=excluded.ReplyMessageId,Name=excluded.Name,AtUtc=excluded.AtUtc
            WHERE excluded.ReplyMessageId<CustomerReplies.ReplyMessageId
            """,("$source",sourceChat),("$message",sourceMessage),("$user",userId),("$reply",replyId),("$name",name),("$at",atUtc.ToString("O")));
    public (string Name,DateTime AtUtc)[] CustomerReplies(long sourceChat,int sourceMessage)
    {
        using var command=Command("""
            SELECT Name,AtUtc FROM CustomerReplies WHERE SourceChatId=$source AND SourceMessageId=$message
            ORDER BY ReplyMessageId
            """,("$source",sourceChat),("$message",sourceMessage));
        using var reader=command.ExecuteReader();
        var result=new List<(string,DateTime)>();
        while(reader.Read())result.Add((reader.GetString(0),DateTime.Parse(reader.GetString(1),null,System.Globalization.DateTimeStyles.RoundtripKind)));
        return result.ToArray();
    }
    public void RecordCustomerReplySummary(long sourceChat,int sourceMessage,long targetChat,int targetMessage,string summary)
        => Execute("""
            UPDATE CustomerNotifications SET ReplySummary=$reply,ReplyMessageId=0
            WHERE SourceChatId=$source AND SourceMessageId=$message AND TargetChatId=$target AND TargetMessageId=$sent
            """,("$reply",summary),("$source",sourceChat),("$message",sourceMessage),("$target",targetChat),("$sent",targetMessage));
    public AdminEmployee[] Employees(string search = "", int page = 1, AdminTopic? availableFor = null)
    {
        using var command = Command("""
            SELECT e.Id,e.Name,e.TelegramUserId,e.Username,e.Shift,e.Notes,e.Active,e.CanUseBot,e.CanChangeLimit,e.NotificationChatId,e.NotificationTopicId,
            COALESCE((SELECT group_concat(g.Title||' / '||t.Title, '; ') FROM Assignments a
                JOIN TelegramGroups g ON g.ChatId=a.ChatId JOIN TelegramTopics t ON t.ChatId=a.ChatId AND t.TopicId=a.TopicId
                WHERE a.EmployeeId=e.Id AND a.Enabled=1),'Chưa gán')
            FROM Employees e WHERE Deleted=0 AND (text_contains(Name,$search) OR text_contains(Username,$search))
            AND ($chat IS NULL OR (e.Active=1 AND NOT EXISTS (SELECT 1 FROM Assignments a WHERE a.EmployeeId=e.Id AND a.ChatId=$chat AND a.TopicId=$topic AND a.Enabled=1)))
            ORDER BY e.Name,e.Id LIMIT 100 OFFSET $skip
            """, ("$search", search.Trim()), ("$chat",availableFor?.ChatId), ("$topic",availableFor?.TopicId), ("$skip", (Math.Clamp(page, 1, 100000)-1)*100));
        using var reader = command.ExecuteReader(); var items = new List<AdminEmployee>();
        while (reader.Read()) items.Add(new AdminEmployee { Id=reader.GetInt64(0), Name=reader.GetString(1), TelegramUserId=reader.IsDBNull(2)?null:reader.GetInt64(2),
            Username=reader.GetString(3), Shift=reader.GetString(4), Notes=reader.GetString(5), Active=reader.GetBoolean(6), CanUseBot=reader.GetBoolean(7), CanChangeLimit=reader.GetBoolean(8), NotificationChatId=reader.IsDBNull(9)?null:reader.GetInt64(9),NotificationTopicId=reader.GetInt32(10),Topic=reader.GetString(11) });
        return items.ToArray();
    }
    public int EmployeeCount() { using var command = Command("SELECT COUNT(*) FROM Employees WHERE Deleted=0"); return Convert.ToInt32(command.ExecuteScalar()); }
    public (int Employees,int Topics,int Previews,int Sent) OverviewCounts()
    {
        using var command=Command("SELECT (SELECT COUNT(*) FROM Employees WHERE Deleted=0),(SELECT COUNT(*) FROM TelegramTopics),(SELECT COUNT(*) FROM BalanceAlerts WHERE Status='dry-run'),(SELECT COUNT(*) FROM NotificationDeliveries WHERE State='sent')+(SELECT COUNT(*) FROM BalanceAlerts WHERE Status='sent')");
        using var row=command.ExecuteReader();row.Read();return(row.GetInt32(0),row.GetInt32(1),row.GetInt32(2),row.GetInt32(3));
    }
    public long SaveEmployee(AdminEmployee item)
    {
        item = item with { Name=item.Name.Trim(), Username=item.Username.Trim().TrimStart('@') };
        if (item.Name.Length is <1 or >120 || item.Username.Length>64 || item.Notes.Length>2000 || item.Shift.Length>120 || item.TelegramUserId is <=0) throw new ArgumentException("Tên 1–120 ký tự, Telegram User ID là số dương; ghi chú tối đa 2000 ký tự.");
        if(item.NotificationChatId is >=0 || item.NotificationTopicId<0 || item.NotificationChatId==null && item.NotificationTopicId!=0)
            throw new ArgumentException("Đích nhắc tin cần Chat ID nhóm âm và Topic ID hợp lệ.");
        if ((item.CanUseBot || item.CanChangeLimit) && item.TelegramUserId == null) throw new ArgumentException("Phải liên kết numeric Telegram User ID trước khi cấp quyền bot.");
        if (item.CanChangeLimit && !item.CanUseBot) throw new ArgumentException("Cần quyền dùng bot trước khi cấp quyền đề nghị chỉnh hạn mức.");
        using var tx = db.BeginTransaction();
        var before = item.Id == 0 ? null : FindEmployee(item.Id);
        if (item.Id == 0)
        {
            Execute("INSERT INTO Employees(Name,TelegramUserId,Username,Shift,Notes,Active,CanUseBot,CanChangeLimit,NotificationChatId,NotificationTopicId) VALUES($name,$uid,$username,$shift,$notes,$active,$bot,$limit,$notificationChat,$notificationTopic)", EmployeeArgs(item));
            using var id = Command("SELECT last_insert_rowid()"); item = item with { Id=Convert.ToInt64(id.ExecuteScalar()) };
        }
        else Execute("UPDATE Employees SET Name=$name,TelegramUserId=$uid,Username=$username,Shift=$shift,Notes=$notes,Active=$active,CanUseBot=$bot,CanChangeLimit=$limit,NotificationChatId=$notificationChat,NotificationTopicId=$notificationTopic WHERE Id=$id AND Deleted=0", EmployeeArgs(item));
        Audit("employee.save", before, item); tx.Commit(); return item.Id;
    }
    private static (string,object?)[] EmployeeArgs(AdminEmployee item) => [("$id",item.Id),("$name",item.Name),("$uid",item.TelegramUserId),("$username",item.Username),("$shift",item.Shift),("$notes",item.Notes),("$active",item.Active),("$bot",item.CanUseBot),("$limit",item.CanChangeLimit),("$notificationChat",item.NotificationChatId),("$notificationTopic",item.NotificationTopicId)];
    public long GetOrCreateReaderEmployee(long userId)
    {
        if(userId<=0)throw new ArgumentException("Đăng nhập Telegram Reader trước khi thêm Admin.");
        using var command=Command("SELECT Id FROM Employees WHERE TelegramUserId=$uid AND Deleted=0",("$uid",userId));
        return command.ExecuteScalar() is long id?id:SaveEmployee(new AdminEmployee{Name="Admin Reader",TelegramUserId=userId});
    }
    private AdminEmployee FindEmployee(long id)
    {
        using var command = Command("SELECT Name,TelegramUserId,Username,Shift,Notes,Active,CanUseBot,CanChangeLimit,NotificationChatId,NotificationTopicId FROM Employees WHERE Id=$id AND Deleted=0",("$id",id));
        using var r=command.ExecuteReader(); if(!r.Read()) throw new ArgumentException("Nhân viên không tồn tại hoặc đã xóa.");
        return new AdminEmployee { Id=id,Name=r.GetString(0),TelegramUserId=r.IsDBNull(1)?null:r.GetInt64(1),Username=r.GetString(2),Shift=r.GetString(3),Notes=r.GetString(4),Active=r.GetBoolean(5),CanUseBot=r.GetBoolean(6),CanChangeLimit=r.GetBoolean(7),NotificationChatId=r.IsDBNull(8)?null:r.GetInt64(8),NotificationTopicId=r.GetInt32(9) };
    }
    public void DeleteEmployee(long id)
    {
        using var tx=db.BeginTransaction(); var item=FindEmployee(id);
        Execute("UPDATE Employees SET Deleted=1,Active=0 WHERE Id=$id",("$id",id));
        Execute("UPDATE Assignments SET Enabled=0 WHERE EmployeeId=$id",("$id",id)); Audit("employee.soft_delete",item,null); tx.Commit();
    }
    public bool CanChangeLimit(long userId)
    {
        using var command=Command("SELECT COUNT(*) FROM Employees WHERE TelegramUserId=$uid AND Active=1 AND Deleted=0 AND CanUseBot=1 AND CanChangeLimit=1",("$uid",userId));
        return Convert.ToInt32(command.ExecuteScalar())==1;
    }
    public AdminGroup[] Groups()
    {
        using var command=Command("SELECT ChatId,Title,Forum,DiscoverySource,LastSeenAt FROM TelegramGroups ORDER BY Title"); using var r=command.ExecuteReader(); var items=new List<AdminGroup>();
        while(r.Read()) items.Add(new(r.GetInt64(0),r.GetString(1),r.GetBoolean(2),r.GetString(3),r.GetString(4))); return items.ToArray();
    }
    public AdminTopic[] Topics(long chatId)
    {
        using var command=Command("SELECT ChatId,TopicId,Title,DiscoverySource,LastSeenAt,Followed FROM TelegramTopics WHERE ChatId=$chat ORDER BY Title",("$chat",chatId)); using var r=command.ExecuteReader(); var items=new List<AdminTopic>();
        while(r.Read()) items.Add(new(r.GetInt64(0),r.GetInt32(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetBoolean(5))); return items.ToArray();
    }
    public void SaveGroup(AdminGroup group)
    {
        if(group.ChatId>=0 || string.IsNullOrWhiteSpace(group.Title) || group.Title.Length>200) throw new ArgumentException("Nhập Chat ID dạng Bot API số âm (supergroup: -100…), tên nhóm tối đa 200 ký tự.");
        using var tx=db.BeginTransaction(); var before=Groups().SingleOrDefault(g=>g.ChatId==group.ChatId);
        if(before is {Forum:true} && !group.Forum && Topics(group.ChatId).Any(t=>t.TopicId!=0)) throw new ArgumentException("Nhóm có Topic; không thể đổi thành nhóm thường.");
        Execute("INSERT INTO TelegramGroups(ChatId,Title,Forum) VALUES($id,$title,$forum) ON CONFLICT(ChatId) DO UPDATE SET Title=excluded.Title,Forum=excluded.Forum",("$id",group.ChatId),("$title",group.Title.Trim()),("$forum",group.Forum));
        if(!group.Forum) Execute("INSERT OR IGNORE INTO TelegramTopics(ChatId,TopicId,Title,DiscoverySource) VALUES($id,0,'Toàn nhóm','Nhập thủ công')",("$id",group.ChatId));
        Audit("group.save",before,group); tx.Commit();
    }
    public void SetTopicFollowed(long chatId,int topicId,bool followed)
    {
        Execute("UPDATE TelegramTopics SET Followed=$follow WHERE ChatId=$chat AND TopicId=$id",("$follow",followed),("$chat",chatId),("$id",topicId));
    }
    public void SetTopicsFollowed((long ChatId,int TopicId,bool Followed)[] changes)
    {
        using var tx=db.BeginTransaction();
        foreach(var (chatId,topicId,followed) in changes)SetTopicFollowed(chatId,topicId,followed);
        tx.Commit();
    }
    public void SaveTopic(AdminTopic topic)
    {
        var group=Groups().SingleOrDefault(g=>g.ChatId==topic.ChatId) ?? throw new ArgumentException("Chọn nhóm trước.");
        if(!group.Forum || topic.TopicId<=0 || string.IsNullOrWhiteSpace(topic.Title) || topic.Title.Length>200) throw new ArgumentException("Topic phải thuộc nhóm Forum, ID dương, tên tối đa 200 ký tự; General = 1.");
        using var tx=db.BeginTransaction(); var before=Topics(topic.ChatId).SingleOrDefault(t=>t.TopicId==topic.TopicId);
        Execute("INSERT INTO TelegramTopics(ChatId,TopicId,Title,DiscoverySource) VALUES($chat,$id,$title,'Nhập thủ công') ON CONFLICT(ChatId,TopicId) DO UPDATE SET Title=excluded.Title",("$chat",topic.ChatId),("$id",topic.TopicId),("$title",topic.Title.Trim()));
        Audit("topic.save",before,topic); tx.Commit();
    }
    public List<(long ChatId,string Group,int TopicId,string Topic,string Employee)> TrackedTopics()
    {
        using var command=Command("""
            SELECT g.ChatId,g.Title,t.TopicId,t.Title,COALESCE(e.Name,'') FROM TelegramTopics t
            JOIN TelegramGroups g ON g.ChatId=t.ChatId
            LEFT JOIN (Assignments a JOIN Employees e ON e.Id=a.EmployeeId AND e.Active=1 AND e.Deleted=0)
                ON a.ChatId=t.ChatId AND a.TopicId=t.TopicId AND a.Enabled=1
            WHERE t.Followed=1 AND g.Forum=(t.TopicId>0)
            ORDER BY g.Title,g.ChatId,t.Title,t.TopicId,e.Name,e.Id
            """);
        using var reader=command.ExecuteReader();
        var rows=new List<(long,string,int,string,string)>();
        while(reader.Read())rows.Add((reader.GetInt64(0),reader.GetString(1),reader.GetInt32(2),reader.GetString(3),reader.GetString(4)));
        return rows;
    }
    public List<(string Name,AdminAssignment Assignment)> TopicManagers(long chatId,int topicId,long readerUserId=0)
    {
        using var command=Command("""
            SELECT e.Name,e.Id,a.NotificationTypes FROM Assignments a JOIN Employees e ON e.Id=a.EmployeeId
            WHERE a.ChatId=$chat AND a.TopicId=$topic AND a.Enabled=1 AND e.Active=1 AND e.Deleted=0
            ORDER BY CASE WHEN e.TelegramUserId=$reader THEN 0 ELSE 1 END,e.Name,e.Id
            """,("$chat",chatId),("$topic",topicId),("$reader",readerUserId));
        using var reader=command.ExecuteReader();var managers=new List<(string,AdminAssignment)>();
        while(reader.Read())managers.Add((reader.GetString(0),new(reader.GetInt64(1),chatId,topicId,reader.GetString(2),true)));
        return managers;
    }
    public AdminAssignment[] Assignments(long employeeId)
    {
        using var command=Command("SELECT EmployeeId,ChatId,TopicId,NotificationTypes,Enabled FROM Assignments WHERE EmployeeId=$id",("$id",employeeId)); using var r=command.ExecuteReader(); var items=new List<AdminAssignment>();
        while(r.Read()) items.Add(new(r.GetInt64(0),r.GetInt64(1),r.GetInt32(2),r.GetString(3),r.GetBoolean(4))); return items.ToArray();
    }
    public void SaveAssignment(AdminAssignment item)=>SaveAssignments([item]);
    public void SaveAssignments(AdminAssignment[] items)
    {
        if(items.Length==0)return;
        using var tx=db.BeginTransaction();
        foreach(var changes in items.GroupBy(item=>item.EmployeeId))
        {
            var employee=FindEmployee(changes.Key);
            var assignments=Assignments(employee.Id).ToDictionary(a=>(a.ChatId,a.TopicId));
            foreach(var item in changes)
            {
                if(item.Enabled && !employee.Active) throw new ArgumentException("Không thể bật gán Topic cho nhân viên đang tạm ngưng.");
                var types=item.NotificationTypes.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
                if(types.Length==0 || types.Any(t=>t is not ("Balance" or "Thủ công" or "Nhắc việc" or "Lỗi"))) throw new ArgumentException("Chọn ít nhất một loại thông báo hợp lệ.");
                using var topic=Command("SELECT g.Forum FROM TelegramTopics t JOIN TelegramGroups g ON g.ChatId=t.ChatId WHERE t.ChatId=$chat AND t.TopicId=$topic",("$chat",item.ChatId),("$topic",item.TopicId));
                var forum=topic.ExecuteScalar()??throw new ArgumentException("Topic không thuộc nhóm đã chọn.");
                if(Convert.ToBoolean(forum)!=(item.TopicId>0))throw new ArgumentException("Topic đã lưu không còn phù hợp loại nhóm hiện tại. Lấy lại thông tin nhóm trước khi gán.");
                var key=(item.ChatId,item.TopicId);
                var normalized=string.Join(',',types.Distinct());
                Execute("INSERT INTO Assignments VALUES($employee,$chat,$topic,$types,$enabled) ON CONFLICT(EmployeeId,ChatId,TopicId) DO UPDATE SET NotificationTypes=excluded.NotificationTypes,Enabled=excluded.Enabled",("$employee",item.EmployeeId),("$chat",item.ChatId),("$topic",item.TopicId),("$types",normalized),("$enabled",item.Enabled));
                Audit("assignment.save",assignments.GetValueOrDefault(key),item);
                assignments[key]=item with {NotificationTypes=normalized};
            }
        }
        tx.Commit();
    }
    public SheetsSetup Sheet(string role)
    {
        using var command=Command("SELECT Config FROM SheetsConnections WHERE Role=$role",("$role",role));
        return command.ExecuteScalar() is string json ? JsonSerializer.Deserialize<SheetsSetup>(json)! : new SheetsSetup { Role=role };
    }
    public void SaveSheet(SheetsSetup setup)
    {
        SaveSheets([setup]);
    }
    public void SaveSheets(SheetsSetup[] setups)
    {
        var normalized=setups.Select(s=>s.Normalize()).ToArray();
        if(normalized.Select(s=>s.Role).Distinct().Count()!=normalized.Length)throw new ArgumentException("Loại bảng bị lặp.");
        using var tx=db.BeginTransaction();
        foreach(var setup in normalized)
        {
            var before=Sheet(setup.Role);
            Execute("INSERT INTO SheetsConnections VALUES($role,$config) ON CONFLICT(Role) DO UPDATE SET Config=excluded.Config",("$role",setup.Role),("$config",JsonSerializer.Serialize(setup)));
            if(before!=setup)Audit("sheets.save",before,setup);
        }
        tx.Commit();
    }
    public long CreateDryRun(string eventId,string customer,string content,long chatId,int topicId)
    {
        if(!Guid.TryParse(eventId,out _) || string.IsNullOrWhiteSpace(customer) || customer.Length>200 || string.IsNullOrWhiteSpace(content) || content.Length>4096) throw new ArgumentException("Tên khách tối đa 200 ký tự, nội dung 1–4096 ký tự.");
        if(!Topics(chatId).Any(t=>t.TopicId==topicId)) throw new ArgumentException("Chọn đúng nhóm/Topic đã lưu trước khi thử.");
        using var tx=db.BeginTransaction();
        using(var existing=Command("SELECT Id,Customer,Content,ChatId,TopicId FROM BalanceAlerts WHERE EventId=$event",("$event",eventId)))
        using(var row=existing.ExecuteReader())
        {
            if(row.Read() && (row.GetString(1)!=customer.Trim() || row.GetString(2)!=content || row.GetInt64(3)!=chatId || row.GetInt32(4)!=topicId)) throw new ArgumentException("Event ID đã dùng cho nội dung khác. Tạo bản thông báo mới.");
        }
        var added=Execute("INSERT OR IGNORE INTO BalanceAlerts(Customer,Content,ChatId,TopicId,Status,CreatedAt,EventId) VALUES($customer,$content,$chat,$topic,'dry-run',$at,$event)",("$customer",customer.Trim()),("$content",content),("$chat",chatId),("$topic",topicId),("$at",DateTime.UtcNow.ToString("O")),("$event",eventId))>0;
        using var command=Command("SELECT Id FROM BalanceAlerts WHERE EventId=$event",("$event",eventId)); var id=Convert.ToInt64(command.ExecuteScalar());
        if(added) Audit("notification.preview",null,new {Id=id,Customer=customer,ChatId=chatId,TopicId=topicId},"dry-run · không gửi");
        tx.Commit(); return id;
    }
    public AdminAlert[] Alerts(string search="")
        =>ReadAlerts(search,200);
    public AdminAlert[] BalanceHistory(string search="")
        =>ReadAlerts(search,-1);
    private AdminAlert[] ReadAlerts(string search,int limit)
    {
        using var command=Command("SELECT Id,Customer,Content,ChatId,TopicId,Status,CreatedAt,EventId FROM BalanceAlerts WHERE instr(lower(Customer),lower($search))>0 ORDER BY Id DESC LIMIT $limit",("$search",search),("$limit",limit));
        using var r=command.ExecuteReader(); var items=new List<AdminAlert>(); while(r.Read()) items.Add(new AdminAlert(r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetInt64(3),r.GetInt32(4),r.GetString(5),r.GetString(6)){EventId=r.IsDBNull(7)?"":r.GetString(7)}); return items.ToArray();
    }
    public AdminEvent[] Events(string search="",int page=1)
    {
        using var command=Command("SELECT Id,At,Actor,Action,BeforeValue,AfterValue,Outcome FROM AuditLog WHERE instr(lower(Action||Actor||BeforeValue||AfterValue),lower($search))>0 ORDER BY Id DESC LIMIT 100 OFFSET $skip",("$search",search),("$skip",(Math.Clamp(page,1,100000)-1)*100));
        using var r=command.ExecuteReader(); var items=new List<AdminEvent>(); while(r.Read()) items.Add(new(r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetString(5),r.GetString(6))); return items.ToArray();
    }
    public SheetLogRow[] SheetRows(string role,string source,HashSet<string> existing)
    {
        if(role is not ("activity" or "notifications"))throw new ArgumentException("Loại bảng không hợp lệ.");
        using var command=Command("SELECT Id,At,Actor,Action,AfterValue,Outcome FROM AuditLog WHERE $role='activity' OR Action LIKE 'notification.%' ORDER BY Id",("$role",role));
        using var r=command.ExecuteReader();var rows=new List<SheetLogRow>();
        // Ponytail: one writer per local database; notes are scanned once per sync. Use a server outbox for concurrent shared writers at scale.
        while(r.Read()&&rows.Count<100)
        {
            var key=$"TelegramControl:{source}:{role}:{r.GetInt64(0)}";if(existing.Contains(key))continue;
            var action=r.GetString(3);using var after=JsonDocument.Parse(r.GetString(4));var data=after.RootElement;
            string Value(string name)=>data.ValueKind==JsonValueKind.Object&&data.TryGetProperty(name,out var value)?value.ToString():"";
            var customer=Value("Customer");var content=Value("Content");var employee="";
            if(role=="notifications"&&Value("EventId") is {Length:>0} eventId)
            {
                using var pending=Command("SELECT a.AfterValue,e.Name FROM AuditLog a LEFT JOIN Employees e ON e.Id=json_extract(a.AfterValue,'$.EmployeeId') WHERE a.Action='notification.test.pending' AND json_extract(a.AfterValue,'$.EventId')=$event LIMIT 1",("$event",eventId));
                using var p=pending.ExecuteReader();if(p.Read()){using var original=JsonDocument.Parse(p.GetString(0));if(original.RootElement.TryGetProperty("Content",out var text))content=text.GetString()??"";employee=p.IsDBNull(1)?"":p.GetString(1);}
            }
            var status=action switch{"notification.preview"=>"Xem trước · không gửi","notification.test.pending"=>"Đang gửi","notification.test.sent"=>"Đã gửi","notification.test.failed"=>"Gửi thất bại","notification.test.unknown"=>"Chưa rõ kết quả",_=>r.GetString(5)};
            var actionText=new AdminEvent(r.GetInt64(0),r.GetString(1),r.GetString(2),action,"",r.GetString(4),r.GetString(5)).ActionText;
            if(role=="notifications"&&content.Length==0)content=actionText+" (không có nội dung lưu từ bản cũ)";
            rows.Add(new(key,[r.GetString(1),role=="activity"?r.GetString(2):employee,customer,role=="activity"?actionText:content,status,role=="activity"?r.GetString(5):"Người thao tác: "+r.GetString(2)]));
        }
        return rows.ToArray();
    }
    public void RecordBotConfiguration(bool configured) => Audit("bot.configuration",null,new {Configured=configured},"DPAPI · cấu hình");
    public void RecordBalanceDelivery(string eventId,string customer,string content,long chatId,int topicId,string state,int? messageId=null)
    {
        if(state is not ("pending" or "sent" or "unknown"))throw new ArgumentException("Trạng thái cảnh báo không hợp lệ.");
        using var tx=db.BeginTransaction();
        Execute("INSERT INTO BalanceAlerts(Customer,Content,ChatId,TopicId,Status,CreatedAt,EventId) VALUES($customer,$content,$chat,$topic,$state,$at,$event) ON CONFLICT(EventId) DO UPDATE SET Status=excluded.Status",("$customer",customer),("$content",content),("$chat",chatId),("$topic",topicId),("$state",state),("$at",DateTime.UtcNow.ToString("O")),("$event",eventId));
        Audit("notification.balance."+state,null,new{EventId=eventId,Customer=customer,Content=content,ChatId=chatId,TopicId=topicId,MessageId=messageId},state);tx.Commit();
    }
    public void ImportDiscovery(AdminGroup[] groups,AdminTopic[] topics,long botId=0,long? lastUpdateId=null)
    {
        if(groups.Any(g=>g.ChatId>=0||string.IsNullOrWhiteSpace(g.Title)||g.Title.Length>512)||topics.Any(t=>t.ChatId>=0||t.TopicId<0||string.IsNullOrWhiteSpace(t.Title)||t.Title.Length>512))throw new ArgumentException("Dữ liệu discovery Telegram không hợp lệ.");
        if(lastUpdateId.HasValue && (botId<=0||lastUpdateId<0))throw new ArgumentException("Checkpoint Bot không hợp lệ.");
        using var tx=db.BeginTransaction();
        foreach(var group in groups)
        {
            Execute("""
                INSERT INTO TelegramGroups(ChatId,Title,Forum,DiscoverySource,LastSeenAt) VALUES($id,$title,$forum,$source,$at)
                ON CONFLICT(ChatId) DO UPDATE SET Title=excluded.Title,Forum=excluded.Forum,DiscoverySource=excluded.DiscoverySource,LastSeenAt=excluded.LastSeenAt
                """,("$id",group.ChatId),("$title",group.Title),("$forum",group.Forum),("$source",group.DiscoverySource),("$at",group.LastSeenAt));
            if(!group.Forum)Execute("INSERT OR IGNORE INTO TelegramTopics(ChatId,TopicId,Title,DiscoverySource,LastSeenAt) VALUES($id,0,'Toàn nhóm',$source,$at)",("$id",group.ChatId),("$source",group.DiscoverySource),("$at",group.LastSeenAt));
        }
        foreach(var topic in topics)
        {
            using var group=Command("SELECT Forum FROM TelegramGroups WHERE ChatId=$id",("$id",topic.ChatId));var forum=group.ExecuteScalar();
            if(forum==null||Convert.ToBoolean(forum)!=(topic.TopicId>0))throw new ArgumentException("Topic không thuộc nhóm/loại nhóm tương ứng.");
            Execute("""
                INSERT INTO TelegramTopics(ChatId,TopicId,Title,DiscoverySource,LastSeenAt) VALUES($chat,$id,$title,$source,$at)
                ON CONFLICT(ChatId,TopicId) DO UPDATE SET
                Title=CASE WHEN excluded.DiscoverySource='Bot quan sát' THEN TelegramTopics.Title ELSE excluded.Title END,
                DiscoverySource=CASE WHEN excluded.DiscoverySource='Bot quan sát' THEN TelegramTopics.DiscoverySource ELSE excluded.DiscoverySource END,
                LastSeenAt=excluded.LastSeenAt
                """,("$chat",topic.ChatId),("$id",topic.TopicId),("$title",topic.Title),("$source",topic.DiscoverySource),("$at",topic.LastSeenAt));
        }
        if(lastUpdateId.HasValue)Execute("""
            INSERT INTO BotCheckpoints VALUES($bot,$last,$at) ON CONFLICT(BotId) DO UPDATE SET
            LastUpdateId=CASE WHEN BotCheckpoints.UpdatedAt<$cutoff THEN excluded.LastUpdateId ELSE MAX(LastUpdateId,excluded.LastUpdateId) END,UpdatedAt=excluded.UpdatedAt
            """,("$bot",botId),("$last",lastUpdateId.Value),("$at",DateTime.UtcNow.ToString("O")),("$cutoff",DateTime.UtcNow.AddDays(-6).ToString("O")));
        if(groups.Length>0||topics.Length>0)Audit("telegram.discovery",null,new{Groups=groups.Length,Topics=topics.Length,BotId=botId});
        tx.Commit();
    }
    public long? BotCheckpoint(long botId)
    {
        // Update IDs may restart after a week idle; queued updates themselves live at most 24 hours.
        using var command=Command("SELECT LastUpdateId FROM BotCheckpoints WHERE BotId=$id AND UpdatedAt>=$cutoff",("$id",botId),("$cutoff",DateTime.UtcNow.AddDays(-6).ToString("O")));return command.ExecuteScalar() is long id?id:null;
    }
    public void PrepareTestDelivery(string eventId,long botId,long employeeId,long chatId,int topicId,string content="")
    {
        if(!Guid.TryParse(eventId,out _)||botId<=0)throw new ArgumentException("Yêu cầu gửi thử không hợp lệ.");
        var employee=FindEmployee(employeeId);
        if(!employee.Active||!Assignments(employeeId).Any(a=>a.Enabled&&a.ChatId==chatId&&a.TopicId==topicId))throw new ArgumentException("Nhân viên chưa hoạt động hoặc chưa được gán đúng Topic đang bật.");
        using var tx=db.BeginTransaction();
        using(var check=Command("SELECT State FROM NotificationDeliveries WHERE EventId=$event",("$event",eventId)))
            if(check.ExecuteScalar() is string state)throw new ArgumentException("Yêu cầu đã ghi nhận ("+state+"). Không tự gửi lại; kiểm tra Telegram trước khi tạo yêu cầu mới.");
        Execute("INSERT INTO NotificationDeliveries VALUES($event,$bot,$employee,$chat,$topic,'pending',NULL,$at)",("$event",eventId),("$bot",botId),("$employee",employeeId),("$chat",chatId),("$topic",topicId),("$at",DateTime.UtcNow.ToString("O")));
        Audit("notification.test.pending",null,new{EventId=eventId,BotId=botId,EmployeeId=employeeId,ChatId=chatId,TopicId=topicId,Content=content});tx.Commit();
    }
    public void CompleteTestDelivery(string eventId,string state,int? messageId=null,string outcome="")
    {
        if(state is not ("sent" or "failed" or "unknown")||(state=="sent"&&messageId is not >0))throw new ArgumentException("Trạng thái gửi thử không hợp lệ.");
        using var tx=db.BeginTransaction();
        var updated=Execute("UPDATE NotificationDeliveries SET State=$state,MessageId=$message,UpdatedAt=$at WHERE EventId=$event AND State='pending'",("$state",state),("$message",messageId),("$at",DateTime.UtcNow.ToString("O")),("$event",eventId));
        if(updated!=1)throw new InvalidOperationException("Yêu cầu gửi thử không còn ở trạng thái pending.");
        Audit("notification.test."+state,null,new{EventId=eventId,MessageId=messageId},outcome);tx.Commit();
    }
    public AdminDelivery[] Deliveries()
    {
        using var command=Command("SELECT EventId,BotId,EmployeeId,ChatId,TopicId,State,MessageId,UpdatedAt FROM NotificationDeliveries ORDER BY UpdatedAt DESC LIMIT 100");using var r=command.ExecuteReader();var result=new List<AdminDelivery>();
        while(r.Read())result.Add(new(r.GetString(0),r.GetInt64(1),r.GetInt64(2),r.GetInt64(3),r.GetInt32(4),r.GetString(5),r.IsDBNull(6)?null:r.GetInt32(6),r.GetString(7)));return result.ToArray();
    }
    private void Audit(string action,object? before,object? after,string outcome="local") => Execute("INSERT INTO AuditLog(At,Actor,Action,BeforeValue,AfterValue,Outcome) VALUES($at,$actor,$action,$before,$after,$outcome)",("$at",DateTime.UtcNow.ToString("O")),("$actor","Windows:"+Environment.UserName),("$action",action),("$before",JsonSerializer.Serialize(before)),("$after",JsonSerializer.Serialize(after)),("$outcome",outcome));
    public void Backup(string path) { using var backup=new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=path}.ToString()); backup.Open(); db.BackupDatabase(backup); }
    private SqliteCommand Command(string sql,params (string Key,object? Value)[] args) { var c=db.CreateCommand(); c.CommandText=sql; foreach(var (key,value) in args)c.Parameters.AddWithValue(key,value??DBNull.Value); return c; }
    private int Execute(string sql,params (string Key,object? Value)[] args) {using var c=Command(sql,args); return c.ExecuteNonQuery();}
    public void Dispose()=>db.Dispose();
}
