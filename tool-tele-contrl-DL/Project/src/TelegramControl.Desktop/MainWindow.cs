using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.AspNetCore.SignalR.Client;
using TelegramControl.Contracts;

namespace TelegramControl.Desktop;

public sealed class MainWindow : Window
{
    private readonly bool adminMode;
    private readonly DockPanel root = new() { Margin = new Thickness(22) };
    private readonly TextBlock connection = new() { Margin = new Thickness(0, 8, 0, 10) };
    private readonly TabControl tabs = new();
    private readonly DataGrid tasks = Grid();
    private readonly DataGrid audit = Grid();
    private readonly TextBlock summary = new() { FontSize = 18, Margin = new Thickness(0, 8, 0, 8) };
    private readonly TextBlock health = new() { TextWrapping = TextWrapping.Wrap, FontSize = 16, Margin = new Thickness(16) };
    private readonly ComboBox sourceFilter = new() { Width = 150, DisplayMemberPath = "Name", SelectedValuePath = "Id", Margin = new Thickness(4) };
    private readonly ComboBox statusFilter = new() { Width = 150, Margin = new Thickness(4), ItemsSource = new[] { "Tất cả", "new", "in_progress", "snoozed", "done", "ignored" }, SelectedIndex = 0 };
    private readonly ComboBox snooze = new() { Width = 80, Margin = new Thickness(4), ItemsSource = new[] { 1, 5, 15, 30, 60, 120 }, SelectedIndex = 2 };
    private readonly ComboBox employees = new() { Width = 260, Margin = new Thickness(4), DisplayMemberPath = "Username", SelectedValuePath = "Id" };
    private readonly StackPanel accessEditor = new();
    private readonly Dictionary<int, CheckBox> sourceChecks = [];
    private readonly Dictionary<string, CheckBox> permissionChecks = [];
    private readonly Dictionary<(int, string), ComboBox> overrideChecks = [];
    private readonly TextBlock effective = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(5) };
    private readonly TextBlock pageLabel = new() { Margin = new Thickness(8), VerticalAlignment = VerticalAlignment.Center };
    private readonly List<Button> taskButtons = [];
    private readonly DispatcherTimer refreshTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly SemaphoreSlim refreshGate = new(1, 1);
    private Api? api;
    private HubConnection? hub;
    private UserDto? me;
    private SourceDto[] sources = [];
    private UserDto[] users = [];
    private TaskDto[] currentTasks = [];
    private HashSet<int> knownIds = [];
    private bool initialized;
    private bool signingOut;
    private bool refreshPending;
    private int generation;
    private int page = 1;
    private int auditPage = 1;

    public MainWindow(bool adminMode)
    {
        this.adminMode = adminMode;
        Title = $"Telegram Control · {(adminMode ? "Admin" : "Client")} · M1 DEMO";
        Width = 1180; Height = 810; MinWidth = 940; MinHeight = 650;
        FontFamily = new FontFamily("Segoe UI"); FontSize = 14;
        Background = new SolidColorBrush(Color.FromRgb(241, 245, 249));
        Content = root;
        Loaded += (_, _) => ShowLogin();
        refreshTimer.Tick += async (_, _) => await Refresh();
        Closing += async (_, _) => { generation++; refreshTimer.Stop(); if (hub != null) await hub.DisposeAsync(); api?.Dispose(); };
    }
    private static DataGrid Grid() => new() { IsReadOnly = true, AutoGenerateColumns = false, SelectionMode = DataGridSelectionMode.Single,
        SelectionUnit = DataGridSelectionUnit.FullRow, CanUserAddRows = false, Margin = new Thickness(4), RowHeight = 34, EnableRowVirtualization = true };
    private static TextBlock Label(string text) => new() { Text = text, Margin = new Thickness(4, 8, 4, 4), TextWrapping = TextWrapping.Wrap };
    private Button Button(string text, Func<Task> action, Panel parent)
    {
        var button = new Button { Content = text, Margin = new Thickness(4), Padding = new Thickness(12, 8, 12, 8) };
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            try { await action(); }
            catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException or ArgumentException or System.ComponentModel.Win32Exception or InvalidOperationException)
            { MessageBox.Show(this, ex.Message, "Telegram Control", MessageBoxButton.OK, MessageBoxImage.Information); if (api != null && me != null) await Refresh(); }
            finally { if (button.IsLoaded) { button.IsEnabled = true; UpdateButtons(); } }
        };
        parent.Children.Add(button); return button;
    }
    private void ShowLogin()
    {
        root.Children.Clear();
        var panel = new StackPanel { Width = 430, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        panel.Children.Add(new TextBlock { Text = adminMode ? "Quản trị Telegram Control" : "Telegram Control · Nhân viên", FontSize = 26, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(Label("M1 DEMO · API + SQLite + SignalR\nTelegram / Sheets / AI chưa kết nối."));
        panel.Children.Add(Label("Địa chỉ Server HTTPS"));
        var address = new TextBox { Text = Environment.GetEnvironmentVariable("TELEGRAM_CONTROL_URL") ?? "https://localhost:7243", Margin = new Thickness(4), Padding = new Thickness(8) };
        panel.Children.Add(address);
        panel.Children.Add(Label("Tên đăng nhập"));
        var username = new TextBox { Text = adminMode ? "admin" : "duong", Margin = new Thickness(4), Padding = new Thickness(8) }; panel.Children.Add(username);
        panel.Children.Add(Label("Mật khẩu"));
        var password = new PasswordBox { Margin = new Thickness(4), Padding = new Thickness(8) }; panel.Children.Add(password);
        var error = Label(""); panel.Children.Add(error);
        Button("Đăng nhập", async () =>
        {
            try
            {
                api?.Dispose(); api = new Api(address.Text);
                var result = await api.Login(username.Text, password.Password);
                password.Clear(); me = result.User;
                if (adminMode && !me.IsAdmin) { await api.Send(HttpMethod.Post, "/api/auth/logout"); me = null; error.Text = "Tài khoản này không phải Admin. Hãy mở Client.exe."; return; }
                if (me.MustChangePassword && !await ChangePassword(true)) { await SignOut(); return; }
                BuildWorkspace();
                await Refresh();
                await ConnectHub(); refreshTimer.Start();
            }
            catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException or ArgumentException)
            { error.Text = ex is HttpRequestException ? "Không kết nối được HTTPS. Kiểm tra Server và chạy setup-local.ps1 để tin cậy chứng chỉ localhost." : ex.Message; }
        }, panel);
        panel.Children.Add(Label("Tài khoản DEMO có trong docs/SETUP_WINDOWS.md. Lần đầu bắt buộc đổi mật khẩu."));
        root.Children.Add(panel);
    }
    private void BuildWorkspace()
    {
        foreach (var element in new FrameworkElement[] { connection, summary, sourceFilter, statusFilter, snooze, pageLabel, tasks, employees, accessEditor, audit, health })
        {
            if (element.Parent is Panel panel) panel.Children.Remove(element);
            else if (element.Parent is ContentControl content) content.Content = null;
        }
        root.Children.Clear(); tabs.Items.Clear(); taskButtons.Clear(); tasks.Columns.Clear(); audit.Columns.Clear();
        initialized = false; knownIds.Clear(); page = 1; auditPage = 1;
        var top = new StackPanel(); DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        top.Children.Add(new TextBlock { Text = adminMode ? "Bảng điều khiển quản trị" : "Tin cần trả lời", FontSize = 27, FontWeight = FontWeights.SemiBold });
        top.Children.Add(Label($"{me!.DisplayName} ({me.Username}) · M1 DEMO · Không có tích hợp live"));
        var sessionBar = new WrapPanel(); top.Children.Add(sessionBar);
        Button("Tải lại", () => Refresh(), sessionBar);
        Button("Đổi mật khẩu", async () => { await ChangePassword(false); }, sessionBar);
        Button("Đăng xuất", SignOut, sessionBar);
        top.Children.Add(connection);
        root.Children.Add(tabs);
        var taskPanel = new DockPanel();
        var controls = new StackPanel(); DockPanel.SetDock(controls, Dock.Top); taskPanel.Children.Add(controls);
        controls.Children.Add(summary);
        var filters = new WrapPanel(); controls.Children.Add(filters);
        filters.Children.Add(Label("Nguồn:")); filters.Children.Add(sourceFilter); filters.Children.Add(statusFilter);
        Button("Lọc", async () => { page = 1; await Refresh(); }, filters);
        Button("← Trang trước", async () => { page = Math.Max(1, page - 1); await Refresh(); }, filters);
        Button("Trang sau →", async () => { if (currentTasks.Length == 100) { page++; await Refresh(); } }, filters);
        filters.Children.Add(pageLabel);
        var actions = new WrapPanel(); controls.Children.Add(actions);
        taskButtons.Add(Button("Đi tới tin nhắn", OpenMessage, actions));
        actions.Children.Add(snooze);
        taskButtons.Add(Button("Nhắc sau (phút)", () => TaskAction("snooze", new SnoozeRequest((int)snooze.SelectedItem)), actions));
        taskButtons.Add(Button("Đã xử lý", () => TaskAction("resolve"), actions));
        taskButtons.Add(Button("Bỏ qua", () => TaskAction("ignore"), actions));
        taskButtons.Add(Button("Phân công", Assign, actions));
        if (adminMode)
        {
            Button("Gắn link Telegram", SetLink, actions);
            Button("Thêm tin DEMO", CreateTask, actions);
        }
        controls.Children.Add(Label("Chọn một dòng để thao tác. Mở Telegram chỉ ghi nhận đang xử lý; không tự đánh dấu đã trả lời."));
        AddColumn(tasks, "ID", "Id", 48); AddColumn(tasks, "Nguồn", "Source", 90); AddColumn(tasks, "Khách", "Customer", 140);
        AddColumn(tasks, "Topic", "Topic", 140); AddColumn(tasks, "Nội dung DEMO", "Preview", 280);
        AddColumn(tasks, "Trạng thái", "Status", 100); AddColumn(tasks, "Nhắc lại (UTC)", "SnoozedUntil", 150); AddColumn(tasks, "Người nhận ID", "AssignedTo", 100);
        tasks.SelectionChanged -= TaskSelection; tasks.SelectionChanged += TaskSelection;
        taskPanel.Children.Add(tasks); tabs.Items.Add(new TabItem { Header = "Tin cần trả lời", Content = taskPanel });
        if (adminMode)
        {
            var usersPanel = new DockPanel();
            var userBar = new WrapPanel(); DockPanel.SetDock(userBar, Dock.Top); usersPanel.Children.Add(userBar);
            userBar.Children.Add(employees); employees.SelectionChanged -= EmployeeSelection; employees.SelectionChanged += EmployeeSelection;
            Button("Tạo nhân viên", CreateUser, userBar);
            Button("Đổi tên / Khóa", EditUser, userBar);
            Button("Reset mật khẩu", ResetPassword, userBar);
            Button("Thu hồi phiên", RevokeSessions, userBar);
            usersPanel.Children.Add(new ScrollViewer { Content = accessEditor, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            tabs.Items.Add(new TabItem { Header = "Nhân viên & Quyền", Content = usersPanel });
            var auditPanel = new DockPanel(); var auditBar = new WrapPanel(); DockPanel.SetDock(auditBar, Dock.Top); auditPanel.Children.Add(auditBar);
            Button("← Nhật ký trước", async () => { auditPage = Math.Max(1, auditPage - 1); await Refresh(); }, auditBar);
            Button("Nhật ký sau →", async () => { auditPage++; await Refresh(); }, auditBar);
            AddColumn(audit, "ID", "Id", 60); AddColumn(audit, "UTC", "At", 170); AddColumn(audit, "Người thao tác", "Actor", 120);
            AddColumn(audit, "Hành động", "Action", 160); AddColumn(audit, "Đối tượng", "Target", 90); AddColumn(audit, "Trước / Sau", "Detail", 400); AddColumn(audit, "Thiết bị", "Device", 200);
            auditPanel.Children.Add(audit); tabs.Items.Add(new TabItem { Header = "Audit log", Content = auditPanel });
            tabs.Items.Add(new TabItem { Header = "Server & Tích hợp", Content = health });
        }
    }
    private static void AddColumn(DataGrid grid, string header, string property, int width) => grid.Columns.Add(new DataGridTextColumn
    { Header = header, Binding = new System.Windows.Data.Binding(property), Width = width });
    private void TaskSelection(object sender, SelectionChangedEventArgs e) => UpdateButtons();
    private void EmployeeSelection(object sender, SelectionChangedEventArgs e) => RenderAccess();
    private void UpdateButtons()
    {
        var task = tasks.SelectedItem as TaskDto;
        var rights = new[] { "ai.message.open", "ai.snooze", "ai.resolve", "ai.ignore", "ai.assign" };
        for (var i = 0; i < taskButtons.Count; i++)
        {
            var allowed = me != null && sources.Any(s => me.Can(s.Id, "ai.notification.view") && me.Can(s.Id, rights[i]));
            taskButtons[i].Visibility = allowed ? Visibility.Visible : Visibility.Collapsed;
            taskButtons[i].IsEnabled = allowed && task != null && me!.Can(task.SourceId, rights[i]) && (i == 0 || task.Status is not ("done" or "ignored"));
        }
    }
    private async Task ConnectHub()
    {
        if (api == null || me == null) return;
        hub = new HubConnectionBuilder().WithUrl(api.Address + "/hubs/notifications", o => o.AccessTokenProvider = () => Task.FromResult(api.Token))
            .WithAutomaticReconnect().Build();
        hub.On("Changed", () => Dispatcher.InvokeAsync(async () => { generation++; ClearTaskData(); await Refresh(); }).Task.Unwrap());
        hub.Reconnecting += _ => Dispatcher.InvokeAsync(() => connection.Text = "Đang nối lại realtime · vẫn thử tải lại mỗi 15 giây").Task;
        hub.Reconnected += _ => Dispatcher.InvokeAsync(async () => await Refresh()).Task.Unwrap();
        try { await hub.StartAsync(); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { connection.Text = "Chưa nối được realtime · tải lại mỗi 15 giây"; }
    }
    private async Task Refresh()
    {
        if (api == null || me == null) return;
        if (!await refreshGate.WaitAsync(0)) { refreshPending = true; return; }
        var version = generation;
        try
        {
            var freshMe = await api.Get<UserDto>("/api/auth/me");
            if (version != generation) return;
            me = freshMe;
            var freshSources = await api.Get<SourceDto[]>("/api/sources");
            if (version != generation) return;
            sources = freshSources;
            var selectedSource = sourceFilter.SelectedValue is int id ? id : 0;
            sourceFilter.ItemsSource = new[] { new SourceDto(0, "Tất cả nguồn") }.Concat(sources).ToArray();
            sourceFilter.SelectedValue = sources.Any(s => s.Id == selectedSource) ? selectedSource : 0;
            var query = $"/api/reply-tasks?page={page}";
            if (sourceFilter.SelectedValue is int filter && filter != 0) query += $"&sourceId={filter}";
            if (statusFilter.SelectedIndex > 0) query += $"&status={statusFilter.SelectedItem}";
            var freshTasks = await api.Get<TaskDto[]>(query);
            if (version != generation) return;
            var newIds = freshTasks.Select(t => t.Id).ToHashSet();
            if (initialized && newIds.Except(knownIds).Any()) { summary.Text = "Có cập nhật mới trong danh sách"; ShowNotice(); }
            knownIds.UnionWith(newIds); initialized = true;
            var selectedId = (tasks.SelectedItem as TaskDto)?.Id;
            currentTasks = freshTasks; tasks.ItemsSource = currentTasks;
            tasks.SelectedItem = currentTasks.FirstOrDefault(t => t.Id == selectedId);
            summary.Text = $"Trang {page}: {currentTasks.Length} tin · {currentTasks.Count(t => t.Status is not ("done" or "ignored"))} chưa kết thúc";
            pageLabel.Text = $"Trang {page} · 100 tin/trang";
            connection.Text = $"Online · {me.Username} · {(hub?.State == HubConnectionState.Connected ? "SignalR realtime" : "Tải lại mỗi 15 giây")} · {DateTime.Now:HH:mm:ss}";
            UpdateButtons();
            if (adminMode)
            {
                users = await api.Get<UserDto[]>("/api/admin/users");
                if (version != generation) return;
                var selected = employees.SelectedValue as int?;
                // Preserve unsaved permission edits while refreshing the rest of the dashboard.
                employees.SelectionChanged -= EmployeeSelection;
                employees.ItemsSource = users.Where(u => !u.IsAdmin).ToArray();
                employees.SelectedValue = selected ?? users.FirstOrDefault(u => !u.IsAdmin)?.Id;
                employees.SelectionChanged += EmployeeSelection;
                if (accessEditor.Children.Count == 0) RenderAccess();
                var freshAudit = await api.Get<AuditDto[]>($"/api/admin/audit?page={auditPage}");
                if (version != generation) return;
                audit.ItemsSource = freshAudit;
                var h = await api.Get<HealthDto>("/api/admin/health");
                if (version != generation) return;
                health.Text = $"API: {h.Api}\nDatabase: {h.Database}\nReminder Worker: {h.ReminderWorker}\nTin đang mở: {h.OpenTasks}\n\nTelegram: {h.Telegram}\nGoogle Sheets: {h.GoogleSheets}\nAI: {h.Ai}\n\nServer chạy độc lập. Đóng Admin/Client không dừng worker.\nM1 chạy process local; Windows Service triển khai ở M4.";
            }
            if (hub?.State == HubConnectionState.Disconnected) { try { await hub.StartAsync(); } catch (HttpRequestException) { } }
        }
        catch (ApiException ex) when (ex.Status == HttpStatusCode.Unauthorized)
        { ClearTaskData(); await SignOut(false); MessageBox.Show(this, ex.Message, "Đăng nhập lại"); }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            ClearTaskData(); connection.Text = $"Offline / Không tải được dữ liệu · {ex.Message}";
            audit.ItemsSource = null; accessEditor.Children.Clear(); employees.ItemsSource = null; health.Text = "Không kết nối được Server.";
        }
        finally
        {
            refreshGate.Release();
            if (refreshPending) { refreshPending = false; _ = Dispatcher.BeginInvoke(new Action(async () => await Refresh())); }
        }
    }
    private void ClearTaskData() { currentTasks = []; tasks.ItemsSource = null; summary.Text = "Đang tải lại dữ liệu / quyền…"; UpdateButtons(); }
    private void ShowNotice()
    {
        // In-app notice intentionally contains no customer preview (including on the lock screen).
        var notice = new Window { Title = "Telegram Control", Width = 320, Height = 110, ShowInTaskbar = false, Topmost = true,
            Content = new TextBlock { Text = "Danh sách tin cần trả lời có cập nhật.", Margin = new Thickness(18), TextWrapping = TextWrapping.Wrap },
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = this };
        notice.Show(); var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        timer.Tick += (_, _) => { timer.Stop(); notice.Close(); }; timer.Start();
    }
    private async Task SignOut() => await SignOut(true);
    private async Task SignOut(bool send)
    {
        if (signingOut) return; signingOut = true;
        try
        {
            generation++; refreshTimer.Stop();
            if (hub != null) { await hub.DisposeAsync(); hub = null; }
            if (send && api?.Token != null) { try { await api.Send(HttpMethod.Post, "/api/auth/logout"); } catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException) { } }
            api?.Dispose(); api = null; me = null; sources = []; users = []; currentTasks = []; tasks.ItemsSource = null;
            audit.ItemsSource = null; employees.ItemsSource = null; accessEditor.Children.Clear(); effective.Text = ""; health.Text = "";
            ShowLogin();
        }
        finally { signingOut = false; }
    }
    private async Task<bool> ChangePassword(bool required)
    {
        var old = new PasswordBox(); var next = new PasswordBox(); var confirm = new PasswordBox();
        if (!Dialog(required ? "Đổi mật khẩu tạm (bắt buộc)" : "Đổi mật khẩu", [("Mật khẩu hiện tại", old), ("Mật khẩu mới: 12–128 ký tự, hoa/thường/số", next), ("Nhập lại mật khẩu mới", confirm)])) return false;
        if (next.Password != confirm.Password) throw new ArgumentException("Hai mật khẩu mới chưa khớp.");
        await api!.Send(HttpMethod.Post, "/api/auth/password", new PasswordRequest(old.Password, next.Password));
        me = await api.Get<UserDto>("/api/auth/me"); return true;
    }
    private TaskDto SelectedTask() => tasks.SelectedItem as TaskDto ?? throw new ArgumentException("Chọn một tin nhắn trước.");
    private UserDto SelectedUser() => employees.SelectedItem as UserDto ?? throw new ArgumentException("Chọn một nhân viên trước.");
    private async Task TaskAction(string action, object? body = null)
    {
        var task = SelectedTask(); await api!.Send(HttpMethod.Post, $"/api/reply-tasks/{task.Id}/{action}", body); await Refresh();
    }
    private async Task OpenMessage()
    {
        var task = SelectedTask(); var result = await api!.Get<LinkDto>($"/api/reply-tasks/{task.Id}/open-link");
        if (!TelegramLinks.IsValid(result.Link)) throw new ArgumentException("Server trả về link không được hỗ trợ.");
        try { Process.Start(new ProcessStartInfo(result.Link) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { throw new ArgumentException("Windows chưa có ứng dụng mở link. Cài Telegram Desktop cho tg:// hoặc trình duyệt cho https://t.me."); }
        await Refresh();
    }
    private async Task SetLink()
    {
        var task = SelectedTask(); var link = new TextBox();
        if (!Dialog("Gắn link tin nhắn thật (để trống để xóa)", [("https://t.me/... hoặc tg://...", link)])) return;
        await api!.Send(HttpMethod.Put, $"/api/admin/reply-tasks/{task.Id}/link", new LinkRequest(link.Text.Trim())); await Refresh();
    }
    private async Task CreateTask()
    {
        var source = new ComboBox { ItemsSource = sources, DisplayMemberPath = "Name", SelectedIndex = 0 };
        var customer = new TextBox { Text = "Khách DEMO mới" }; var topic = new TextBox { Text = "Hỗ trợ DEMO" }; var preview = new TextBox { Text = "Yêu cầu thử realtime M1" }; var link = new TextBox();
        if (!Dialog("Tạo tin DEMO (không gửi Telegram)", [("Nguồn", source), ("Khách", customer), ("Topic", topic), ("Nội dung", preview), ("Link tin nhắn thật (tùy chọn)", link)])) return;
        await api!.Send(HttpMethod.Post, "/api/admin/reply-tasks", new CreateTaskRequest(((SourceDto)source.SelectedItem).Id, customer.Text, topic.Text, preview.Text, link.Text)); await Refresh();
    }
    private async Task Assign()
    {
        var assignee = new TextBox();
        if (!Dialog("Phân công tin", [("ID tài khoản (trống để bỏ phân công)", assignee)])) return;
        if (!int.TryParse(assignee.Text, out var id) && !string.IsNullOrWhiteSpace(assignee.Text)) throw new ArgumentException("ID phải là số.");
        await TaskAction("assign", new AssignRequest(string.IsNullOrWhiteSpace(assignee.Text) ? null : id));
    }
    private void RenderAccess()
    {
        accessEditor.Children.Clear(); sourceChecks.Clear(); permissionChecks.Clear(); overrideChecks.Clear();
        if (employees.SelectedItem is not UserDto user) return;
        accessEditor.Children.Add(Label($"{user.DisplayName} · ID {user.Id} · {(user.Locked ? "ĐANG KHÓA" : "Hoạt động")}"));
        accessEditor.Children.Add(Label("1. Nguồn được cấp")); var sourceRow = new WrapPanel(); accessEditor.Children.Add(sourceRow);
        foreach (var s in sources) { var check = new CheckBox { Content = s.Name, IsChecked = user.Access.SourceIds.Contains(s.Id), Margin = new Thickness(8) }; sourceChecks[s.Id] = check; sourceRow.Children.Add(check); }
        accessEditor.Children.Add(Label("2. Quyền chung · Quyền ngoài AI là cấu hình dành cho M2/M3, chưa có màn hình thao tác trong M1."));
        var rightRows = new WrapPanel(); accessEditor.Children.Add(rightRows);
        foreach (var right in Rights.All.Except(Rights.AdminOnly))
        {
            var check = new CheckBox { Content = right, Width = 230, IsChecked = user.Access.Permissions.Contains(right), Margin = new Thickness(8) };
            permissionChecks[right] = check; rightRows.Children.Add(check);
        }
        accessEditor.Children.Add(Label("3. Override theo nguồn: Kế thừa / Cho phép / Từ chối. Override chỉ có hiệu lực khi đã tick nguồn."));
        foreach (var s in sources)
        {
            var expander = new Expander { Header = s.Name, Margin = new Thickness(8) }; var rows = new WrapPanel(); expander.Content = rows; accessEditor.Children.Add(expander);
            foreach (var right in permissionChecks.Keys)
            {
                var cell = new StackPanel { Width = 230, Margin = new Thickness(4) }; cell.Children.Add(Label(right));
                var current = user.Access.Overrides.FirstOrDefault(o => o.SourceId == s.Id && o.Permission == right);
                var combo = new ComboBox { ItemsSource = new[] { "Kế thừa", "Cho phép", "Từ chối" }, SelectedIndex = current == null ? 0 : current.Allowed ? 1 : 2 };
                overrideChecks[(s.Id, right)] = combo; cell.Children.Add(combo); rows.Children.Add(cell);
            }
        }
        var buttons = new WrapPanel(); accessEditor.Children.Add(buttons);
        Button("Xem quyền hiệu lực", () => { var access = ReadAccess(); var preview = user with { Access = access };
            effective.Text = string.Join("\n", sources.Select(s => $"{s.Name}: {string.Join(", ", permissionChecks.Keys.Where(p => preview.Can(s.Id, p)))}")); return Task.CompletedTask; }, buttons);
        Button("Lưu quyền", async () =>
        {
            var access = ReadAccess();
            var old = user.Access;
            var reduced = old.SourceIds.Any(id => !access.SourceIds.Contains(id)) || sources.Any(s => Rights.All.Any(p => user.Can(s.Id, p) && !(user with { Access = access }).Can(s.Id, p)));
            if (reduced && MessageBox.Show(this, "Bạn đang thu hồi nguồn hoặc quyền. Client sẽ xóa dữ liệu đang hiển thị. Tiếp tục?", "Thu hồi quyền", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            await api!.Send(HttpMethod.Put, $"/api/admin/users/{user.Id}/access", access); await Refresh(); RenderAccess();
        }, buttons);
        Button("Khôi phục từ Server", async () => { await Refresh(); RenderAccess(); }, buttons);
        effective.Text = "Bấm Xem quyền hiệu lực để kiểm tra trước khi lưu."; accessEditor.Children.Add(effective);
    }
    private AccessDto ReadAccess()
    {
        var ids = sourceChecks.Where(x => x.Value.IsChecked == true).Select(x => x.Key).ToArray();
        return new AccessDto(ids, permissionChecks.Where(x => x.Value.IsChecked == true).Select(x => x.Key).ToArray(),
            overrideChecks.Where(x => ids.Contains(x.Key.Item1) && x.Value.SelectedIndex > 0).Select(x => new OverrideDto(x.Key.Item1, x.Key.Item2, x.Value.SelectedIndex == 1)).ToArray());
    }
    private async Task CreateUser()
    {
        var name = new TextBox(); var display = new TextBox(); var password = new PasswordBox();
        if (!Dialog("Tạo nhân viên", [("Tên đăng nhập (a-z, số, _, -)", name), ("Tên hiển thị", display), ("Mật khẩu tạm: 12+ ký tự, hoa/thường/số", password)])) return;
        await api!.Send(HttpMethod.Post, "/api/admin/users", new CreateUserRequest(name.Text, display.Text, password.Password)); await Refresh();
    }
    private async Task EditUser()
    {
        var user = SelectedUser(); var name = new TextBox { Text = user.DisplayName }; var locked = new CheckBox { Content = "Khóa tài khoản và thu hồi phiên", IsChecked = user.Locked };
        if (!Dialog("Thông tin nhân viên", [("Tên hiển thị", name), ("Trạng thái", locked)])) return;
        await api!.Send(HttpMethod.Patch, $"/api/admin/users/{user.Id}", new UpdateUserRequest(name.Text, locked.IsChecked == true)); await Refresh(); RenderAccess();
    }
    private async Task ResetPassword()
    {
        var user = SelectedUser(); var password = new PasswordBox();
        if (!Dialog("Reset mật khẩu · thu hồi mọi phiên nhân viên", [("Mật khẩu tạm mới", password)])) return;
        await api!.Send(HttpMethod.Post, $"/api/admin/users/{user.Id}/reset-password", new ResetPasswordRequest(password.Password)); await Refresh();
    }
    private async Task RevokeSessions() { var user = SelectedUser(); await api!.Send(HttpMethod.Post, $"/api/admin/users/{user.Id}/revoke-sessions"); }
    private bool Dialog(string title, (string Label, Control Input)[] fields)
    {
        var window = new Window { Title = title, Width = 540, SizeToContent = SizeToContent.Height, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize };
        var panel = new StackPanel { Margin = new Thickness(18) }; window.Content = panel;
        foreach (var field in fields) { panel.Children.Add(Label(field.Label)); field.Input.Margin = new Thickness(4); field.Input.Padding = new Thickness(7); panel.Children.Add(field.Input); }
        var buttons = new WrapPanel(); panel.Children.Add(buttons);
        var ok = new Button { Content = "Lưu / Tiếp tục", IsDefault = true, Margin = new Thickness(4, 14, 4, 4), Padding = new Thickness(14, 7, 14, 7) }; ok.Click += (_, _) => window.DialogResult = true; buttons.Children.Add(ok);
        var cancel = new Button { Content = "Hủy", IsCancel = true, Margin = new Thickness(4, 14, 4, 4), Padding = new Thickness(14, 7, 14, 7) }; buttons.Children.Add(cancel);
        return window.ShowDialog() == true;
    }
}
