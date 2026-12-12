# Telegram Control V3 — M1

Phạm vi theo bước đầu trong `CODEX_TELEGRAM_CONTROL_V3_6_TABS.md`. Bản này là **Admin WPF + SQLite cục bộ, dry-run**, không tuyên bố đã làm M2–M6.

## Đối chiếu trước khi sửa

| Hạng mục | Trước V3 | M1 đã thực hiện |
|---|---|---|
| Entry point | App cá nhân, theo dõi tin cần trả lời | EXE mặc định mở Admin 6 tab; app cá nhân giữ qua `--personal` |
| UI | Sáu tab dành cho cá nhân | Tổng quan, Nhân viên, Cảnh báo Balance, Bot Telegram, Google Sheets, Nhật ký & Cài đặt |
| Nhân viên | Admin cũ dùng Server M1 | CRUD cục bộ, tạm ngưng/xóa mềm, 100 dòng/trang, tìm tên/username, chi tiết, audit, quyền gắn numeric User ID |
| Nhóm/Topic | Personal reader hỗ trợ đọc Telegram | Nhóm → danh sách Topic đúng nhóm → gán nhân viên, loại thông báo, bật/tắt; nhập thủ công và link private forum, không giả discovery |
| Balance | GAS vận hành độc lập | Không sửa GAS, không tự chuyển công thức; bảng preview không có cột mã khách, không dựng số dư/hạn mức giả |
| Thông báo thủ công | Chưa có Admin preview | Xem trước đúng nhóm/Topic, lưu dry-run có Event ID chống trùng; tuyệt đối không gửi mạng |
| Bot Token | Chưa có cấu hình Admin V3 | Nhập PasswordBox, lưu DPAPI, không hiển thị lại/log/export; chưa gọi getMe/sendMessage |
| Google Sheets | Chưa có cấu hình Admin V3 | Ba cấu hình tách biệt: Balance, log hoạt động, log thông báo; URL/ID, worksheet, mapping, chu kỳ, bật/tắt; validation và audit cục bộ |
| Nhật ký | Personal task events | Audit append-only bằng trigger SQLite, old/new, actor Windows, UTC; tìm/lật trang/chi tiết/xuất trang CSV chống formula injection |
| Backup | Personal session DPAPI | Backup SQLite online; export cấu hình nhóm/Sheets không chứa secrets |
| Bảo toàn dữ liệu | Personal DB/session | Không sửa PersonalStore, không reset DB hoặc session; Admin dùng database riêng có migration version 1 |

## Cách chạy

1. Mở `E:\toolDL\TelegramControl.Client.exe` → Admin V3 M1.
2. Tab **Nhân viên** → **Thêm nhân viên**. Có thể chưa gắn User ID; muốn cấp quyền bot phải liên kết numeric User ID dương. Username/tên không dùng làm định danh bảo mật.
3. Tab **Bot Telegram** → nhập nhóm bằng Bot API Chat ID âm (`-100…` cho supergroup), chọn Forum nếu có Topic. Chọn nhóm rồi nhập Topic ID hoặc private link `https://t.me/c/<channel>/<topic>`. General = 1. Nhóm thường tự dùng đích toàn nhóm với Topic ID nội bộ 0.
4. Chọn Topic và nhân viên, chọn loại thông báo, lưu. Nút gửi thử chỉ ghi **dry-run**, không gửi Telegram. Gán Topic không tạo phân quyền đọc riêng trong nhóm.
5. Tab **Google Sheets** có ba subtab nguồn/đích độc lập. Worksheet nhập bằng tay; chưa có gọi Google để liệt kê, đọc hàng hoặc xác minh quyền. Với nguồn Balance cần ID khách ổn định, tên, theo dõi, số dư, hạn mức. Mapping cột không được trùng.
6. Tab **Cảnh báo Balance** cho phép tạo thông báo preview và xem chi tiết; số dư/hạn mức để trống khi chưa có nguồn thật. Chỉnh hạn mức khóa ở M1.
7. Tab **Nhật ký & Cài đặt** xem audit, xuất trang CSV, sao lưu SQLite hoặc xuất cấu hình không secret.

App cá nhân trước đây vẫn có thể mở từ PowerShell:

```powershell
& E:\toolDL\TelegramControl.Client.exe --personal
```

Chỉ chạy một cửa sổ app tại một thời điểm. Thoát Admin trước khi mở chế độ cá nhân, và ngược lại. Không có chuyển đổi tự động giữa hai chế độ.

Database Admin: `%LOCALAPPDATA%\TelegramControl\AdminV3\admin-v3.db`. Bot Token nằm trong file DPAPI riêng, chỉ tài khoản Windows/máy đã tạo mới đọc được. Backup database không gồm token/session. Nhân viên có thể chưa có dữ liệu; production không seed tài khoản mẫu.

## Kiểm thử và build

Từ `E:\toolDL\Project`:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\test-personal.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build-personal.ps1
```

Build xuất EXE nén tự chứa vào thư mục cha, vẫn không cần cài thêm .NET. Đóng EXE trước khi build. API ID/hash ứng dụng dùng cấu hình cục bộ đã có, không commit file bí mật.

Bộ kiểm tra có 125 nhân viên, phân trang, tìm Unicode, unique User ID, kiểm tra quyền tại lớp nghiệp vụ, tạm ngưng/xóa mềm, gán Topic nhầm nhóm, idempotency dry-run, mapping Sheets, audit append-only, backup/reopen, DPAPI và render sáu tab WPF. Giữ toàn bộ kiểm tra Personal trước đó. Không gọi Telegram/Google hoặc gửi thông báo thật trong test.

Kết quả ngày 16/11/2026: **146 kiểm tra đã qua**, tại `test-results/personal-20261116-121502-5a5b05/` (ảnh `admin-v3-tab-0.png` đến `admin-v3-tab-5.png`). Build toàn solution thành công **0 warning, 0 error**; kiểm tra cú pháp/đường dẫn script đã qua. Đã publish EXE nén một file ở thư mục chính. Chưa thực hiện bất kỳ gửi tin Telegram hoặc đọc/ghi Google Sheets thật nào cho Admin V3.

## Chưa thực hiện / thông tin còn thiếu

- **M2:** kết nối Reader/Bot trong Admin, discovery nhóm/Topic, gửi thật, thử quyền thực tế trong Telegram. Nút cấu hình M1 không được xem là kiểm tra kết nối online. Module cá nhân trước đây vẫn riêng, không tự chạy trong Admin.
- **M3:** nguồn Customer ID ổn định, snapshot số dư, công thức/điều kiện Balance, nhịp nhắc/ACK theo GAS, chỉnh hạn mức qua app/bot, xác nhận và audit old/new. Không ghi hạn mức từ tên khách.
- **M4:** Google credentials, chọn worksheet qua API, preview dữ liệu thật, mapping được Admin duyệt, outbox bền vững và đồng bộ chống trùng. Chưa ghi ô/công thức.
- **M5:** Windows Service 24/24, IPC, autostart, lịch làm việc, khôi phục có xác nhận, retention, worker retry/backoff, filter log nâng cao. Hiện đóng app là dừng; không hiển thị online giả.
- Không có AI reply hoặc suy đoán click là đã đọc/đã trả lời. Không áp logic nhận diện tin cá nhân cũ vào Admin.
- Source audit cũ ghi nhận GAS có điều kiện âm/zero/dưới/tại limit và nhịp lặp. Chưa có nguồn GAS ở đường dẫn `.gs.txt` trong working tree hiện tại để kiểm chứng lại đầy đủ; không dựa vào ghi nhận đó để chạy Balance mới. Cần bản GAS đang vận hành, mapping/công thức và quyền Sheets thật trước M3/M4.

Các thông số cần chuẩn bị chỉ nhập trên máy/app khi tích hợp: Spreadsheet/worksheet/mapping, quy tắc Balance/ACK, Bot Token và quyền nhóm, nhân viên/User IDs, nhóm/Topic đích, credentials Google. Không gửi bí mật vào Markdown/chat.
