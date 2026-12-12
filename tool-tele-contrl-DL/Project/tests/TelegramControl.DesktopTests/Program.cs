using System.Reflection;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using TelegramControl.Contracts;
using TelegramControl.Desktop;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var destination = Path.GetFullPath(Path.Combine(args.Length > 0 ? args[0] : ".", "test-results", "desktop-layout"));
        Directory.CreateDirectory(destination);
        var checks = 0;
        foreach (var isAdmin in new[] { true, false })
        {
            var window = new MainWindow(isAdmin);
            window.Left = -10000; window.Top = -10000; window.ShowInTaskbar = false;
            window.Show();
            var sources = new[] { new SourceDto(1, "DƯƠNG"), new SourceDto(2, "HIẾU"), new SourceDto(3, "KIỀU") };
            var user = new UserDto(2, "duong", "DƯƠNG DEMO", false, false, false, new AccessDto([1], Rights.Demo, []));
            Set(window, "me", user with { IsAdmin = isAdmin }); Set(window, "sources", sources);
            for (var cycle = 0; cycle < 3; cycle++)
            {
                Invoke(window, "BuildWorkspace");
                var tasks = Get<DataGrid>(window, "tasks");
                tasks.ItemsSource = new[] { new TaskDto(1, 1, "DƯƠNG", "Khách DEMO", "Hỗ trợ", "Ảnh kiểm tra bố cục WPF, dữ liệu tổng hợp.", "new", DateTime.UtcNow, null, null) };
                tasks.SelectedIndex = 0;
                var tabs = Get<TabControl>(window, "tabs");
                Assert(tabs.Items.Count == (isAdmin ? 4 : 1), "tab count"); checks++;
                var buttons = Get<List<Button>>(window, "taskButtons");
                Assert(buttons[0].IsEnabled && buttons[2].IsEnabled, "allowed actions enabled"); checks++;
                Assert(isAdmin || buttons[3].Visibility == Visibility.Collapsed, "ungranted ignore hidden"); checks++;
                if (isAdmin)
                {
                    var employees = Get<ComboBox>(window, "employees"); employees.ItemsSource = new[] { user }; employees.SelectedIndex = 0;
                    Assert(Get<StackPanel>(window, "accessEditor").Children.Count > 5, "permission editor created"); checks++;
                }
                var content = (FrameworkElement)window.Content;
                ((DockPanel)content).Background = window.Background;
                tabs.SelectedIndex = 0;
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                content.Measure(new Size(1130, 740)); content.Arrange(new Rect(0, 0, 1130, 740)); content.UpdateLayout();
                Assert(tasks.IsVisible && tasks.ActualHeight > 100, "task table visible after layout"); checks++;
                if (cycle == 2)
                {
                    var bitmap = new RenderTargetBitmap(1130, 740, 96, 96, PixelFormats.Pbgra32); bitmap.Render(content);
                    var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var file = File.Create(Path.Combine(destination, isAdmin ? "admin.png" : "client.png")); encoder.Save(file);
                }
            }
            window.Close();
        }
        Console.WriteLine($"PASS: {checks} WPF layout checks (Admin/Client repeated workspace construction). Synthetic layout renders: {destination}");
        Application.Current.Shutdown();
    }
    private static void Assert(bool condition, string name) { if (!condition) throw new Exception("WPF FAIL: " + name); }
    private static T Get<T>(MainWindow window, string name) => (T)typeof(MainWindow).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
    private static void Set(MainWindow window, string name, object value) => typeof(MainWindow).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(window, value);
    private static void Invoke(MainWindow window, string name) => typeof(MainWindow).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, null);
}
