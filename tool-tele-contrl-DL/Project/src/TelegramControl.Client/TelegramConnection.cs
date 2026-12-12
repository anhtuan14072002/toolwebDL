using System.IO;
using System.Text.Json;
using System.Collections.Concurrent;
using TelegramControl.Personal;
using TL;
using WTelegram;

namespace TelegramControl.Client;

public sealed class TelegramConnection(PrivateFiles files, Action changed, Action<string> status) : IAsyncDisposable
{
    private WTelegram.Client? client;
    private UpdateManager? updates;
    private readonly PeerCache peers = new();
    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private PersonalSettings settings = new();
    private bool disposed;
    public PersonalStore? Store { get; private set; }
    public User? Me { get; private set; }
    public bool Online => client != null && !client.Disconnected && Me != null && !disposed;
    public event Func<TelegramConnection,LocalMessage,Task>? NewGroupMessage;
    public static string PresenceLabel(UserStatus? status,DateTime now)=>status switch
    {
        UserStatusOnline online when online.expires>now=>"Online",
        UserStatusOffline offline when offline.was_online> DateTime.UnixEpoch && offline.was_online<=now=>"Offline",
        _=>"Không thể xác minh"
    };
    public async Task<Dictionary<long,UserStatus>> ReadPresence(long[] ids,CancellationToken token)
    {
        var result=new Dictionary<long,UserStatus>();
        var inputs=new List<InputUserBase>();
        foreach(var id in ids)
        {
            if(id==Me?.id)inputs.Add(new InputUserSelf());
            else if(peers.Users.TryGetValue(id,out var user) && !user.flags.HasFlag(User.Flags.min) && user.access_hash!=0)
                inputs.Add(new InputUser(id,user.access_hash));
        }
        if(inputs.Count<ids.Length)
        {
            var contacts=await client!.Contacts_GetStatuses().WaitAsync(token);
            foreach(var contact in contacts)
                if(contact.status!=null && Array.IndexOf(ids,contact.user_id)>=0)result[contact.user_id]=contact.status;
        }
        if(inputs.Count>0)
        {
            var users=await client!.Users_GetUsers(inputs.ToArray()).WaitAsync(token);
            foreach(var user in users.OfType<User>())
                if(!user.flags.HasFlag(User.Flags.bot) && !user.flags.HasFlag(User.Flags.deleted) && user.status!=null)result[user.id]=user.status;
        }
        return result;
    }
    public event Action<TelegramConnection,UpdateUserStatus>? PresenceChanged;
    public bool Syncing { get; private set; }
    public bool CaughtUp { get; private set; }
    public bool StorageError { get; private set; }
    public bool NeedsReconnectSync { get; private set; }
    public async Task<PersonalSettings> Connect(PersonalSettings config, Func<string, Task<string?>> ask, bool interactive = true,
        Action<string>? displayQr = null, CancellationToken cancellationToken = default, bool useQr = true)
    {
        settings = config; config.Validate();
        // Do not write library payload logs: they can contain account and message data.
        WTelegram.Helpers.Log = (_, _) => { };
        try
        {
            await Task.Run(async () =>
            {
                client = new WTelegram.Client(key => key switch
                {
                    "api_id" => config.ApiId.ToString(), "api_hash" => config.ApiHash,
                    "user_id" => config.AccountId > 0 ? config.AccountId.ToString() : "-1",
                    "phone_number" or "verification_code" or "password" or "email" or "email_verification_code" => interactive
                        ? Prompt(key, ask, cancellationToken) : throw new InvalidOperationException("Cần đăng nhập lại Telegram."),
                    "first_name" => throw new InvalidOperationException("Chỉ hỗ trợ tài khoản Telegram đã đăng ký. Hãy tạo tài khoản trong Telegram chính thức."),
                    "device_model" => "Telegram Control Windows", "app_version" => "2.0", _ => null
                }, files.Read("telegram.session"), bytes => files.Write("telegram.session", bytes));
                client.OnOther += item => { if (item is NewSessionCreated && Me != null) MarkOffline(); return Task.CompletedTask; };
                var state = config.AccountId > 0 ? files.ReadJson<Dictionary<long, UpdateManager.MBoxState>>($"updates-{config.AccountId}.bin") : null;
                updates = new UpdateManager(client, OnUpdate, state, peers) { Log = null };
                if (!interactive && client.UserId == 0) throw new InvalidOperationException("Phiên Telegram không còn dùng được. Bấm Kết nối để đăng nhập lại bằng QR.");
                if (client.UserId != 0 || !interactive)
                    await client.LoginUserIfNeeded(reloginOnFailedResume: false).WaitAsync(cancellationToken);
                else if (useQr)
                {
                    if (displayQr == null) throw new InvalidOperationException("Chưa có cửa sổ hiển thị mã QR.");
                    await client.LoginWithQRCode(displayQr, logoutFirst: false, ct: cancellationToken).WaitAsync(cancellationToken);
                }
                else await client.LoginUserIfNeeded(reloginOnFailedResume: false).WaitAsync(cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                Me = client.User;
                if (Me == null) throw new InvalidOperationException("Telegram chưa xác nhận đăng nhập.");
                if (config.AccountId > 0 && config.AccountId != Me.id) throw new InvalidOperationException("Phiên thuộc tài khoản khác. Đăng xuất rồi thiết lập lại.");
                Store = new PersonalStore(Path.Combine(files.DirectoryPath, $"account-{Me.id}.db"));
                settings = config with { AccountId = Me.id, Phone = string.IsNullOrEmpty(Me.phone) ? "" : "+" + Me.phone.TrimStart('+') };
                files.WriteJson("settings.bin", settings);
                ready.TrySetResult();
            });
            status($"Đã kết nối Telegram · {Me!.first_name} {Me.last_name} · ID {Me.id}");
            return settings;
        }
        catch { ready.TrySetCanceled(); await DisposeAsync(); throw; }
    }
    public static string Prompt(string request, Func<string, Task<string?>> ask, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (request is not ("phone_number" or "verification_code" or "password" or "email" or "email_verification_code"))
            throw new InvalidOperationException("Bước xác minh Telegram không được hỗ trợ.");
        var value = ask(request).WaitAsync(cancellationToken).GetAwaiter().GetResult()
            ?? throw new OperationCanceledException("Đã hủy đăng nhập Telegram.");
        return request == "phone_number" ? PersonalSettings.ValidatePhone(value) : value;
    }
    public static bool IsExpiredSession(Exception exception) => exception is RpcException { Message: "SESSION_REVOKED" or "SESSION_EXPIRED" or "AUTH_KEY_UNREGISTERED" };
    public void MarkOffline() { CaughtUp = false; NeedsReconnectSync = true; }
    public void Configure(PersonalSettings value) { value.Validate(); settings = value; files.WriteJson("settings.bin", value); }
    private async Task OnUpdate(Update update)
    {
        await ready.Task;
        if (disposed || Store == null) return;
        try
        {
            switch (update)
            {
                case UpdateUserStatus presence: PresenceChanged?.Invoke(this,presence); break;
                case UpdateEditMessage edit when edit.message is Message message: Process(message, true); break;
                case UpdateNewMessage fresh when fresh.message is Message message:
                    var local=Process(message,false);
                    if(local is {Kind:"channel" or "chat",IsBot:false} && NewGroupMessage is {} received)await received(this,local);
                    break;
                case UpdateDeleteChannelMessages deleted: Store.Deleted("channel", deleted.channel_id, deleted.messages); changed(); break;
                case UpdateDeleteMessages deleted: Store.Deleted("chat", null, deleted.messages); Store.Deleted("user", null, deleted.messages); changed(); break;
            }
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
        {
            StorageError = true;
            status("Không lưu được cập nhật Telegram. Kiểm tra dung lượng/quyền thư mục; kết nối lại để tải bù.");
            throw;
        }
    }
    private LocalMessage? Process(Message message, bool edit)
    {
        if (Me == null || Store == null || updates == null) return null;
        var local = Map(message, Me.id, Me.username, peers.Users, peers.Chats, edit);
        if (local != null && Store.Process(local, settings)) changed();
        return local;
    }
    public static LocalMessage? Map(Message message, long ownId, string? username, IReadOnlyDictionary<long, User> users, IReadOnlyDictionary<long, ChatBase> chats, bool edit = false)
    {
        if (message.peer_id == null || message.id <= 0) return null;
        var peer = message.peer_id;
        if (peer is PeerUser && peer.ID == ownId && message.from_id is PeerUser sender && sender.ID != ownId) peer = sender;
        var kind = peer switch { PeerChannel => "channel", PeerChat => "chat", PeerUser => "user", _ => "" };
        if (kind.Length == 0 || peer is PeerUser && peer.ID == ownId) return null;
        var own = message.from_id is PeerUser from && from.ID == ownId || message.from_id == null && message.flags.HasFlag(Message.Flags.out_);
        var senderId = message.from_id?.ID ?? (peer is PeerUser && !own ? peer.ID : own ? ownId : 0);
        users.TryGetValue(senderId, out var author);
        var header = message.reply_to as MessageReplyHeader;
        var text = message.message ?? "";
        var topic = 0;
        if (peer is PeerChannel && chats.TryGetValue(peer.ID, out var chat) && chat is Channel channel && channel.flags.HasFlag(Channel.Flags.forum))
            topic = header != null && header.flags.HasFlag(MessageReplyHeader.Flags.forum_topic) ? header.reply_to_top_id > 0 ? header.reply_to_top_id : header.reply_to_msg_id : 1;
        var mentioned = message.flags.HasFlag(Message.Flags.mentioned) ||
            (message.entities?.OfType<MessageEntityMentionName>().Any(e => e.user_id == ownId) ?? false) ||
            (!string.IsNullOrEmpty(username) && (message.entities?.OfType<MessageEntityMention>().Any(e => e.offset >= 0 && e.length > 0 &&
                e.offset <= text.Length - e.length && string.Equals(text.Substring(e.offset, e.length), "@" + username, StringComparison.OrdinalIgnoreCase)) ?? false));
        var sameChat = header?.reply_to_peer_id == null || header.reply_to_peer_id.GetType() == peer.GetType() && header.reply_to_peer_id.ID == peer.ID;
        return new LocalMessage(kind, peer.ID, message.id, topic, senderId, author == null ? $"Telegram ID {senderId}" : $"{author.first_name} {author.last_name}".Trim(),
            text, DateTime.SpecifyKind(message.date, DateTimeKind.Utc), DateTime.SpecifyKind(message.edit_date == default ? message.date : message.edit_date, DateTimeKind.Utc),
            own, author?.flags.HasFlag(User.Flags.bot) ?? false, mentioned, header?.reply_to_msg_id ?? 0, sameChat, edit);
    }
    public async Task<WatchChat[]> Chats()
    {
        if (client == null || updates == null || Me == null) throw new InvalidOperationException("Chưa kết nối Telegram.");
        var dialogs = await client.Messages_GetAllDialogs();
        peers.Collect(dialogs.users.Values); peers.Collect(dialogs.chats.Values);
        var saved = Store!.Watches().ToDictionary(w => w.Key);
        var items = new Dictionary<string, WatchChat>();
        foreach (var dialog in dialogs.Dialogs.OfType<Dialog>())
        {
            WatchChat? item = null;
            if (dialog.peer is PeerChannel channelPeer && dialogs.chats.TryGetValue(channelPeer.ID, out var chat) && chat is Channel channel && channel.IsActive && !channel.flags.HasFlag(Channel.Flags.broadcast))
                item = new WatchChat { Kind = "channel", ChatId = channel.ID, Title = channel.Title, Username = channel.username };
            else if (dialog.peer is PeerChat chatPeer && dialogs.chats.TryGetValue(chatPeer.ID, out var basic) && basic.IsActive)
                item = new WatchChat { Kind = "chat", ChatId = basic.ID, Title = basic.Title };
            else if (dialog.peer is PeerUser userPeer && userPeer.ID != Me.id && dialogs.users.TryGetValue(userPeer.ID, out var user) && !user.flags.HasFlag(User.Flags.bot))
                item = new WatchChat { Kind = "user", ChatId = user.id, Title = $"{user.first_name} {user.last_name}".Trim(), Username = user.username };
            if (item == null) continue;
            if (saved.TryGetValue(item.Key, out var previous)) { item.Enabled = previous.Enabled; item.TopicIds = previous.TopicIds; item.SinceUtc = previous.SinceUtc; }
            items[item.Key] = item;
        }
        // Preserve saved selections outside the current dialog page; never silently switch them off.
        foreach (var watch in saved.Values) items.TryAdd(watch.Key, watch);
        return items.Values.OrderBy(w => w.Title).ToArray();
    }
    private InputPeer Peer(WatchChat watch) => watch.Kind switch
    {
        "channel" when peers.Chats.TryGetValue(watch.ChatId, out var chat) && chat is Channel c => new InputPeerChannel(c.id, c.access_hash),
        "chat" => new InputPeerChat(watch.ChatId),
        "user" when peers.Users.TryGetValue(watch.ChatId, out var user) => new InputPeerUser(user.id, user.access_hash),
        _ => throw new InvalidOperationException("Không có quyền hoặc chưa lấy được thông tin chat: " + watch.Title)
    };
    public async Task<string> Topics(WatchChat watch)
    {
        if (watch.Kind != "channel") return "Chat này không có forum topic.";
        var result = await client!.Channels_GetAllForumTopics(Peer(watch));
        return string.Join("\n", result.topics.OfType<ForumTopic>().Select(t => $"{t.id}: {t.title}"));
    }
    public async Task<AdminGroup[]> AdminGroups(CancellationToken cancellationToken)
    {
        var chats = await Chats().WaitAsync(cancellationToken);
        var at = DateTime.UtcNow.ToString("O");
        return chats.Where(c=>c.Kind is "channel" or "chat").Select(c=>new AdminGroup(
            TelegramGroupIds.ToBotId(c.Kind,c.ChatId),c.Title,
            c.Kind=="channel" && peers.Chats.TryGetValue(c.ChatId,out var peer) && peer is Channel channel && channel.flags.HasFlag(Channel.Flags.forum),"Telegram Reader",at)).ToArray();
    }
    public async Task<AdminTopic[]> AdminTopics(AdminGroup group,CancellationToken cancellationToken)
    {
        if(!Online) throw new InvalidOperationException("Telegram chưa kết nối.");
        var at=DateTime.UtcNow.ToString("O");
        if(!group.Forum)return [new(group.ChatId,0,"Toàn nhóm","Telegram Reader",at)];
        var watch=new WatchChat {Kind="channel",ChatId=TelegramGroupIds.ToChannelId(group.ChatId),Title=group.Title};
        var result=await client!.Channels_GetAllForumTopics(Peer(watch)).WaitAsync(cancellationToken);
        return result.topics.OfType<ForumTopic>().Select(t=>new AdminTopic(group.ChatId,t.id,t.title,"Telegram Reader",at)).ToArray();
    }
    internal async Task<LocalMessage?> ReadGroupMessage(LocalMessage source,int messageId,CancellationToken token)
    {
        var ids=new InputMessage[]{new InputMessageID {id=messageId}};
        var result=source.Kind=="channel"&&peers.Chats.GetValueOrDefault(source.ChatId) is Channel channel
            ? await client!.Channels_GetMessages(new InputChannel(channel.id,channel.access_hash),ids).WaitAsync(token)
            : source.Kind=="chat"?await client!.Messages_GetMessages(ids).WaitAsync(token):null;
        var message=result?.Messages.OfType<Message>().FirstOrDefault(m=>m.id==messageId&&m.peer_id?.ID==source.ChatId);
        return message==null?null:Map(message,Me!.id,Me.username,peers.Users,peers.Chats);
    }
    public async Task SyncRecent(CancellationToken cancellationToken = default)
    {
        if (client == null || Store == null || Syncing) return;
        Syncing = true; CaughtUp = false;
        try
        {
            foreach (var watch in Store.Watches().Where(w => w.Enabled))
            {
                var since = Store.HistorySince(watch);
                var scanStarted = DateTime.UtcNow;
                var offset = 0;
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var history = await client.Messages_GetHistory(Peer(watch), offset_id: offset, limit: 100).WaitAsync(cancellationToken);
                    history.CollectUsersChats(peers.Users, peers.Chats);
                    var messages = history.Messages.OfType<Message>().ToArray();
                    // Newer replies can precede replayed originals; SQLite keeps their relationship for resolution.
                    foreach (var message in messages.Where(m => m.date >= since).OrderBy(m => m.date).ThenBy(m => m.id)) Process(message, false);
                    if (history.Messages.Length < 100 || messages.Any(m => m.date < since)) break;
                    var next = history.Messages.Min(m => m.ID);
                    if (next <= 0 || next == offset) throw new InvalidOperationException("Telegram không trả trang lịch sử tiếp theo; chưa đánh dấu đồng bộ hoàn tất.");
                    offset = next;
                }
                Store.SaveHistoryCheckpoint(watch, scanStarted);
            }
            CaughtUp = true; NeedsReconnectSync = false; changed();
        }
        finally { Syncing = false; }
    }
    public async Task SaveCheckpoint()
    {
        if (updates == null || Me == null || disposed || StorageError || !CaughtUp) return;
        var state = await Task.Run(() => updates.State);
        files.WriteJson($"updates-{Me.id}.bin", state);
    }
    public async Task Logout()
    {
        if (client == null || Me == null) throw new InvalidOperationException("Kết nối Telegram trước khi đăng xuất để thu hồi phiên.");
        await client.Auth_LogOut();
        await DisposeAsync();
        files.Delete("telegram.session");
        if (settings.AccountId > 0) files.Delete($"updates-{settings.AccountId}.bin");
        files.WriteJson("settings.bin", settings with { AccountId = 0, Phone = "" });
    }
    public async ValueTask DisposeAsync()
    {
        if (disposed) return;
        disposed = true; ready.TrySetCanceled();
        if (client != null) await client.DisposeAsync();
        Store?.Dispose(); Store = null;
    }
    private sealed class PeerCache : IPeerCollector
    {
        public readonly ConcurrentDictionary<long, User> Users = new();
        public readonly ConcurrentDictionary<long, ChatBase> Chats = new();
        public void Collect(IEnumerable<User> users)
        {
            foreach (var user in users)
                if (user.flags.HasFlag(User.Flags.min)) Users.TryAdd(user.id, user); else Users[user.id] = user;
        }
        public void Collect(IEnumerable<ChatBase> chats)
        {
            foreach (var chat in chats)
                if (chat is Channel c && c.flags.HasFlag(Channel.Flags.min)) Chats.TryAdd(chat.ID, chat); else Chats[chat.ID] = chat;
        }
        public bool HasUser(long id) => Users.ContainsKey(id);
        public bool HasChat(long id) => Chats.ContainsKey(id);
    }
}
