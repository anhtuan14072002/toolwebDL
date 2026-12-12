using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using TelegramControl.Client;
using TelegramControl.Personal;

internal static class AdminChecks
{
    public static void Run(string directory, Action<bool,string> check)
    {
        var path=Path.Combine(directory,"admin-checks.db");
        using(var store=new AdminStore(path))
        {
            check(store.EmployeeCount()==0 && store.Alerts().Length==0 && store.Groups().Length==0,"Admin database starts empty without production seed");
            for(var i=0;i<125;i++)store.SaveEmployee(new AdminEmployee{Name=$"Nhân viên {i:000}",Username=$"user{i:000}",TelegramUserId=10000+i});
            check(store.EmployeeCount()==125 && store.Employees().Length==100 && store.Employees(page:2).Length==25,"125 employees paginate 100/25");
            var id=store.SaveEmployee(new AdminEmployee{Name="DƯƠNG",TelegramUserId=99,CanUseBot=true,CanChangeLimit=true});
            check(store.Employees("dương").Single().Id==id,"Vietnamese employee search ignores letter case");
            check(store.Employees("user124").Length==1,"employee search finds username beyond first page");
            check(store.CanChangeLimit(99) && !store.CanChangeLimit(999),"sensitive bot permission uses linked numeric User ID only");
            var before=store.Events().Length;
            try{store.SaveEmployee(new AdminEmployee{Name="Trùng ID",TelegramUserId=99});throw new Exception("Duplicate ID accepted");}catch(SqliteException){check(store.EmployeeCount()==126&&store.Events().Length==before,"duplicate Telegram ID rolls back employee and audit transaction");}
            try{store.SaveEmployee(new AdminEmployee{Name="Không ID",CanUseBot=true});throw new Exception("Unlinked permission accepted");}catch(ArgumentException){check(true,"cannot grant bot permission before numeric identity link");}
            var duong=store.Employees("DƯƠNG").Single();store.SaveEmployee(duong with{Active=false});check(!store.CanChangeLimit(99),"suspension revokes effective limit permission");store.SaveEmployee(duong);
            store.SaveGroup(new(-100123,"Nhóm A",true));store.SaveGroup(new(-100456,"Nhóm B",true));store.SaveGroup(new(-789,"Nhóm thường",false));
            store.SaveTopic(new(-100123,10,"DƯƠNG"));store.SaveTopic(new(-100123,20,"KIỀU"));store.SaveTopic(new(-100456,30,"HIẾU"));
            check(store.Topics(-100123).Length==2&&store.Topics(-100456).Single().TopicId==30,"topic queries are scoped to selected group");
            check(store.Topics(-789).Single().TopicId==0,"ordinary group uses whole-group destination instead of invented forum topic");
            try{store.SaveAssignment(new(id,-100123,30,"Balance",true));throw new Exception("Cross-group topic accepted");}catch(ArgumentException){check(true,"assignment rejects topic from a different group");}
            store.SaveAssignment(new(id,-100123,10,"Balance,Thủ công",true));
            store.SetTopicFollowed(-100123,10,true);
            var second=new AdminAssignment(id,-100123,20,"Balance",true);
            store.SaveAssignment(second);
            store.SaveAssignment(store.TopicManagers(-100123,20).Single().Assignment with {Enabled=false});
            check(store.TopicManagers(-100123,20).Count==0 && store.TopicManagers(-100123,10).Single().Assignment.EmployeeId==id,"removing a manager affects only the selected topic");
            check(!store.Employees("DƯƠNG",availableFor:store.Topics(-100123).Single(t=>t.TopicId==10)).Any(e=>e.Id==id) && store.Employees("DƯƠNG",availableFor:store.Topics(-100123).Single(t=>t.TopicId==20)).Any(e=>e.Id==id),"candidate search excludes only active assignments on selected topic");
            store.SetTopicFollowed(-100123,10,false);
            check(store.TopicManagers(-100123,10).Count==1 && store.TopicManagers(-100123,20).Count==0,"manager list follows selected topic even when unfollowed");
            check(store.TrackedTopics().Count==0 && store.Assignments(id).Single(a=>a.TopicId==10).Enabled,"unfollowing preserves manager assignment");
            store.SetTopicFollowed(-100123,10,true);
            check(store.TrackedTopics().Single() is {ChatId:-100123,TopicId:10},"tracked group lists its assigned topic");
            check(store.Assignments(id).Single(a=>a.TopicId==10).TopicId==10&&store.Employees("DƯƠNG").Single().Topic.Contains("Nhóm A"),"employee assignment persists group/topic and appears in compact list");
            var eventId=Guid.NewGuid().ToString();var alert=store.CreateDryRun(eventId,"Khách trùng tên","Xem trước",-100123,10);
            check(store.CreateDryRun(eventId,"Khách trùng tên","Xem trước",-100123,10)==alert&&store.Alerts().Length==1,"retrying dry-run with same Event ID never duplicates notification");
            try{store.CreateDryRun(eventId,"Khách khác","Nội dung khác",-100123,10);throw new Exception("Changed event accepted");}catch(ArgumentException){check(true,"idempotency rejects reuse for different payload");}
            check(store.Alerts().Single().Status=="dry-run"&&store.Alerts().Single().Balance==null,"preview never pretends to be sent or supplies fabricated balance");
            foreach(var role in new[]{"balance","activity","notifications"})store.SaveSheet(new SheetsSetup {Role=role,SpreadsheetId="https://docs.google.com/spreadsheets/d/"+role+"_sheet/edit",Worksheet="Tab "+role,CustomerIdColumn="ID",NameColumn="Tên",WatchColumn="Theo dõi",BalanceColumn="Số dư",LimitColumn="Hạn mức",EventIdColumn="Event ID",Enabled=true});
            check(store.Sheet("balance").SpreadsheetId=="balance_sheet"&&store.Sheet("activity").SpreadsheetId=="activity_sheet"&&store.Sheet("notifications").SpreadsheetId=="notifications_sheet","three independent Sheets roles normalize URL and retain separate destinations");
            try{store.SaveSheet(store.Sheet("balance") with{LimitColumn="Số dư"});throw new Exception("Duplicate mapping accepted");}catch(ArgumentException){check(store.Sheet("balance").LimitColumn=="Hạn mức","invalid column collision leaves existing mapping intact");}
            try{new SheetsSetup{SpreadsheetId="https://example.com/secrets"}.Normalize();throw new Exception("Foreign URL accepted");}catch(ArgumentException){check(true,"Sheets rejects external credential-trap URLs");}
            var audit=store.Events().First(e=>e.Action=="sheets.save");check(audit.Before.Contains("balance")||audit.After.Contains("sheet"),"configuration changes retain before/after audit");
            store.DeleteEmployee(id);check(!store.CanChangeLimit(99)&&store.EmployeeCount()==125&&!store.Assignments(id).Single(a=>a.TopicId==10).Enabled,"soft deletion preserves history while disabling permissions and assignments");
            check(store.OverviewCounts()==(125,4,1,0),"dashboard KPI counts come from all persisted rows rather than mock values or current page");
            var backup=Path.Combine(directory,"admin-backup.db");store.Backup(backup);using var restored=new AdminStore(backup);check(restored.EmployeeCount()==125&&restored.Alerts().Length==1,"SQLite online backup includes consistent local records");
        }
        using(var reopened=new AdminStore(path))check(reopened.EmployeeCount()==125&&reopened.Sheet("balance").Enabled,"Admin migration is restart-safe and preserves configuration");
        using(var db=new SqliteConnection("Data Source="+path))
        {
            db.Open();using var command=db.CreateCommand();command.CommandText="DELETE FROM AuditLog";
            try{command.ExecuteNonQuery();throw new Exception("Audit deletion accepted");}catch(SqliteException){check(true,"database trigger enforces append-only audit");}
        }
        using var vm=new AdminViewModel(Path.Combine(directory,"admin-viewmodel"));var token="123456789:"+new string('a',35);vm.SaveBot(token);
        check(vm.BotStatus.Contains("chưa kết nối")&&!System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(vm.Files.DirectoryPath,"notification-bot.bin"))).Contains(token),"Bot token is DPAPI protected and status never claims network connection");
        check(!string.Join(' ',vm.Store.Events().Select(e=>e.After)).Contains(token),"audit never contains Bot Token");
    }
    public static void Layout(string directory,Action<bool,string> check)
    {
        var now=DateTime.UtcNow;
        check(TelegramConnection.PresenceLabel(new TL.UserStatusOnline {expires=now.AddMinutes(1)},now)=="Online"
            && TelegramConnection.PresenceLabel(new TL.UserStatusOffline {was_online=now.AddMinutes(-1)},now)=="Offline"
            && TelegramConnection.PresenceLabel(new TL.UserStatusRecently(),now)=="Không thể xác minh"
            && TelegramConnection.PresenceLabel(new TL.UserStatusOnline {expires=now},now)=="Không thể xác minh"
            && TelegramConnection.PresenceLabel(null,now)=="Không thể xác minh","employee presence requires explicit unexpired Telegram status");
        var window=new AdminWindow(Path.Combine(directory,"admin-layout"),false){Left=-10000,Top=-10000,ShowInTaskbar=false};window.Show();
        var vm=(AdminViewModel)window.DataContext;
        check(!Descendants<Button>(window).Any(b=>b.IsVisible&&(b.Content as string is "Đăng nhập Telegram (QR)" or "Tài khoản Telegram" or "Thiết lập kết nối  →")),"Telegram account actions are absent from the header and overview");
        var liveRow=new AdminEmployee {TelegramUserId=123};
        vm.Employees.Add(liveRow);
        var applyPresence=typeof(AdminWindow).GetMethod("ApplyPresence",BindingFlags.NonPublic|BindingFlags.Instance)!;
        applyPresence.Invoke(window,[new TL.UpdateUserStatus {user_id=123,status=new TL.UserStatusOnline {expires=now.AddMinutes(1)}}]);
        check(liveRow.Status=="Online","Telegram online update changes employee row without polling");
        applyPresence.Invoke(window,[new TL.UpdateUserStatus {user_id=123,status=new TL.UserStatusOffline {was_online=now}}]);
        check(liveRow.Status=="Offline","Telegram offline update changes employee row without polling");
        vm.Employees.Remove(liveRow);
        var themeButton=(Button)typeof(AdminWindow).GetField("themeButton",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(window)!;
        check(themeButton.BorderThickness==new Thickness(0)&&Equals(themeButton.Content,"☀")&&System.Windows.Automation.AutomationProperties.GetName(themeButton)=="Chuyển sang giao diện tối","new Admin shows an accessible sun button in light theme");
        themeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(Equals(themeButton.Content,"☾")&&System.Windows.Automation.AutomationProperties.GetName(themeButton)=="Chuyển sang giao diện sáng","pressing the sun switches to dark theme and shows a moon");
        vm.Store.SaveGroup(new(-100123,"Nhóm test A",true));vm.Store.SaveGroup(new(-100456,"Nhóm test B",true));
        vm.Store.SaveTopic(new(-100123,10,"Topic DƯƠNG"));vm.Store.SaveTopic(new(-100456,20,"Topic KIỀU"));
        vm.Store.SetTopicFollowed(-100456,20,true);
        for(var i=0;i<25;i++)vm.Store.SaveEmployee(new AdminEmployee{Name="Nhân viên kiểm tra "+i});
        for(var i=0;i<26;i++)
        {
            var customer=i==0?"Khách âm":"Khách kiểm tra "+i;
            var content=$"🔴 SỐ DƯ KHÁCH HÀNG ĐANG BỊ ÂM\nKhách: {customer}\nNguồn: Dương\nSố dư: -12.34\nLimit: 50\nhttps://docs.google.com/spreadsheets/d/example/edit#gid=0\nHàng: {i+3}\n24/11/2026 00:00:00";
            vm.Store.RecordBalanceDelivery(Guid.NewGuid().ToString(),customer,content,-100123,10,"sent");
        }
        vm.Refresh();
        var nav=typeof(AdminWindow).GetMethod("Navigate",BindingFlags.NonPublic|BindingFlags.Instance)!;
        var busy=typeof(AdminWindow).GetField("networkBusy",BindingFlags.NonPublic|BindingFlags.Instance)!;
        var existingEmployee=vm.Employees.First();
        busy.SetValue(window,true);
        try{Descendants<Button>(window).Single(b=>Equals(b.Content,"Nhật ký & Cài đặt")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
        finally{busy.SetValue(window,false);vm.RefreshConnections();}
        Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        check(Descendants<TabControl>(window).Any()&&ReferenceEquals(existingEmployee,vm.Employees.First()),"sidebar switches tabs during network activity and reuses loaded rows");
        nav.Invoke(window,[1]);Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        var editGrid=Descendants<DataGrid>(window).Single(grid=>grid.IsVisible);
        busy.SetValue(window,true);
        try
        {
            vm.EmployeePage=2;
            Descendants<Button>(window).Single(b=>Equals(b.Content,"⌕  Tìm nhân viên")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(vm.EmployeePage==1,"employee search resets the page during network activity");
        }
        finally{busy.SetValue(window,false);vm.RefreshConnections();}
        editGrid.SelectedIndex=0;
        var employee=(AdminEmployee)editGrid.SelectedItem;
        busy.SetValue(window,true);
        var observation=Dispatcher.CurrentDispatcher.InvokeAsync(()=>
        {
            var popup=window.OwnedWindows.Cast<Window>().Single(w=>w.IsVisible&&w.Title=="Sửa nhân viên");
            try
            {
                Descendants<TextBox>(popup).First().Text=employee.Name+" changed";
                Descendants<Button>(popup).Single(b=>Equals(b.Content,"Lưu")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                check(popup.IsVisible&&vm.Store.Employees(employee.Name).Any(e=>e.Id==employee.Id&&e.Name==employee.Name)
                    &&Descendants<TextBlock>(popup).Any(t=>t.Text.Contains("bấm Lưu lại")),"employee edit opens while syncing and preserves the draft when save is blocked");
            }
            finally{popup.Close();}
        },DispatcherPriority.ApplicationIdle);
        try
        {
            editGrid.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0,System.Windows.Input.MouseButton.Left)
                {RoutedEvent=Control.MouseDoubleClickEvent});
            observation.Wait();
        }
        finally{busy.SetValue(window,false);vm.RefreshConnections();}
        nav.Invoke(window,[5]);Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        var connectionTab=Descendants<TabControl>(window).Single().Items.Cast<TabItem>().Single(t=>Equals(t.Header,"Kết nối Telegram"));
        connectionTab.IsSelected=true;Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        var readerConnect=Descendants<Button>(window).Single(b=>Equals(b.Content,"Kết nối Telegram (QR)"));
        var botConnect=Descendants<Button>(window).Single(b=>Equals(b.Content,"Kết nối Bot"));
        var saveToken=Descendants<Button>(window).Single(b=>Equals(b.Content,"Lưu Token"));
        var tokenInput=Descendants<PasswordBox>(window).Single();
        check(readerConnect.IsVisible&&!botConnect.IsVisible&&!saveToken.IsVisible,"Telegram Settings shows Reader connect and hides Bot actions until configured");
        tokenInput.Password="synthetic";
        check(saveToken.IsVisible&&!botConnect.IsVisible,"typing a Bot token reveals Save before the Bot can connect");
        tokenInput.Clear();
        check(AdminWindow.TabNames.SequenceEqual(new[]{"Tổng quan","Nhân viên","Cảnh báo Balance","Bot Telegram","Google Sheets","Nhật ký & Cài đặt"}),"Admin exposes exactly the six approved tabs");
        for(var i=0;i<6;i++)
        {
            nav.Invoke(window,[i]);Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
            if(i==1)
            {
                var employeeGrid=(DataGrid)typeof(AdminWindow).GetField("employeeGrid",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(window)!;
                employeeGrid.SelectedIndex=0;Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
                var details=(StackPanel)typeof(AdminWindow).GetField("employeeDetails",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(window)!;
                check(Descendants<TextBlock>(details).Any(t=>t.Text==((AdminEmployee)employeeGrid.SelectedItem).Name),"employee detail panel reflects selected real record");
            }
            if(i==2)
            {
                var balance=Descendants<DataGrid>((DependencyObject)window.Content).Single(grid=>grid.IsVisible);
                var nextBalancePage=Descendants<Button>((DependencyObject)window.Content).Single(button=>button.IsVisible&&Equals(button.Content,"Trang sau"));
                var search=Descendants<TextBox>((DependencyObject)window.Content).Single(box=>box.IsVisible&&System.Windows.Automation.AutomationProperties.GetName(box)=="Tên khách hàng");
                var firstPage=balance.Items.Count;
                nextBalancePage.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var secondPage=balance.Items.Count;
                search.Text="Khách âm";
                var row=balance.Items[0];
                check(firstPage==25&&secondPage==1&&balance.Items.Count==1
                    &&Equals(row.GetType().GetProperty("Balance")!.GetValue(row),-12.34m)
                    &&Equals(row.GetType().GetProperty("Source")!.GetValue(row),"Dương"),"Balance WPF pages and searches historical Telegram deliveries with parsed amounts and sources");
                search.Clear();
            }
            var root=(FrameworkElement)window.Content;root.Measure(new Size(1240,850));root.Arrange(new Rect(0,0,1240,850));root.UpdateLayout();
            var image=new RenderTargetBitmap(1240,850,96,96,PixelFormats.Pbgra32);image.Render(root);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));using var output=File.Create(Path.Combine(directory,$"admin-v3-tab-{i}.png"));png.Save(output);
            check(root.ActualWidth>0&&window.Title.Contains("Admin"),"Admin WPF tab renders "+AdminWindow.TabNames[i]);
        }
        nav.Invoke(window,[3]);
        Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        check(Descendants<ListBox>(window).Any(box=>System.Windows.Automation.AutomationProperties.GetName(box)=="Chọn nhân viên gán Topic")
            &&!Descendants<ComboBox>(window).Any(box=>box.IsVisible),"Bot Telegram opens on employee assignment");
        Descendants<Button>(window).Single(button=>Equals(button.Content,"Quản lý nhóm / Topic")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        var groups=(ComboBox)typeof(AdminWindow).GetField("groups",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(window)!;
        var topics=(ListBox)typeof(AdminWindow).GetField("topics",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(window)!;
        groups.SelectedIndex=0;check(topics.Items.Count==1&&((AdminTopic)topics.Items[0]).ChatId==((AdminGroup)groups.SelectedItem).ChatId,"selecting group updates visible Topic list through actual UI event");
        groups.SelectedIndex=1;check(topics.Items.Count==1&&((AdminTopic)topics.Items[0]).TopicId==20&&topics.SelectedItem==null,"switching group clears stale Topic selection");
        window.UpdateLayout();window.Activate();
        Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        var groupEditor=(TextBox)groups.Template.FindName("PART_EditableTextBox",groups);
        groupEditor.Focus();groupEditor.Text=" TEST A ";
        check(groups.IsDropDownOpen && groups.Items.Count==1 && ((AdminGroup)groups.Items[0]).ChatId==-100123,$"typing in the group picker filters by partial name (focus: {groupEditor.IsKeyboardFocusWithin}, rows: {groups.Items.Count}, text: {groupEditor.Text})");
        groups.SelectedIndex=0;groups.IsDropDownOpen=false;
        check(groups.Items.Count==2 && groups.Text=="Nhóm test A","choosing a filtered group restores the full list and displays its name");
        groups.SelectedIndex=1;
        var topicSearch=Descendants<TextBox>(window).Single(box=>System.Windows.Automation.AutomationProperties.GetName(box)=="Tìm Topic theo tên");
        topicSearch.Text=" missing ";check(topics.Items.Count==0,"topic search hides non-matching names");
        topicSearch.Text=" kiều ";check(topics.Items.Cast<AdminTopic>().Single().TopicId==20,"pasted topic text matches a partial name regardless of case and outer spaces");
        topicSearch.Clear();
        var employees=(ComboBox)typeof(AdminWindow).GetField("assignees",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(window)!;
        check(topics.ItemTemplate!=null && employees.IsEditable,"topics have custom rows and employee picker accepts search");
        topics.SelectedIndex=0;employees.SelectedIndex=0;check(employees.SelectedItem is AdminEmployee,"employee dropdown supports picking a manager");
        employees.SelectedIndex=-1;employees.IsDropDownOpen=true;
        Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        var person=(AdminEmployee)employees.Items[0];
        var candidate=(ComboBoxItem)employees.ItemContainerGenerator.ContainerFromIndex(0);
        Descendants<Button>(candidate).Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        check(employees.IsDropDownOpen && !employees.Items.Cast<AdminEmployee>().Any(e=>e.Id==person.Id) &&
            Descendants<Button>(window).Any(b=>b.IsVisible && b.ToolTip as string=="Quyền của "+person.Name),"add keeps picker open and moves employee to manager list");
        var next=(AdminEmployee)employees.Items[0];
        var nextRow=(ComboBoxItem)employees.ItemContainerGenerator.ContainerFromIndex(0);
        Descendants<Button>(nextRow).Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        var summary=Descendants<ComboBox>(window).Single(box=>Equals(box.Tag,-100456L));
        var names=Descendants<TextBlock>((Grid)summary.Parent).Single(text=>text.Text.Contains(person.Name) && text.Text.Contains(next.Name));
        check(Equals(summary.SelectedValue,20) && names.IsVisible,"both consecutive additions appear in the tracked topic summary");
        employees.IsDropDownOpen=false;
        var eye=Descendants<Button>(window).Single(b=>b.ToolTip as string=="Ẩn bảng Topic và nhân viên quản lý");
        var selectedTopic=topics.SelectedItem;
        eye.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(!topics.IsVisible && !employees.IsVisible && summary.IsVisible && groups.IsVisible,"eye hides only the two detail panels");
        eye.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(topics.IsVisible && employees.IsVisible && Equals(topics.SelectedItem,selectedTopic),"eye restores panels with topic selection");
        var summaryRow=(Grid)summary.Parent;
        window.Width=1560;window.UpdateLayout();var wide=summaryRow.ActualWidth;
        window.Width=1080;window.UpdateLayout();
        check(wide>960 && summaryRow.ActualWidth<wide-300,"tracked table grows and shrinks with window");
        var admin=next with {Name="ZZ Admin",TelegramUserId=987654321};
        vm.Store.SaveEmployee(admin);
        vm.ReaderFiles.WriteJson("settings.bin",new PersonalSettings {AccountId=admin.TelegramUserId.Value});
        vm.Store.SetTopicFollowed(-100456,20,false);
        var employeeCount=vm.Store.EmployeeCount();
        var addAdmin=Descendants<Button>(window).Single(b=>b.Content as string=="Thêm chính tôi (Telegram Admin)");
        addAdmin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(vm.Store.EmployeeCount()==employeeCount &&
            vm.Store.TrackedTopics().Any(t=>t.ChatId==-100456&&t.TopicId==20&&t.Employee==admin.Name) &&
            Descendants<Button>(window).First(b=>b.ToolTip is string label&&label.StartsWith("Quyền của ")).ToolTip as string=="Quyền của "+admin.Name,
            "Admin self-assignment reuses the linked Telegram ID and puts Admin first in the topic manager list");
        window.Width=1240;
        nav.Invoke(window,[4]);
        Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        void UseSettingsPopup(string title,Action<Window> verify,string? windowTitle=null)
        {
            var action=Descendants<Button>(window).Single(b=>b.Content as string==title);
            var observation=Dispatcher.CurrentDispatcher.InvokeAsync(()=>
            {
                var popup=window.OwnedWindows.Cast<Window>().Single(w=>w.IsVisible&&w.Title==(windowTitle??title));
                try{verify(popup);}
                finally{popup.Close();}
            },DispatcherPriority.ApplicationIdle);
            action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            observation.Task.GetAwaiter().GetResult();
        }
        var sheetSettings=Descendants<Button>(window).Single(b=>b.Content as string=="Cài đặt link Google Sheets");
        var linkStatus=((DockPanel)sheetSettings.Parent).Children.OfType<TextBlock>().Single();
        check(!Descendants<TextBox>(window).Any()&&!Descendants<DataGrid>(window).Any()&&linkStatus.Text=="Chưa lưu đủ link","Sheets keeps only actions and their statuses on the main tab");
        TextBox tab=null!;
        UseSettingsPopup("Cài đặt link Google Sheets",popup=>
        {
            var sheetInputs=Descendants<TextBox>(popup).Where(t=>System.Windows.Automation.AutomationProperties.GetName(t).StartsWith("Link bảng",StringComparison.Ordinal)).ToArray();
            check(sheetInputs.Length==3&&!Descendants<TabControl>(popup).Any()&&popup.Owner==window,"link settings open in an owned popup");
            check(!Descendants<ComboBox>(popup).Any(c=>System.Windows.Automation.AutomationProperties.GetName(c)=="Cách kết nối Google Sheets")&&!Descendants<Button>(popup).Any(b=>b.Content as string=="Kết nối Google"),"Sheets has only Apps Script and no Google login/provider selector");
            for(var i=0;i<sheetInputs.Length;i++)sheetInputs[i].Text=$"https://docs.google.com/spreadsheets/d/sheet_{i}/edit#gid={i+10}";
            var save=Descendants<Button>(popup).Single(b=>b.Content as string=="Lưu các link");
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(vm.Store.Sheet("balance").WorksheetId==10&&vm.Store.Sheet("activity").WorksheetId==11&&vm.Store.Sheet("notifications").WorksheetId==12&&linkStatus.Text=="Đã lưu · Balance trực tiếp","saving links in the popup updates the main tab status");
            Descendants<Button>(popup).Single(b=>b.Content as string=="+ Thêm Balance").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var extra=Descendants<TextBox>(popup).Single(t=>System.Windows.Automation.AutomationProperties.GetName(t)=="Link bảng Balance bổ sung");extra.Text="https://docs.google.com/spreadsheets/d/extra_balance/edit#gid=99";
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(vm.Files.ReadJson<string[]>("balance-links.bin") is {Length:1} links&&links[0].Contains("extra_balance"),"popup saves an extra Balance while keeping common log targets");
            tab=sheetInputs[0];
        });
        var syncButton=Descendants<Button>(window).Single(b=>b.Content as string=="Kiểm tra / Đồng bộ");
        var syncStatus=((DockPanel)syncButton.Parent).Children.OfType<TextBlock>().Single();
        try{((Task)typeof(AdminWindow).GetMethod("SyncSheets",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(window,null)!).GetAwaiter().GetResult();throw new Exception("Missing Apps Script setup ignored");}catch(InvalidOperationException ex){check(ex.Message.Contains("Apps Script")&&!ex.Message.Contains("cấu hình ứng dụng Google")&&syncStatus.Text==$"Lỗi · {ex.Message}","Sheets shows the error reason directly next to the sync button");}
        UseSettingsPopup("Cài đặt link Google Sheets",popup=>
        {
            var registryToggle=Descendants<CheckBox>(popup).Single(c=>c.Content as string=="Lấy danh sách Balance từ BOT-CONTROL");registryToggle.IsChecked=true;
            var registryInput=Descendants<TextBox>(popup).Single(t=>System.Windows.Automation.AutomationProperties.GetName(t)=="Link BOT-CONTROL");registryInput.Text="https://docs.google.com/spreadsheets/d/control/edit#gid=99";
            Descendants<Button>(popup).Single(b=>b.Content as string=="Lưu các link").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(vm.Files.ReadJson<bool>("sheets-registry-enabled.bin")&&vm.Files.ReadJson<string>("sheets-registry.bin")!.EndsWith("#gid=99")&&!tab.IsVisible,"reopened popup saves registry mode and hides manual Balance inputs");
            check(tab.Background is SolidColorBrush background&&background.Color.R<60,"popup inputs use the current dark theme");
        });
        foreach(var title in new[]{"Cài đặt Apps Script","Cài đặt cảnh báo Balance","Cài đặt lịch tự động"})
            UseSettingsPopup(title,popup=>check(Descendants<Button>(popup).Any(b=>b.IsCancel&&Equals(b.Content,"Đóng")),title+" opens in a closable popup"));
        var selected=employees.SelectedItem;
        themeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        UseSettingsPopup("Cài đặt link Google Sheets",_=>check(tab.Background is SolidColorBrush light&&light.Color.R>230&&employees.SelectedItem==selected,"reopened popup uses the light theme without losing selection"));
        check(!vm.Files.ReadJson<bool>("appearance.bin"),"light theme preference is saved outside account/session settings");
        for(var i=0;i<6;i++)
        {
            nav.Invoke(window,[i]);Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
            var root=(FrameworkElement)window.Content;root.Measure(new Size(1240,850));root.Arrange(new Rect(0,0,1240,850));root.UpdateLayout();
            var bitmap=new RenderTargetBitmap(1240,850,96,96,PixelFormats.Pbgra32);bitmap.Render(root);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var file=File.Create(Path.Combine(directory,$"admin-light-tab-{i}.png"));encoder.Save(file);
        }
        themeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));nav.Invoke(window,[4]);Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        check(vm.Files.ReadJson<bool>("appearance.bin"),"dark theme preference persists on the Sheets tab");
        window.Width=1000;window.Height=680;Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);check(window.ActualWidth>=1000,"Admin supports minimum window size without card-only employee layout");
        vm.Store.SaveTopic(new(-100123,11,"Topic gán hàng loạt"));
        vm.Store.SaveAssignment(new(admin.Id,-100123,10,"Lỗi",true));
        nav.Invoke(window,[3]);
        Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        var staff=Descendants<ListBox>(window).Single(box=>System.Windows.Automation.AutomationProperties.GetName(box)=="Chọn nhân viên gán Topic");
        staff.SelectedItem=staff.Items.Cast<AdminEmployee>().Single(e=>e.Id==admin.Id);
        Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        UseSettingsPopup("Gán nhóm / Topic",popup=>
        {
            var groupList=Descendants<ListBox>(popup).Single(list=>System.Windows.Automation.AutomationProperties.GetName(list)=="Nhóm Telegram");
            var group=groupList.Items.Cast<ListBoxItem>().Single(row=>System.Windows.Automation.AutomationProperties.GetName(row)=="Nhóm test A");
            var groupBox=((DockPanel)group.Content).Children.OfType<CheckBox>().Single();
            groupList.SelectedItem=group;popup.UpdateLayout();
            var dropdown=Descendants<Expander>(popup).Single();
            var opensBesideGroup=dropdown.IsExpanded&&Grid.GetColumn(dropdown)==1&&Equals(dropdown.Header,"Nhóm test A");
            var initialHeight=groupList.ActualHeight;
            var initialWidth=dropdown.ActualWidth;
            popup.Width=popup.MinWidth;popup.Height=popup.MinHeight;
            Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
            var shrank=groupList.ActualHeight<initialHeight&&dropdown.ActualWidth<initialWidth;
            popup.Width=900;popup.Height=740;
            Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
            var grew=groupList.ActualHeight>initialHeight&&dropdown.ActualWidth>initialWidth;
            var boxes=Descendants<CheckBox>(dropdown).ToArray();
            var all=boxes.Single(box=>Equals(box.Content,"Chọn tất cả Topic"));
            var partial=groupBox.IsChecked==null&&all.IsChecked==null;
            all.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var allChecked=boxes.All(box=>box.IsChecked==true)&&groupBox.IsChecked==true;
            groupBox.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var cleared=boxes.All(box=>box.IsChecked==false);
            all.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            groupList.SelectedIndex=1;groupList.SelectedItem=group;
            var retained=boxes.All(box=>box.IsChecked==true);
            Descendants<Button>(popup).Single(button=>Equals(button.Content,"Lưu gán Topic")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var assignments=vm.Store.Assignments(admin.Id);
            check(opensBesideGroup&&shrank&&grew&&partial&&allChecked&&cleared&&retained&&assignments.Any(a=>a is {ChatId:-100123,TopicId:11,Enabled:true})
                &&assignments.Any(a=>a is {ChatId:-100123,TopicId:10,Enabled:true,NotificationTypes:"Lỗi"})
                &&assignments.Any(a=>a is {ChatId:-100456,TopicId:20,Enabled:true}),"employee topic dropdown resizes beside its group and saves retained checkbox selections");
        },"Gán nhóm / Topic · "+admin.Name);
        window.Close();
        var reopened=new AdminWindow(Path.Combine(directory,"admin-layout"),false){Left=-10000,Top=-10000,ShowInTaskbar=false};reopened.Show();
        check(Equals(((Button)typeof(AdminWindow).GetField("themeButton",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(reopened)!).Content,"☾"),"reopening Admin restores the selected dark theme and moon icon");
        check(((AdminViewModel)reopened.DataContext).Files.ReadJson<string[]>("balance-links.bin") is {Length:1}&&((AdminViewModel)reopened.DataContext).Store.Sheet("balance").WorksheetId==10,"reopening preserves extra Balance and common log links");
        nav.Invoke(reopened,[4]);Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        var scriptRoot=(FrameworkElement)reopened.Content;scriptRoot.Measure(new Size(1240,850));scriptRoot.Arrange(new Rect(0,0,1240,850));scriptRoot.UpdateLayout();
        var scriptImage=new RenderTargetBitmap(1240,850,96,96,PixelFormats.Pbgra32);scriptImage.Render(scriptRoot);var scriptPng=new PngBitmapEncoder();scriptPng.Frames.Add(BitmapFrame.Create(scriptImage));using(var scriptOutput=File.Create(Path.Combine(directory,"admin-sheets-apps-script.png")))scriptPng.Save(scriptOutput);
        reopened.Close();
    }
    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T:DependencyObject
    {
        for(var i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){var child=VisualTreeHelper.GetChild(parent,i);if(child is T item)yield return item;foreach(var nested in Descendants<T>(child))yield return nested;}
    }
}
