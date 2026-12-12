using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QRCoder;

namespace TelegramControl.Client;

public sealed class TelegramQrWindow : Window
{
    private readonly Image qr = new() { Width = 300, Height = 300, Stretch = Stretch.Uniform };
    private readonly TextBlock state = new() { Text = "Đang lấy mã QR từ Telegram…", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 8) };
    private readonly CancellationTokenSource canceled = new();
    private bool complete;
    public CancellationToken Cancellation => canceled.Token;
    public TelegramQrWindow(bool darkTheme=true)
    {
        Title = "Kết nối Telegram bằng QR"; Width = 430; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        Background = darkTheme ? new SolidColorBrush(Color.FromRgb(36, 40, 46)) : Brushes.White; Foreground = darkTheme ? Brushes.White : Brushes.Black;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        RenderOptions.SetBitmapScalingMode(qr, BitmapScalingMode.NearestNeighbor);
        var panel = new StackPanel { Margin = new Thickness(26) }; Content = panel;
        panel.Children.Add(new TextBlock { Text = "Đăng nhập Telegram", FontSize = 23, FontWeight = FontWeights.SemiBold, Foreground = Foreground });
        panel.Children.Add(new TextBlock { Text = "Telegram trên điện thoại → Cài đặt → Thiết bị → Liên kết thiết bị.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 18), Foreground = Foreground });
        panel.Children.Add(new Border { Background = Brushes.White, Padding = new Thickness(12), HorizontalAlignment = HorizontalAlignment.Center, Child = qr });
        state.Foreground = Foreground; panel.Children.Add(state);
        Closed += (_, _) => { ClearToken(); if (!complete) canceled.Cancel(); };
    }
    public void Display(string loginUrl)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(() => Display(loginUrl)); return; }
        if (complete || canceled.IsCancellationRequested) return;
        qr.Source = CreateBitmap(loginUrl);
        state.Text = "Mã QR tự làm mới khi hết hạn.";
    }
    private void ClearToken() { qr.Source = null; }
    public void AwaitingPassword() { ClearToken(); state.Text = "Nhập mật khẩu 2FA để tiếp tục."; }
    public void Finish() { complete = true; ClearToken(); Close(); canceled.Dispose(); }
    public static BitmapSource CreateBitmap(string loginUrl)
    {
        if (!Uri.TryCreate(loginUrl, UriKind.Absolute, out var uri) || uri.Scheme != "tg" || uri.Host != "login" ||
            !System.Text.RegularExpressions.Regex.IsMatch(uri.Query, @"^\?token=[A-Za-z0-9_-]{1,2048}={0,2}$"))
            throw new ArgumentException("Telegram trả về mã QR đăng nhập không hợp lệ.");
        using var data = QRCodeGenerator.GenerateQrCode(loginUrl, QRCodeGenerator.ECCLevel.M);
        using var code = new PngByteQRCode(data);
        using var stream = new MemoryStream(code.GetGraphic(6));
        var bitmap = new BitmapImage(); bitmap.BeginInit(); bitmap.CacheOption = BitmapCacheOption.OnLoad; bitmap.StreamSource = stream; bitmap.EndInit(); bitmap.Freeze();
        return bitmap;
    }
}
