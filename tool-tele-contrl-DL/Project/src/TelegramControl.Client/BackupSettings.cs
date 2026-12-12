using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;
using TelegramControl.Personal;

namespace TelegramControl.Client;

internal static class BackupSettings
{
    internal static string Root { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TelegramControl");

    internal static UIElement Build(Window owner, Func<Task> checkpoint, Func<bool> isBusy, Thickness? margin = null)
    {
        var panel = new StackPanel { Margin = margin ?? new Thickness(4, 12, 4, 4) };
        panel.Children.Add(new TextBlock { Text = "Chuyển dữ liệu sang máy khác", FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 0, 2, 11) });
        var row = new WrapPanel();
        panel.Children.Add(row);
        AddButton("Xuất toàn bộ dữ liệu", true);
        AddButton("Nhập toàn bộ dữ liệu", false);
        return panel;

        void AddButton(string title, bool export)
        {
            var button = new Button { Content = title, Margin = new Thickness(0, 0, 8, 4), Padding = new Thickness(10, 5, 10, 5), MinHeight = 30 };
            row.Children.Add(button);
            button.Click += async (_, _) =>
            {
                if (isBusy())
                {
                    MessageBox.Show(owner, "Chờ thao tác đang chạy hoàn tất rồi thử lại.", title);
                    return;
                }

                const string filter = "Bản sao lưu Telegram Control (*.tcbackup)|*.tcbackup";
                FileDialog dialog = export
                    ? new SaveFileDialog { Filter = filter, DefaultExt = ".tcbackup", FileName = $"telegram-control-{DateTime.Now:yyyyMMdd-HHmmss}.tcbackup" }
                    : new OpenFileDialog { Filter = filter };
                if (dialog.ShowDialog(owner) != true || AskPassword(owner, title, export) is not { } password) return;
                if (!export && MessageBox.Show(owner,
                    "Dữ liệu hiện tại sẽ được thay bằng bản sao lưu khi mở lại app. App giữ một bản dữ liệu cũ trên máy. Tiếp tục?",
                    title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;

                var imported = false;
                owner.IsEnabled = false;
                System.ComponentModel.CancelEventHandler preventClose = (_, e) => e.Cancel = true;
                owner.Closing += preventClose;
                try
                {
                    if (export)
                    {
                        await checkpoint();
                        await Task.Run(() => DataBackup.Export(Root, dialog.FileName, password));
                    }
                    else
                    {
                        await Task.Run(() => DataBackup.StageImport(Root, dialog.FileName, password));
                        imported = true;
                    }
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or
                    CryptographicException or ArgumentException or SqliteException)
                {
                    MessageBox.Show(owner, ex.Message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                finally
                {
                    owner.Closing -= preventClose;
                    owner.IsEnabled = true;
                }

                MessageBox.Show(owner, imported
                    ? "Đã kiểm tra bản sao lưu. App sẽ đóng. Mở lại để dùng dữ liệu vừa nhập."
                    : "Đã xuất bản sao lưu. Hãy giữ file và mật khẩu để nhập trên máy khác.", title);
                if (imported) owner.Close();
            };
        }
    }

    private static string? AskPassword(Window owner, string title, bool export)
    {
        var panel = new StackPanel { Margin = new Thickness(16) };
        var dialog = new Window
        {
            Title = title, Owner = owner, Width = 420, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize, Content = panel
        };
        panel.Children.Add(new TextBlock { Text = export ? "Đặt mật khẩu cho file sao lưu (ít nhất 12 ký tự)" : "Nhập mật khẩu của file sao lưu" });
        var password = new PasswordBox { Margin = new Thickness(0, 6, 0, 8), Padding = new Thickness(6) };
        panel.Children.Add(password);
        var confirmation = new PasswordBox { Margin = new Thickness(0, 6, 0, 8), Padding = new Thickness(6) };
        if (export)
        {
            panel.Children.Add(new TextBlock { Text = "Nhập lại mật khẩu" });
            panel.Children.Add(confirmation);
        }
        var submit = new Button { Content = "Tiếp tục", IsDefault = true, IsEnabled = false, Padding = new Thickness(10, 6, 10, 6) };
        void Validate(object sender, RoutedEventArgs args) =>
            submit.IsEnabled = export ? password.Password.Length >= 12 && password.Password == confirmation.Password : password.Password.Length > 0;
        password.PasswordChanged += Validate;
        confirmation.PasswordChanged += Validate;
        submit.Click += (_, _) => dialog.DialogResult = true;
        panel.Children.Add(submit);
        dialog.Loaded += (_, _) => password.Focus();
        return dialog.ShowDialog() == true ? password.Password : null;
    }
}
