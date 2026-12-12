using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using TelegramControl.Personal;

namespace TelegramControl.Client;

public sealed partial class AdminWindow
{
    private (SheetsSetup Source,SheetBalance[] Rows)[] balanceAlertSources=[];
    private Action<long>? selectBalanceAlert;

    private sealed record BalanceAlertRow(AdminAlert Alert,string Source,string Key,decimal? Balance,decimal? Limit,string Reason,string Status,BalanceDeliveryState? Delivery)
    {
        public DateTime Time=>Alert.OccurredAt.ToLocalTime();
        public string Customer=>Alert.Customer;
        public string BalanceText=>Balance is {} amount?SpendReport.Money(amount):"";
        public bool Negative=>Balance<0;
    }

    private UIElement Balance()
    {
        const int pageSize=25;
        var panel=new DockPanel();
        var controls=new StackPanel();
        DockPanel.SetDock(controls,Dock.Top);panel.Children.Add(controls);
        var filters=new WrapPanel();controls.Children.Add(filters);
        var search=Input();filters.Children.Add(Labeled("Tên khách hàng",search));
        var source=new ComboBox {MinWidth=120,Margin=new Thickness(4)};
        filters.Children.Add(Labeled("Nguồn",source));
        var status=new ComboBox {MinWidth=150,Margin=new Thickness(4),ItemsSource=new[]{"Tất cả","Chờ ACK","Đã ACK","Hết vi phạm","Đã tắt theo dõi","Đã gửi","Đang gửi","Lỗi gửi","Chưa rõ kết quả","Dry-run"},SelectedIndex=0};
        filters.Children.Add(Labeled("Trạng thái",status));
        var from=new DatePicker {Margin=new Thickness(4),Width=130};
        var to=new DatePicker {Margin=new Thickness(4),Width=130};
        filters.Children.Add(Labeled("Từ ngày",from));filters.Children.Add(Labeled("Đến ngày",to));

        var grid=Table();
        Columns(grid,("Thời gian","Time"),("Khách hàng","Customer"),("Nguồn","Source"),("Số dư","BalanceText"),("Hạn mức","Limit"),("Nguyên nhân","Reason"),("Trạng thái","Status"));
        grid.Columns[3].SortMemberPath="Balance";
        ((DataGridTextColumn)grid.Columns[0]).Binding=new Binding("Time"){StringFormat="dd/MM/yyyy HH:mm:ss"};
        grid.Columns[0].MinWidth=132;
        grid.Columns[5].MinWidth=124;
        grid.Columns[6].MinWidth=125;
        var numbers=new Style(typeof(TextBlock),(Style)FindResource("AdminCellText"));
        var negative=new DataTrigger {Binding=new Binding("Negative"),Value=true};
        negative.Setters.Add(new Setter(TextBlock.FontWeightProperty,FontWeights.Bold));
        var negativeText=new Setter(TextBlock.ForegroundProperty,new DynamicResourceExtension("WarningText"));
        negative.Setters.Add(negativeText);numbers.Triggers.Add(negative);
        ((DataGridTextColumn)grid.Columns[3]).ElementStyle=numbers;

        BalanceAlertRow[] history=[];
        var page=0;
        var pageText=Text("");
        var paging=new WrapPanel();
        DockPanel.SetDock(paging,Dock.Bottom);panel.Children.Add(paging);
        var previous=new Button {Content="Trang trước",Margin=new Thickness(4),IsEnabled=false};
        var next=new Button {Content="Trang sau",Margin=new Thickness(4),IsEnabled=false};
        previous.Click+=(_,_)=>ShowPage(page-1);
        next.Click+=(_,_)=>ShowPage(page+1);
        paging.Children.Add(previous);paging.Children.Add(pageText);paging.Children.Add(next);
        var actions=new WrapPanel();controls.Children.Add(actions);
        actions.Children.Add(ActionButton("Làm mới",Reload,allowWhileBusy:true));
        actions.Children.Add(ActionButton("Xem lịch sử khách",ShowHistory,allowWhileBusy:true));
        actions.Children.Add(ActionButton("Mở Topic",OpenTopic,allowWhileBusy:true));
        actions.Children.Add(ActionButton("Tạo thông báo thủ công (dry-run)",ManualNotification,allowWhileBusy:true));
        panel.Children.Add(grid);

        search.TextChanged+=(_,_)=>ShowPage(0);
        source.SelectionChanged+=(_,_)=>ShowPage(0);
        status.SelectionChanged+=(_,_)=>ShowPage(0);
        from.SelectedDateChanged+=(_,_)=>ShowPage(0);
        to.SelectedDateChanged+=(_,_)=>ShowPage(0);
        panel.IsVisibleChanged+=(_,_)=>{if(panel.IsVisible)Reload();};
        vm.PropertyChanged+=(_,e)=>{if(panel.IsVisible&&e.PropertyName==nameof(AdminViewModel.Summary))Reload();};
        selectBalanceAlert=id=>
        {
            search.Clear();source.SelectedIndex=0;status.SelectedIndex=0;from.SelectedDate=null;to.SelectedDate=null;
            var index=Array.FindIndex(history,item=>item.Alert.Id==id);
            if(index<0)return;
            ShowPage(index/pageSize);
            grid.SelectedItem=history[index];
            grid.ScrollIntoView(history[index]);
        };
        return panel;

        StackPanel Labeled(string label,FrameworkElement field)
        {
            System.Windows.Automation.AutomationProperties.SetName(field,label);
            var block=new StackPanel();block.Children.Add(Text(label));block.Children.Add(field);return block;
        }

        void Reload()
        {
            var selected=source.SelectedItem as string;
            // Ponytail: history is projected locally for ACK and recovery filters; move the projection into SQLite if history outgrows memory.
            history=ReadBalanceAlertRows();
            var sources=new[]{"Tất cả"}.Concat(history.Select(item=>item.Source).Where(name=>name.Length>0).Distinct().Order()).ToArray();
            if(source.ItemsSource is not string[] old||!old.SequenceEqual(sources))
            {
                source.ItemsSource=sources;
                source.SelectedItem=sources.Contains(selected)?selected:sources[0];
            }
            ShowPage(page);
        }

        void ShowPage(int requested)
        {
            var name=search.Text.Trim();
            var filtered=history.Where(item=>(name.Length==0||item.Customer.Contains(name,StringComparison.CurrentCultureIgnoreCase))
                &&(source.SelectedIndex<=0||item.Source==source.SelectedItem as string)
                &&(status.SelectedIndex<=0||item.Status==status.SelectedItem as string)
                &&(!from.SelectedDate.HasValue||item.Time.Date>=from.SelectedDate.Value)
                &&(!to.SelectedDate.HasValue||item.Time.Date<=to.SelectedDate.Value)).ToArray();
            var pages=Math.Max(1,(filtered.Length+pageSize-1)/pageSize);
            var selectedId=(grid.SelectedItem as BalanceAlertRow)?.Alert.Id;
            page=Math.Clamp(requested,0,pages-1);
            var visible=filtered.Skip(page*pageSize).Take(pageSize).ToArray();
            grid.ItemsSource=visible;
            if(selectedId.HasValue)grid.SelectedItem=visible.FirstOrDefault(item=>item.Alert.Id==selectedId);
            pageText.Text=filtered.Length==0?"Không có cảnh báo phù hợp":$"Trang {page+1}/{pages} · {filtered.Length} bản ghi";
            previous.IsEnabled=page>0;next.IsEnabled=page+1<pages;
        }

        BalanceAlertRow Selected()=>grid.SelectedItem as BalanceAlertRow??throw new ArgumentException("Chọn một cảnh báo.");

        void ShowHistory()
        {
            var selected=Selected();
            var (dialog,body)=Dialog("Lịch sử cảnh báo · "+selected.Customer);
            var ack=selected.Delivery?.AcknowledgedAt is {} at?$" · {selected.Delivery.AcknowledgedBy} · {at.ToLocalTime():dd/MM/yyyy HH:mm:ss}":"";
            body.Children.Add(Text($"{selected.Status}{ack}\n{selected.Alert.Content}"));
            var entries=Table();entries.Height=260;
            Columns(entries,("Thời gian","Time"),("Trạng thái","Status"),("Topic","Alert.TopicId"));
            ((DataGridTextColumn)entries.Columns[0]).Binding=new Binding("Time"){StringFormat="dd/MM HH:mm:ss"};
            entries.ItemsSource=history.Where(item=>item.Key==selected.Key).ToArray();
            body.Children.Add(entries);dialog.ShowDialog();
        }

        void OpenTopic()
        {
            var item=Selected().Alert;
            const long channelOffset=1_000_000_000_000;
            if(item.ChatId>=-channelOffset||item.TopicId<=0)throw new ArgumentException("Bản ghi này chưa có link Topic Telegram.");
            Process.Start(new ProcessStartInfo($"https://t.me/c/{-item.ChatId-channelOffset}/{item.TopicId}"){UseShellExecute=true});
        }
    }

    private BalanceAlertRow[] ReadBalanceAlertRows()
    {
        var monitor=vm.Files.ReadJson<BalanceMonitorSettings>("balance-monitor.bin");
        var botId=vm.Bot?.Id;
        var deliveries=monitor is null||botId is null
            ? []
            : (vm.Files.ReadJson<Dictionary<string,BalanceDeliveryState>>($"balance-deliveries-{botId}-{monitor.ChatId}.bin")??[]).Values.ToDictionary(item=>item.EventId);
        var current=balanceAlertSources.SelectMany(item=>item.Rows.Select(row=>(item.Source,Row:row)))
            .ToDictionary(item=>(item.Source.Url,item.Row.SourceRow));
        return vm.Store.BalanceHistory().Select(alert=>
        {
            var lines=alert.Content.Split('\n');
            var offset=lines.Length-6;
            var status=alert.Status switch
            {
                "dry-run"=>"Dry-run","sent"=>"Đã gửi","pending"=>"Đang gửi","failed"=>"Lỗi gửi","unknown"=>"Chưa rõ kết quả",_=>alert.Status
            };
            if(alert.Status=="dry-run"||offset<2||!lines[offset].StartsWith("Nguồn: ",StringComparison.Ordinal)
                ||!lines[offset+1].StartsWith("Số dư: ",StringComparison.Ordinal)||!lines[offset+2].StartsWith("Limit: ",StringComparison.Ordinal)
                ||!lines[offset+4].StartsWith("Hàng: ",StringComparison.Ordinal)||!int.TryParse(lines[offset+4].AsSpan(6),out var rowNumber))
                return new BalanceAlertRow(alert,"","record:"+alert.Id,null,null,"",status,null);

            var source=lines[offset][7..];
            var url=lines[offset+3];
            var key=$"{url}#{rowNumber}|{alert.Customer}";
            var balance=ParseAlertAmount(lines[offset+1].AsSpan(7));
            var limit=ParseAlertAmount(lines[offset+2].AsSpan(7));
            var reason=lines[0] switch
            {
                "🔴 SỐ DƯ KHÁCH HÀNG ĐANG BỊ ÂM"=>"Âm","❌ SỐ DƯ KHÁCH HÀNG KHÔNG ĐỦ"=>"Bằng 0",
                "⚠️ SỐ DƯ KHÁCH HÀNG DƯỚI GIỚI HẠN"=>"Dưới hạn mức","🎯 SỐ DƯ KHÁCH HÀNG ĐÃ ĐẠT GIỚI HẠN"=>"Bằng hạn mức",_=>""
            };
            deliveries.TryGetValue(alert.EventId,out var delivery);
            if(alert.Status=="sent")
            {
                if(delivery is {State:"sent"})status=delivery.AcknowledgedAt.HasValue?"Đã ACK":"Chờ ACK";
                else if(current.TryGetValue((url,rowNumber),out var match)&&match.Row.Customer==alert.Customer)
                {
                    if(!match.Row.Follow)status="Đã tắt theo dõi";
                    else if(match.Row.Balance.HasValue&&BalanceMonitor.AlertType(match.Row.Balance,match.Row.Limit)==null)status="Hết vi phạm";
                }
            }
            if(delivery!=null&&current.TryGetValue((url,rowNumber),out var fresh)&&fresh.Row.Customer==alert.Customer
                &&BalanceMonitor.Fingerprint(fresh.Row)==delivery.Fingerprint)
                (balance,limit)=(fresh.Row.Balance,fresh.Row.Limit);
            return new BalanceAlertRow(alert,source,key,balance,limit,reason,status,delivery);
        }).ToArray();
    }

    private static decimal? ParseAlertAmount(ReadOnlySpan<char> value)
        =>decimal.TryParse(value,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var amount)?amount:null;
}
