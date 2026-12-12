using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using System.Text.Json;
using TelegramControl.Contracts;
using TelegramControl.Personal;

namespace TelegramControl.Client;

public sealed partial class PersonalWindow : Window
{
    private readonly PrivateFiles files;
    private PersonalSettings settings = new();
    private TelegramConnection? telegram;
    private readonly TextBlock connection = new() { Text = "Chưa kết nối Telegram", Margin = new Thickness(4), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock summary = new() { Text = "Kết nối Telegram và chọn chat để bắt đầu.", FontSize = 18, Margin = new Thickness(4, 12, 4, 8) };
    private readonly ListBox tasks = new();
    private readonly DataGrid chats = Grid(false);
    private readonly TextBox details = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Height = 120, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(4) };
    private TelegramQrWindow? qrWindow;
    private CancellationTokenSource? loginCancellation;
    private readonly CancellationTokenSource lifetime = new();
    private bool closeAfterLogin;
    private DateTime nextRecoveryAttempt;
    private readonly TextBox delay = Input("5");
    private readonly TextBox repeat = Input("15");
    private readonly TextBox keywords = Input();
    private readonly CheckBox autoConnect = new() { Content = "Tự kết nối Telegram khi mở app (nếu đã có phiên)", Margin = new Thickness(4, 12, 4, 12), IsChecked = true };
    private readonly ComboBox filter = new() { Margin = new Thickness(4), Width = 170, DisplayMemberPath = "Value", SelectedValuePath = "Key" };
    private readonly ComboBox snooze = new() { Margin = new Thickness(4), Width = 80, ItemsSource = new[] { 1, 5, 15, 30, 60, 120 }, SelectedIndex = 2 };
    private readonly TextBlock pages = new() { Margin = new Thickness(8), VerticalAlignment = VerticalAlignment.Center };
    private readonly List<Button> taskButtons = [];
    private readonly List<Button> connectionButtons = [];
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(5) };
    private bool busy;
    private bool tickBusy;
    private bool refreshing;
    private bool closing;
    private bool connectBusy;
    private int page = 1;
    private int ticks;
    private string statusText = "Chưa kết nối Telegram";

    public PersonalWindow(string? dataDirectory = null, bool autoStart = true)
    {
        files = new PrivateFiles(dataDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TelegramControl", "Personal"));
        Title = "Telegram Control · Cá nhân · Balance dùng bot GAS hiện có";
        Width = 980; Height = 820; MinWidth = 760; MinHeight = 640;
        FontFamily = new FontFamily("Segoe UI"); FontSize = 14;
        Background = new SolidColorBrush(Color.FromRgb(8, 20, 35));
        Foreground = Brushes.White;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/TelegramControl.Client;component/Theme.xaml", UriKind.Relative) });
        Build();
        Loaded += async (_, _) =>
        {
            try
            {
                settings = files.ReadJson<PersonalSettings>("settings.bin") ?? new PersonalSettings();
                if (TelegramAppKeys.LoadApplication(typeof(PersonalWindow).Assembly) is { } appKeys)
                    settings = settings with { ApiId = appKeys.ApiId, ApiHash = appKeys.ApiHash };
                FillSettings();
                if (autoStart) timer.Start();
                if (autoStart && settings.AutoConnect && settings.AccountId > 0 && files.Read("telegram.session") != null)
                    await Run(() => Connect(false));
            }
            catch (Exception ex) { ShowError(ex); }
        };
        timer.Tick += async (_, _) => await Tick();
        Closing += async (_, e) =>
        {
            if (closing) return;
            e.Cancel = true;
            if (connectBusy) { closeAfterLogin = true; loginCancellation?.Cancel(); return; }
            closing = true; lifetime.Cancel(); timer.Stop(); IsEnabled = false;
            try { if (telegram != null) { try { await telegram.SaveCheckpoint(); } finally { await telegram.DisposeAsync(); } } }
            catch (Exception ex) { MessageBox.Show(this, "Không lưu được checkpoint cuối: " + ex.GetType().Name + ". Công việc đã lưu trong SQLite vẫn được giữ.", "Telegram Control"); }
            finally { Close(); }
        };
    }
    private static DataGrid Grid(bool readOnly) => new() { AutoGenerateColumns = false, IsReadOnly = readOnly, CanUserAddRows = false,
        SelectionMode = DataGridSelectionMode.Single, SelectionUnit = DataGridSelectionUnit.FullRow, Margin = new Thickness(4), RowHeight = 36, EnableRowVirtualization = true };
    private static TextBox Input(string text = "") => new() { Text = text, Margin = new Thickness(4), Padding = new Thickness(7) };
    private static TextBlock Label(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 8, 4, 4) };
    private Button Button(Panel panel, string text, Func<Task> action)
    {
        var button = new Button { Content = text, Margin = new Thickness(4), Padding = new Thickness(12, 8, 12, 8) };
        button.Click += async (_, _) => { if (busy) return; button.IsEnabled = false; await Run(action); button.IsEnabled = true; UpdateButtons(); };
        panel.Children.Add(button); return button;
    }
    private async Task Run(Func<Task> action)
    {
        busy = true;
        try { await action(); }
        catch (OperationCanceledException) { SetStatus("Đã hủy thao tác. Bấm Kết nối để thử lại."); }
        catch (Exception ex) { ShowError(ex); }
        finally { busy = false; UpdateButtons(); }
    }
    private UIElement BuildSettings()
    {
        var setup = new StackPanel { Margin = new Thickness(12), MaxWidth = 1000, HorizontalAlignment = HorizontalAlignment.Left };
        setup.Children.Add(Label("1. Bấm Kết nối Telegram → chọn Số điện thoại hoặc Quét QR. Xác minh mã đăng nhập và mật khẩu 2FA nếu Telegram yêu cầu."));
        setup.Children.Add(autoConnect);
        setup.Children.Add(Label("Phiên được tự lưu trên máy để dùng lần sau. Telegram có thể yêu cầu mật khẩu 2FA; app không lưu mật khẩu này."));
        setup.Children.Add(Label("Ứng dụng sử dụng cấu hình Telegram đã được nhà phát hành chuẩn bị. Không cần nhập khóa ứng dụng."));
        setup.Children.Add(Label("2. Quy tắc nhắc việc (chạy cục bộ, chưa sử dụng AI bên ngoài)"));
        var timing = new Grid(); timing.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) }); timing.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
        AddField(timing, 0, "Nhắc đầu sau (phút)", delay); AddField(timing, 1, "Nhắc lại mỗi (phút)", repeat); setup.Children.Add(timing);
        setup.Children.Add(Label("Từ khóa yêu cầu, ngăn bằng dấu ;. Câu hỏi và nhắc tên bạn luôn được nhận diện."));
        keywords.AcceptsReturn = true; keywords.TextWrapping = TextWrapping.Wrap; keywords.Height = 70; setup.Children.Add(keywords);
        var saveRow = new WrapPanel(); setup.Children.Add(saveRow); Button(saveRow, "Lưu thiết lập", SaveSettings);
        setup.Children.Add(Label("3. Chọn chat/topic · App chỉ đọc và nhắc các mục được bật. Chat mới bắt đầu theo dõi từ lúc bạn Lưu."));
        var chatRow = new WrapPanel(); setup.Children.Add(chatRow);
        connectionButtons.Add(Button(chatRow, "Lấy danh sách chat", LoadChats));
        connectionButtons.Add(Button(chatRow, "Xem topic của chat", ShowTopics));
        connectionButtons.Add(Button(chatRow, "Lưu chat đang theo dõi", SaveChats));
        connectionButtons.Add(Button(chatRow, "Tải bù tin gần đây", Sync));
        chats.Height = 260; chats.Columns.Add(new DataGridCheckBoxColumn { Header = "Theo dõi", Binding = new Binding("Enabled") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = 90 });
        Column(chats, "Chat", "Title", 330, true); Column(chats, "Loại", "Kind", 85, true); Column(chats, "Chat ID", "ChatId", 150, true); Column(chats, "Topic IDs (trống = tất cả)", "TopicIds", 290);
        setup.Children.Add(chats);
        setup.Children.Add(Label("Topic IDs ngăn bằng dấu phẩy; topic General = 1. Với chat cá nhân/nhóm thường để trống. Không đọc broadcast channel hoặc bot."));
        setup.Children.Add(Label("App phải đang chạy để theo dõi/nhắc. Thu nhỏ cửa sổ vẫn chạy; đóng app hoặc máy sleep thì dừng. Không tự gửi tin nhắn thay bạn."));
        setup.Children.Add(BackupSettings.Build(this, () => telegram?.SaveCheckpoint() ?? Task.CompletedTask, () => busy || connectBusy));
        setup.Children.Add(Label("Dữ liệu cục bộ: " + files.DirectoryPath));
        return new ScrollViewer { Content = setup, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }
    private static void AddField(Grid grid, int column, string name, Control input)
    {
        var panel = new StackPanel(); System.Windows.Controls.Grid.SetColumn(panel, column); panel.Children.Add(Label(name)); panel.Children.Add(input); grid.Children.Add(panel);
    }
    private static void Column(DataGrid grid, string name, string property, int width, bool readOnly = false) => grid.Columns.Add(new DataGridTextColumn
    { Header = name, Binding = new Binding(property) { Mode = readOnly || grid.IsReadOnly ? BindingMode.OneWay : BindingMode.TwoWay }, Width = width, IsReadOnly = readOnly });
    private void FillSettings()
    {
        delay.Text = settings.DelayMinutes.ToString(); repeat.Text = settings.RepeatMinutes.ToString(); keywords.Text = settings.Keywords; autoConnect.IsChecked = settings.AutoConnect;
    }
    private PersonalSettings ReadSettings()
    {
        if (!int.TryParse(delay.Text, out var first) || !int.TryParse(repeat.Text, out var again)) throw new ArgumentException("Thời gian nhắc phải là số nguyên.");
        var value = settings with { DelayMinutes = first, RepeatMinutes = again, Keywords = keywords.Text.Trim(), AutoConnect = autoConnect.IsChecked == true };
        value.Validate();
        return value;
    }
    private Task SaveSettings()
    {
        settings = ReadSettings(); files.WriteJson("settings.bin", settings); telegram?.Configure(settings); SetStatus("Đã lưu thiết lập trên máy này."); return Task.CompletedTask;
    }
    private async Task Connect(bool interactive)
    {
        if (telegram != null) throw new InvalidOperationException("Ngắt kết nối trước khi kết nối lại.");
        var config = interactive ? ReadSettings() : settings; config.Validate(); settings = config; files.WriteJson("settings.bin", settings);
        loginCancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        CancellationTokenRegistration qrClosed = default;
        connectBusy = true; SetStatus("Đang kết nối Telegram…");
        try
        {
            if (interactive)
            {
                qrWindow = new TelegramQrWindow { Owner = this }; qrWindow.Show();
                var attempt = loginCancellation; qrClosed = qrWindow.Cancellation.Register(attempt.Cancel);
            }
            telegram = new TelegramConnection(files, () => Dispatcher.BeginInvoke(new Action(Refresh)), text => Dispatcher.BeginInvoke(new Action(() => SetStatus(text))));
            Action<string>? renderQr = qrWindow == null ? null : qrWindow.Display;
            settings = await telegram.Connect(config, Ask, interactive, renderQr, loginCancellation.Token);
            qrWindow?.Finish(); qrWindow = null; FillSettings();
            await LoadChats(); await Sync(); timer.Start(); Navigate(0);
        }
        catch (Exception ex)
        {
            if (telegram != null) await telegram.DisposeAsync(); telegram = null;
            if (TelegramConnection.IsExpiredSession(ex))
            {
                files.Delete("telegram.session"); settings = settings with { AccountId = 0, Phone = "" }; files.WriteJson("settings.bin", settings);
                throw new InvalidOperationException("Phiên Telegram đã hết hiệu lực. Bấm Kết nối để đăng nhập lại bằng QR.");
            }
            throw;
        }
        finally
        {
            qrClosed.Dispose(); qrWindow?.Finish(); qrWindow = null;
            loginCancellation.Dispose(); loginCancellation = null; connectBusy = false; UpdateButtons();
            if (closeAfterLogin) Close();
        }
    }
    private async Task<string?> Ask(string request)
    {
        return await Dispatcher.InvokeAsync(() =>
        {
            var title = request switch { "phone_number" => "Số điện thoại Telegram (+84…)", "verification_code" => "Mã đăng nhập Telegram", "password" => "Mật khẩu 2FA Telegram", "email" => "Email Telegram yêu cầu", "email_verification_code" => "Mã xác minh email", _ => throw new InvalidOperationException("Telegram yêu cầu đăng nhập không được hỗ trợ: " + request) };
            if (request == "password") qrWindow?.AwaitingPassword();
            var dialog = new Window { Title = title, Owner = (Window?)qrWindow ?? this, Width = 500, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            var panel = new StackPanel { Margin = new Thickness(18) }; dialog.Content = panel;
            panel.Children.Add(Label(title + ". Nhập trực tiếp tại đây; không gửi mã cho người khác. Hủy để dừng đăng nhập."));
            var secret = new PasswordBox { Padding = new Thickness(9), Margin = new Thickness(4) };
            var text = Input(request == "phone_number" ? "+" : "");
            var plain = request is "phone_number" or "email";
            Control input = plain ? text : secret; panel.Children.Add(input);
            using var cancelPrompt = (loginCancellation?.Token ?? lifetime.Token).Register(() => Dispatcher.BeginInvoke(new Action(dialog.Close)));
            var row = new WrapPanel(); panel.Children.Add(row);
            var ok = new Button { Content = "Tiếp tục", IsDefault = true, Margin = new Thickness(4, 12, 4, 4), Padding = new Thickness(14, 8, 14, 8) }; row.Children.Add(ok);
            ok.Click += (_, _) =>
            {
                if (string.IsNullOrWhiteSpace(plain ? text.Text : secret.Password)) return;
                if (request == "phone_number")
                {
                    try { text.Text = PersonalSettings.ValidatePhone(text.Text); }
                    catch (ArgumentException ex) { MessageBox.Show(dialog, ex.Message, title); return; }
                }
                dialog.DialogResult = true;
            };
            row.Children.Add(new Button { Content = "Hủy", IsCancel = true, Margin = new Thickness(4, 12, 4, 4), Padding = new Thickness(14, 8, 14, 8) });
            dialog.Loaded += (_, _) => input.Focus();
            return dialog.ShowDialog() == true ? plain ? text.Text.Trim() : secret.Password : null;
        });
    }
    private async Task LoadChats() { NeedConnection(); chats.ItemsSource = await telegram!.Chats(); Refresh(); }
    private async Task ShowTopics()
    {
        NeedConnection();
        if (chats.SelectedItem is not WatchChat watch) throw new ArgumentException("Chọn một chat trước.");
        var text = await telegram!.Topics(watch);
        var dialog = new Window { Title = "Danh sách topic (ID: tên)", Owner = this, Width = 620, Height = 480, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new TextBox { Text = string.IsNullOrEmpty(text) ? "Không có topic." : text, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(16) } };
        dialog.ShowDialog();
    }
    private async Task SaveChats()
    {
        NeedConnection(); chats.CommitEdit(DataGridEditingUnit.Cell, true); chats.CommitEdit(DataGridEditingUnit.Row, true);
        if (chats.ItemsSource is not WatchChat[] items) throw new ArgumentException("Lấy danh sách chat trước.");
        if (items.Any(w => w.Kind != "channel" && !string.IsNullOrWhiteSpace(w.TopicIds))) throw new ArgumentException("Chỉ supergroup có topic. Xóa Topic IDs ở chat cá nhân/nhóm thường.");
        telegram!.Store!.SaveWatches(items, DateTime.UtcNow); await Sync(); Refresh();
    }
    private async Task Sync()
    {
        NeedConnection(); SetStatus("Đang tải bù các chat đã chọn… Nhắc việc tạm dừng đến khi đồng bộ xong.");
        await telegram!.SyncRecent(loginCancellation?.Token ?? lifetime.Token); await telegram.SaveCheckpoint(); SetStatus("Đã đồng bộ · đang theo dõi các chat đã chọn."); Refresh();
    }
    private async Task Disconnect()
    {
        timer.Stop();
        if (telegram != null) { await telegram.SaveCheckpoint(); await telegram.DisposeAsync(); telegram = null; }
        tasks.ItemsSource = null; chats.ItemsSource = null; details.Clear(); SetStatus("Đã ngắt kết nối; phiên được giữ cho lần mở sau."); Refresh();
    }
    private async Task Logout()
    {
        NeedConnection();
        if (MessageBox.Show(this, "Thu hồi phiên Telegram của app trên máy này? Dữ liệu công việc cũ vẫn giữ riêng theo tài khoản.", "Đăng xuất Telegram", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        timer.Stop(); await telegram!.Logout(); telegram = null;
        settings = settings with { AccountId = 0, Phone = "" }; tasks.ItemsSource = null; chats.ItemsSource = null; details.Clear();
        SetStatus("Đã đăng xuất Telegram. Bạn có thể thiết lập tài khoản khác."); Refresh();
    }
    private void NeedConnection() { if (telegram?.Online != true) throw new InvalidOperationException("Chưa kết nối Telegram. Kiểm tra mạng rồi bấm Kết nối."); }
    private void Refresh()
    {
        if (closing || refreshing) return;
        refreshing = true;
        try
        {
            var selected = (tasks.SelectedItem as PersonalTask)?.Id;
            var items = telegram?.Store?.Tasks(page, screen == 2 ? "alerts" : filter.SelectedValue as string ?? "active") ?? [];
            tasks.ItemsSource = items; tasks.SelectedItem = items.FirstOrDefault(t => t.Id == selected);
            summary.Text = telegram?.Store == null ? "Kết nối Telegram và chọn chat để bắt đầu." : $"Trang {page} · {items.Length} tin · {items.Count(t => t.Status is not ("done" or "ignored" or "deleted"))} chưa kết thúc";
            pages.Text = $"Trang {page} · 100 tin/trang"; UpdateButtons();
            RefreshShell(telegram?.Store?.Counts() ?? []);
        }
        catch (Exception ex) { ShowError(ex); }
        finally { refreshing = false; }
    }
    private void UpdateButtons()
    {
        var selected = tasks.SelectedItem as PersonalTask;
        foreach (var button in taskButtons) button.IsEnabled = !busy && telegram?.Store != null && selected != null;
        if (taskButtons.Count > 0) taskButtons[0].IsEnabled &= selected?.Link != null;
        for (var i = 1; i < Math.Min(4, taskButtons.Count); i++) taskButtons[i].IsEnabled &= selected?.Status is "waiting" or "open" or "in_progress" or "snoozed";
        for (var i = 0; i < connectionButtons.Count; i++) connectionButtons[i].IsEnabled = !busy && (i == 0 ? telegram == null : telegram != null);
    }
    private Task Change(string action)
    {
        var item = Selected(); telegram!.Store!.Change(item.Id, action, DateTime.UtcNow, (int)snooze.SelectedItem); Refresh(); return Task.CompletedTask;
    }
    private PersonalTask Selected() => tasks.SelectedItem as PersonalTask ?? throw new ArgumentException("Chọn một tin trước.");
    private Task OpenMessage()
    {
        var item = Selected();
        if (!TelegramLinks.IsValid(item.Link)) throw new ArgumentException("Chat này chưa có link tới tin nhắn được hỗ trợ. Mở Telegram và tìm theo chat/người gửi/thời gian đang hiển thị.");
        try { Process.Start(new ProcessStartInfo(item.Link!) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { throw new InvalidOperationException("Windows chưa có ứng dụng mở link Telegram. Cài Telegram Desktop hoặc trình duyệt."); }
        telegram!.Store!.Change(item.Id, "open", DateTime.UtcNow); Refresh(); return Task.CompletedTask;
    }
    private Task History()
    {
        var item = Selected(); var history = telegram!.Store!.History(item.Id);
        MessageBox.Show(this, history.Length == 0 ? "Chưa có thao tác hoặc nhắc việc được ghi nhận." : string.Join("\n", history), "Lịch sử trên máy này"); return Task.CompletedTask;
    }
    private async Task Tick()
    {
        if (tickBusy || closing || busy) return;
        tickBusy = true;
        var recoveryBusy = false;
        try
        {
            if (telegram == null)
            {
                if (!settings.AutoConnect || settings.AccountId == 0 || DateTime.UtcNow < nextRecoveryAttempt || files.Read("telegram.session") == null) return;
                nextRecoveryAttempt = DateTime.UtcNow.AddSeconds(30); recoveryBusy = busy = true; UpdateButtons();
                await Connect(false); return;
            }
            RefreshPresence();
            if (!telegram.Online) { telegram.MarkOffline(); connection.Text = "Mất kết nối Telegram · đang chờ thư viện nối lại; nhắc việc tạm dừng."; return; }
            if (telegram.NeedsReconnectSync)
            {
                if (DateTime.UtcNow < nextRecoveryAttempt) return;
                nextRecoveryAttempt = DateTime.UtcNow.AddSeconds(30); recoveryBusy = busy = true; UpdateButtons();
                await telegram.Chats(); await Sync(); return;
            }
            if (telegram.StorageError || !telegram.CaughtUp || telegram.Syncing) return;
            var due = telegram.Store!.ClaimReminders(DateTime.UtcNow, settings.RepeatMinutes);
            if (due.Length > 0) { Refresh(); Notice(due.Length); }
            connection.Text = statusText + $" · {DateTime.Now:HH:mm:ss}";
            if (++ticks % 3 == 0) await telegram.SaveCheckpoint();
        }
        catch (Exception ex)
        {
            if (closing) return;
            if (TelegramConnection.IsExpiredSession(ex))
            {
                timer.Stop(); if (telegram != null) await telegram.DisposeAsync(); telegram = null; files.Delete("telegram.session");
                settings = settings with { AccountId = 0, Phone = "" }; files.WriteJson("settings.bin", settings); Refresh();
                SetStatus("Phiên đã bị thu hồi. Bấm Kết nối để đăng nhập lại.");
            }
            else if (recoveryBusy) SetStatus("Chưa kết nối/đồng bộ được Telegram; nhắc việc tạm dừng. Nếu phiên còn hiệu lực, app tự thử lại sau 30 giây.");
            else ShowError(ex);
        }
        finally { if (recoveryBusy) { busy = false; UpdateButtons(); } tickBusy = false; }
    }
    private void Notice(int count)
    {
        var notice = new Window { Title = "Telegram Control · Nhắc việc", Width = 370, Height = 130, Owner = this, Topmost = true, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = new TextBlock { Text = $"Có {count} tin cần bạn kiểm tra phản hồi.\nMở danh sách Tin cần trả lời để xử lý.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(20) } };
        notice.Show(); var close = new DispatcherTimer { Interval = TimeSpan.FromSeconds(7) };
        close.Tick += (_, _) => { close.Stop(); notice.Close(); }; close.Start();
    }
    private void SetStatus(string text) { statusText = text; connection.Text = text; }
    private void ShowError(Exception ex)
    {
        var message = ex switch
        {
            TL.RpcException rpc when rpc.Message.StartsWith("FLOOD_WAIT", StringComparison.Ordinal) => "Telegram yêu cầu chờ: " + rpc.Message + ". Không thử đăng nhập liên tục.",
            TL.RpcException rpc => "Telegram từ chối yêu cầu: " + rpc.Message,
            System.Security.Cryptography.CryptographicException => "Không giải mã được phiên/cấu hình. Hãy dùng đúng tài khoản Windows trên máy đã thiết lập; không chép phiên từ máy khác.",
            JsonException => "File cấu hình ứng dụng Telegram không hợp lệ. Nhờ chủ tool xuất lại cấu hình.",
            IOException => "Không đọc/ghi được dữ liệu cục bộ. Kiểm tra dung lượng và quyền thư mục.",
            ArgumentException or InvalidOperationException => ex.Message,
            _ => "Thao tác chưa hoàn tất (" + ex.GetType().Name + "). Kiểm tra mạng và kết nối lại Telegram."
        };
        SetStatus(message); MessageBox.Show(this, message, "Telegram Control", MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
