using System.IO;
using System.Windows;
using TelegramControl.Personal;

namespace TelegramControl.Client;
public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        using var instance = new Mutex(true, "Local\\TelegramControl.Personal." + Environment.UserName, out var first);
        if (!first) { MessageBox.Show("Telegram Control đang chạy. Hãy mở cửa sổ app hiện có.", "Telegram Control"); return; }
        try
        {
            string? previous;
            try { previous = DataBackup.ApplyPending(BackupSettings.Root); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show("Chưa áp dụng được bản sao lưu. Hãy kiểm tra quyền thư mục rồi mở lại app.\n" + ex.Message,
                    "Telegram Control", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (previous != null)
                MessageBox.Show("Đã nhập dữ liệu. Bản dữ liệu trước khi nhập được giữ tại:\n" + previous, "Telegram Control");
            new Application().Run(args.Contains("--personal") ? new PersonalWindow() : new AdminWindow());
        }
        finally { instance.ReleaseMutex(); }
    }
}
