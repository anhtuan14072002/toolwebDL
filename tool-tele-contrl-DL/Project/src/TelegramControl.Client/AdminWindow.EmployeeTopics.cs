using System.Windows;
using System.Windows.Controls;
using TelegramControl.Personal;

namespace TelegramControl.Client;

public sealed partial class AdminWindow
{
    private void EditEmployeeTopics(AdminEmployee employee)
    {
        var existing=vm.Store.Assignments(employee.Id).ToDictionary(a=>(a.ChatId,a.TopicId));
        var layout=new DockPanel {Margin=new Thickness(18)};
        var dialog=new Window
        {
            Title="Gán nhóm / Topic · "+employee.Name,Owner=this,Width=780,Height=680,
            MinWidth=540,MinHeight=400,ResizeMode=ResizeMode.CanResizeWithGrip,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=layout
        };
        ConfigureDialogTheme(dialog);
        var filters=new StackPanel();DockPanel.SetDock(filters,Dock.Top);layout.Children.Add(filters);
        var search=Field(filters,"Tìm nhóm");
        var list=new ListBox {Margin=new Thickness(4)};
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        System.Windows.Automation.AutomationProperties.SetName(list,"Nhóm Telegram");
        var dropdown=new Expander {Margin=new Thickness(8,4,4,4),Visibility=Visibility.Collapsed};
        var groups=new List<(string Title,ListBoxItem Row,DockPanel Topics)>();
        var choices=new List<(AdminAssignment Assignment,CheckBox Box)>();
        var save=ActionButton("Lưu gán Topic",()=>
        {
            var changes=choices.Where(choice=>choice.Assignment.Enabled!=(choice.Box.IsChecked==true))
                .Select(choice=>choice.Assignment with {Enabled=choice.Box.IsChecked==true}).ToArray();
            vm.Store.SaveAssignments(changes);
            dialog.Close();
            vm.Refresh();
            employeeGrid.SelectedItem=vm.Employees.FirstOrDefault(item=>item.Id==employee.Id);
            RefreshTopics();RefreshTracked();
            vm.SetStatus($"Đã cập nhật {changes.Length} Topic cho {employee.Name}.");
        });
        save.HorizontalAlignment=HorizontalAlignment.Right;
        DockPanel.SetDock(save,Dock.Bottom);layout.Children.Add(save);
        var columns=new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(2,GridUnitType.Star)});
        columns.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(3,GridUnitType.Star)});
        columns.Children.Add(list);
        Grid.SetColumn(dropdown,1);columns.Children.Add(dropdown);
        layout.Children.Add(columns);
        foreach(var group in vm.Store.Groups())
        {
            var available=vm.Store.Topics(group.ChatId).Where(topic=>group.Forum?topic.TopicId>0:topic.TopicId==0).ToArray();
            if(available.Length==0)continue;
            var header=new DockPanel();
            var groupBox=Toggle(header,"",false);
            DockPanel.SetDock(groupBox,Dock.Left);
            System.Windows.Automation.AutomationProperties.SetName(groupBox,"Chọn tất cả Topic trong "+group.Title);
            header.Children.Add(Text(group.Title,14));
            var content=new DockPanel {Margin=new Thickness(16,0,4,4)};
            var all=Toggle(content,"Chọn tất cả Topic",false);DockPanel.SetDock(all,Dock.Top);
            var topicList=new StackPanel();
            content.Children.Add(new ScrollViewer {Content=topicList,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            var boxes=new List<CheckBox>();
            var row=new ListBoxItem {Content=header,HorizontalContentAlignment=HorizontalAlignment.Stretch};
            System.Windows.Automation.AutomationProperties.SetName(row,group.Title);
            groups.Add((group.Title,row,content));list.Items.Add(row);
            void SyncGroup()
            {
                var count=boxes.Count(box=>box.IsChecked==true);
                groupBox.IsChecked=all.IsChecked=count==boxes.Count?true:count==0?false:null;
            }
            void ToggleGroup(object sender,RoutedEventArgs args)
            {
                var check=boxes.Any(box=>box.IsChecked!=true);
                foreach(var box in boxes)box.IsChecked=check;
                SyncGroup();
            }
            groupBox.Click+=ToggleGroup;
            all.Click+=ToggleGroup;
            foreach(var topic in available)
            {
                var assignment=existing.GetValueOrDefault((topic.ChatId,topic.TopicId))
                    ??new AdminAssignment(employee.Id,topic.ChatId,topic.TopicId,"Balance,Thủ công",false);
                var box=Toggle(topicList,"",assignment.Enabled);
                box.Content=new TextBlock {Text=topic.Title,TextWrapping=TextWrapping.Wrap};
                box.Click+=(_,_)=>SyncGroup();
                boxes.Add(box);choices.Add((assignment,box));
            }
            SyncGroup();
        }
        var empty=Text(groups.Count==0?"Chưa có nhóm có Topic đã lưu. Thêm nhóm / Topic trong tab Bot Telegram.":"Không tìm thấy nhóm.");
        filters.Children.Add(empty);
        list.SelectionChanged+=(_,_)=>
        {
            var selected=groups.Find(group=>group.Row==list.SelectedItem);
            dropdown.Content=selected.Topics;
            dropdown.Header=selected.Title;
            dropdown.Visibility=selected.Row==null?Visibility.Collapsed:Visibility.Visible;
            dropdown.IsExpanded=selected.Row!=null;
        };
        void FilterGroups()
        {
            var query=search.Text.Trim();
            foreach(var group in groups)group.Row.Visibility=group.Title.Contains(query,StringComparison.CurrentCultureIgnoreCase)?Visibility.Visible:Visibility.Collapsed;
            if(list.SelectedItem is ListBoxItem {Visibility:Visibility.Collapsed})list.SelectedIndex=-1;
            empty.Visibility=groups.Any(group=>group.Row.Visibility==Visibility.Visible)?Visibility.Collapsed:Visibility.Visible;
        }
        search.TextChanged+=(_,_)=>FilterGroups();
        FilterGroups();
        dialog.ShowDialog();
    }
}
