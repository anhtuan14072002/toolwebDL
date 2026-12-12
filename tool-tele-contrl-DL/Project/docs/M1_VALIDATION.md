# Kết quả xác minh M1

Ngày 16/11/2026, Windows x64, workspace `E:\toolDL`.

## Đã chạy và pass

- `scripts/build.ps1`: Release build và publish đủ Server/Admin/Client, **0 warning, 0 error**. File `.exe` nằm trong `artifacts/Server`, `artifacts/Admin`, `artifacts/Client`.
- Server self-contained: runtimeconfig xác nhận `Microsoft.NETCore.App` và `Microsoft.AspNetCore.App` **10.0.14**, không dùng ASP.NET runtime 10.0.11 của máy.
- **37 unit checks**: allowlist link tin nhắn public/private supergroup/forum, tg resolve/privatepost; từ chối scheme/host/port/query tùy ý; quyền chung, override allow/deny, không có nguồn không được truy cập.
- **60 integration checks**: server/API/SQLite thật; login bắt đổi mật khẩu; 401/403; lọc nguồn; chặn giả mạo mở/snooze/resolve/ignore/assign chéo nguồn; chặn tự nâng quyền; payload null sai cấu trúc trả 400; thiếu link/link sai; mở link chỉ in_progress; grant/revoke và override ở request tiếp theo; SignalR invalidation; thêm task; restart giữ DB/session; worker đánh thức snooze; Done/không snooze Done; tạo/khóa/mở/reset tài khoản; thu hồi phiên/logout; audit trước/sau và không có mật khẩu; health ghi rõ integration chưa kết nối.
- **27 WPF layout/lifecycle checks**: dựng Admin/Client workspace 3 lần trên WPF dispatcher thật; số tab; nút được cấp quyền; ẩn Ignore khi chưa được cấp; render editor quyền; bảng tin thực sự visible và có kích thước. Bài test đã bắt và giúp sửa lỗi tái sử dụng control khi đăng nhập lại. Ảnh render dùng dữ liệu tổng hợp trong `test-results/desktop-layout/`, không phải bằng chứng Telegram live.
- `scripts/setup-local.ps1`: đã tin cậy chứng chỉ localhost trong tài khoản Windows hiện tại.
- `scripts/run-local.ps1`: đã chạy thành công, health HTTPS OK, Server chạy ẩn và có hai cửa sổ WPF thật. Đã xem trực tiếp màn hình đăng nhập Admin và Client bằng computer-use; bố cục/tiếng Việt hiển thị được.

Lần integration suite cuối trước khi mở app: database riêng `test-results/20261116-004120-940b58/`, log tại `server.log`. Test WPF bổ sung đã chạy lại sau đó và pass 27 checks. `scripts/test.ps1` chạy cả ba bộ kiểm tra bằng một lệnh.

## Giới hạn xác minh

- Chưa tự thao tác đăng nhập/đổi mật khẩu và toàn bộ luồng qua hai cửa sổ GUI. Authentication/permissions/actions đã kiểm tra bằng API thật; WPF có kiểm tra bố cục và lifecycle riêng. Tester nên làm checklist trong `SETUP_WINDOWS.md` để xác nhận luồng sử dụng hoàn chỉnh.
- Chưa có link Telegram thật từ chủ dự án, nên chưa xác nhận mở đúng tin/topic trong Telegram Desktop, quyền vào nhóm, tin đã xóa hoặc tài khoản nhân viên. Không gọi Telegram, Sheets, AI trong các test này.
- Chưa kiểm thử tải lớn, production service recovery/installer, backup/restore thực tế, native Windows toast hay cutover GAS. Thuộc M2–M4.
- Script reset giữ nguyên dữ liệu cũ bằng đổi tên backup và từ chối khi cổng server vẫn mở; chưa chạy reset trên database demo đang mở để không làm gián đoạn dữ liệu của người dùng.

## Trạng thái bàn giao

Server local và hai app đã được mở. Database sử dụng thật khi test UI nằm ở `data/`, khác toàn bộ DB kiểm thử. Chưa đổi mật khẩu tài khoản seed trong database này; user tự đổi ở lần đăng nhập đầu.

Để chạy lại: double-click `MO_APP_CA_NHAN.cmd` hoặc chạy `scripts/run-local.ps1`. Không cần build lại nếu không sửa source. Mật khẩu khởi tạo và hướng dẫn nằm trong `SETUP_WINDOWS.md`.
