using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using TelegramControl.Personal;

namespace TelegramControl.Client;

public sealed partial class AdminWindow
{
    private readonly Dictionary<string,TextBox> sheetLinks=[];
    private readonly DispatcherTimer sheetsTimer=new(){Interval=TimeSpan.FromMinutes(1)};
    private readonly List<TextBox> extraBalanceLinks=[];
    private readonly StackPanel balanceLinksPanel=new();
    private readonly StackPanel manualBalancePanel=new();
    private TextBox registryLink=null!;
    private CheckBox useRegistry=null!;
    private string? sheetSyncStatus,sheetReportStatus,sheetBalanceStatus,sheetBridgeStatus;
    private Action? refreshSheetStatuses;
    private UIElement Sheets()
    {
        var panel=new StackPanel{Margin=new Thickness(14)};
        TextBlock Row(Button button)
        {
            var row=new DockPanel();
            button.Width=219;DockPanel.SetDock(button,Dock.Left);row.Children.Add(button);
            var status=Text("");status.VerticalAlignment=VerticalAlignment.Center;status.Margin=new Thickness(12,4,4,4);
            row.Children.Add(status);panel.Children.Add(row);
            return status;
        }
        TextBlock Settings(string title,FrameworkElement content)
        {
            var button=new Button {Content=title,Margin=new Thickness(4),Padding=new Thickness(10,8,10,8)};
            button.Click+=(_,_)=>
            {
                var (dialog,body)=Dialog(title);
                dialog.MinHeight=0;dialog.MaxHeight=SystemParameters.WorkArea.Height*0.85;
                dialog.SizeToContent=SizeToContent.Height;dialog.ShowInTaskbar=false;
                body.Children.Add(content);
                body.Children.Add(new Button {Style=(Style)dialog.FindResource("AdminQuietButton"),Content="Đóng",IsCancel=true,HorizontalAlignment=HorizontalAlignment.Right,MinWidth=90,MinHeight=32,Margin=new Thickness(4,10,4,4)});
                try{dialog.ShowDialog();}
                finally{body.Children.Remove(content);}
            };
            return Row(button);
        }
        var links=new StackPanel{Margin=new Thickness(12,0,4,8)};
        var linksStatus=Settings("Cài đặt link Google Sheets",links);
        var bridgeStatus=Settings("Cài đặt Apps Script",BridgeSetup());
        var monitorPanel=new StackPanel{Margin=new Thickness(12,0,4,8)};
        var balanceStatus=Settings("Cài đặt cảnh báo Balance",monitorPanel);
        var monitorSettings=vm.Files.ReadJson<BalanceMonitorSettings>("balance-monitor.bin")??new(false,0);
        var monitorEnabled=Toggle(monitorPanel,"Bật thông báo Balance khi app mở",monitorSettings.Enabled);
        var monitorChat=Field(monitorPanel,"Chat ID nhóm nhận Balance",monitorSettings.ChatId==0?"":monitorSettings.ChatId.ToString());
        monitorPanel.Children.Add(Text("Gửi cảnh báo vào Topic của nguồn và global_balance. Chưa ACK: nhắc sau 2 phút hai lần, sau đó mỗi 2 giờ. Đã ACK: nhắc mỗi 2 giờ."));
        monitorPanel.Children.Add(ActionButton("Lưu thông báo Balance",()=>
        {
            if(!long.TryParse(monitorChat.Text,out var chatId)||chatId>=0)throw new ArgumentException("Nhập Chat ID âm của nhóm nhận Balance.");
            if(monitorEnabled.IsChecked==true&&useRegistry.IsChecked!=true)throw new ArgumentException("Bật nguồn BOT-CONTROL và lưu link trước khi bật thông báo Balance.");
            vm.Files.WriteJson("balance-monitor.bin",new BalanceMonitorSettings(monitorEnabled.IsChecked==true,chatId));
            sheetBalanceStatus=null;
            UpdateSheetsTimer();
            vm.SetStatus("Đã lưu cài đặt cảnh báo Balance.");
        }));
        useRegistry=Toggle(links,"Lấy danh sách Balance từ BOT-CONTROL",vm.Files.ReadJson<bool>("sheets-registry-enabled.bin"));
        var registryPanel=new StackPanel();registryLink=Field(registryPanel,"Link BOT-CONTROL · tab LinkSheet",vm.Files.ReadJson<string>("sheets-registry.bin")??"");
        System.Windows.Automation.AutomationProperties.SetName(registryLink,"Link BOT-CONTROL");links.Children.Add(registryPanel);links.Children.Add(manualBalancePanel);
        void ShowSource(){registryPanel.Visibility=useRegistry.IsChecked==true?Visibility.Visible:Visibility.Collapsed;manualBalancePanel.Visibility=useRegistry.IsChecked==true?Visibility.Collapsed:Visibility.Visible;}
        useRegistry.Checked+=(_,_)=>ShowSource();useRegistry.Unchecked+=(_,_)=>ShowSource();ShowSource();
        foreach(var (role,label) in new[]{("balance","Link bảng Balance"),("activity","Link bảng Log hoạt động"),("notifications","Link bảng Lưu thông báo")})
        {
            var setup=vm.Store.Sheet(role);sheetLinks[role]=Field(role=="balance"?manualBalancePanel:links,label,setup.Url);
            System.Windows.Automation.AutomationProperties.SetName(sheetLinks[role],label);
            if(role=="balance"){manualBalancePanel.Children.Add(balanceLinksPanel);manualBalancePanel.Children.Add(ActionButton("+ Thêm Balance",()=>AddBalanceLink(""),allowWhileBusy:true));}
        }
        foreach(var link in vm.Files.ReadJson<string[]>("balance-links.bin")??[])AddBalanceLink(link);
        links.Children.Add(ActionButton("Lưu các link",SaveSheetLinks));
        var schedulePanel=new StackPanel{Margin=new Thickness(12,0,4,8)};
        var scheduleStatus=Settings("Cài đặt lịch tự động",schedulePanel);
        var scheduled=Toggle(schedulePanel,"Gửi báo cáo vào global_balance lúc phút 05, 20, 35, 50",SpendScheduleEnabled(monitorSettings));
        scheduled.Checked+=(_,_)=>{vm.Files.WriteJson("spend-report-auto.bin",true);UpdateSheetsTimer();};
        scheduled.Unchecked+=(_,_)=>{vm.Files.WriteJson("spend-report-auto.bin",false);UpdateSheetsTimer();};
        var automatic=Toggle(schedulePanel,"Đồng bộ mỗi phút khi app mở",vm.Files.ReadJson<bool>("sheets-auto.bin"));
        automatic.Checked+=(_,_)=>{vm.Files.WriteJson("sheets-auto.bin",true);UpdateSheetsTimer();};
        automatic.Unchecked+=(_,_)=>{vm.Files.WriteJson("sheets-auto.bin",false);UpdateSheetsTimer();};
        var syncStatus=Row(NetworkButton("Kiểm tra / Đồng bộ",SyncSheets));
        var reportStatus=Row(NetworkButton("Gửi báo cáo chi tiêu",()=>ReadSheets(sendSpendReport:true)));
        refreshSheetStatuses=()=>
        {
            var monitor=vm.Files.ReadJson<BalanceMonitorSettings>("balance-monitor.bin");
            var registry=vm.Files.ReadJson<bool>("sheets-registry-enabled.bin");
            var sourceReady=registry?!string.IsNullOrWhiteSpace(vm.Files.ReadJson<string>("sheets-registry.bin")):vm.Store.Sheet("balance").Enabled;
            var linksReady=sourceReady&&vm.Store.Sheet("activity").Enabled&&vm.Store.Sheet("notifications").Enabled;
            var bridgeReady=vm.SheetsBridge.Configured;
            var syncAuto=vm.Files.ReadJson<bool>("sheets-auto.bin");
            var reportAuto=SpendScheduleEnabled(monitor);
            SetSheetRowStatus(linksStatus,linksReady?(registry?"Đã lưu · BOT-CONTROL":"Đã lưu · Balance trực tiếp"):"Chưa lưu đủ link");
            SetSheetRowStatus(bridgeStatus,bridgeReady?sheetBridgeStatus??"Đã lưu · chờ kiểm tra":"Chưa thiết lập");
            SetSheetRowStatus(balanceStatus,monitor is not {ChatId:<0}?"Chưa thiết lập":!monitor.Enabled?"Đã lưu · đang tắt":
                !registry||!linksReady||!bridgeReady?"Đã bật · thiếu cấu hình Sheets/BOT-CONTROL":sheetBalanceStatus??"Đã bật · chờ lần kiểm tra");
            SetSheetRowStatus(scheduleStatus,$"Đồng bộ {(syncAuto?"bật":"tắt")} · Báo cáo {(reportAuto?"bật":"tắt")}");
            SetSheetRowStatus(syncStatus,sheetSyncStatus??(linksReady&&bridgeReady?"Chờ đồng bộ":"Chưa đủ cấu hình"));
            SetSheetRowStatus(reportStatus,sheetReportStatus??(registry&&linksReady&&bridgeReady&&monitor is {ChatId:<0}?"Sẵn sàng · global_balance":"Chưa đủ cấu hình"));
        };
        sheetsTimer.Tick+=async(_,_)=>await CheckSheetsTimer();
        Loaded+=(_,_)=>UpdateSheetsTimer();Closed+=(_,_)=>sheetsTimer.Stop();
        refreshSheetStatuses();
        return new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    }
    private static void SetSheetRowStatus(TextBlock label,string status)
    {
        label.Text=status;
        label.SetResourceReference(TextBlock.ForegroundProperty,status.StartsWith("Lỗi",StringComparison.Ordinal)||status.Contains("thiếu",StringComparison.Ordinal)?
            "WarningText":status.StartsWith("Đã",StringComparison.Ordinal)||status.StartsWith("Đang",StringComparison.Ordinal)?"SuccessText":"Muted");
    }
    private bool SpendScheduleEnabled(BalanceMonitorSettings? monitor)
        =>vm.Files.ReadJson<bool?>("spend-report-auto.bin")??(monitor is {Enabled:true,ChatId:<0}&&vm.Files.ReadJson<bool>("sheets-registry-enabled.bin"));

    private void UpdateSheetsTimer()
    {
        var monitor=vm.Files.ReadJson<BalanceMonitorSettings>("balance-monitor.bin");
        sheetsTimer.IsEnabled=monitor is {Enabled:true}||vm.Files.ReadJson<bool>("sheets-auto.bin")||SpendScheduleEnabled(monitor);
        refreshSheetStatuses?.Invoke();
    }

    private static string SpendAttemptFile(long chatId)=>$"spend-report-attempt-{chatId}.bin";
    private sealed record SpendAttempt(DateTimeOffset Slot,int? MessageId=null);

    private async Task CheckSheetsTimer()
    {
        if(networkBusy||!vm.SheetsBridge.Configured)return;
        var monitor=vm.Files.ReadJson<BalanceMonitorSettings>("balance-monitor.bin");
        if(monitor is {ChatId:<0}&&SpendScheduleEnabled(monitor)&&vm.Files.ReadJson<bool>("sheets-registry-enabled.bin"))
        {
            var lastAttempt=vm.Files.ReadJson<SpendAttempt>(SpendAttemptFile(monitor.ChatId));
            if(SpendReport.PendingSlot(DateTimeOffset.UtcNow,lastAttempt?.Slot) is {} slot)
                await RunNetwork(()=>ReadSheets(sendSpendReport:true,scheduledSlot:slot),false);
        }
        if(sheetsTimer.IsEnabled&&(monitor is {Enabled:true}||vm.Files.ReadJson<bool>("sheets-auto.bin")))
            await RunNetwork(SyncSheets,false);
    }
    private StackPanel BridgeSetup()
    {
        var panel=new StackPanel{Margin=new Thickness(8)};
        panel.Children.Add(Text("Chủ tool tạo Apps Script riêng, thêm dịch vụ Google Sheets API, chạy configureBridge rồi triển khai Web app (Execute as Me, Anyone). Không sửa project bot Balance."));
        panel.Children.Add(ActionButton("Sao chép mã Apps Script",()=>{Clipboard.SetText(BuildBridgeScript(ReadSheetLinks()));vm.SetStatus("Đã sao chép mã Apps Script.");},allowWhileBusy:true));
        var url=Field(panel,"URL Apps Script (/exec)",vm.SheetsBridge.Settings?.Url??"");panel.Children.Add(Text("TC_BRIDGE_TOKEN · lưu mã hóa, không hiển thị lại"));
        var token=new PasswordBox{Margin=new Thickness(4),Padding=new Thickness(8)};panel.Children.Add(token);
        panel.Children.Add(ActionButton("Lưu cầu nối",()=>
        {
            if(networkBusy)throw new InvalidOperationException("Chờ đồng bộ xong trước khi đổi cầu nối.");
            vm.SheetsBridge.Save(new(url.Text,token.Password.Length==0?vm.SheetsBridge.Settings?.Token??"":token.Password));token.Clear();
            sheetBridgeStatus=sheetSyncStatus=sheetReportStatus=sheetBalanceStatus=null;
            refreshSheetStatuses?.Invoke();
            vm.SetStatus("Đã lưu Apps Script. Bấm Kiểm tra / Đồng bộ.");vm.SetSheetsStatus("Apps Script · đã lưu, chưa kiểm tra");
        }));
        return panel;
    }
    public static string BuildBridgeScript(SheetsSetup[] setups)
    {
        setups=setups.Select(s=>s.Normalize()).Where(s=>s.Enabled).ToArray();
        if(setups.Length<2||setups.Count(s=>s.Role=="activity")!=1||setups.Count(s=>s.Role=="notifications")!=1||setups.Select(s=>(s.SpreadsheetId,s.WorksheetId)).Distinct().Count()!=setups.Length)throw new ArgumentException("Dán hai đích Log/Thông báo khác nhau trước khi tạo mã.");
        using var embedded=typeof(AdminWindow).Assembly.GetManifestResourceStream("SheetsBridgeCode")??throw new InvalidOperationException("EXE thiếu mã Apps Script. Cần build lại.");
        using var reader=new StreamReader(embedded);var script=reader.ReadToEnd();
        foreach(var value in new[]{setups.Single(s=>s.Role=="activity"),setups.Single(s=>s.Role=="notifications")})
        {
            var setup=value.Normalize();if(!setup.Enabled||!setup.FixedTemplate)throw new ArgumentException("Dán hai đích Log/Thông báo trước khi tạo mã Apps Script.");
            script=script.Replace("__"+setup.Role.ToUpperInvariant()+"_SPREADSHEET__",setup.SpreadsheetId).Replace("__"+setup.Role.ToUpperInvariant()+"_GID__",setup.WorksheetId!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        if(setups.Any(s=>!s.Enabled||!s.FixedTemplate))throw new ArgumentException("Link bảng không hợp lệ.");
        return script;
    }
    private void AddBalanceLink(string link)
    {
        var row=new StackPanel();var input=Field(row,"Link bảng Balance bổ sung",link);extraBalanceLinks.Add(input);
        System.Windows.Automation.AutomationProperties.SetName(input,"Link bảng Balance bổ sung");
        row.Children.Add(ActionButton("Bỏ bảng này",()=>{extraBalanceLinks.Remove(input);balanceLinksPanel.Children.Remove(row);},allowWhileBusy:true));balanceLinksPanel.Children.Add(row);
    }
    private SheetsSetup[] ReadSheetLinks()
    {
        var setups=sheetLinks.Select(p=>p.Key=="balance"&&useRegistry.IsChecked==true?vm.Store.Sheet("balance"):SheetsSetup.FromLink(p.Key,p.Value.Text)).Concat(useRegistry.IsChecked==true?(vm.Files.ReadJson<string[]>("balance-links.bin")??[]).Select(link=>SheetsSetup.FromLink("balance",link)):extraBalanceLinks.Select(p=>SheetsSetup.FromLink("balance",p.Text)).Where(s=>s.Enabled)).ToArray();
        if(setups.Where(s=>s.Enabled).GroupBy(s=>(s.SpreadsheetId,s.WorksheetId)).Any(g=>g.Count()>1))throw new ArgumentException("Mỗi link cần trỏ tới một tab khác nhau.");
        return setups;
    }
    private void SaveSheetLinks()
    {
        if(networkBusy)throw new InvalidOperationException("Chờ đồng bộ xong trước khi đổi link.");
        var setups=ReadSheetLinks();
        var registry=SheetsSetup.FromLink("balance",useRegistry.IsChecked==true?registryLink.Text:vm.Files.ReadJson<string>("sheets-registry.bin")??"");
        if(useRegistry.IsChecked==true&&!registry.Enabled)throw new ArgumentException("Dán link BOT-CONTROL, đúng tab LinkSheet.");
        vm.Store.SaveSheets(setups.Take(3).ToArray());
        vm.Files.WriteJson("sheets-registry.bin",registry.Url);vm.Files.WriteJson("sheets-registry-enabled.bin",useRegistry.IsChecked==true);
        vm.Files.WriteJson("balance-links.bin",setups.Skip(3).Where(s=>s.Enabled).Select(s=>s.Url).ToArray());
        sheetSyncStatus=sheetReportStatus=sheetBalanceStatus=null;
        UpdateSheetsTimer();
        vm.SetStatus("Đã lưu link. Nếu đổi đích Log hoặc Thông báo, cập nhật triển khai Apps Script.");vm.SetSheetsStatus("Đã lưu · chưa kiểm tra");
    }
    private Task SyncSheets()=>ReadSheets(sendSpendReport:false);

    private async Task ReadSheets(bool sendSpendReport,DateTimeOffset? scheduledSlot=null)
    {
        if(!sendSpendReport)balanceAlertSources=[];
        var setups=new[]{"balance","activity","notifications"}.Select(vm.Store.Sheet).Concat((vm.Files.ReadJson<string[]>("balance-links.bin")??[]).Select(link=>SheetsSetup.FromLink("balance",link))).ToArray();
        var registryEnabled=vm.Files.ReadJson<bool>("sheets-registry-enabled.bin");
        var reportChat=sendSpendReport?vm.Files.ReadJson<BalanceMonitorSettings>("balance-monitor.bin")?.ChatId??0:0;
        void Status(string status)
        {
            if(sendSpendReport)sheetReportStatus=status;else sheetSyncStatus=status;
            refreshSheetStatuses?.Invoke();
        }
        var checkingBridge=false;
        var checkingBalance=false;
        try
        {
            if(sendSpendReport&&(!registryEnabled||reportChat>=0))throw new ArgumentException("Lưu nguồn BOT-CONTROL và Chat ID nhóm nhận Balance trước khi gửi báo cáo.");
            if(setups.Skip(1).Take(2).Any(s=>!s.Enabled||!s.FixedTemplate)||(!registryEnabled&&!setups[0].Enabled))throw new ArgumentException("Dán và lưu nguồn Balance/BOT-CONTROL cùng hai đích Log/Thông báo trước khi đồng bộ.");
            checkingBridge=vm.SheetsBridge.Configured;
            if(checkingBridge)sheetBridgeStatus="Đang kiểm tra";
            vm.SetSheetsStatus("Đang kiểm tra");Status("Đang kiểm tra");
            var sources=registryEnabled?await vm.SheetsBridge.Sources(SheetsSetup.FromLink("balance",vm.Files.ReadJson<string>("sheets-registry.bin")??""),OperationToken):setups.Where(s=>s.Role=="balance").ToArray();
            if(sources.Length==0)
            {
                if(!sendSpendReport)sheetBalanceStatus="Đã bật · chưa có nguồn";
                sheetBridgeStatus="Đang hoạt động";
                vm.SetSheetsStatus("0 nguồn Enabled");Status("Chưa có nguồn bật");
                return;
            }
            SheetsSnapshot? snapshot=null;var snapshots=new List<(SheetsSetup Source,SheetBalance[] Rows)>();
            foreach(var target in sources)
            {
                var current=await vm.SheetsBridge.Inspect([target,setups[1],setups[2]],OperationToken,sendSpendReport);snapshot??=current;
                snapshots.Add((target,current.Balances));
            }
            checkingBridge=false;sheetBridgeStatus="Đang hoạt động";
            if(sendSpendReport)
            {
                Status("Đang gửi vào global_balance");
                var report=SpendReport.Build(snapshots.Select(item=>(item.Source.SourceName,item.Rows)),scheduledSlot??DateTimeOffset.UtcNow);
                var parts=SpendReport.Split(report);
                var reportTopic=BalanceMonitor.ResolveTopic(vm.Store.Topics(reportChat),BalanceMonitor.GlobalTopicName);
                if(vm.Bot==null)await vm.ConnectBot(OperationToken);
                // A lost Telegram response can still mean delivery. Claim the slot before sending.
                var attempt=scheduledSlot is {} slot?new SpendAttempt(slot):null;
                if(attempt!=null)vm.Files.WriteJson(SpendAttemptFile(reportChat),attempt);
                var messageId=0;
                for(var i=0;i<parts.Length;i++)
                {
                    if(i>0)await Task.Delay(1100,OperationToken);
                    messageId=await vm.Bot!.SendMessage(reportChat,reportTopic,parts[i],null,OperationToken);
                }
                if(attempt!=null)vm.Files.WriteJson(SpendAttemptFile(reportChat),attempt with{MessageId=messageId});
                vm.SetSheetsStatus("Đã đọc "+sources.Length+" nguồn");Status($"Đã gửi · {DateTime.Now:HH:mm}");vm.SetStatus($"Đã gửi báo cáo chi tiêu vào global_balance ({parts.Length} tin).");
                return;
            }
            balanceAlertSources=snapshots.ToArray();
            if(vm.Files.ReadJson<BalanceMonitorSettings>("balance-monitor.bin") is {Enabled:true} monitor)
            {
                checkingBalance=true;sheetBalanceStatus="Đang kiểm tra · gửi cảnh báo";Status("Đang kiểm tra Balance");
                if(!registryEnabled)throw new ArgumentException("Thông báo Balance cần nguồn BOT-CONTROL đã lưu.");
                if(vm.Bot==null)await vm.ConnectBot(OperationToken);
                await new BalanceMonitor(vm.Files,vm.Store).Send(monitor,balanceAlertSources,vm.Bot!,vm.Reader?.Me?.id??0,OperationToken);
                checkingBalance=false;sheetBalanceStatus=$"Đang hoạt động · lần cuối {DateTime.Now:HH:mm}";
            }
            var source=vm.Files.ReadJson<string>("sheets-source.bin")??Guid.NewGuid().ToString("N");vm.Files.WriteJson("sheets-source.bin",source);
            var activity=vm.Store.SheetRows("activity",source,snapshot!.ActivityKeys);var notifications=vm.Store.SheetRows("notifications",source,snapshot!.NotificationKeys);
            checkingBridge=true;Status("Đang ghi log");
            await vm.SheetsBridge.Append(setups[1],activity,OperationToken);
            await vm.SheetsBridge.Append(setups[2],notifications,OperationToken);
            checkingBridge=false;
            vm.SetSheetsStatus("Đồng bộ "+DateTime.Now.ToString("HH:mm"));Status($"Đã đồng bộ · {DateTime.Now:HH:mm}");
            vm.SetStatus(activity.Length==100||notifications.Length==100?"Đã đồng bộ. Có thể còn dữ liệu cũ cho lần chạy tiếp theo.":"Đã đồng bộ Google Sheets.");
        }
        catch(Exception ex)
        {
            var failed=ex is OperationCanceledException?"Đã dừng":"Lỗi";
            if(checkingBridge)sheetBridgeStatus=failed+" · Apps Script";
            if(checkingBalance)sheetBalanceStatus=failed+" · kiểm tra Balance";
            var reason=ex is ArgumentException or InvalidOperationException or BotApiException?ex.Message:"Lần chạy chưa hoàn tất. Xem trạng thái ở cuối cửa sổ.";
            vm.SetSheetsStatus(sendSpendReport?"Gửi báo cáo · "+failed:"Đồng bộ · "+failed);
            Status(ex is OperationCanceledException?failed:$"{failed} · {reason}");
            throw;
        }
    }
}
