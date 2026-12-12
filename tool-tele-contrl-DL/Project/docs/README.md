# Telegram Control — Admin V3

EXE mặc định mở **Admin V3 M2 với 6 tab**: kết nối Reader QR, kiểm tra Bot, lấy nhóm/Topic và gán nhân viên. Gửi thử mặc định dry-run; gửi thật cần bật và xác nhận riêng. Sheets/Balance vẫn dry-run. Xem [V3_M2_TELEGRAM.md](V3_M2_TELEGRAM.md).

Đối chiếu nền tảng M1 và phần chưa thực hiện: [V3_M1_IMPLEMENTATION.md](V3_M1_IMPLEMENTATION.md).

Mở `E:\toolDL\TelegramControl.Client.exe`. Build/test tại `Project` bằng `scripts\build-personal.ps1` và `scripts\test-personal.ps1`.

App cá nhân cũ được giữ qua `TelegramControl.Client.exe --personal`; các ghi nhận bên dưới mô tả chế độ này.

## App cá nhân trước V3

**Chế độ cá nhân cũ:** mỗi nhân viên mở app Windows và tự kết nối Telegram; Balance giữ nguyên bot GAS. Không cần Server/Admin/VPN/tên miền.

- Thư mục gốc `E:\toolDL` chỉ có EXE và thư mục `Project` chứa mã nguồn, cấu hình, script và tài liệu trong `docs/`.
- Chạy: `E:\toolDL\TelegramControl.Client.exe` hoặc `Project\MO_APP_CA_NHAN.cmd`.
- Phát cho nhân viên: duy nhất `TelegramControl.Client.exe` (đã kèm runtime, thư viện và cấu hình ứng dụng lúc build).
- Thiết lập và giới hạn: [HUONG_DAN_APP_CA_NHAN.md](HUONG_DAN_APP_CA_NHAN.md).
- Kết quả build/test thực tế: [PERSONAL_VALIDATION.md](PERSONAL_VALIDATION.md).
- Build/test: mở PowerShell tại `E:\toolDL\Project`, chạy `scripts/build-personal.ps1` hoặc `scripts/test-personal.ps1`. Build xuất EXE vào thư mục cha `E:\toolDL`.
- Source mới: `TelegramControl.Personal` (rules + SQLite + DPAPI) và `TelegramControl.Client` (WPF + WTelegramClient).
- Giao diện tối dạng thẻ tin nhắn, menu Thông báo/Khách hàng/Cảnh báo/Lịch sử/Báo cáo/**Cài đặt**; Cài đặt là phần thiết lập Telegram/chat.
- Đăng nhập bằng QR (2FA nếu yêu cầu), có nút mở Telegram app/Web, lưu phiên DPAPI, tự nối lại/tải bù. Giao diện nhân viên không có ô API ID/hash. Nhà phát hành chạy `scripts/configure-telegram-app.ps1` một lần rồi `scripts/build-personal.ps1`; release thiếu cấu hình thật sẽ bị chặn. `-AllowUnconfigured` chỉ tạo gói DEV kiểm tra giao diện.
- Bản M1 Server/Admin và dữ liệu cũ giữ lại để tham khảo; không dùng cho app độc lập. Các phần bên dưới mô tả kiến trúc cũ và **không còn là hướng chạy chính**. Client entrypoint hiện đã chuyển sang app cá nhân.

---

# Tài liệu lưu: M1 Server/Admin/Client cũ

Ba entrypoint thật: **Server HTTPS + SQLite + SignalR**, **Admin WPF**, **Client WPF**. Giao diện tiếng Việt. M1 dùng dữ liệu DEMO, chưa kết nối Telegram / Google Sheets / AI.

Hướng dẫn đầy đủ: [SETUP_WINDOWS.md](SETUP_WINDOWS.md). Đối chiếu source ban đầu: [SOURCE_AUDIT.md](SOURCE_AUDIT.md).

## Chạy trên máy này

Mở PowerShell tại `E:\toolDL\Project`:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/setup-local.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/run-local.ps1
```

`scripts/run-local.ps1` khởi động Server ẩn, mở cửa sổ Admin và Client. Server không dừng khi đóng hai cửa sổ này. Dừng Server bằng `scripts/stop-local.ps1`.

Tài khoản khởi tạo DEMO (bắt buộc đổi mật khẩu ngay lần đăng nhập đầu):

| App | Tài khoản | Mật khẩu tạm |
|---|---|---|
| Admin | `admin` | `DemoAdmin!2026` |
| Client | `duong`, `hieu`, `kieu` | `DemoStaff!2026` |

Mật khẩu mới 12–128 ký tự, có chữ hoa, chữ thường, số. Mật khẩu tạm trên chỉ dành cho database DEMO local.

## Đã triển khai

- Đăng nhập, đổi mật khẩu, logout, phiên bearer 8 giờ lưu hash trong DB; khóa/mở nhân viên, reset mật khẩu, thu hồi phiên.
- Gán 0..N nguồn, tick từng quyền, allow/deny override theo nguồn, xem preview, khôi phục chỉnh sửa chưa lưu, cảnh báo thu hồi quyền.
- Kiểm tra user + source + action tại API. Có nguồn không tự có quyền xem; mở/sửa task yêu cầu cả quyền xem và quyền thao tác. Task thuộc nguồn là đối tượng được cấp; phân công không thay đổi phạm vi nguồn.
- Tin DEMO lưu SQLite, lọc/phân trang, tạo tin từ Admin, mở link Telegram qua shell Windows, Snooze/Done/Ignore/Assign theo quyền.
- SignalR gửi sự kiện invalidation riêng theo user đủ quyền; nội dung được tải lại qua API. Không truyền preview khách hàng trong socket hoặc popup thông báo.
- Worker nhắc lại sau Snooze chạy độc lập, khôi phục deadline sau restart. Thao tác + audit quan trọng dùng transaction.
- SQLite WAL, EF Core migration + snapshot, indexes, audit trước/sau quyền, HTTPS localhost, rate limit và lockout login.
- Server self-contained win-x64 kèm runtime 10.0.14. Admin/Client framework-dependent, dùng .NET Desktop Runtime 10 đang có trên máy.

## Cấu trúc

```text
docs/                         Tài liệu và đặc tả dự án
src/TelegramControl.Contracts  DTO, quyền hiệu lực, kiểm tra deep link
src/TelegramControl.Server     API, EF SQLite, migrations, SignalR, worker
src/TelegramControl.Desktop    Giao diện WPF dùng chung + API client
src/TelegramControl.Admin      Entry point Admin.exe
src/TelegramControl.Client     Entry point Client.exe
tests/TelegramControl.UnitTests
tests/TelegramControl.IntegrationTests
tests/TelegramControl.DesktopTests WPF layout/lifecycle + ảnh render tổng hợp
artifacts/                    Ba bộ file publish (sinh bởi scripts/build.ps1)
data/                         Database/log local (không commit)
test-results/                 Database/log kiểm thử độc lập
```

Chưa tách Domain/Data/Workers thành nhiều assembly: M1 giữ ít project, worker vẫn có lifecycle độc lập với desktop và host hỗ trợ Windows Service. Có thể tách khi M2/M3 có thêm logic.

Quyền/nguồn được lưu trong một `AccessJson` trên mỗi user để cập nhật nguyên tử và tránh thêm bảng join chưa cần thiết. EF migrations quản lý schema. M2 có thể chuẩn hóa khi cần truy vấn quyền ở tải lớn. Session không được lưu xuống đĩa phía Client; không có cache chứa dữ liệu khách hàng.

## Kiểm thử

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/test.ps1
```

Console checks nhỏ, không cần test framework. Unit kiểm tra link/override; WPF kiểm tra dựng lại workspace và trạng thái nút; integration tự khởi động server tại `https://localhost:7343`, dùng DB riêng, kiểm tra API thật, SignalR, restart, worker, audit và thu hồi quyền. Cổng 7343 cần trống. `data/` của bạn không bị reset bởi test.

## Giới hạn M1

- Không có Balance/Sheets/Telegram bot/MTProto/AI live; không gửi Telegram hay suy đoán ID. Các quyền Balance/khách/report được cấu hình nhưng chưa có màn hình/API nghiệp vụ tương ứng.
- Link nhập thủ công được kiểm tra định dạng/allowlist, không xác minh quyền thành viên hoặc sự tồn tại của tin. Chỉ Telegram biết tin bị xóa, tài khoản không có quyền hoặc topic không tồn tại. Không thể khẳng định mở đúng tin thật cho tới khi có link mẫu do tester cung cấp. Private chat không có link message tổng quát được hỗ trợ ở M1.
- Mở `https://t.me` bằng handler mặc định (thường trình duyệt rồi chuyển Telegram); `tg://` cần Telegram Desktop. Thiếu handler có lỗi rõ. Mở link không tính là replied/Done.
- Thông báo là popup trong app và số tin ở danh sách, chưa phải Windows Action Center toast/tray khi đóng app.
- Mất mạng xóa danh sách nhạy cảm và vô hiệu thao tác; thử lại mỗi 15 giây. Không có thao tác offline. Socket reconnect hoặc polling sẽ tải lại trạng thái; không có outbox đảm bảo từng sự kiện realtime. Dữ liệu chính vẫn ở DB.
- Phiên 8 giờ, hết hạn đăng nhập lại; chưa có refresh-token rotation, SSO hay installer/auto-update.
- Chỉ test local. Triển khai service tự khởi động, TLS thực, ACL dữ liệu, backup tự động/restore, VPN, tải đồng thời và production hardening thuộc M4. Không expose cấu hình DEMO ra Internet.

Tham khảo kỹ thuật: [Microsoft SignalR authentication](https://learn.microsoft.com/en-us/aspnet/core/signalr/authn-and-authz?view=aspnetcore-10.0), [EF Core migrations](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying), [advisory bản vá SignalR](https://github.com/advisories/GHSA-334f-vvp4-7g6p).

## Dọn thư mục

Toàn bộ tài liệu Markdown được gom vào `Project/docs/`. Đã xóa demo HTML cũ (`index.html`, `README.txt`, `Telegram-Control-Demo.zip`) và launcher trùng `CHAY_3_APP.cmd`; dùng `MO_APP_CA_NHAN.cmd` để mở app. Các ghi chép kiểm thử/đặc tả cũ được giữ làm lịch sử.
