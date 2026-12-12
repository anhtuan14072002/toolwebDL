using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.Win32;
using TelegramControl.Personal;

namespace TelegramControl.Client;

public sealed partial class AdminWindow : Window
{
    public static readonly string[] TabNames=["Tổng quan","Nhân viên","Cảnh báo Balance","Bot Telegram","Google Sheets","Nhật ký & Cài đặt"];
    private readonly AdminViewModel vm;
    private readonly ContentControl host=new();
    private readonly TextBlock heading=new(){FontSize=24,FontWeight=FontWeights.SemiBold};
    private readonly List<Button> navigation=[];
    private readonly UIElement[] pages=new UIElement[6];
    private readonly DataGrid employeeGrid=Table();
    private readonly ComboBox groups=new(){DisplayMemberPath="Title",MinWidth=170};
    private readonly TextBox topicSearch=Input();
    private readonly ListBox topics=new(){MaxHeight=340,MinWidth=170};
    private readonly ComboBox assignees=new(){MinWidth=170};
    private readonly StackPanel tracked=new();
    private bool refreshingGroups;
    public AdminWindow(string? directory=null,bool autoStart=true)
    {
        vm=new AdminViewModel(directory); DataContext=vm;
        Title="Telegram Control – Admin · V3 M2"; Width=1240;Height=850;MinWidth=1000;MinHeight=680;
        FontFamily=new FontFamily("Segoe UI");FontSize=14;
        Resources.MergedDictionaries.Add(new ResourceDictionary {Source=new Uri("/TelegramControl.Client;component/AdminTheme.xaml",UriKind.Relative)});
        ApplyTheme(vm.Files.ReadJson<bool>("appearance.bin"),false);
        BuildShell();
        pages[0]=Overview();pages[1]=Employees();pages[2]=Balance();pages[3]=Bot();pages[4]=Sheets();pages[5]=Settings();Navigate(0);
        WireTelegramLifetime(autoStart);
    }
    private void Navigate(int index)
    {
        if(ReferenceEquals(host.Content,pages[index]))return;
        heading.Text=TabNames[index];pageSubtitle.Text=PageDescriptions[index];host.Content=pages[index];
        for(var i=0;i<navigation.Count;i++){navigation[i].SetResourceReference(BackgroundProperty,i==index?"AccentSurface":"Surface");navigation[i].BorderBrush=Brushes.Transparent;}
    }
    private void Run(Action action,bool allowWhileBusy=false)
    {
        if(networkBusy&&!allowWhileBusy){vm.SetStatus("Đang có tác vụ kết nối hoặc đồng bộ. Chờ hoàn tất rồi thử lại.");return;}
        try{action();if(!allowWhileBusy)vm.Refresh();}
        catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException or IOException or System.Security.Cryptography.CryptographicException or JsonException or KeyNotFoundException)
        {MessageBox.Show(this,ex is Microsoft.Data.Sqlite.SqliteException ? "Không lưu được: User ID đã liên kết hoặc dữ liệu tham chiếu không hợp lệ. Kiểm tra lại cấu hình." : ex.Message,"Không hoàn tất thao tác",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }
    private UIElement Overview()
    {
        var content=new Grid();content.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(1.7,GridUnitType.Star)});content.ColumnDefinitions.Add(new ColumnDefinition());
        var employees=Table();Columns(employees,("Nhân viên","Name"),("Trạng thái","Status"));employees.ItemsSource=vm.OverviewEmployees;
        employees.MouseDoubleClick+=(_,_)=>{if(employees.SelectedItem is AdminEmployee employee){vm.EmployeeSearch="";vm.EmployeePage=1;vm.Refresh();Navigate(1);employeeGrid.SelectedItem=vm.Employees.FirstOrDefault(e=>e.Id==employee.Id);}};
        var staff=new DockPanel();var all=new Button {Content="Xem tất cả nhân viên  →",Margin=new Thickness(4),Padding=new Thickness(10,8,10,8)};
        all.Click+=(_,_)=>Navigate(1);DockPanel.SetDock(all,Dock.Bottom);staff.Children.Add(all);staff.Children.Add(employees);content.Children.Add(PanelCard(Section("♟  Danh sách nhân viên",staff)));
        var right=new StackPanel();var scroll=new ScrollViewer {Content=right,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Margin=new Thickness(12,0,0,0)};Grid.SetColumn(scroll,1);content.Children.Add(scroll);
        var alerts=Table();Columns(alerts,("Khách hàng","Customer"),("Trạng thái","Status"));alerts.ItemsSource=vm.RecentAlerts;
        alerts.MouseDoubleClick+=(_,_)=>{if(alerts.SelectedItem is AdminAlert alert){Navigate(2);selectBalanceAlert?.Invoke(alert.Id);}};
        var recent=PanelCard(Section("△  Thông báo gần đây",alerts));recent.Height=250;right.Children.Add(recent);
        var services=new StackPanel();var connections=Text("");connections.FontSize=12;connections.SetBinding(TextBlock.TextProperty,"ConnectionSummary");services.Children.Add(connections);
        services.Children.Add(new TextBlock {Text="Bật theo dõi Balance tại Google Sheets. Cảnh báo và ACK chạy khi app mở; bot GAS dự phòng dùng cấu hình riêng.",FontSize=11,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(4,7,4,7)});
        right.Children.Add(PanelCard(Section("◉  Trạng thái kết nối",services),new Thickness(0,12,0,0)));return content;
    }
    private UIElement Employees()
    {
        var panel=new DockPanel();var controls=new StackPanel();DockPanel.SetDock(controls,Dock.Top);panel.Children.Add(controls);
        var search=Input();search.ToolTip="Tìm tên/username";search.SetBinding(TextBox.TextProperty,new Binding("EmployeeSearch"){UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged});controls.Children.Add(search);
        var row=new WrapPanel();controls.Children.Add(row);
        row.Children.Add(ActionButton("⌕  Tìm nhân viên",()=>{vm.EmployeePage=1;vm.Refresh();},allowWhileBusy:true));var add=ActionButton("+  Thêm nhân viên",()=>EditEmployee(null),allowWhileBusy:true);add.Style=(Style)FindResource("AdminPrimary");row.Children.Add(add);
        row.Children.Add(ActionButton("← 100",()=>{vm.EmployeePage=Math.Max(1,vm.EmployeePage-1);vm.Refresh();},allowWhileBusy:true));row.Children.Add(ActionButton("100 →",()=>{if(vm.Employees.Count==100)vm.EmployeePage++;vm.Refresh();},allowWhileBusy:true));
        controls.Children.Add(Text("Chọn nhân viên để xem chi tiết và gán Topic quản lý."));
        Columns(employeeGrid,("Nhân viên","Name"),("Trạng thái","Status"));employeeGrid.ItemsSource=vm.Employees;
        employeeGrid.MouseDoubleClick+=(_,_)=>Run(()=>EditEmployee(SelectedEmployee()),allowWhileBusy:true);employeeGrid.SelectionChanged+=(_,_)=>RefreshEmployeeDetails();
        var split=new Grid();split.ColumnDefinitions.Add(new ColumnDefinition());split.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(290)});split.Children.Add(PanelCard(employeeGrid));
        var detail=PanelCard(Section("Chi tiết nhân viên",new ScrollViewer {Content=employeeDetails,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}),new Thickness(12,0,0,0));Grid.SetColumn(detail,1);split.Children.Add(detail);RefreshEmployeeDetails();panel.Children.Add(split);return panel;
    }
    private AdminEmployee SelectedEmployee()=>employeeGrid.SelectedItem as AdminEmployee ?? throw new ArgumentException("Chọn một nhân viên.");
    private void EditEmployee(AdminEmployee? employee)
    {
        var original=employee??new AdminEmployee();var (dialog,panel)=Dialog(employee==null?"Thêm nhân viên":"Sửa nhân viên");
        var name=Field(panel,"Tên",original.Name);var uid=Field(panel,"Telegram ID",original.TelegramUserId?.ToString()??"");
        var username=Field(panel,"Username",original.Username);
        var notificationChat=Field(panel,"Chat ID nhận tin",original.NotificationChatId?.ToString()??"");
        var notificationTopic=Field(panel,"Topic ID / link",original.NotificationTopicId>0?original.NotificationTopicId.ToString():"");
        panel.Children.Add(Text("Dán link Topic hoặc nhập ID. Nhóm thường chỉ cần Chat ID."));
        var active=Toggle(panel,"Hoạt động",original.Active);var bot=Toggle(panel,"Quyền dùng bot",original.CanUseBot);
        var saveStatus=Text("");panel.Children.Add(saveStatus);
        bool CanSave()
        {
            saveStatus.Text=networkBusy?"Đang có tác vụ kết nối hoặc đồng bộ. Chờ hoàn tất rồi bấm Lưu lại.":"";
            return !networkBusy;
        }
        panel.Children.Add(ActionButton("Lưu",()=>{
            if(!CanSave())return;
            long? userId=null;if(!string.IsNullOrWhiteSpace(uid.Text)){if(!long.TryParse(uid.Text,out var parsed)||parsed<=0)throw new ArgumentException("Telegram User ID phải là số dương.");userId=parsed;}
            var destination=TelegramGroupIds.NotificationDestination(notificationChat.Text,notificationTopic.Text);
            if(employee!=null && (!Confirm("Lưu thay đổi thông tin và quyền nhân viên?")||!CanSave()))return;
            var canUseBot=bot.IsChecked==true;
            vm.Store.SaveEmployee(original with{Name=name.Text,TelegramUserId=userId,Username=username.Text,NotificationChatId=destination.ChatId,NotificationTopicId=destination.TopicId,Active=active.IsChecked==true,CanUseBot=canUseBot,CanChangeLimit=canUseBot&&original.CanChangeLimit});dialog.Close();vm.Refresh();
        },allowWhileBusy:true));dialog.ShowDialog();
    }
    private void ManualNotification()
    {
        var (dialog,panel)=Dialog("Thông báo thủ công · chỉ dry-run");var customer=Field(panel,"Tên khách (chưa liên kết nguồn Balance)");var content=Field(panel,"Nội dung (tối đa 4096 ký tự)");content.AcceptsReturn=true;content.Height=100;
        var group=new ComboBox {ItemsSource=vm.Store.Groups(),DisplayMemberPath="Title",Margin=new Thickness(4)};panel.Children.Add(Text("Nhóm đích"));panel.Children.Add(group);
        var topic=new ComboBox {DisplayMemberPath="Title",Margin=new Thickness(4)};panel.Children.Add(Text("Topic đích"));panel.Children.Add(topic);
        group.SelectionChanged+=(_,_)=>{topic.ItemsSource=group.SelectedItem is AdminGroup g?vm.Store.Topics(g.ChatId):Array.Empty<AdminTopic>();topic.SelectedIndex=-1;};
        var eventId=Guid.NewGuid().ToString();panel.Children.Add(Text("Không gửi thật. Cùng một bản xem trước dùng Event ID ổn định để chống tạo trùng."));
        panel.Children.Add(ActionButton("Xem trước / Gửi thử dry-run",()=>{if(topic.SelectedItem is not AdminTopic t)throw new ArgumentException("Chọn nhóm và Topic.");if(!Confirm($"XEM TRƯỚC · không gửi\nKhách: {customer.Text}\nĐích: {t.ChatId}/{t.TopicId}\n\n{content.Text}"))return;var id=vm.Store.CreateDryRun(eventId,customer.Text,content.Text,t.ChatId,t.TopicId);vm.SetStatus($"Đã lưu dry-run #{id}. Không có tin nhắn gửi ra Telegram.");vm.Refresh();dialog.Close();}));dialog.ShowDialog();
    }
    private UIElement TelegramSettings()
    {
        var top=new StackPanel {Margin=new Thickness(8)};
        var readerStatus=Text("");readerStatus.SetBinding(TextBlock.TextProperty,"ReaderStatus");top.Children.Add(readerStatus);
        var readerActions=new WrapPanel();top.Children.Add(readerActions);
        var connection=NetworkButton("Kết nối Telegram (QR)",()=>vm.Reader==null?ConnectReader(true):DisconnectReader());
        connection.ToolTip="Ngắt kết nối sẽ giữ phiên đăng nhập đã lưu.";
        var refreshGroups=NetworkButton("Cập nhật nhóm",FetchReaderGroups);
        var logout=NetworkButton("Đăng xuất Telegram",LogoutReader);
        logout.ToolTip="Thu hồi phiên Telegram trước khi đổi tài khoản.";
        var cancelRequest=new Button {Content="Hủy yêu cầu"};
        cancelRequest.Click+=(_,_)=>operationCancellation?.Cancel();
        foreach(var button in new[]{connection,refreshGroups,logout,cancelRequest})
        {
            button.Margin=new Thickness(4,0,4,4);button.Padding=new Thickness(10,5,10,5);button.MinHeight=30;
            readerActions.Children.Add(button);
        }
        void UpdateReaderActions()
        {
            connection.Content=vm.Reader==null?"Kết nối Telegram (QR)":"Ngắt Telegram";
            connection.Visibility=networkBusy?Visibility.Collapsed:Visibility.Visible;
            refreshGroups.Visibility=networkBusy||!vm.ReaderConnected?Visibility.Collapsed:Visibility.Visible;
            logout.Visibility=networkBusy||vm.Reader==null?Visibility.Collapsed:Visibility.Visible;
            cancelRequest.Visibility=networkBusy?Visibility.Visible:Visibility.Collapsed;
        }
        vm.PropertyChanged+=(_,e)=>{if(e.PropertyName is nameof(AdminViewModel.ReaderConnected) or nameof(AdminViewModel.Status))UpdateReaderActions();};
        UpdateReaderActions();
        var status=Text("");status.SetBinding(TextBlock.TextProperty,"BotStatus");top.Children.Add(status);
        var token=new PasswordBox {Margin=new Thickness(4),Padding=new Thickness(8)};
        top.Children.Add(Text("Bot Token"));
        var tokenRow=new DockPanel();top.Children.Add(tokenRow);
        var reveal=ActionButton("Xem Bot Token đã lưu",ShowSavedBotToken,allowWhileBusy:true);
        reveal.ToolTip="Xem Bot Token đã lưu";
        System.Windows.Automation.AutomationProperties.SetName(reveal,"Xem Bot Token đã lưu");
        var eye=new System.Windows.Shapes.Path
        {
            Width=16,Height=12,Stretch=Stretch.Uniform,StrokeThickness=1.6,
            Data=Geometry.Parse("M1,6 C5,-1 13,-1 17,6 C13,13 5,13 1,6 Z M11,6 A2,2 0 1 1 7,6 A2,2 0 1 1 11,6")
        };
        eye.SetBinding(System.Windows.Shapes.Shape.StrokeProperty,new Binding(nameof(Foreground)){Source=reveal});
        reveal.Content=eye;
        DockPanel.SetDock(reveal,Dock.Right);tokenRow.Children.Add(reveal);tokenRow.Children.Add(token);
        var actions=new WrapPanel();top.Children.Add(actions);
        var save=ActionButton("Lưu Token",()=>{vm.SaveBot(token.Password);token.Clear();vm.SetStatus("Đã lưu token DPAPI. Bấm Kết nối Bot để kiểm tra getMe và webhook.");});
        var botConnection=NetworkButton("Kết nối Bot",async()=>
        {
            if(vm.Bot==null)await vm.ConnectBot(OperationToken);
            else vm.DisconnectBot();
            vm.SetStatus(vm.BotStatus);
        });
        var delete=ActionButton("Xóa Token",()=>{if(Confirm("Xóa cấu hình token trên máy này?"))vm.DeleteBot();});
        foreach(var button in new[]{save,botConnection,delete})
        {
            button.Padding=new Thickness(10,5,10,5);button.MinHeight=30;
            actions.Children.Add(button);
        }
        void UpdateBotActions()
        {
            var connected=vm.Bot!=null;
            var saved=File.Exists(Path.Combine(vm.Files.DirectoryPath,"notification-bot.bin"));
            reveal.IsEnabled=saved;
            save.Visibility=!connected&&token.SecurePassword.Length>0?Visibility.Visible:Visibility.Collapsed;
            botConnection.Content=connected?"Ngắt Bot":"Kết nối Bot";
            botConnection.Visibility=saved||connected?Visibility.Visible:Visibility.Collapsed;
            delete.Visibility=saved&&!connected?Visibility.Visible:Visibility.Collapsed;
        }
        token.PasswordChanged+=(_,_)=>UpdateBotActions();
        vm.PropertyChanged+=(_,e)=>{if(e.PropertyName==nameof(AdminViewModel.BotStatus))UpdateBotActions();};
        UpdateBotActions();
        return new ScrollViewer {Content=top,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    }

    private UIElement Bot()
    {
        var page=new DockPanel();
        var header=new WrapPanel();DockPanel.SetDock(header,Dock.Top);page.Children.Add(header);
        var content=new ContentControl();page.Children.Add(content);
        var assignments=new StackPanel();
        var search=Field(assignments,"Tìm nhân viên theo tên hoặc username");
        var staff=new ListBox {DisplayMemberPath=nameof(AdminEmployee.Name),MaxHeight=360,Margin=new Thickness(4)};
        System.Windows.Automation.AutomationProperties.SetName(staff,"Chọn nhân viên gán Topic");
        assignments.Children.Add(staff);
        void FindStaff()=>staff.ItemsSource=vm.Store.Employees(search.Text);
        search.TextChanged+=(_,_)=>FindStaff();
        var assign=ActionButton("Gán nhóm / Topic",()=>
        {
            if(staff.SelectedItem is AdminEmployee employee)EditEmployeeTopics(employee);
        },allowWhileBusy:true);
        assign.IsEnabled=false;
        staff.SelectionChanged+=(_,_)=>assign.IsEnabled=staff.SelectedItem is AdminEmployee;
        staff.MouseDoubleClick+=(_,_)=>{if(assign.IsEnabled)assign.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));};
        assignments.Children.Add(assign);
        var manage=BotGroups();
        void ShowAssignments()
        {
            FindStaff();content.Content=assignments;
        }
        header.Children.Add(ActionButton("Gán theo nhân viên",ShowAssignments,allowWhileBusy:true));
        header.Children.Add(ActionButton("Quản lý nhóm / Topic",()=>
        {
            content.Content=manage;RefreshGroups();
        },allowWhileBusy:true));
        page.IsVisibleChanged+=(_,_)=>{if(page.IsVisible)ShowAssignments();};
        content.Content=assignments;
        return page;
    }

    private UIElement BotGroups()
    {
        var grid=new Grid();grid.ColumnDefinitions.Add(new ColumnDefinition());grid.ColumnDefinitions.Add(new ColumnDefinition());
        var left=new StackPanel {Margin=new Thickness(4)};grid.Children.Add(PanelCard(left,new Thickness(0,0,5,0)));
        var page=new StackPanel();var labelRow=new StackPanel {Orientation=Orientation.Horizontal};page.Children.Add(labelRow);labelRow.Children.Add(Text("Chọn nhóm"));
        var showDetails=true;
        var eye=new Button {Style=(Style)FindResource("AdminQuietButton"),FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=17,MinWidth=34,Padding=new Thickness(5,2,5,2),Margin=new Thickness(4,0,0,0)};
        void UpdateDetails()
        {
            eye.IsEnabled=groups.SelectedItem is AdminGroup;
            grid.Visibility=eye.IsEnabled && showDetails?Visibility.Visible:Visibility.Collapsed;
            eye.Content=showDetails?"\uE7B3":"\uED1A";
            var label=(showDetails?"Ẩn":"Hiện")+" bảng Topic và nhân viên quản lý";
            eye.ToolTip=label;System.Windows.Automation.AutomationProperties.SetName(eye,label);
        }
        eye.Click+=(_,_)=>{showDetails=!showDetails;UpdateDetails();};
        labelRow.Children.Add(eye);UpdateDetails();
        var heading=new DockPanel();page.Children.Add(heading);
        var add=ActionButton("+",EditGroup,allowWhileBusy:true);add.Style=(Style)FindResource("AdminQuietButton");add.FontSize=18;add.ToolTip="Thêm nhóm";System.Windows.Automation.AutomationProperties.SetName(add,"Thêm nhóm");DockPanel.SetDock(add,Dock.Right);heading.Children.Add(add);
        EnableSearch<AdminGroup>(groups,"Gõ tên để tìm nhóm",group=>group.Title,query=>
        {
            var name=query.Trim();
            groups.Items.Filter=name.Length==0?null:item=>((AdminGroup)item).Title.Contains(name,StringComparison.CurrentCultureIgnoreCase);
        });
        heading.Children.Add(groups);page.Children.Add(ActionButton("Chọn nhiều Topic",EditFollowedTopics,allowWhileBusy:true));page.Children.Add(grid);
        left.Children.Add(Text("Topic của nhóm"));
        left.Children.Add(Text("Tìm Topic theo tên"));left.Children.Add(topicSearch);
        System.Windows.Automation.AutomationProperties.SetName(topicSearch,"Tìm Topic theo tên");
        topicSearch.TextChanged+=(_,_)=>
        {
            var name=topicSearch.Text.Trim();
            topics.Items.Filter=name.Length==0?null:item=>((AdminTopic)item).Title.Contains(name,StringComparison.CurrentCultureIgnoreCase);
        };
        left.Children.Add(topics);left.Children.Add(ActionButton("Nhập Topic ID / link",EditTopic,allowWhileBusy:true));
        left.Children.Add(NetworkButton("Lấy Topic từ Telegram",()=>FetchReaderTopics(groups.SelectedItem as AdminGroup??throw new ArgumentException("Chọn nhóm."))));
        groups.SelectionChanged+=async(_,_)=>
        {
            if(groups.SelectedItem is AdminGroup && groups.Items.Filter!=null)groups.Items.Filter=null;
            UpdateDetails();RefreshTopics();topicSearch.Clear();
            if(!refreshingGroups&&vm.Reader is {Online:true}&&!networkBusy&&groups.SelectedItem is AdminGroup selected)await RunNetwork(()=>FetchReaderTopics(selected));
        };
        topics.ItemTemplate=(DataTemplate)FindResource("TopicRow");
        topics.AddHandler(Button.ClickEvent,new RoutedEventHandler((_,e)=>
        {
            if(e.OriginalSource is not Button {DataContext:AdminTopic topic})return;
            Run(()=>{
                vm.Store.SetTopicFollowed(topic.ChatId,topic.TopicId,!topic.Followed);
                RefreshTopics();RefreshTracked();
            });
        }));
        var right=new StackPanel {Margin=new Thickness(4)};var rightCard=PanelCard(right,new Thickness(5,0,0,0));Grid.SetColumn(rightCard,1);grid.Children.Add(rightCard);rightCard.Visibility=Visibility.Collapsed;var managerTitle=Text("Nhân viên quản lý",16);managerTitle.FontWeight=FontWeights.SemiBold;right.Children.Add(managerTitle);
        var empty=Text("Chưa có nhân viên",15);right.Children.Add(empty);
        var managers=new StackPanel {Margin=new Thickness(4,8,4,4)};
        var iconStyle=(Style)FindResource("ManagerAction");
        long ReaderUserId()=>vm.Reader?.Me?.id??vm.ReaderFiles.ReadJson<PersonalSettings>("settings.bin")?.AccountId??0;
        void AssignManager(long employeeId,AdminTopic topic)
        {
            var prior=vm.Store.Assignments(employeeId).SingleOrDefault(a=>a.ChatId==topic.ChatId && a.TopicId==topic.TopicId);
            vm.Store.SaveAssignment(prior is null?new(employeeId,topic.ChatId,topic.TopicId,"Balance,Thủ công",true):prior with {Enabled=true});
        }
        right.Children.Add(ActionButton("Thêm chính tôi (Telegram Admin)",()=>
        {
            if(topics.SelectedItem is not AdminTopic topic)return;
            AssignManager(vm.Store.GetOrCreateReaderEmployee(ReaderUserId()),topic);
            vm.Store.SetTopicFollowed(topic.ChatId,topic.TopicId,true);
            RefreshTopics();RefreshManagers();RefreshTracked();
            vm.SetStatus($"Đã thêm tài khoản Admin vào {topic.Title}.");
        }));
        right.Children.Add(Text("Tìm và thêm nhân viên",14));
        void Candidates(string query)=>assignees.ItemsSource=topics.SelectedItem is AdminTopic topic?vm.Store.Employees(query,availableFor:topic):Array.Empty<AdminEmployee>();
        EnableSearch<AdminEmployee>(assignees,"Tìm nhân viên để thêm",employee=>employee.Name,Candidates);
        TextSearch.SetTextPath(assignees,"Name");
        var candidateRow=new FrameworkElementFactory(typeof(DockPanel));
        var plus=new FrameworkElementFactory(typeof(Button));
        plus.SetValue(ContentControl.ContentProperty,"+");plus.SetValue(DockPanel.DockProperty,Dock.Right);
        plus.SetValue(FrameworkElement.StyleProperty,iconStyle);
        plus.SetValue(UIElement.FocusableProperty,false);
        plus.SetValue(FrameworkElement.ToolTipProperty,"Thêm vào Topic");
        plus.AddHandler(Button.ClickEvent,new RoutedEventHandler((sender,e)=>Run(()=>{
            if(sender is not Button {DataContext:AdminEmployee employee} || topics.SelectedItem is not AdminTopic topic)return;
            AssignManager(employee.Id,topic);
            RefreshManagers();RefreshTracked();assignees.IsDropDownOpen=true;e.Handled=true;
        })));
        var candidateName=new FrameworkElementFactory(typeof(TextBlock));candidateName.SetBinding(TextBlock.TextProperty,new Binding("Name"));candidateName.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
        candidateRow.AppendChild(plus);candidateRow.AppendChild(candidateName);assignees.ItemTemplate=new DataTemplate {VisualTree=candidateRow};right.Children.Add(assignees);
        right.Children.Add(new ScrollViewer {Content=managers,MaxHeight=240,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        void RefreshManagers()
        {
            managers.Children.Clear();Candidates(assignees.Text);
            if(topics.SelectedItem is not AdminTopic topic)return;
            foreach(var manager in vm.Store.TopicManagers(topic.ChatId,topic.TopicId,ReaderUserId()))
            {
                var row=new DockPanel();
                var remove=ActionButton("×",()=>{
                    vm.Store.SaveAssignment(manager.Assignment with {Enabled=false});
                    RefreshManagers();RefreshTracked();
                });
                var settings=ActionButton("⚙",()=>{
                    var (dialog,panel)=Dialog("Quyền của "+manager.Name);
                    dialog.Width=380;dialog.MinHeight=0;dialog.SizeToContent=SizeToContent.Height;
                    panel.Children.Add(Text(topic.Title,16));
                    var types=manager.Assignment.NotificationTypes.Split(',');
                    var options=new[]{"Balance","Thủ công","Nhắc việc","Lỗi"}.Select(type=>(Type:type,Box:Toggle(panel,type=="Nhắc việc"?"Nhắc việc (chưa bật module)":type,types.Contains(type)))).ToArray();
                    panel.Children.Add(ActionButton("Lưu quyền",()=>{
                        vm.Store.SaveAssignment(manager.Assignment with {NotificationTypes=string.Join(',',options.Where(o=>o.Box.IsChecked==true).Select(o=>o.Type))});
                        dialog.Close();RefreshManagers();
                    }));
                    panel.Children.Add(ActionButton("Gửi thử đúng Topic",()=>{dialog.Close();OpenTestDelivery(topic,manager.Assignment.EmployeeId,manager.Name);}));
                    dialog.ShowDialog();
                },allowWhileBusy:true);
                foreach(var (button,label) in new[]{(remove,$"Bỏ {manager.Name} khỏi {topic.Title}"),(settings,$"Quyền của {manager.Name}")})
                {
                    button.ToolTip=label;System.Windows.Automation.AutomationProperties.SetName(button,label);
                    button.ClearValue(Control.PaddingProperty);button.Style=iconStyle;DockPanel.SetDock(button,Dock.Right);row.Children.Add(button);
                }
                row.Children.Add(Text(manager.Name,15));managers.Children.Add(row);
            }
            empty.Visibility=managers.Children.Count==0?Visibility.Visible:Visibility.Collapsed;
        }
        topics.SelectionChanged+=(_,_)=>
        {
            rightCard.Visibility=topics.SelectedItem!=null?Visibility.Visible:Visibility.Collapsed;
            managerTitle.Text=topics.SelectedItem is AdminTopic t?"Nhân viên quản lý · "+t.Title:"Nhân viên quản lý";
            assignees.SelectedIndex=-1;assignees.Text="";RefreshManagers();
            if(topics.SelectedItem is AdminTopic selected)
                foreach(var picker in tracked.Children.OfType<Grid>().SelectMany(row=>row.Children.OfType<ComboBox>()))
                    if(Equals(picker.Tag,selected.ChatId) && selected.Followed)picker.SelectedValue=selected.TopicId;
        };var trackedTitle=Text("Nhóm đang theo dõi",19);trackedTitle.FontWeight=FontWeights.SemiBold;trackedTitle.Margin=new Thickness(4,20,4,8);page.Children.Add(trackedTitle);
        page.Children.Add(Text("Khi Telegram đã kết nối, tin mới ở các nhóm/Topic đang theo dõi sẽ tag nhân viên đã liên kết Telegram User ID trong CSKH - Chung."));
        page.Children.Add(PanelCard(tracked));

        return new ScrollViewer {Content=page,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    }
    private static void EnableSearch<T>(ComboBox box,string label,Func<T,string> displayName,Action<string> filter)
    {
        box.IsEditable=true;box.IsTextSearchEnabled=false;box.StaysOpenOnEdit=true;box.ToolTip=label;
        System.Windows.Automation.AutomationProperties.SetName(box,label);
        var updating=false;
        box.AddHandler(TextBox.TextChangedEvent,new TextChangedEventHandler((_,e)=>
        {
            if(updating||e.OriginalSource is not TextBox editor||!editor.IsKeyboardFocusWithin)return;
            var query=editor.Text;
            if(box.SelectedItem is T selected && query==displayName(selected))return;
            updating=true;
            try
            {
                var caret=editor.CaretIndex;
                box.SelectedIndex=-1;filter(query);box.IsDropDownOpen=true;
                box.Text=query;editor.CaretIndex=Math.Min(caret,editor.Text.Length);
            }
            finally {updating=false;}
        }));
    }
    private void RefreshGroups()
    {
        var id=(groups.SelectedItem as AdminGroup)?.ChatId;var loaded=vm.Store.Groups();
        refreshingGroups=true;
        try{groups.ItemsSource=loaded;groups.SelectedItem=loaded.FirstOrDefault(g=>g.ChatId==id);}
        finally{refreshingGroups=false;}
        RefreshTracked();
    }
    private void RefreshTopics()
    {
        var selected=topics.SelectedItem as AdminTopic;
        topics.ItemsSource=groups.SelectedItem is AdminGroup group?vm.Store.Topics(group.ChatId).Where(t=>(group.Forum?t.TopicId>0:t.TopicId==0)).ToArray():Array.Empty<AdminTopic>();topics.SelectedItem=topics.Items.Cast<AdminTopic>().FirstOrDefault(t=>t.ChatId==selected?.ChatId && t.TopicId==selected.TopicId);
    }
    private void RefreshTracked()
    {
        var previous=tracked.Children.OfType<Grid>().SelectMany(row=>row.Children.OfType<ComboBox>())
            .ToDictionary(box=>(long)box.Tag,box=>(int?)box.SelectedValue);
        tracked.Children.Clear();
        Grid Row(FrameworkElement group,FrameworkElement topic,FrameworkElement employee)
        {
            var row=new Grid {MinHeight=42};
            if(tracked.Children.Count==0)row.SetResourceReference(Panel.BackgroundProperty,"ControlSurface");
            foreach(var cell in new[]{group,topic,employee})
            {
                cell.Margin=new Thickness(12,6,12,6);cell.VerticalAlignment=VerticalAlignment.Center;Grid.SetColumn(cell,row.ColumnDefinitions.Count);row.ColumnDefinitions.Add(new ColumnDefinition());row.Children.Add(cell);
            }
            tracked.Children.Add(row);tracked.Children.Add(new Separator {Margin=new Thickness(0)});return row;
        }
        var header=Row(Text("Nhóm",14),Text("Topic đang theo dõi",14),Text("Nhân viên quản lý",14));foreach(TextBlock label in header.Children)label.FontWeight=FontWeights.SemiBold;
        foreach(var group in vm.Store.TrackedTopics().GroupBy(r=>r.ChatId))
        {
            var choices=group.GroupBy(r=>r.TopicId).Select(topic=>new {Id=topic.Key,Title=topic.First().Topic,Names=string.Join(", ",topic.Select(r=>r.Employee.Length==0?"Chưa gán":r.Employee))}).ToArray();
            var picker=new ComboBox {Tag=group.Key,ItemsSource=choices,DisplayMemberPath="Title",SelectedValuePath="Id"};
            var names=Text("",15);names.SetBinding(TextBlock.TextProperty,new Binding("SelectedItem.Names"){Source=picker});
            var current=topics.SelectedItem as AdminTopic;
            picker.SelectedValue=current?.ChatId==group.Key && current.Followed?current.TopicId:previous.GetValueOrDefault(group.Key);if(picker.SelectedIndex<0)picker.SelectedIndex=0;
            picker.SelectionChanged+=(_,_)=>
            {
                if(picker.SelectedValue is not int id)return;
                if(groups.Items.Filter!=null)groups.Items.Filter=null;
                var target=groups.Items.Cast<AdminGroup>().FirstOrDefault(g=>g.ChatId==group.Key);
                if(target==null)return;
                groups.SelectedItem=target;
                topicSearch.Clear();
                topics.SelectedItem=topics.Items.Cast<AdminTopic>().FirstOrDefault(t=>t.TopicId==id);
            };
            Row(Text(group.First().Group,15),picker,names);
        }
        if(tracked.Children.Count==2)tracked.Children.Add(Text("Chưa theo dõi Topic nào."));
    }
    private void EditGroup()
    {
        var (dialog,panel)=Dialog("Nhóm Telegram · nhập thủ công");var id=Field(panel,"Chat ID Bot API (-100… cho supergroup)");var title=Field(panel,"Tên nhóm");var forum=Toggle(panel,"Nhóm Forum có Topic",true);
        panel.Children.Add(ActionButton("Lưu nhóm",()=>{if(!long.TryParse(id.Text,out var chatId))throw new ArgumentException("Chat ID phải là số âm.");vm.Store.SaveGroup(new(chatId,title.Text,forum.IsChecked==true));dialog.Close();RefreshGroups();}));dialog.ShowDialog();
    }
    private sealed class TopicSelection(string group,AdminTopic topic)
    {
        public string Group { get; }=group;
        public AdminTopic Topic { get; }=topic;
        public bool Followed { get; set; }=topic.Followed;
    }
    private void EditFollowedTopics()
    {
        var rows=vm.Store.Groups().SelectMany(group=>vm.Store.Topics(group.ChatId)
            .Where(topic=>group.Forum?topic.TopicId>0:topic.TopicId==0)
            .Select(topic=>new TopicSelection(group.Title,topic))).ToArray();
        var (dialog,panel)=Dialog("Chọn nhiều Topic theo dõi");
        var search=Field(panel,"Tìm theo tên nhóm hoặc Topic");
        if(rows.Length==0)panel.Children.Add(Text("Chưa có Topic đã lưu. Lấy Topic từ Telegram hoặc nhập Topic ID / link trong tab Bot Telegram."));
        var table=Table();table.Height=390;table.IsReadOnly=false;
        var checkbox=new FrameworkElementFactory(typeof(CheckBox));
        checkbox.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty,new Binding(nameof(TopicSelection.Followed)){Mode=BindingMode.TwoWay,UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged});
        checkbox.SetValue(HorizontalAlignmentProperty,HorizontalAlignment.Center);
        table.Columns.Add(new DataGridTemplateColumn {Header="Theo dõi",Width=90,IsReadOnly=true,CellTemplate=new DataTemplate {VisualTree=checkbox}});
        Columns(table,("Nhóm",nameof(TopicSelection.Group)),("Topic","Topic.Title"));
        foreach(var column in table.Columns)column.IsReadOnly=true;
        table.ItemsSource=rows;panel.Children.Add(table);
        search.TextChanged+=(_,_)=>
        {
            var query=search.Text.Trim();
            table.Items.Filter=query.Length==0?null:item=>item is TopicSelection row&&
                (row.Group+" "+row.Topic.Title).Contains(query,StringComparison.CurrentCultureIgnoreCase);
        };
        panel.Children.Add(ActionButton("Lưu theo dõi",()=>
        {
            var changes=rows.Where(row=>row.Followed!=row.Topic.Followed)
                .Select(row=>(row.Topic.ChatId,row.Topic.TopicId,row.Followed)).ToArray();
            vm.Store.SetTopicsFollowed(changes);
            dialog.Close();RefreshTopics();RefreshTracked();
            vm.SetStatus($"Đã cập nhật theo dõi cho {changes.Length} Topic.");
        }));
        dialog.ShowDialog();
    }
    private void EditTopic()
    {
        if(groups.SelectedItem is not AdminGroup group)throw new ArgumentException("Chọn nhóm trước.");
        var (dialog,panel)=Dialog("Topic của "+group.Title);var id=Field(panel,"Topic ID dương hoặc link https://t.me/c/…/…");var title=Field(panel,"Tên Topic");
        panel.Children.Add(ActionButton("Lưu Topic",()=>{var raw=id.Text.Trim();if(Uri.TryCreate(raw,UriKind.Absolute,out var uri)){
                var parts=uri.AbsolutePath.Split('/',StringSplitOptions.RemoveEmptyEntries);
                if(uri.Scheme!="https"||uri.Host!="t.me"||parts.Length<3||parts[0]!="c"||!long.TryParse(parts[1],out var channel)||channel<=0||TelegramGroupIds.ToBotId("channel",channel)!=group.ChatId)throw new ArgumentException("Link cần dạng https://t.me/c/<channel>/<topic> của đúng nhóm đã chọn.");raw=parts[2];}
            if(!int.TryParse(raw,out var topicId)||topicId<=0)throw new ArgumentException("Topic ID phải là số dương.");vm.Store.SaveTopic(new(group.ChatId,topicId,title.Text));dialog.Close();RefreshTopics();}));dialog.ShowDialog();
    }
    private UIElement Settings()
    {
        var tabs=new TabControl();var logs=new DockPanel();var top=new StackPanel();DockPanel.SetDock(top,Dock.Top);logs.Children.Add(top);
        var search=Input();search.SetBinding(TextBox.TextProperty,new Binding("EventSearch"){UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged});top.Children.Add(search);
        var row=new WrapPanel();top.Children.Add(row);row.Children.Add(ActionButton("Tìm nhật ký",()=>{vm.EventPage=1;vm.Refresh();},allowWhileBusy:true));row.Children.Add(ActionButton("← 100",()=>{vm.EventPage=Math.Max(1,vm.EventPage-1);vm.Refresh();},allowWhileBusy:true));row.Children.Add(ActionButton("100 →",()=>{if(vm.Events.Count==100)vm.EventPage++;vm.Refresh();},allowWhileBusy:true));
        row.Children.Add(ActionButton("Xuất trang CSV",ExportEvents,allowWhileBusy:true));top.Children.Add(Text("Audit append-only · Windows User là actor Admin cục bộ. M2 ghi discovery và kết quả gửi thử. Không xem click là đã đọc/trả lời; chưa xử lý lệnh nhân viên ở M3."));
        var grid=Table();Columns(grid,("Thời gian UTC","At"),("Người thao tác","Actor"),("Sự kiện","Action"),("Kết quả","Outcome"));grid.ItemsSource=vm.Events;
        grid.MouseDoubleClick+=(_,_)=>{if(grid.SelectedItem is AdminEvent item)MessageBox.Show(this,$"{item.Action}\nTrước: {item.Before}\nSau: {item.After}\n{item.Outcome}","Chi tiết audit");};logs.Children.Add(grid);tabs.Items.Add(new TabItem{Header="Nhật ký hoạt động",Content=logs});
        var settings=new StackPanel {Margin=new Thickness(14)};settings.HorizontalAlignment=HorizontalAlignment.Left;
        var actions=new WrapPanel();
        actions.Children.Add(ActionButton("Sao lưu SQLite",()=>{var save=new SaveFileDialog {Filter="SQLite backup|*.db",FileName="admin-v3-backup-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".db"};if(save.ShowDialog(this)==true){if(string.Equals(Path.GetFullPath(save.FileName),Path.Combine(vm.Files.DirectoryPath,"admin-v3.db"),StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Chọn file khác database đang chạy.");vm.Store.Backup(save.FileName);vm.SetStatus("Đã sao lưu SQLite. Token DPAPI và session Telegram không được đưa vào bản sao lưu này.");}},allowWhileBusy:true));
        actions.Children.Add(ActionButton("Xuất cấu hình không secret",()=>{var save=new SaveFileDialog {Filter="JSON|*.json",FileName="admin-config.json"};if(save.ShowDialog(this)==true)File.WriteAllText(save.FileName,JsonSerializer.Serialize(new {Groups=vm.Store.Groups(),Sheets=new[]{vm.Store.Sheet("balance"),vm.Store.Sheet("activity"),vm.Store.Sheet("notifications")}},new JsonSerializerOptions{WriteIndented=true}));},allowWhileBusy:true));
        foreach (Button button in actions.Children)
        {
            button.Margin=new Thickness(0,0,8,4);button.Padding=new Thickness(10,5,10,5);button.MinHeight=30;
        }
        settings.Children.Add(PanelCard(Section("Cài đặt chung",actions),new Thickness(0,0,0,10)));
        settings.Children.Add(PanelCard(BackupSettings.Build(this,()=>vm.Reader?.SaveCheckpoint()??Task.CompletedTask,()=>networkBusy,new Thickness(0))));
        tabs.Items.Add(new TabItem{Header="Cài đặt & Dữ liệu",Content=new ScrollViewer {Content=settings,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}});
        tabs.Items.Add(new TabItem{Header="Kết nối Telegram",Content=TelegramSettings()});return tabs;
    }
    private void ExportEvents()
    {
        var save=new SaveFileDialog {Filter="CSV UTF-8|*.csv",FileName="admin-audit.csv"};if(save.ShowDialog(this)!=true)return;
        static string Cell(string value){if(value.TrimStart().Length>0&&"=+-@".Contains(value.TrimStart()[0]))value="'"+value;return "\""+value.Replace("\"","\"\"")+"\"";}
        var rows=new List<string>{"EventId,UTC,Actor,Event,Before,After,Outcome"};rows.AddRange(vm.Events.Select(e=>string.Join(',',new[]{e.Id.ToString(),e.At,e.Actor,e.Action,e.Before,e.After,e.Outcome}.Select(Cell))));File.WriteAllLines(save.FileName,rows,new UTF8Encoding(true));
    }
    private (Window,StackPanel) Dialog(string title)
    {
        var panel=new StackPanel {Margin=new Thickness(18)};var dialog=new Window {Title=title,Owner=this,Width=610,Height=680,MinHeight=400,Background=Background,Foreground=Foreground,WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=new ScrollViewer {Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};ConfigureDialogTheme(dialog);return(dialog,panel);
    }
    private bool Confirm(string text)=>MessageBox.Show(this,text,"Xác nhận",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes;
    private Button ActionButton(string title,Action action,bool allowWhileBusy=false){var b=new Button{Content=title,Margin=new Thickness(4),Padding=new Thickness(10,8,10,8)};b.Click+=(_,_)=>Run(action,allowWhileBusy);return b;}
    private static TextBlock Text(string text,int size=12)=>new(){Text=text,FontSize=size,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(4,7,4,7)};
    private static TextBox Input(string text="")=>new(){Text=text,Margin=new Thickness(4),Padding=new Thickness(8),MinWidth=100};
    private static TextBox Field(Panel parent,string label,string value=""){parent.Children.Add(Text(label));var input=Input(value);parent.Children.Add(input);return input;}
    private static CheckBox Toggle(Panel parent,string label,bool value){var toggle=new CheckBox {Content=label,IsChecked=value,Margin=new Thickness(4,8,4,8)};parent.Children.Add(toggle);return toggle;}
    private static SolidColorBrush Brush(string color)=>new((Color)ColorConverter.ConvertFromString(color));
    private static DataGrid Table()=>new(){AutoGenerateColumns=false,IsReadOnly=true,CanUserAddRows=false,EnableRowVirtualization=true,EnableColumnVirtualization=true,SelectionMode=DataGridSelectionMode.Single,Margin=new Thickness(4),ColumnWidth=new DataGridLength(1,DataGridLengthUnitType.Star),HeadersVisibility=DataGridHeadersVisibility.Column};
    private void Columns(DataGrid grid,params (string Title,string Property)[] fields)
    {
        foreach(var (title,property) in fields)
        {
            var binding=new Binding(property is "At" or "CreatedAt"?"OccurredAt":property=="Action"?"ActionText":property);
            if(property is "At" or "CreatedAt")binding.StringFormat="dd/MM HH:mm:ss";
            DataGridColumn column=property=="Status"?new DataGridTemplateColumn {Header=title,CellTemplate=(DataTemplate)FindResource("AdminStatusCell")}:new DataGridTextColumn {Header=title,Binding=binding,ElementStyle=(Style)FindResource("AdminCellText")};
            column.Width=new DataGridLength(property is "Name" or "Customer" or "Topic"?1.5:1,DataGridLengthUnitType.Star);grid.Columns.Add(column);
        }
    }
}
