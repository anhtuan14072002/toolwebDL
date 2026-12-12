using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using TelegramControl.Personal;

namespace TelegramControl.Client;

public sealed partial class PersonalWindow
{
    private readonly Border pageHost = new() { Margin = new Thickness(18, 10, 18, 0) };
    private readonly TextBlock pageTitle = new() { FontSize = 21, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock profile = new() { Text = "Tài khoản của bạn", FontSize = 16, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock online = new() { Text = "● Offline", Foreground = ColorBrush("#A9BCCF"), FontSize = 12 };
    private readonly TextBlock footer = new() { FontSize = 12, Foreground = ColorBrush("#B8CDE0"), Margin = new Thickness(18, 12, 18, 12), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock notificationBadge = new() { Text = "0", FontSize = 11 };
    private readonly List<Button> navigation = [];
    private readonly List<Button> chips = [];
    private readonly UIElement[] views = new UIElement[6];
    private readonly ListBox customers = new();
    private readonly ListBox activity = new();
    private readonly WrapPanel report = new();
    private int screen;
    private readonly string[] screenTitles = ["Tin nhắn cần xử lý", "Khách hàng", "Cảnh báo nhắc việc", "Lịch sử xử lý", "Báo cáo công việc", "Cài đặt · Thiết lập Telegram"];
    private static SolidColorBrush ColorBrush(string color) => new((Color)ColorConverter.ConvertFromString(color));
    private void Build()
    {
        Title = "Telegram Control · Client";
        WindowStyle = WindowStyle.None;
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 38, ResizeBorderThickness = new Thickness(6), CornerRadius = new CornerRadius(12), GlassFrameThickness = new Thickness(0) });
        var root = new DockPanel { Background = Background };
        var frame = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Child = root,
            BorderBrush = new LinearGradientBrush(Color.FromRgb(4, 194, 230), Color.FromRgb(162, 125, 242), 70) };
        Content = frame;
        var caption = new DockPanel { Height = 38, Background = ColorBrush("#13273A") }; DockPanel.SetDock(caption, Dock.Top); root.Children.Add(caption);
        var windowActions = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(windowActions, Dock.Right); caption.Children.Add(windowActions);
        CaptionButton(windowActions, "—", "Thu nhỏ", () => SystemCommands.MinimizeWindow(this));
        CaptionButton(windowActions, "□", "Phóng to / Khôi phục", () => { if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this); else SystemCommands.MaximizeWindow(this); });
        CaptionButton(windowActions, "×", "Đóng", () => SystemCommands.CloseWindow(this));
        caption.Children.Add(new TextBlock { Text = "◉  Telegram Control – Client", FontSize = 13, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        var sidebar = new DockPanel { Width = 153, Background = ColorBrush("#0B1929") }; DockPanel.SetDock(sidebar, Dock.Left); root.Children.Add(sidebar);
        var sideFoot = Label("CÁ NHÂN\nDữ liệu trên máy này"); sideFoot.FontSize = 11; sideFoot.Foreground = ColorBrush("#708DA7"); sideFoot.Margin = new Thickness(15, 14, 10, 20); DockPanel.SetDock(sideFoot, Dock.Bottom); sidebar.Children.Add(sideFoot);
        var nav = new StackPanel { Margin = new Thickness(6, 24, 6, 0) }; sidebar.Children.Add(nav);
        var names = new[] { "Thông báo", "Khách hàng", "Cảnh báo", "Lịch sử", "Báo cáo", "Cài đặt" };
        var icons = new[] { "\uE7F4", "\uE716", "\uE7BA", "\uE81C", "\uE9D9", "\uE713" };
        for (var i = 0; i < names.Length; i++)
        {
            var index = i;
            var label = new StackPanel { Orientation = Orientation.Horizontal };
            label.Children.Add(new TextBlock { Text = icons[i], FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 16, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
            label.Children.Add(new TextBlock { Text = names[i], VerticalAlignment = VerticalAlignment.Center, FontSize = 13 });
            if (i == 0) label.Children.Add(new Border { Child = notificationBadge, Background = ColorBrush("#EF4F67"), CornerRadius = new CornerRadius(10), Padding = new Thickness(5, 1, 5, 1), Margin = new Thickness(5, 0, 0, 0) });
            var button = new Button { Content = label, Margin = new Thickness(0, 3, 0, 3), Padding = new Thickness(10, 12, 10, 12), HorizontalContentAlignment = HorizontalAlignment.Left, BorderThickness = new Thickness(0), Background = Brushes.Transparent };
            AutomationProperties.SetName(button, names[i]); button.Click += (_, _) => Navigate(index); navigation.Add(button); nav.Children.Add(button);
        }
        var body = new DockPanel(); root.Children.Add(body);
        var head = new Grid { Margin = new Thickness(18, 17, 18, 10) }; head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) }); head.ColumnDefinitions.Add(new ColumnDefinition()); head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); DockPanel.SetDock(head, Dock.Top); body.Children.Add(head);
        var avatar = new Border { Background = ColorBrush("#29465E"), CornerRadius = new CornerRadius(22), Width = 38, Height = 38, HorizontalAlignment = HorizontalAlignment.Left,
            Child = new TextBlock { Text = "\uE77B", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 22, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } }; head.Children.Add(avatar);
        var identity = new StackPanel(); System.Windows.Controls.Grid.SetColumn(identity, 1); identity.Children.Add(profile); identity.Children.Add(new TextBlock { Text = "Trợ lý trả lời Telegram", FontSize = 11, Foreground = ColorBrush("#95AEC5"), Margin = new Thickness(0, 4, 0, 0) }); head.Children.Add(identity);
        var onlineBorder = new Border { Background = ColorBrush("#123C34"), CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 6, 12, 6), VerticalAlignment = VerticalAlignment.Center, Child = online }; System.Windows.Controls.Grid.SetColumn(onlineBorder, 2); head.Children.Add(onlineBorder);
        DockPanel.SetDock(footer, Dock.Bottom); body.Children.Add(footer);
        var heading = new StackPanel { Margin = new Thickness(18, 8, 18, 0) }; DockPanel.SetDock(heading, Dock.Top); heading.Children.Add(pageTitle); connection.FontSize = 11; connection.Foreground = ColorBrush("#8EA9C1"); connection.Margin = new Thickness(0, 7, 0, 3); heading.Children.Add(connection); body.Children.Add(heading);
        body.Children.Add(pageHost);
        views[0] = BuildMessages();
        views[1] = BuildListPage(customers, "Hội thoại / topic có yêu cầu hỗ trợ trên máy này. Balance và danh sách khách trên Sheets vẫn do bot GAS quản lý.");
        views[2] = views[0];
        views[3] = BuildListPage(activity, "Nhận diện, nhắc việc và thao tác được lưu cục bộ. Không đồng bộ lịch sử giữa các máy.");
        views[4] = new ScrollViewer { Content = report, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var setup = new DockPanel(); var setupActions = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) }; DockPanel.SetDock(setupActions, Dock.Top); setup.Children.Add(setupActions);
        connectionButtons.Add(Button(setupActions, "Kết nối Telegram", () => Connect(true))); connectionButtons[0].Style = (Style)FindResource("PrimaryButton");
        connectionButtons.Add(Button(setupActions, "Ngắt kết nối", Disconnect)); connectionButtons.Add(Button(setupActions, "Đăng xuất / Đổi tài khoản", Logout));
        setup.Children.Add(BuildSettings()); views[5] = setup;
        Navigate(5);
    }
    private void CaptionButton(Panel parent, string text, string name, Action action)
    {
        var button = new Button { Content = text, Width = 42, Height = 36, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0), FontSize = 17 };
        WindowChrome.SetIsHitTestVisibleInChrome(button, true); AutomationProperties.SetName(button, name); button.Click += (_, _) => action(); parent.Children.Add(button);
    }
    private UIElement BuildMessages()
    {
        var panel = new DockPanel();
        var controls = new StackPanel(); DockPanel.SetDock(controls, Dock.Top); panel.Children.Add(controls);
        var chipRow = new WrapPanel { Margin = new Thickness(0, 2, 0, 12) }; controls.Children.Add(chipRow);
        var filters = new[] { "active", "needs_reply", "in_progress" };
        for (var i = 0; i < filters.Length; i++)
        {
            var value = filters[i]; var chip = Button(chipRow, "", () => { filter.SelectedValue = value; page = 1; Refresh(); return Task.CompletedTask; }); chips.Add(chip);
        }
        var tools = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) }; controls.Children.Add(tools);
        filter.ItemsSource = new Dictionary<string, string> { ["active"] = "Chưa kết thúc", ["needs_reply"] = "Cần trả lời", ["in_progress"] = "Đang xử lý", ["snoozed"] = "Nhắc sau", ["done"] = "Đã xử lý", ["ignored"] = "Bỏ qua", [""] = "Toàn bộ lịch sử" };
        filter.SelectedIndex = 0; tools.Children.Add(filter);
        Button(tools, "Lọc", () => { page = 1; Refresh(); return Task.CompletedTask; });
        Button(tools, "←", () => { page = Math.Max(1, page - 1); Refresh(); return Task.CompletedTask; });
        Button(tools, "→", () => { if (tasks.Items.Count == 100) { page++; Refresh(); } return Task.CompletedTask; });
        tools.Children.Add(pages);
        var expand = new Expander { Header = "Tùy chọn & chi tiết tin đã chọn", Margin = new Thickness(3, 0, 3, 8) }; controls.Children.Add(expand);
        var more = new StackPanel(); var actions = new WrapPanel(); more.Children.Add(actions); actions.Children.Add(snooze);
        taskButtons.Add(Button(actions, "Đi tới tin nhắn", OpenMessage)); taskButtons.Add(Button(actions, "Nhắc sau (phút)", () => Change("snooze")));
        taskButtons.Add(Button(actions, "Đã xử lý", () => Change("done"))); taskButtons.Add(Button(actions, "Bỏ qua", () => Change("ignore"))); taskButtons.Add(Button(actions, "Lịch sử", History));
        more.Children.Add(details); expand.Content = more;
        tasks.Background = Brushes.Transparent; tasks.Foreground = Brushes.White; tasks.BorderThickness = new Thickness(0); tasks.ItemTemplate = (DataTemplate)FindResource("MessageCard");
        tasks.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        tasks.SetValue(VirtualizingPanel.IsVirtualizingProperty, true); tasks.SetValue(VirtualizingPanel.VirtualizationModeProperty, VirtualizationMode.Recycling);
        var itemStyle = new Style(typeof(ListBoxItem)); itemStyle.Setters.Add(new Setter(HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        itemStyle.Setters.Add(new Setter(PaddingProperty, new Thickness(0))); itemStyle.Setters.Add(new Setter(MarginProperty, new Thickness(0))); itemStyle.Setters.Add(new Setter(BackgroundProperty, Brushes.Transparent));
        itemStyle.Setters.Add(new Setter(ForegroundProperty, Brushes.White));
        var template = new ControlTemplate(typeof(ListBoxItem)); var presenter = new FrameworkElementFactory(typeof(ContentPresenter)); template.VisualTree = presenter; itemStyle.Setters.Add(new Setter(TemplateProperty, template)); tasks.ItemContainerStyle = itemStyle;
        tasks.SelectionChanged += (_, _) => { details.Text = tasks.SelectedItem is PersonalTask item ? $"{item.Preview}\n\nLý do: {item.Reason}\nChat {item.ChatId} · Message {item.MessageId} · Topic {item.TopicId}" : ""; UpdateButtons(); };
        tasks.AddHandler(System.Windows.Controls.Button.ClickEvent, new RoutedEventHandler(async (_, args) =>
        {
            if (busy || args.OriginalSource is not Button button || button.DataContext is not PersonalTask item) return;
            args.Handled = true; tasks.SelectedItem = item;
            await Run(() => (button.Tag as string) switch { "open" => OpenMessage(), "snooze" => Change("snooze"), "done" => Change("done"), _ => CardDetails(item) });
        }));
        panel.Children.Add(tasks); return panel;
    }
    private Task CardDetails(PersonalTask item)
    {
        var dialog = new Window { Title = "Chi tiết tin nhắn", Owner = this, Width = 570, Height = 460, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Background, Foreground = Foreground };
        var panel = new DockPanel { Margin = new Thickness(18) }; dialog.Content = panel;
        var actions = new WrapPanel(); DockPanel.SetDock(actions, Dock.Bottom); panel.Children.Add(actions);
        var ignore = new Button { Content = "Bỏ qua tin này", Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(4), IsEnabled = item.IsActive };
        ignore.Click += async (_, _) => { dialog.Close(); await Run(() => Change("ignore")); }; actions.Children.Add(ignore);
        panel.Children.Add(new TextBox { Text = $"{item.Preview}\n\nLý do: {item.Reason}\n\n" + string.Join("\n", telegram!.Store!.History(item.Id)), IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = ColorBrush("#122539"), Foreground = Brushes.White });
        dialog.ShowDialog(); return Task.CompletedTask;
    }
    private UIElement BuildListPage(ListBox list, string description)
    {
        var panel = new DockPanel(); var top = new StackPanel(); DockPanel.SetDock(top, Dock.Top); panel.Children.Add(top); top.Children.Add(Label(description));
        var actions = new WrapPanel(); top.Children.Add(actions); Button(actions, "← Trang trước", () => { page = Math.Max(1, page - 1); Refresh(); return Task.CompletedTask; }); Button(actions, "Trang sau →", () => { if (list.Items.Count == 100) { page++; Refresh(); } return Task.CompletedTask; });
        list.Background = ColorBrush("#102134"); list.Foreground = Brushes.White; list.BorderBrush = ColorBrush("#2B455F");
        var text = new FrameworkElementFactory(typeof(TextBlock)); text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding()); text.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap); text.SetValue(MarginProperty, new Thickness(10, 12, 10, 12)); list.ItemTemplate = new DataTemplate { VisualTree = text };
        panel.Children.Add(list); return panel;
    }
    private void Navigate(int index)
    {
        screen = index; page = 1;
        pageHost.Child = null; pageHost.Child = views[index]; pageTitle.Text = screenTitles[index];
        for (var i = 0; i < navigation.Count; i++) navigation[i].Background = i == index ? ColorBrush("#0A566B") : Brushes.Transparent;
        Refresh();
    }
    private void RefreshShell(Dictionary<string, int> counts)
    {
        int Count(string state) => counts.GetValueOrDefault(state);
        var needs = Count("waiting") + Count("open"); var progress = Count("in_progress"); var active = needs + progress + Count("snoozed");
        chips[0].Content = $"Tất cả ({active})"; chips[1].Content = $"Cần trả lời ({needs})"; chips[2].Content = $"Đang xử lý ({progress})";
        var selectedFilter = filter.SelectedValue as string;
        for (var i = 0; i < chips.Count; i++) chips[i].Style = (Style)FindResource(selectedFilter == (i switch { 0 => "active", 1 => "needs_reply", _ => "in_progress" }) ? "PrimaryButton" : typeof(Button));
        notificationBadge.Text = active.ToString();
        footer.Text = $"Tổng: {active} tin   |   Cần trả lời: {needs}   |   Đang xử lý: {progress}   |   Nhắc sau: {Count("snoozed")}";
        RefreshPresence();
        if (screen == 1) customers.ItemsSource = telegram?.Store?.Customers(page) ?? ["Chưa có hội thoại cần trả lời. Chọn chat trong Cài đặt để bắt đầu."];
        if (screen == 3) activity.ItemsSource = telegram?.Store?.Activity(page) ?? ["Chưa có lịch sử trên máy này."];
        if (screen == 4)
        {
            report.Children.Clear();
            foreach (var stat in new[] { ("Tổng công việc", counts.Values.Sum()), ("Cần trả lời", needs), ("Đang xử lý", progress), ("Nhắc sau", Count("snoozed")), ("Đã xử lý", Count("done")), ("Bỏ qua", Count("ignored")) })
            {
                var content = new StackPanel(); content.Children.Add(new TextBlock { Text = stat.Item1, Foreground = ColorBrush("#9DB7D0") }); content.Children.Add(new TextBlock { Text = stat.Item2.ToString(), FontSize = 36, FontWeight = FontWeights.SemiBold, Foreground = ColorBrush("#0ED9EF"), Margin = new Thickness(0, 12, 0, 0) });
                report.Children.Add(new Border { Width = 230, Padding = new Thickness(20), Margin = new Thickness(5, 5, 10, 10), CornerRadius = new CornerRadius(12), Background = ColorBrush("#152A40"), BorderBrush = ColorBrush("#2C4964"), BorderThickness = new Thickness(1), Child = content });
            }
            report.Children.Add(Label("Số liệu từ công việc đã lưu ở các chat/topic đang theo dõi trên máy này. Báo cáo Balance vẫn ở bot GAS."));
        }
    }
    private void RefreshPresence()
    {
        profile.Text = telegram?.Me is { } user ? $"{user.first_name} {user.last_name}".Trim() : "Tài khoản của bạn";
        online.Text = telegram?.Online == true ? "● Online" : "● Offline";
        online.Foreground = ColorBrush(telegram?.Online == true ? "#61EAB0" : "#A9BCCF");
    }
}
