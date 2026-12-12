using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using TelegramControl.Client;
using TelegramControl.Personal;
using TL;

internal static class Program
{
    private static int checks;
    private static void Check(bool value, string name) { if (!value) throw new Exception("FAIL: " + name); checks++; Console.WriteLine(" OK " + name); }
    [STAThread]
    private static void Main(string[] args)
    {
        var root = Path.GetFullPath(args.Length > 0 ? args[0] : ".");
        var directory = Path.Combine(root, "test-results", "personal-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(directory);
        if (args.Contains("--data-backup"))
        {
            BackupChecks.RoundTrip(directory, Check);
            Console.WriteLine($"PASS: {checks} data backup checks.");
            return;
        }
        if (args.Contains("--admin-layout"))
        {
            _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            AdminChecks.Layout(directory, Check);
            Console.WriteLine($"PASS: {checks} Admin layout checks.");
            return;
        }
        var now = new DateTime(2026, 11, 16, 0, 0, 0, DateTimeKind.Utc);
        var config = new PersonalSettings { ApiId = 12345, ApiHash = new string('a', 32), Phone = "+84000000000" };
        config.Validate(); checks++;
        (config with { Phone = "" }).Validate(); checks++;
        foreach (var request in new[] { "phone_number", "verification_code", "password", "email", "email_verification_code" })
        {
            var answer = request == "phone_number" ? "+84000000000" : "SYNTHETIC_INPUT";
            Check(TelegramConnection.Prompt(request, key => Task.FromResult<string?>(key == request ? answer : null), CancellationToken.None) == answer, "Telegram auth prompt supports " + request);
        }
        try { TelegramConnection.Prompt("api_hash", _ => throw new Exception("Must not ask employee for API keys"), CancellationToken.None); throw new Exception("Unexpected auth prompt"); } catch (InvalidOperationException) { checks++; }
        try { TelegramConnection.Prompt("password", _ => Task.FromResult<string?>(null), CancellationToken.None); throw new Exception("Cancellation ignored"); } catch (OperationCanceledException) { checks++; }
        using (var canceledLogin = new CancellationTokenSource())
        {
            canceledLogin.Cancel();
            try { TelegramConnection.Prompt("verification_code", _ => throw new Exception("Canceled auth must not display a prompt"), canceledLogin.Token); throw new Exception("Cancellation ignored"); } catch (OperationCanceledException) { checks++; }
        }
        foreach (var expired in new[] { "SESSION_REVOKED", "SESSION_EXPIRED", "AUTH_KEY_UNREGISTERED" })
            Check(TelegramConnection.IsExpiredSession(new RpcException(401, expired, 0)), "expired session recognized: " + expired);
        Check(!TelegramConnection.IsExpiredSession(new RpcException(400, "PHONE_CODE_INVALID", 0)), "wrong OTP does not discard an existing session");
        using (var cancelWaitingPrompt = new CancellationTokenSource())
        {
            var pending = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var prompt = Task.Run(() => TelegramConnection.Prompt("password", _ => pending.Task, cancelWaitingPrompt.Token));
            cancelWaitingPrompt.Cancel();
            try { prompt.GetAwaiter().GetResult(); throw new Exception("Pending prompt ignored cancellation"); } catch (OperationCanceledException) { checks++; }
        }
        foreach (var invalid in new[] { config with { ApiId = 0 }, config with { ApiHash = "bot:token" }, config with { Phone = "0123" }, config with { DelayMinutes = 0 }, config with { RepeatMinutes = 1441 } })
        { try { invalid.Validate(); throw new Exception("Invalid settings accepted"); } catch (ArgumentException) { checks++; } }
        LocalMessage Message(int id, int topic = 10, string text = "Anh kiểm tra giúp em nhé?", bool own = false, int reply = 0, long chat = 100)
            => new("channel", chat, id, topic, own ? 1 : 2, own ? "Tôi" : "Khách DEMO", text, now.AddSeconds(id), now.AddSeconds(id), own, false, false, reply);
        Check(ReplyRules.Classify(Message(1), config.Keywords) == "Có câu hỏi", "question rule");
        Check(ReplyRules.Classify(Message(1, text: "KIEM TRA GIUP EM"), config.Keywords) != null, "Vietnamese diacritic-insensitive keyword");
        Check(ReplyRules.Classify(Message(1, text: "Cảm ơn anh"), config.Keywords) == null, "ordinary text ignored");
        Check(ReplyRules.Classify(Message(1) with { MentionsMe = true }, config.Keywords)!.Contains("Nhắc"), "mention rule");
        Check(ReplyRules.Classify(Message(1) with { IsBot = true }, config.Keywords) == null, "bots ignored");
        Check(ReplyRules.Classify(Message(1, own: true), config.Keywords) == null, "own messages never tasks");
        Check(ReplyRules.MessageLink("channel", 100, 50, 10, null) == "https://t.me/c/100/10/50", "private forum message link");
        Check(ReplyRules.MessageLink("channel", 100, 50, 1, "examplegroup") == "https://t.me/examplegroup/50", "public General topic link");
        Check(ReplyRules.MessageLink("user", 100, 50, 0, "someone") == null, "no invented private chat message link");
        Check(WatchChat.ParseTopics("10, 11,10").SequenceEqual(new[] { 10, 11 }), "topics normalized");
        try { WatchChat.ParseTopics("10,abc"); throw new Exception("Bad topic accepted"); } catch (ArgumentException) { checks++; }
        var path = Path.Combine(directory, "account.db");
        long firstId;
        using (var store = new PersonalStore(path))
        {
            var watch = new WatchChat { Kind = "channel", ChatId = 100, Title = "Chat DEMO", Enabled = true, TopicIds = "10,11" };
            store.SaveWatches([watch], now);
            Check(!store.Process(Message(1, chat: 999), config), "unselected chat ignored");
            Check(!store.Process(Message(1, topic: 99), config), "unselected topic ignored");
            Check(!store.Process(Message(1) with { AtUtc = now.AddSeconds(-1) }, config), "history before watch start ignored");
            Check(store.Process(Message(1), config), "incoming request creates task");
            Check(!store.Process(Message(1), config) && store.Tasks().Length == 1, "duplicate update deduped");
            firstId = store.Tasks().Single().Id;
            Check(store.ClaimReminders(now.AddMinutes(4), 15).Length == 0, "no reminder before five minutes");
            Check(store.ClaimReminders(now.AddMinutes(5).AddSeconds(1), 15).SequenceEqual(new[] { firstId }), "first reminder at five minutes");
            Check(store.ClaimReminders(now.AddMinutes(5).AddSeconds(1), 15).Length == 0, "same reminder not duplicated");
            Check(store.Tasks().Single().Status == "open", "due task becomes open");
            store.Change(firstId, "open", now.AddMinutes(6));
            Check(store.Tasks().Single().Status == "in_progress", "opening never auto resolves");
            store.Process(Message(20, topic: 11, own: true, reply: 1), config);
            Check(store.Tasks().Single().Status == "in_progress", "wrong topic reply does not resolve");
            store.Process(Message(21, own: true, reply: 1) with { ReplyInSameChat = false }, config);
            Check(store.Tasks().Single().Status == "in_progress", "cross-chat reply does not resolve");
            store.Process(Message(22, own: true, reply: 1) with { IsEdit = true }, config);
            Check(store.Tasks().Single().Status == "in_progress", "editing own message not proof of reply");
            store.Process(Message(23, own: true), config);
            Check(store.Tasks().Single().Status == "in_progress", "unrelated own message not proof of reply");
            store.Process(Message(24, own: true, reply: 1), config);
            Check(store.Tasks().Single().Status == "done", "exact own direct reply resolves");
            Check(store.ClaimReminders(now.AddHours(1), 15).Length == 0, "resolved task never reminds");
            store.Process(Message(2), config); var secondId = store.Tasks().Single(t => t.MessageId == 2).Id;
            store.Change(secondId, "snooze", now.AddMinutes(6), 30);
            Check(store.ClaimReminders(now.AddMinutes(35), 15).Length == 0, "snooze suppresses reminder");
            Check(store.ClaimReminders(now.AddMinutes(36), 15).Contains(secondId), "snooze wakes at deadline");
            store.Process(Message(2) with { Text = "Nội dung sửa?", UpdatedUtc = now.AddMinutes(2), IsEdit = true }, config);
            store.Process(Message(2), config);
            Check(store.Tasks().Single(t => t.Id == secondId).Preview == "Nội dung sửa?", "stale replay cannot overwrite edited text");
            store.Change(secondId, "ignore", now.AddMinutes(37));
            Check(store.ClaimReminders(now.AddHours(2), 15).Length == 0, "ignored task never reminds");
            store.Process(Message(31, own: true, reply: 30), config); store.Process(Message(30), config);
            Check(store.Tasks().Single(t => t.MessageId == 30).Status == "done", "reply arriving before replayed original still resolves");
            store.Process(Message(40), config); store.Deleted("channel", 100, [40]);
            Check(store.Tasks().Single(t => t.MessageId == 40).Status == "deleted", "deleted Telegram message suppresses reminders");
            store.Process(Message(50), config); watch.Enabled = false; store.SaveWatches([watch], now.AddMinutes(1));
            Check(store.Tasks().Length == 0 && store.ClaimReminders(now.AddHours(2), 15).Length == 0, "disabled chat hidden and silent");
            Check(store.Counts().Count == 0 && store.Customers().Length == 0 && store.Activity().Length == 0, "sidebar summaries respect disabled scopes");
            watch.Enabled = true; watch.TopicIds = "11"; store.SaveWatches([watch], now.AddMinutes(2));
            Check(store.Tasks().Length == 0 && store.ClaimReminders(now.AddHours(2), 15).Length == 0, "topic filter also applies to existing tasks");
            watch.TopicIds = "10,11"; store.SaveWatches([watch], now.AddMinutes(2));
            Check(store.Tasks().Length == 5, "retained local history reappears when scope restored");
            Check(store.Counts().Values.Sum() == 5 && store.Counts()["done"] == 2, "report counts all persisted visible states");
            Check(store.Tasks(status: "active").Length == 1 && store.Tasks(status: "needs_reply").Length == 1, "card chip filters match active and needs-reply states");
            Check(store.Customers().Length == 1 && store.Activity().Length > 0, "customers and history contain real local task data");
        }
        using (var reopened = new PersonalStore(path))
        {
            Check(reopened.Tasks().Any(t => t.Id == firstId && t.Status == "done"), "restart retains resolved state");
            Check(reopened.Watches().Single().Enabled, "restart retains chat configuration");
            Check(reopened.History(firstId).Length >= 2, "local task history persists");
            Check(reopened.Tasks().Single(t => t.MessageId == 50).ReminderCount == 0, "restart does not reset reminder count");
            var scope = reopened.Watches().Single();
            Check(reopened.HistorySince(scope) == scope.SinceUtc, "first history sync starts at watch activation");
            reopened.SaveHistoryCheckpoint(scope, now.AddHours(1));
            Check(reopened.HistorySince(scope) == now.AddMinutes(58), "catch-up starts from persisted checkpoint with two-minute overlap");
            reopened.SaveHistoryCheckpoint(scope, now.AddMinutes(30));
            Check(reopened.HistorySince(scope) == now.AddMinutes(58), "older checkpoint never moves progress backward");
            reopened.SaveWatches([scope], now.AddHours(2));
            Check(reopened.HistorySince(scope) == now.AddMinutes(58), "unchanged scope retains catch-up progress");
            scope.TopicIds = "10"; reopened.SaveWatches([scope], now.AddHours(2));
            Check(reopened.HistorySince(scope) == scope.SinceUtc, "changing topic scope invalidates history progress");
        }
        using (var other = new PersonalStore(Path.Combine(directory, "other-account.db"))) Check(other.Tasks().Length == 0, "account databases isolated");
        using (var legacy = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path}"))
        {
            legacy.Open(); using var migrationFixture = legacy.CreateCommand();
            migrationFixture.CommandText = "DROP TABLE HistoryCheckpoints; PRAGMA user_version=1;"; migrationFixture.ExecuteNonQuery();
        }
        using (var migrated = new PersonalStore(path)) Check(migrated.Tasks().Length == 5 && migrated.HistorySince(migrated.Watches().Single()) == migrated.Watches().Single().SinceUtc, "v1 database upgrades to history checkpoints without losing tasks");
        var files = new PrivateFiles(Path.Combine(directory, "private")); var payload = Encoding.UTF8.GetBytes("SYNTHETIC_SESSION_SECRET");
        files.Write("test.bin", payload);
        Check(!Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(files.DirectoryPath, "test.bin"))).Contains("SYNTHETIC"), "DPAPI file contains no plaintext secret");
        Check(files.Read("test.bin")!.SequenceEqual(payload), "DPAPI roundtrip for current Windows user");
        File.WriteAllBytes(Path.Combine(files.DirectoryPath, "test.bin.tmp"), [1, 2, 3]);
        files.Delete("test.bin");
        Check(!File.Exists(Path.Combine(files.DirectoryPath, "test.bin")) && !File.Exists(Path.Combine(files.DirectoryPath, "test.bin.tmp")), "session deletion also removes stale encrypted temp file");
        files.WriteJson("settings.bin", config); Check(files.ReadJson<PersonalSettings>("settings.bin") == config, "encrypted settings roundtrip");
        var bundled = Path.Combine(directory, "telegram-app.json");
        File.WriteAllText(bundled, System.Text.Json.JsonSerializer.Serialize(new TelegramAppKeys(config.ApiId, config.ApiHash)));
        Check(TelegramAppKeys.Load(bundled) == new TelegramAppKeys(config.ApiId, config.ApiHash), "packaged application API keys load once without employee input");
        Check(!File.ReadAllText(bundled).Contains("Phone") && !File.ReadAllText(bundled).Contains("AccountId"), "application key export excludes employee identity and session");
        File.WriteAllText(bundled, "{\"ApiId\":0,\"ApiHash\":\"\"}");
        try { TelegramAppKeys.Load(bundled); throw new Exception("Invalid application credentials accepted"); } catch (ArgumentException) { checks++; }
        Check(TelegramAppKeys.Load(Path.Combine(directory, "missing.json")) == null, "missing bundled credentials remain explicitly unconfigured");
        AdminChecks.Run(directory,Check);
        BotChecks.Run(directory,Check).GetAwaiter().GetResult();
        SheetsChecks.Run(directory,Check).GetAwaiter().GetResult();
        Mapping(now);
        Layout(directory, now);
        Console.WriteLine($"PASS: {checks} standalone checks. No external Google/Telegram requests or messages; OAuth uses a synthetic loopback callback. Results: {directory}");
    }
    private static void Mapping(DateTime now)
    {
        var users = new Dictionary<long, User> { [1] = new() { id = 1, first_name = "Tôi" }, [2] = new() { id = 2, first_name = "Khách" } };
        var chats = new Dictionary<long, ChatBase> { [100] = new Channel { id = 100, flags = Channel.Flags.forum | Channel.Flags.megagroup, title = "Forum" } };
        var message = new Message { id = 50, peer_id = new PeerChannel { channel_id = 100 }, from_id = new PeerUser { user_id = 2 }, date = now, message = "Kiểm tra giúp em?",
            reply_to = new MessageReplyHeader { flags = MessageReplyHeader.Flags.forum_topic, reply_to_msg_id = 10 } };
        var mapped = TelegramConnection.Map(message, 1, "me_user", users, chats)!;
        Check(mapped.TopicId == 10 && mapped.ReplyToId == 10 && !mapped.IsOwn, "forum root reply maps to topic");
        ((MessageReplyHeader)message.reply_to).reply_to_top_id = 10; ((MessageReplyHeader)message.reply_to).reply_to_msg_id = 45;
        mapped = TelegramConnection.Map(message, 1, "me_user", users, chats)!;
        Check(mapped.TopicId == 10 && mapped.ReplyToId == 45, "forum nested reply preserves root and direct target");
        message.reply_to = null; Check(TelegramConnection.Map(message, 1, null, users, chats)!.TopicId == 1, "General topic normalized to one");
        message.from_id = new PeerUser { user_id = 1 }; Check(TelegramConnection.Map(message, 1, null, users, chats)!.IsOwn, "own account recognized");
        message.from_id = new PeerChannel { channel_id = 100 }; message.flags = Message.Flags.out_;
        Check(!TelegramConnection.Map(message, 1, null, users, chats)!.IsOwn, "anonymous channel sender not assumed self");
        message.from_id = new PeerUser { user_id = 2 }; message.flags = Message.Flags.mentioned;
        Check(TelegramConnection.Map(message, 1, null, users, chats)!.MentionsMe, "Telegram mention metadata preserved");
        message.peer_id = new PeerUser { user_id = 1 }; message.flags = 0;
        mapped = TelegramConnection.Map(message, 1, null, users, chats)!;
        Check(mapped.Kind == "user" && mapped.ChatId == 2, "incoming private peer normalized to correspondent");
        message.from_id = new PeerUser { user_id = 1 }; Check(TelegramConnection.Map(message, 1, null, users, chats) == null, "Saved Messages ignored");
    }
    private static void Layout(string directory, DateTime now)
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        AdminChecks.Layout(directory,Check);
        var files = new PrivateFiles(Path.Combine(directory, "layout"));
        var window = new PersonalWindow(files.DirectoryPath, false) { Left = -10000, Top = -10000, ShowInTaskbar = false };
        window.Show();
        var store = new PersonalStore(Path.Combine(files.DirectoryPath, "layout.db"));
        store.SaveWatches([new WatchChat { Kind = "channel", ChatId = 100, Title = "Nhóm thử bố cục", Enabled = true }], now);
        store.Process(new LocalMessage("channel", 100, 10, 1, 2, "Khách DEMO", "Anh kiểm tra giúp em nhé?", now.AddSeconds(1), now.AddSeconds(1), false, false, false), new PersonalSettings());
        store.Process(new LocalMessage("channel", 100, 11, 10, 3, "Khách hàng B · DEMO", "Mình chuyển khoản này đã tới chưa ạ?", now.AddSeconds(2), now.AddSeconds(2), false, false, false), new PersonalSettings());
        store.Process(new LocalMessage("channel", 100, 12, 20, 4, "Khách hàng C · DEMO", "Em gửi lại thông tin hồ sơ nhé?", now.AddSeconds(3), now.AddSeconds(3), false, false, false), new PersonalSettings());
        store.Change(store.Tasks().Single(t => t.MessageId == 12).Id, "open", now.AddMinutes(1));
        var telegram = new TelegramConnection(files, () => { }, _ => { });
        telegram.MarkOffline();
        Check(telegram.NeedsReconnectSync && !telegram.CaughtUp, "network loss requires catch-up before reminders can resume");
        typeof(TelegramConnection).GetProperty("Store")!.SetValue(telegram, store);
        typeof(PersonalWindow).GetField("telegram", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(window, telegram);
        typeof(PersonalWindow).GetMethod("Refresh", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, null);
        var grid = (ListBox)typeof(PersonalWindow).GetField("tasks", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
        grid.SelectedIndex = 0;
        var root = (FrameworkElement)window.Content;
        var navigate = typeof(PersonalWindow).GetMethod("Navigate", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var names = new[] { "tasks", "customers", "alerts", "history", "reports", "settings" };
        for (var i = 0; i < 6; i++)
        {
            navigate.Invoke(window, [i]); Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            root.Measure(new Size(980, 820)); root.Arrange(new Rect(0, 0, 980, 820)); root.UpdateLayout();
            var bitmap = new RenderTargetBitmap(980, 820, 96, 96, PixelFormats.Pbgra32); bitmap.Render(root);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(directory, names[i] + "-layout.png")); encoder.Save(file);
            Check(i != 0 || grid.IsVisible && grid.Items.Count == 3, "standalone sidebar page layout " + i);
        }
        Check(!Visuals<TextBlock>(root).Any(t => t.Text.Contains("API ID") || t.Text.Contains("API hash")), "employee settings never ask for application API credentials");
        Check(typeof(PersonalWindow).GetMethod("ChooseLoginMethod", BindingFlags.NonPublic | BindingFlags.Instance) == null, "phone login selection removed; connect opens QR directly");
        navigate.Invoke(window, [0]); Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); root.UpdateLayout();
        Check(Visuals<Button>(grid).Any(b => b.Tag as string == "snooze"), "message card has real snooze action");
        var preview = Visuals<TextBlock>(grid).Single(t => t.Text == "Anh kiểm tra giúp em nhé?");
        Check(preview.Foreground is SolidColorBrush brush && brush.Color.R > 180, "message text has readable contrast on dark cards");
        var done = Visuals<Button>(grid).First(b => b.Tag as string == "done");
        done.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent, done));
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Check(store.Tasks().Count(t => t.Status == "done") == 1, "card Done button persists actual task state");
        Check(grid.Items.Count == 2, "resolved card leaves active list");
        navigate.Invoke(window, [4]);
        Check(Visuals<TextBlock>(root).Any(t => t.Text == "Đã xử lý"), "report page renders persisted totals");
        const string qrUrl = "tg://login?token=SYNTHETIC_TEST_TOKEN_NOT_VALID_FOR_TELEGRAM";
        var qrBitmap = TelegramQrWindow.CreateBitmap(qrUrl);
        Check(qrBitmap.IsFrozen && qrBitmap.PixelWidth > 100 && qrBitmap.PixelHeight == qrBitmap.PixelWidth, "Telegram login token renders QR locally as a frozen square bitmap");
        try { TelegramQrWindow.CreateBitmap("https://evil.example/login"); throw new Exception("Arbitrary QR URL accepted"); } catch (ArgumentException) { checks++; }
        var qrDialog = new TelegramQrWindow() { Owner = window, Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false };
        qrDialog.Show(); qrDialog.Display(qrUrl);
        var qrContent = (FrameworkElement)qrDialog.Content;
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        qrContent.Measure(new Size(420, 610)); qrContent.Arrange(new Rect(0, 0, 420, 610)); qrContent.UpdateLayout();
        var qrRender = new RenderTargetBitmap(420, 610, 96, 96, PixelFormats.Pbgra32); qrRender.Render(qrContent);
        var qrEncoder = new PngBitmapEncoder(); qrEncoder.Frames.Add(BitmapFrame.Create(qrRender));
        using (var qrFile = File.Create(Path.Combine(directory, "qr-login-synthetic.png"))) qrEncoder.Save(qrFile);
        var qrImage = Visuals<Image>(qrContent).Single(); var initialQr = qrImage.Source;
        qrDialog.Display("tg://login?token=RENEWED_SYNTHETIC_TOKEN");
        Check(!ReferenceEquals(initialQr, qrImage.Source), "renewed Telegram token replaces the QR bitmap");
        Check(!Visuals<Button>(qrContent).Any(), "QR login has no app/Web or footer buttons; native close still cancels login");
        qrDialog.AwaitingPassword();
        Check(qrImage.Source == null, "2FA phase clears the login QR image");
        var cancel = qrDialog.Cancellation; qrDialog.Close();
        Check(cancel.IsCancellationRequested, "closing QR dialog cancels the pending Telegram login");
        qrDialog.Finish();
        window.Close(); Application.Current.Shutdown();
    }
    private static IEnumerable<T> Visuals<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T result) yield return result;
            foreach (var descendant in Visuals<T>(child)) yield return descendant;
        }
    }
}
