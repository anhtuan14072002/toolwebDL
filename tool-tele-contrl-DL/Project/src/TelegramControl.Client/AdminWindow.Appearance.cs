using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using TelegramControl.Personal;

namespace TelegramControl.Client;

public sealed partial class AdminWindow
{
    private readonly StackPanel employeeDetails=new();
    private readonly TextBlock pageSubtitle=new(){FontSize=12,TextWrapping=TextWrapping.Wrap};
    private readonly Button themeButton=new(){FontFamily=new FontFamily("Segoe UI Symbol"),FontSize=21,Width=40,Height=40,Padding=new Thickness(0),Margin=new Thickness(8,0,0,0)};
    private bool darkTheme;
    private static readonly string[] PageDescriptions=["Tình hình hoạt động và các thông báo gần đây","Danh sách nhân viên, Topic và cấu hình thông báo","Theo dõi cảnh báo · Balance GAS chạy riêng","Chọn nhân viên để gán nhóm và Topic","Dán link Balance, Log và Thông báo","Hoạt động hệ thống, kết nối và sao lưu dữ liệu"];
    private void ApplyTheme(bool dark,bool save=true)
    {
        darkTheme=dark;SetPalette(Resources,dark);
        themeButton.Content=dark?"☾":"☀";
        var nextTheme=dark?"Chuyển sang giao diện sáng":"Chuyển sang giao diện tối";
        themeButton.ToolTip=nextTheme;
        System.Windows.Automation.AutomationProperties.SetName(themeButton,nextTheme);
        if(save)vm.Files.WriteJson("appearance.bin",dark);
    }
    private static void SetPalette(ResourceDictionary resources,bool dark)
    {
        foreach(var (key,light,night) in new[]{
            ("AppBackground","#F4F5F7","#191C21"),("Surface","#FFFFFF","#24282E"),("ControlSurface","#F1F2F4","#2D3239"),
            ("Text","#20242A","#E5E8ED"),("Muted","#59616C","#AAB2BE"),("Border","#D5D9DF","#444B55"),
            ("Accent","#3569B7","#376EBA"),("AccentSurface","#E3ECFA","#293F5B"),("Selection","#DCE8F8","#304A68"),
            ("OnAccent","#FFFFFF","#FFFFFF"),("SuccessSurface","#E6F3E9","#233F2D"),("SuccessText","#206A36","#A1DEB0"),
            ("WarningSurface","#FFF4D8","#493D21"),("WarningText","#815D0C","#E6CB89"),("ScrollThumb","#A7AFBA","#69737F")})
            resources[key]=Brush(dark?night:light);
    }
    private void ConfigureDialogTheme(Window dialog)
    {
        dialog.Resources.MergedDictionaries.Add(new ResourceDictionary {Source=new Uri("/TelegramControl.Client;component/AdminTheme.xaml",UriKind.Relative)});
        SetPalette(dialog.Resources,darkTheme);dialog.SetResourceReference(BackgroundProperty,"Surface");dialog.SetResourceReference(ForegroundProperty,"Text");
    }
    private void BuildShell()
    {
        WindowStyle=WindowStyle.SingleBorderWindow;
        SetResourceReference(BackgroundProperty,"AppBackground");SetResourceReference(ForegroundProperty,"Text");pageSubtitle.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
        var root=new DockPanel();root.SetResourceReference(Panel.BackgroundProperty,"AppBackground");Content=root;
        var header=new DockPanel {Margin=new Thickness(18,14,18,12)};DockPanel.SetDock(header,Dock.Top);root.Children.Add(header);
        themeButton.Style=(Style)FindResource("AdminQuietButton");themeButton.Click+=(_,_)=>ApplyTheme(!darkTheme);
        themeButton.VerticalAlignment=VerticalAlignment.Center;DockPanel.SetDock(themeButton,Dock.Right);header.Children.Add(themeButton);
        var title=new StackPanel();header.Children.Add(title);title.Children.Add(new TextBlock {Text="Telegram Control – Admin",FontSize=22,FontWeight=FontWeights.SemiBold});
        var connections=new TextBlock {FontSize=11,Margin=new Thickness(0,7,12,0),TextWrapping=TextWrapping.Wrap};connections.SetBinding(TextBlock.TextProperty,"ConnectionSummary");connections.SetResourceReference(TextBlock.ForegroundProperty,"Muted");title.Children.Add(connections);
        var footer=new TextBlock {Margin=new Thickness(18,10,18,10),TextWrapping=TextWrapping.Wrap,FontSize=11};footer.SetBinding(TextBlock.TextProperty,"Status");footer.SetResourceReference(TextBlock.ForegroundProperty,"Muted");DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
        var side=new DockPanel {Width=178,Margin=new Thickness(0,0,12,0)};side.SetResourceReference(Panel.BackgroundProperty,"Surface");DockPanel.SetDock(side,Dock.Left);root.Children.Add(side);
        var note=new TextBlock {Text="Admin M2\nDữ liệu trên máy này",FontSize=11,Margin=new Thickness(15,12,12,17)};note.SetResourceReference(TextBlock.ForegroundProperty,"Muted");DockPanel.SetDock(note,Dock.Bottom);side.Children.Add(note);
        var nav=new StackPanel {Margin=new Thickness(0,10,0,0)};side.Children.Add(nav);
        for(var i=0;i<TabNames.Length;i++)
        {
            var index=i;var button=new Button {Content=TabNames[i],Style=(Style)FindResource("AdminNavigation")};
            button.Click+=(_,_)=>Navigate(index);
            System.Windows.Automation.AutomationProperties.SetName(button,TabNames[i]);navigation.Add(button);nav.Children.Add(button);
        }
        var body=new DockPanel {Margin=new Thickness(0,0,15,0)};root.Children.Add(body);
        var pageHeader=new StackPanel {Margin=new Thickness(2,2,0,12)};DockPanel.SetDock(pageHeader,Dock.Top);body.Children.Add(pageHeader);
        heading.FontSize=20;heading.FontWeight=FontWeights.SemiBold;heading.Margin=new Thickness(0,0,0,4);pageHeader.Children.Add(heading);pageHeader.Children.Add(pageSubtitle);
        body.Children.Add(PanelCard(host));
    }
    private Border PanelCard(UIElement content,Thickness? margin=null)
    {
        var border=new Border {Child=content,Padding=new Thickness(11),Margin=margin??new Thickness(0),CornerRadius=new CornerRadius(4),BorderThickness=new Thickness(1)};
        border.SetResourceReference(Border.BackgroundProperty,"Surface");border.SetResourceReference(Border.BorderBrushProperty,"Border");return border;
    }
    private DockPanel Section(string title,UIElement content)
    {
        var panel=new DockPanel();var label=new TextBlock {Text=title,FontSize=13,FontWeight=FontWeights.SemiBold,Margin=new Thickness(2,0,2,11)};DockPanel.SetDock(label,Dock.Top);panel.Children.Add(label);panel.Children.Add(content);return panel;
    }
    private void RefreshEmployeeDetails()
    {
        employeeDetails.Children.Clear();
        if(employeeGrid.SelectedItem is not AdminEmployee employee){employeeDetails.Children.Add(Text("Chọn nhân viên trong danh sách để xem chi tiết, Topic và quyền sử dụng Bot."));return;}
        employeeDetails.Children.Add(new TextBlock {Text=employee.Name,FontSize=22,FontWeight=FontWeights.Bold,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(3,4,3,8)});
        var status=Text("");status.SetBinding(TextBlock.TextProperty,new Binding("Status"){Source=employee});employeeDetails.Children.Add(status);
        employeeDetails.Children.Add(Text("Đích nhắc tin khách\n"+(employee.NotificationChatId is {} chat?$"{chat} / {(employee.NotificationTopicId>0?employee.NotificationTopicId.ToString():"Toàn nhóm")}":"Dùng CSKH - Chung")));
        employeeDetails.Children.Add(Text("Topic khách được gán\n"+employee.Topic));employeeDetails.Children.Add(Text("Telegram User ID\n"+(employee.TelegramUserId?.ToString()??"Chưa liên kết")));employeeDetails.Children.Add(Text("Username\n"+(employee.Username.Length==0?"—":"@"+employee.Username)));
        employeeDetails.Children.Add(Text("Quyền Bot: "+(employee.CanUseBot?"Được sử dụng":"Chưa cấp")));
        employeeDetails.Children.Add(ActionButton("✎  Chỉnh sửa nhân viên",()=>EditEmployee(SelectedEmployee()),allowWhileBusy:true));
        employeeDetails.Children.Add(ActionButton("Gán nhóm / Topic",()=>EditEmployeeTopics(employee),allowWhileBusy:true));
        employeeDetails.Children.Add(ActionButton(employee.Active?"Tạm ngưng nhân viên":"Bật hoạt động",()=>{if(Confirm("Đổi trạng thái của "+employee.Name+"?"))vm.Store.SaveEmployee(employee with {Active=!employee.Active});}));
        employeeDetails.Children.Add(ActionButton("Xóa mềm",()=>{if(Confirm("Xóa mềm "+employee.Name+"? Lịch sử được giữ lại."))vm.Store.DeleteEmployee(employee.Id);}));
    }
}
