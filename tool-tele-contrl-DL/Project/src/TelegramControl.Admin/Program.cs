using System.Windows;
using TelegramControl.Desktop;

namespace TelegramControl.Admin;
public static class Program
{
    [STAThread]
    public static void Main() => new Application().Run(new MainWindow(true));
}
