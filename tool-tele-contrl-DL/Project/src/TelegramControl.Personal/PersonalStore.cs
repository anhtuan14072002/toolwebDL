using Microsoft.Data.Sqlite;

namespace TelegramControl.Personal;

public sealed class PersonalStore : IDisposable
{
    private readonly object gate = new();
    private readonly SqliteConnection db;
    public PersonalStore(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, DefaultTimeout = 10 }.ToString()); db.Open();
        Execute("PRAGMA journal_mode=WAL;");
        var version = Convert.ToInt32(Scalar("PRAGMA user_version;"));
        if (version > 2) throw new InvalidOperationException("Database được tạo bởi bản app mới hơn. Hãy cập nhật app, không reset dữ liệu.");
        if (version == 0)
        {
            using var tx = db.BeginTransaction();
            Execute("""
                CREATE TABLE Watches (Kind TEXT NOT NULL, ChatId INTEGER NOT NULL, Title TEXT NOT NULL, Username TEXT,
                    Enabled INTEGER NOT NULL, TopicIds TEXT NOT NULL, SinceUtc INTEGER NOT NULL, PRIMARY KEY(Kind,ChatId));
                CREATE TABLE Tasks (Id INTEGER PRIMARY KEY, Kind TEXT NOT NULL, ChatId INTEGER NOT NULL, MessageId INTEGER NOT NULL,
                    TopicId INTEGER NOT NULL, Sender TEXT NOT NULL, Preview TEXT NOT NULL, Reason TEXT NOT NULL,
                    Status TEXT NOT NULL, CreatedUtc INTEGER NOT NULL, UpdatedUtc INTEGER NOT NULL, NextUtc INTEGER NOT NULL,
                    Link TEXT, ReminderCount INTEGER NOT NULL DEFAULT 0, UNIQUE(Kind,ChatId,MessageId));
                CREATE INDEX IX_Tasks_Due ON Tasks(Status,NextUtc);
                CREATE TABLE Replies (Kind TEXT NOT NULL, ChatId INTEGER NOT NULL, MessageId INTEGER NOT NULL, TopicId INTEGER NOT NULL,
                    ReplyToId INTEGER NOT NULL, AtUtc INTEGER NOT NULL, PRIMARY KEY(Kind,ChatId,MessageId));
                CREATE INDEX IX_Replies_Target ON Replies(Kind,ChatId,TopicId,ReplyToId,AtUtc);
                CREATE TABLE Events (Id INTEGER PRIMARY KEY, TaskId INTEGER NOT NULL, AtUtc INTEGER NOT NULL, Action TEXT NOT NULL);
                PRAGMA user_version=1;
                """);
            tx.Commit();
        }
        if (version < 2)
        {
            using var tx = db.BeginTransaction();
            Execute("CREATE TABLE HistoryCheckpoints (Kind TEXT NOT NULL, ChatId INTEGER NOT NULL, AtUtc INTEGER NOT NULL, PRIMARY KEY(Kind,ChatId)); PRAGMA user_version=2;");
            tx.Commit();
        }
    }
    public WatchChat[] Watches()
    {
        lock (gate)
        {
            using var command = Command("SELECT Kind,ChatId,Title,Username,Enabled,TopicIds,SinceUtc FROM Watches ORDER BY Title");
            using var reader = command.ExecuteReader(); var items = new List<WatchChat>();
            while (reader.Read()) items.Add(new WatchChat { Kind = reader.GetString(0), ChatId = reader.GetInt64(1), Title = reader.GetString(2), Username = reader.IsDBNull(3) ? null : reader.GetString(3), Enabled = reader.GetBoolean(4), TopicIds = reader.GetString(5), SinceUtc = At(reader.GetInt64(6)) });
            return items.ToArray();
        }
    }
    public void SaveWatches(IEnumerable<WatchChat> items, DateTime now)
    {
        var array = items.ToArray();
        foreach (var item in array)
        {
            if (item.Kind is not ("channel" or "chat" or "user") || item.ChatId <= 0 || string.IsNullOrWhiteSpace(item.Title)) throw new ArgumentException("Chat không hợp lệ.");
            WatchChat.ParseTopics(item.TopicIds);
        }
        lock (gate)
        {
            using var tx = db.BeginTransaction();
            foreach (var item in array)
            {
                var topics = string.Join(',', WatchChat.ParseTopics(item.TopicIds));
                Execute("DELETE FROM HistoryCheckpoints WHERE Kind=$kind AND ChatId=$chat AND EXISTS(SELECT 1 FROM Watches WHERE Kind=$kind AND ChatId=$chat AND (Enabled=0 OR TopicIds<>$topics))",
                    ("$kind", item.Kind), ("$chat", item.ChatId), ("$topics", topics));
                Execute("""
                    INSERT INTO Watches VALUES($kind,$chat,$title,$username,$enabled,$topics,$since)
                    ON CONFLICT(Kind,ChatId) DO UPDATE SET Title=excluded.Title,Username=excluded.Username,Enabled=excluded.Enabled,TopicIds=excluded.TopicIds,
                    SinceUtc=CASE WHEN Watches.Enabled=0 AND excluded.Enabled=1 THEN excluded.SinceUtc ELSE Watches.SinceUtc END
                    """, ("$kind", item.Kind), ("$chat", item.ChatId), ("$title", item.Title), ("$username", item.Username),
                    ("$enabled", item.Enabled), ("$topics", topics), ("$since", Stamp(now) / 1000 * 1000));
            }
            tx.Commit();
        }
    }
    public DateTime HistorySince(WatchChat watch)
    {
        lock (gate)
        {
            using var command = Command("SELECT AtUtc FROM HistoryCheckpoints WHERE Kind=$kind AND ChatId=$chat", ("$kind", watch.Kind), ("$chat", watch.ChatId));
            var value = command.ExecuteScalar();
            var checkpoint = value is long stamp ? At(stamp).AddMinutes(-2) : watch.SinceUtc;
            return checkpoint > watch.SinceUtc ? checkpoint : watch.SinceUtc;
        }
    }
    public void SaveHistoryCheckpoint(WatchChat watch, DateTime at)
    {
        lock (gate) Execute("INSERT INTO HistoryCheckpoints VALUES($kind,$chat,$at) ON CONFLICT(Kind,ChatId) DO UPDATE SET AtUtc=MAX(AtUtc,excluded.AtUtc)",
            ("$kind", watch.Kind), ("$chat", watch.ChatId), ("$at", Stamp(at)));
    }
    public bool Process(LocalMessage message, PersonalSettings settings)
    {
        lock (gate)
        {
            var watch = Watches().SingleOrDefault(w => w.Kind == message.Kind && w.ChatId == message.ChatId && w.Enabled);
            if (watch == null || !watch.Accepts(message.TopicId) || message.AtUtc < watch.SinceUtc) return false;
            using var tx = db.BeginTransaction();
            if (message.IsOwn)
            {
                if (message.IsEdit || message.ReplyToId <= 0 || !message.ReplyInSameChat) return false;
                Execute("INSERT OR IGNORE INTO Replies VALUES($kind,$chat,$msg,$topic,$reply,$at)",
                    ("$kind", message.Kind), ("$chat", message.ChatId), ("$msg", message.MessageId), ("$topic", message.TopicId), ("$reply", message.ReplyToId), ("$at", Stamp(message.AtUtc)));
                var ids = ResolveAnswered(message.Kind, message.ChatId);
                tx.Commit(); return ids > 0;
            }
            var reason = ReplyRules.Classify(message, settings.Keywords);
            if (reason == null) return false;
            var changed = Execute("""
                INSERT INTO Tasks(Kind,ChatId,MessageId,TopicId,Sender,Preview,Reason,Status,CreatedUtc,UpdatedUtc,NextUtc,Link)
                VALUES($kind,$chat,$msg,$topic,$sender,$text,$reason,'waiting',$at,$updated,$due,$link)
                ON CONFLICT(Kind,ChatId,MessageId) DO UPDATE SET Preview=excluded.Preview,Reason=excluded.Reason,UpdatedUtc=excluded.UpdatedUtc
                WHERE excluded.UpdatedUtc>=Tasks.UpdatedUtc AND (Tasks.Preview<>excluded.Preview OR Tasks.Reason<>excluded.Reason)
                """, ("$kind", message.Kind), ("$chat", message.ChatId), ("$msg", message.MessageId), ("$topic", message.TopicId),
                ("$sender", message.Sender), ("$text", message.Text), ("$reason", reason), ("$at", Stamp(message.AtUtc)), ("$updated", Stamp(message.UpdatedUtc)),
                ("$due", Stamp(message.AtUtc.AddMinutes(settings.DelayMinutes))), ("$link", ReplyRules.MessageLink(message.Kind, message.ChatId, message.MessageId, message.TopicId, watch.Username)));
            if (changed > 0)
            {
                using var find = Command("SELECT Id FROM Tasks WHERE Kind=$kind AND ChatId=$chat AND MessageId=$msg", ("$kind", message.Kind), ("$chat", message.ChatId), ("$msg", message.MessageId));
                Event(Convert.ToInt64(find.ExecuteScalar()), DateTime.UtcNow, message.IsEdit ? "Cập nhật nội dung từ Telegram" : "Nhận diện: " + reason);
            }
            ResolveAnswered(message.Kind, message.ChatId);
            tx.Commit(); return changed > 0;
        }
    }
    private int ResolveAnswered(string kind, long chat)
    {
        using var command = Command("""
        UPDATE Tasks SET Status='done' WHERE Kind=$kind AND ChatId=$chat AND Status IN ('waiting','open','in_progress','snoozed')
        AND EXISTS(SELECT 1 FROM Replies r WHERE r.Kind=Tasks.Kind AND r.ChatId=Tasks.ChatId AND r.TopicId=Tasks.TopicId
            AND r.ReplyToId=Tasks.MessageId AND r.AtUtc>=Tasks.CreatedUtc) RETURNING Id
        """, ("$kind", kind), ("$chat", chat));
        var ids = new List<long>(); using (var reader = command.ExecuteReader()) while (reader.Read()) ids.Add(reader.GetInt64(0));
        foreach (var id in ids) Event(id, DateTime.UtcNow, "Tự hoàn tất: tài khoản của bạn Reply trực tiếp đúng tin/chat/topic");
        return ids.Count;
    }
    public PersonalTask[] Tasks(int page = 1, string status = "")
    {
        lock (gate)
        {
            using var command = Command("""
                SELECT t.Id,t.Kind,t.ChatId,w.Title,t.MessageId,t.TopicId,t.Sender,t.Preview,t.Reason,t.Status,t.CreatedUtc,t.NextUtc,t.Link,t.ReminderCount
                FROM Tasks t JOIN Watches w ON w.Kind=t.Kind AND w.ChatId=t.ChatId
                WHERE w.Enabled=1 AND ($status='' OR t.Status=$status
                  OR ($status='active' AND t.Status IN ('waiting','open','in_progress','snoozed'))
                  OR ($status='needs_reply' AND t.Status IN ('waiting','open'))
                  OR ($status='alerts' AND t.Status IN ('waiting','open','in_progress','snoozed') AND (t.ReminderCount>0 OR t.NextUtc<=$now)))
                  AND (w.TopicIds='' OR instr(','||w.TopicIds||',',','||t.TopicId||',')>0)
                ORDER BY t.Id DESC LIMIT 100 OFFSET $skip
                """, ("$status", status), ("$now", Stamp(DateTime.UtcNow)), ("$skip", (Math.Clamp(page, 1, 100000) - 1) * 100));
            using var reader = command.ExecuteReader(); var items = new List<PersonalTask>();
            while (reader.Read()) items.Add(new PersonalTask(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2), reader.GetString(3), reader.GetInt32(4), reader.GetInt32(5),
                reader.GetString(6), reader.GetString(7), reader.GetString(8), reader.GetString(9), At(reader.GetInt64(10)), At(reader.GetInt64(11)), reader.IsDBNull(12) ? null : reader.GetString(12), reader.GetInt32(13)));
            return items.ToArray();
        }
    }
    public long[] ClaimReminders(DateTime now, int repeatMinutes)
    {
        lock (gate)
        {
            using var tx = db.BeginTransaction();
            using var command = Command("""
                UPDATE Tasks SET Status=CASE WHEN Status IN ('waiting','snoozed') THEN 'open' ELSE Status END, NextUtc=$next, ReminderCount=ReminderCount+1
                WHERE Status IN ('waiting','open','in_progress','snoozed') AND NextUtc<=$now
                  AND EXISTS(SELECT 1 FROM Watches w WHERE w.Kind=Tasks.Kind AND w.ChatId=Tasks.ChatId AND w.Enabled=1
                    AND (w.TopicIds='' OR instr(','||w.TopicIds||',',','||Tasks.TopicId||',')>0)) RETURNING Id
                """, ("$now", Stamp(now)), ("$next", Stamp(now.AddMinutes(repeatMinutes))));
            var ids = new List<long>(); using (var reader = command.ExecuteReader()) while (reader.Read()) ids.Add(reader.GetInt64(0));
            foreach (var id in ids) Event(id, now, "Nhắc việc");
            tx.Commit(); return ids.ToArray();
        }
    }
    public void Change(long id, string action, DateTime now, int minutes = 15)
    {
        if (action is not ("open" or "snooze" or "done" or "ignore") || minutes is < 1 or > 10080) throw new ArgumentException("Thao tác không hợp lệ.");
        lock (gate)
        {
            using var tx = db.BeginTransaction();
            var status = action switch { "open" => "in_progress", "snooze" => "snoozed", "done" => "done", _ => "ignored" };
            var count = Execute("""
                UPDATE Tasks SET Status=$status,NextUtc=CASE WHEN $action='snooze' THEN $due ELSE NextUtc END
                WHERE Id=$id AND Status IN ('waiting','open','in_progress','snoozed')
                """, ("$status", status), ("$action", action), ("$due", Stamp(now.AddMinutes(minutes))), ("$id", id));
            if (count > 0) Event(id, now, action);
            tx.Commit();
        }
    }
    public void Deleted(string kind, long? chat, int[] messages)
    {
        lock (gate)
        {
            using var tx = db.BeginTransaction();
            foreach (var id in messages) Execute("UPDATE Tasks SET Status='deleted' WHERE Kind=$kind AND ($chat IS NULL OR ChatId=$chat) AND MessageId=$id AND Status NOT IN ('done','ignored')",
                ("$kind", kind), ("$chat", chat), ("$id", id));
            tx.Commit();
        }
    }
    public string[] History(long taskId)
    {
        lock (gate)
        {
            using var command = Command("SELECT AtUtc,Action FROM Events WHERE TaskId=$id ORDER BY Id DESC LIMIT 50", ("$id", taskId));
            using var reader = command.ExecuteReader(); var items = new List<string>();
            while (reader.Read()) items.Add($"{At(reader.GetInt64(0)).ToLocalTime():dd/MM HH:mm:ss} · {reader.GetString(1)}");
            return items.ToArray();
        }
    }
    public Dictionary<string, int> Counts()
    {
        lock (gate)
        {
            using var command = Command("""
                SELECT t.Status,COUNT(*) FROM Tasks t JOIN Watches w ON w.Kind=t.Kind AND w.ChatId=t.ChatId
                WHERE w.Enabled=1 AND (w.TopicIds='' OR instr(','||w.TopicIds||',',','||t.TopicId||',')>0) GROUP BY t.Status
                """);
            using var reader = command.ExecuteReader(); var counts = new Dictionary<string, int>();
            while (reader.Read()) counts[reader.GetString(0)] = reader.GetInt32(1);
            return counts;
        }
    }
    public string[] Activity(int page = 1)
    {
        lock (gate)
        {
            using var command = Command("""
                SELECT e.AtUtc,w.Title,t.Sender,e.Action FROM Events e JOIN Tasks t ON t.Id=e.TaskId
                JOIN Watches w ON w.Kind=t.Kind AND w.ChatId=t.ChatId
                WHERE w.Enabled=1 AND (w.TopicIds='' OR instr(','||w.TopicIds||',',','||t.TopicId||',')>0)
                ORDER BY e.Id DESC LIMIT 100 OFFSET $skip
                """, ("$skip", (Math.Clamp(page, 1, 100000) - 1) * 100));
            using var reader = command.ExecuteReader(); var items = new List<string>();
            while (reader.Read()) items.Add($"{At(reader.GetInt64(0)).ToLocalTime():dd/MM HH:mm:ss}  ·  {reader.GetString(1)}  ·  {reader.GetString(2)}\n{reader.GetString(3)}");
            return items.ToArray();
        }
    }
    public string[] Customers(int page = 1)
    {
        lock (gate)
        {
            using var command = Command("""
                SELECT w.Title,t.TopicId,COUNT(*),SUM(CASE WHEN t.Status IN ('waiting','open','in_progress','snoozed') THEN 1 ELSE 0 END),MAX(t.CreatedUtc)
                FROM Tasks t JOIN Watches w ON w.Kind=t.Kind AND w.ChatId=t.ChatId
                WHERE w.Enabled=1 AND (w.TopicIds='' OR instr(','||w.TopicIds||',',','||t.TopicId||',')>0)
                GROUP BY t.Kind,t.ChatId,t.TopicId ORDER BY MAX(t.CreatedUtc) DESC LIMIT 100 OFFSET $skip
                """, ("$skip", (Math.Clamp(page, 1, 100000) - 1) * 100));
            using var reader = command.ExecuteReader(); var items = new List<string>();
            while (reader.Read()) items.Add($"{reader.GetString(0)}{(reader.GetInt32(1) > 0 ? $" · Topic {reader.GetInt32(1)}" : "")}\n{reader.GetInt32(2)} tin  ·  {reader.GetInt32(3)} chưa xử lý  ·  Gần nhất: {At(reader.GetInt64(4)).ToLocalTime():dd/MM HH:mm}");
            return items.ToArray();
        }
    }
    private void Event(long id, DateTime at, string action) => Execute("INSERT INTO Events(TaskId,AtUtc,Action) VALUES($id,$at,$action)", ("$id", id), ("$at", Stamp(at)), ("$action", action));
    private SqliteCommand Command(string sql, params (string Key, object? Value)[] args)
    {
        var command = db.CreateCommand(); command.CommandText = sql;
        foreach (var arg in args) command.Parameters.AddWithValue(arg.Key, arg.Value ?? DBNull.Value);
        return command;
    }
    private int Execute(string sql, params (string Key, object? Value)[] args) { using var command = Command(sql, args); return command.ExecuteNonQuery(); }
    private object? Scalar(string sql) { using var command = Command(sql); return command.ExecuteScalar(); }
    private static long Stamp(DateTime date) => new DateTimeOffset(date.ToUniversalTime()).ToUnixTimeMilliseconds();
    private static DateTime At(long timestamp) => DateTimeOffset.FromUnixTimeMilliseconds(timestamp).UtcDateTime;
    public void Dispose() { lock (gate) db.Dispose(); }
}
