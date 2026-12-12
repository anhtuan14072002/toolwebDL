using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using TelegramControl.Personal;

namespace TelegramControl.Client;

public sealed partial class AdminWindow
{
    private readonly CancellationTokenSource telegramLifetime=new();
    private CancellationTokenSource? operationCancellation;
    private CancellationToken OperationToken=>operationCancellation?.Token??telegramLifetime.Token;
    private readonly List<Button> networkButtons=[];
    private readonly DispatcherTimer connectionTimer=new(){Interval=TimeSpan.FromSeconds(5)};
    private bool networkBusy;
    private bool closeAfterNetwork;
    private bool telegramClosing;
    private TelegramQrWindow? readerQr;
    private CancellationToken readerLoginToken;
    private readonly SemaphoreSlim customerMessageGate=new(1);
    private void ShowSavedBotToken()
    {
        var panel=new StackPanel {Margin=new Thickness(16)};
        var dialog=new Window
        {
            Title="Xem Bot Token đã lưu",Owner=this,Width=460,SizeToContent=SizeToContent.Height,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize,Content=panel
        };
        ConfigureDialogTheme(dialog);
        var prompt=Text("Nhập mật khẩu để xem Bot Token.");
        var password=new PasswordBox {Margin=new Thickness(4),Padding=new Thickness(8)};
        var verify=ActionButton("Hiện token",()=>
        {
            var hash=Rfc2898DeriveBytes.Pbkdf2(password.Password,
                Convert.FromHexString("c04b1a0c4670a75ef9abcf8f0b704a74"),600_000,HashAlgorithmName.SHA256,32);
            password.Clear();
            if(!CryptographicOperations.FixedTimeEquals(hash,Convert.FromHexString("80612da99e609dc7807cf9054a999e152bfc1811e17d1aff204404edd41f1fc4")))
            {
                prompt.Text="Mật khẩu không đúng.";
                password.Focus();
                return;
            }
            var bytes=vm.Files.Read("notification-bot.bin")??throw new ArgumentException("Chưa có Bot Token đã lưu.");
            var value=Input();value.IsReadOnly=true;
            try{value.Text=Encoding.UTF8.GetString(bytes);}
            finally{CryptographicOperations.ZeroMemory(bytes);}
            dialog.Closed+=(_,_)=>value.Clear();
            panel.Children.Clear();
            panel.Children.Add(value);
            var close=ActionButton("Ẩn và đóng",dialog.Close,allowWhileBusy:true);close.IsCancel=true;panel.Children.Add(close);
            close.Focus();
        });
        verify.IsDefault=true;
        var cancel=ActionButton("Hủy",dialog.Close,allowWhileBusy:true);cancel.IsCancel=true;
        panel.Children.Add(prompt);panel.Children.Add(password);
        var buttons=new WrapPanel();buttons.Children.Add(verify);buttons.Children.Add(cancel);panel.Children.Add(buttons);
        dialog.Loaded+=(_,_)=>password.Focus();
        dialog.ShowDialog();
    }
    private Button NetworkButton(string title,Func<Task> action)
    {
        var button=new Button {Content=title,Margin=new Thickness(4),Padding=new Thickness(10,8,10,8)};
        button.Click+=async(_,_)=>await RunNetwork(action);networkButtons.Add(button);return button;
    }
    private async Task RunNetwork(Func<Task> action,bool showErrors=true)
    {
        if(networkBusy)return;
        operationCancellation=CancellationTokenSource.CreateLinkedTokenSource(telegramLifetime.Token);
        networkBusy=true;foreach(var button in networkButtons)button.IsEnabled=false;
        vm.SetStatus("Đang thực hiện yêu cầu kết nối…");
        try{await action();if(vm.Status=="Đang thực hiện yêu cầu kết nối…")vm.SetStatus("Yêu cầu đã hoàn tất. Xem trạng thái kết nối và nhật ký.");}
        catch(OperationCanceledException){vm.SetStatus("Yêu cầu bị hủy hoặc hết thời gian chờ. Kiểm tra trạng thái trước khi gửi hoặc ghi lại.");}
        catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or BotApiException or TL.RpcException or IOException or Microsoft.Data.Sqlite.SqliteException or System.Security.Cryptography.CryptographicException or OverflowException or System.Text.Json.JsonException or KeyNotFoundException or FormatException or System.Net.Http.HttpRequestException or System.Net.HttpListenerException or System.ComponentModel.Win32Exception)
        {
            vm.SetStatus(ex is Microsoft.Data.Sqlite.SqliteException?"Không lưu được dữ liệu. Kiểm tra ổ đĩa/quyền thư mục; không tự gửi lại tin.":ex is System.Text.Json.JsonException or KeyNotFoundException or FormatException?"Phản hồi hoặc cấu hình không hợp lệ. Kiểm tra lại kết nối.":ex.Message);
            if(showErrors&&!telegramClosing&&!closeAfterNetwork)MessageBox.Show(this,vm.Status,"Kết nối",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
        finally
        {
            networkBusy=false;foreach(var button in networkButtons)button.IsEnabled=true;
            operationCancellation.Dispose();operationCancellation=null;
            vm.Refresh();if(closeAfterNetwork)Close();
        }
    }
    private TelegramConnection? presenceReader;
    private Dictionary<long,TL.UserStatus> presence=[];
    private DateTime nextPresence;
    private long[] presenceIds=[];
    private bool checkingPresence;
    private readonly HashSet<long> pushedDuringCheck=[];
    private void ApplyPresence(TL.UpdateUserStatus update)
    {
        var rows=vm.Employees.Concat(vm.OverviewEmployees).Where(row=>row.TelegramUserId==update.user_id);
        foreach(var row in rows)
        {
            presence[update.user_id]=update.status;
            if(checkingPresence)pushedDuringCheck.Add(update.user_id);
            row.SetPresence(TelegramConnection.PresenceLabel(update.status,DateTime.UtcNow));
        }
    }
    private async Task UpdatePresence()
    {
        var reader=vm.Reader;
        if(!ReferenceEquals(reader,presenceReader) || reader?.Online!=true)
        {
            presence.Clear();nextPresence=default;presenceReader=reader;
        }
        void Display()
        {
            foreach(var row in vm.Employees.Concat(vm.OverviewEmployees))
                row.SetPresence(TelegramConnection.PresenceLabel(presence.GetValueOrDefault(row.TelegramUserId??0),DateTime.UtcNow));
        }
        Display();
        if(checkingPresence || reader?.Online!=true || (host.Content!=pages[0] && host.Content!=pages[1]))return;
        var ids=vm.Employees.Concat(vm.OverviewEmployees).Where(e=>e.TelegramUserId>0).Select(e=>e.TelegramUserId!.Value).Distinct().Order().ToArray();
        if(ids.Length==0 || DateTime.UtcNow<nextPresence && ids.SequenceEqual(presenceIds))return;
        pushedDuringCheck.Clear();checkingPresence=true;presenceIds=ids;nextPresence=DateTime.UtcNow.AddSeconds(30);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(telegramLifetime.Token);timeout.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            var fresh=await reader.ReadPresence(ids,timeout.Token);
            if(ReferenceEquals(reader,vm.Reader) && reader.Online)
            {
                foreach(var id in pushedDuringCheck)if(presence.TryGetValue(id,out var latest))fresh[id]=latest;
                presence=fresh;
            }
            else presence.Clear();
        }
        catch(Exception ex) when(ex is TL.RpcException or OperationCanceledException or IOException or InvalidOperationException or System.Net.Sockets.SocketException)
        {foreach(var id in ids)if(!pushedDuringCheck.Contains(id))presence.Remove(id);}
        finally {checkingPresence=false;if(!telegramClosing)Display();}
    }
    private void WireTelegramLifetime(bool autoStart)
    {
        connectionTimer.Tick+=async(_,_)=>{vm.RefreshConnections();await UpdatePresence();};
        if(autoStart)Loaded+=async(_,_)=>await RunNetwork(async()=>
        {
            connectionTimer.Start();var settings=vm.ReaderFiles.ReadJson<PersonalSettings>("settings.bin");
            if(settings is {AutoConnect:true,AccountId:>0}&&vm.ReaderFiles.Read("telegram.session")!=null)await ConnectReader(false);
        });
        Closing+=(_,e)=>{if(networkBusy){e.Cancel=true;closeAfterNetwork=true;telegramLifetime.Cancel();}};
        Closed+=async(_,_)=>
        {
            telegramClosing=true;telegramLifetime.Cancel();connectionTimer.Stop();
            try{if(vm.Reader!=null)await vm.Reader.DisposeAsync();}
            finally{vm.Dispose();telegramLifetime.Dispose();}
        };
    }
    private async Task ConnectReader(bool interactive)
    {
        if(vm.Reader is {Online:true})throw new InvalidOperationException("Telegram đã kết nối. Ngắt hoặc đăng xuất trước khi đổi tài khoản.");
        if(vm.Reader!=null){await vm.Reader.DisposeAsync();vm.Reader=null;}
        var settings=vm.ReaderFiles.ReadJson<PersonalSettings>("settings.bin")??new PersonalSettings();
        if(TelegramAppKeys.LoadApplication(typeof(AdminWindow).Assembly) is {} keys)settings=settings with{ApiId=keys.ApiId,ApiHash=keys.ApiHash};
        settings.Validate();
        using var attempt=CancellationTokenSource.CreateLinkedTokenSource(OperationToken);
        CancellationTokenRegistration qrCanceled=default;
        vm.SetReaderStatus("Đang kết nối Telegram…");
        try
        {
            if(interactive){readerQr=new TelegramQrWindow(darkTheme:darkTheme) {Owner=this};ConfigureDialogTheme(readerQr);readerQr.Show();qrCanceled=readerQr.Cancellation.Register(attempt.Cancel);}
            readerLoginToken=attempt.Token;
            vm.Reader=new TelegramConnection(vm.ReaderFiles,()=>{},text=>Dispatcher.BeginInvoke(new Action(()=>{if(!telegramClosing)vm.SetReaderStatus(text);} )));
            var readerStarted=DateTime.UtcNow;
            vm.Reader.NewGroupMessage+=(reader,message)=>Dispatcher.InvokeAsync(async()=>
            {
                if(telegramClosing||message.AtUtc.AddSeconds(1)<readerStarted)return;
                var token=telegramLifetime.Token;
                try
                {
                    await customerMessageGate.WaitAsync(token);
                    try
                    {
                        if(ReferenceEquals(reader,vm.Reader)&&reader.Online)await vm.NotifyCustomerMessage(message,token);
                    }
                    finally{customerMessageGate.Release();}
                }
                catch(OperationCanceledException) when(token.IsCancellationRequested){}
                catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or BotApiException or IOException or Microsoft.Data.Sqlite.SqliteException or System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException)
                {
                    if(!telegramClosing)vm.SetStatus("Lỗi gửi hoặc cập nhật nhắc tin khách: "+ex.Message);
                }
            }).Task.Unwrap();
            presence.Clear();presenceReader=vm.Reader;nextPresence=default;
            vm.Reader.PresenceChanged+=(source,update)=>Dispatcher.BeginInvoke(new Action(()=>{
                if(!telegramClosing && ReferenceEquals(source,vm.Reader) && source.Online)ApplyPresence(update);
            }));
            await vm.Reader.Connect(settings,AskReader,interactive,readerQr==null?null:readerQr.Display,attempt.Token);
            readerQr?.Finish();readerQr=null;vm.SetReaderStatus("Telegram đã đăng nhập; đang lấy nhóm…");
            await FetchReaderGroups();
        }
        catch(Exception ex)
        {
            if(vm.Reader!=null){await vm.Reader.DisposeAsync();vm.Reader=null;}
            if(TelegramConnection.IsExpiredSession(ex))
            {
                vm.ReaderFiles.Delete("telegram.session");vm.ReaderFiles.WriteJson("settings.bin",settings with{AccountId=0,Phone=""});
                vm.SetReaderStatus("Phiên Telegram đã hết hiệu lực. Bấm kết nối QR lại.");
            }
            else vm.SetReaderStatus("Telegram chưa kết nối hoặc đã ngắt. Có thể thử lại bằng QR.");
            throw;
        }
        finally{qrCanceled.Dispose();readerQr?.Finish();readerQr=null;}
    }
    private async Task<string?> AskReader(string request)
    {
        if(request is not ("password" or "email" or "email_verification_code"))throw new InvalidOperationException("Tài khoản Telegram dùng đăng nhập QR. Hãy xác nhận trên Telegram; không nhập số điện thoại ở đây.");
        return await Dispatcher.InvokeAsync(()=>
        {
            if(request=="password")readerQr?.AwaitingPassword();
            var title=request=="password"?"Mật khẩu 2FA Telegram":request=="email"?"Email Telegram yêu cầu":"Mã xác minh email";
            var dialog=new Window {Title=title,Owner=(Window?)readerQr??this,Width=460,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Background,Foreground=Foreground};
            ConfigureDialogTheme(dialog);
            var panel=new StackPanel {Margin=new Thickness(18)};dialog.Content=panel;panel.Children.Add(Text(title+". Nhập trực tiếp, không gửi mã hoặc mật khẩu qua chat."));
            var secret=new PasswordBox {Padding=new Thickness(8),Margin=new Thickness(4)};var email=Input();
            Control input=request=="email"?email:secret;panel.Children.Add(input);
            using var registration=readerLoginToken.Register(()=>Dispatcher.BeginInvoke(new Action(dialog.Close)));
            var ok=new Button {Content="Tiếp tục",IsDefault=true,Margin=new Thickness(4),Padding=new Thickness(10)};
            ok.Click+=(_,_)=>{if(!string.IsNullOrWhiteSpace(request=="email"?email.Text:secret.Password))dialog.DialogResult=true;};panel.Children.Add(ok);
            panel.Children.Add(new Button {Content="Hủy",IsCancel=true,Margin=new Thickness(4),Padding=new Thickness(10)});
            dialog.Loaded+=(_,_)=>input.Focus();return dialog.ShowDialog()==true?request=="email"?email.Text.Trim():secret.Password:null;
        });
    }
    private async Task DisconnectReader()
    {
        if(vm.Reader!=null)await vm.Reader.DisposeAsync();vm.Reader=null;vm.SetReaderStatus("Telegram đã ngắt kết nối · phiên DPAPI được giữ lại");
    }
    private async Task LogoutReader()
    {
        if(!Confirm("Đăng xuất và thu hồi phiên Telegram của Admin? Phiên app cá nhân không bị ảnh hưởng."))return;
        if(vm.Reader==null)throw new ArgumentException("Kết nối Telegram trước để thu hồi phiên.");
        await vm.Reader.Logout();vm.Reader=null;vm.SetReaderStatus("Telegram đã đăng xuất. Kết nối QR để dùng tài khoản khác.");
    }
    private async Task FetchReaderGroups()
    {
        var reader=vm.Reader??throw new ArgumentException("Kết nối Telegram trước.");
        var imported=await reader.AdminGroups(OperationToken);
        vm.Store.ImportDiscovery(imported,[]);RefreshGroups();vm.RefreshConnections();
        vm.SetStatus($"Đã lấy {imported.Length} nhóm từ Telegram. Danh sách vẫn giữ nhóm đã lưu; quyền truy cập có thể thay đổi.");
    }
    private async Task FetchReaderTopics(AdminGroup group)
    {
        var reader=vm.Reader??throw new ArgumentException("Kết nối Telegram trước.");
        var imported=await reader.AdminTopics(group,OperationToken);
        vm.Store.ImportDiscovery([],imported);
        if(groups.SelectedItem is AdminGroup current&&current.ChatId==group.ChatId)RefreshTopics();
        vm.SetStatus($"Đã lấy {imported.Length} Topic của {group.Title}. Topic đã lưu nhưng không còn trả về vẫn giữ để bảo toàn cấu hình; cần kiểm tra quyền trước khi gửi.");
    }
    private void OpenTestDelivery(AdminTopic topic,long employeeId,string employeeName)
    {
        var (dialog,panel)=Dialog("Gửi thử → "+employeeName);
        panel.Children.Add(Text($"Nhân viên: {employeeName}\nNhóm/Topic: {topic.ChatId}/{topic.TopicId} · {topic.Title}"));
        var content=Field(panel,"Nội dung gửi thử","[TEST] Kiểm tra cấu hình thông báo cho "+employeeName);content.AcceptsReturn=true;content.Height=90;
        var live=Toggle(panel,"Cho phép gửi thử THẬT qua Bot (mặc định tắt)",false);var eventId=Guid.NewGuid().ToString();
        var result=Text("Dry-run mặc định: không gửi Telegram.");panel.Children.Add(result);
        var send=NetworkButton("Xem trước / Gửi thử",async()=>
        {
            var text=content.Text;
            if(live.IsChecked!=true){vm.Store.CreateDryRun(eventId,employeeName,text,topic.ChatId,topic.TopicId);result.Text="Đã lưu dry-run, không gửi tin.";return;}
            if(MessageBox.Show(dialog,$"GỬI TIN THẬT\nBot: @{vm.Bot?.Username??"chưa kết nối"}\nNhân viên: {employeeName}\nĐích: {topic.ChatId}/{topic.TopicId}\n\n{text}","Xác nhận gửi thật",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
            var messageId=await vm.SendAssignedTest(eventId,employeeId,topic,text,true,true,OperationToken);
            result.Text="Đã gửi · Message ID "+messageId;vm.SetStatus(result.Text+" · "+topic.ChatId+"/"+topic.TopicId);
        });panel.Children.Add(send);dialog.Closed+=(_,_)=>networkButtons.Remove(send);
        var deliveries=Table();Columns(deliveries,("Trạng thái gần nhất","State"),("Chat","ChatId"),("Topic","TopicId"),("Message ID","MessageId"));deliveries.Height=160;deliveries.ItemsSource=vm.Deliveries;panel.Children.Add(deliveries);
        panel.Children.Add(Text("Mất mạng khi gửi có thể có kết quả chưa rõ. Không tự retry pending/unknown; kiểm tra Telegram trước khi tạo yêu cầu mới. Nhật ký giữ Event ID và kết quả."));dialog.ShowDialog();
    }
}
