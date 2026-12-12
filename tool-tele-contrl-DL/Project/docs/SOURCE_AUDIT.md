# Kiểm tra đầu vào trước khi triển khai M1

Ngày: 16/11/2026 (Asia/Bangkok).

## Đầu vào hiện có

- 13 file `00_Config.gs.txt` đến `99_Test.gs.txt`: source Google Apps Script cho Balance, nguồn Sheets, log sửa sheet, Telegram API, webhook/commands/callback, Today report và tiện ích/test.
- `index.html`, `README.txt`, `Telegram-Control-Demo.zip`: bản HTML offline dùng localStorage. Chỉ tham chiếu UX, không có bảo mật/API/database chung.
- `CODEX_BUILD_SPEC_TELEGRAM_CONTROL.md`: đặc tả M1–M4.
- Không có `.sln`, `.csproj` hoặc source C# worker trong thư mục ban đầu; không có ZIP C# được nêu ở phần tài liệu tham khảo.
- Máy có SDK 8.0.424 và 10.0.400, ASP.NET/Desktop Runtime 10.0.11; template WPF sẵn có.

## Phần tái sử dụng và khác biệt

M1 tham chiếu luồng Admin tick nguồn/quyền, Client tin cần trả lời, mở link, Snooze/Done từ HTML. Không dùng localStorage hoặc role switch làm xác thực. Xây ba entrypoint thật; chỉ Server có SQLite, desktop chỉ gọi HTTPS API.

Đã đọc cấu hình, quy tắc cảnh báo, lịch state và mapping nguồn; lập danh mục hàm/dependency GAS. Chưa audit đầy đủ từng nhánh Telegram/Today/callback và chưa chứng minh tương đương GAS; việc này thuộc M2 trước cutover.

- `00_Config` còn `WARNING_DISTANCE=200`, lịch 5 phút/1 phút cũ.
- Hàm thực tế `getCustomerBalanceAlertType` ở `04_BalanceMonitor` không dùng WARNING_DISTANCE: âm → zero → dưới limit → tại limit; trên limit không cảnh báo.
- `getAlertRepeatPolicy` ở `05_AlertState` dùng 3 lần/2 phút rồi 120 phút. Khi ACK, lần nhắc kế tiếp tính từ max(ACK, lần gửi); balance/limit/fingerprint đổi thì xét chu kỳ mới.
- State key GAS dùng spreadsheet + sheet ID + số dòng. M2 cần CustomerKey ổn định để tránh gắn nhầm state khi chèn/sắp xếp dòng.
- `getSources` lấy mapping từ LinkSheet, không có ID thật được hardcode trong bản M1.
- ScriptApp, PropertiesService, LockService, SpreadsheetApp và UrlFetchApp là dịch vụ GAS; cần chuyển tương ứng sang worker, SQLite transaction/checkpoint và integration C#, không thể đổi đuôi `.gs` thành `.exe`.
- Sheet edit trigger không tự chuyển thành tính năng WPF: nếu vẫn sửa trực tiếp Sheets cần quyết định cách phát hiện/log ở M2.
- Chưa có source MTProto/AI thực trong đầu vào hiện tại.

## Build và phạm vi

Source đầu vào không có solution .NET để build. Solution mới M1 được tạo dưới `src/`, giữ nguyên GAS và HTML gốc. Kết quả build/test nằm trong `M1_VALIDATION.md`.

Không cần và không sử dụng credentials Telegram/Sheets ở M1; không chạy hay sửa trigger GAS đang hoạt động. Chưa có link tin nhắn thật từ tester để xác minh Telegram Desktop end-to-end.
