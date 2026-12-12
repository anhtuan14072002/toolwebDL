# Telegram Control V3 — M2 Telegram Reader / Bot

M2 bổ sung kết nối Telegram trong Admin; Balance/GAS, công thức và Google Sheets không bị thay đổi. Gửi thử thật chỉ chạy từ nút được bật riêng và có xác nhận, không tự chạy khi mở app.

## Đã triển khai

- Reader dùng WTelegramClient hiện có và luồng QR; 2FA/email nếu Telegram yêu cầu. API ID/hash lấy từ cấu hình ứng dụng đã đóng gói, nhân viên không nhập.
- Phiên Reader Admin lưu DPAPI riêng tại `%LOCALAPPDATA%\TelegramControl\AdminV3\reader`, không sao chép hoặc thay thế phiên của app cá nhân. Có ngắt, đăng xuất/đổi tài khoản và dùng lại phiên khi mở app nếu còn hợp lệ. Phiên bị thu hồi được reset cục bộ, yêu cầu đăng nhập lại.
- Reader lấy nhóm/supergroup từ dialogs, lấy Forum Topics qua WTelegramClient; bỏ chat cá nhân và broadcast channels. ID MTProto được chuyển đúng sang Bot API ID bằng offset, không ghép chuỗi `-100` với ID ngắn.
- Chọn nhóm hiển thị Topic đã lưu của nhóm đó, và tự lấy thêm từ Reader khi đã kết nối, không có yêu cầu khác đang chạy. Có nút lấy Topic chủ động để thử lại. Khi đổi nhóm giữa lúc tải, kết quả không trộn vào nhóm đang chọn.
- Nhóm/Topic lưu nguồn phát hiện và thời gian thấy gần nhất. Không xóa cấu hình gán nhân viên khi danh sách mạng thiếu nhóm/Topic; dữ liệu cache có thể cũ. Topic từng biết tên không bị tin nhắn quan sát chung ghi đè thành tên placeholder.
- Bot dùng HTTPS Bot API với thư viện chuẩn .NET, không thêm package. Kết nối kiểm tra `getMe` và `getWebhookInfo`, hiển thị danh tính và thời điểm xác minh. Không hiển thị online giả từ việc có token.
- Kiểm tra nhóm bằng Bot gọi `getChat`/`getChatMember` cho chính Bot. Khi gửi thử vẫn kiểm tra lại nhóm/quyền hiện tại; việc Reader thấy nhóm không có nghĩa Bot được gửi vào đó.
- Bot riêng có thể nhận tối đa 100 cập nhật mỗi lần bấm, lưu các nhóm/Topic quan sát được và checkpoint theo numeric Bot ID trong cùng transaction. Không tự đổi `allowed_updates`, không xóa/set webhook. Nếu có webhook GAS thì khóa `getUpdates`. Bot có polling ở ứng dụng khác cũng không được dùng chung luồng nhận cập nhật này.
- Checkpoint cũ quá 6 ngày không dùng offset để tránh mất update khi Telegram khởi tạo lại chuỗi ID sau thời gian dài không hoạt động. Bot chỉ giữ cập nhật chưa nhận tối đa 24 giờ; không thể khôi phục mọi Topic cũ từ Bot API.
- Gán nhân viên → nhóm/Topic, chọn loại thông báo, bật/tắt và nạp lại cấu hình đã lưu khi chọn. Kiểm tra ở lớp nghiệp vụ: nhân viên hoạt động và có gán đích đang bật mới được gửi thử thật. Username không phải định danh quyền bot.
- Gửi thử mặc định dry-run. Gửi thật cần checkbox bật và xác nhận riêng có Bot, nhân viên, Chat ID/Topic ID, nội dung. General dùng thread mặc định; Topic khác truyền `message_thread_id`.
- Mỗi yêu cầu gửi thật có Event ID, ghi `pending` trước HTTP, rồi `sent` với Message ID, `failed` khi Telegram từ chối rõ, hoặc `unknown` khi mạng/timeout/5xx/kết quả sai đích chưa xác định. Không tự retry thao tác gửi; Event ID đã ghi không được gửi lại. Chỉ tạo yêu cầu mới sau khi kiểm tra tin trong Telegram. Pending còn lại sau crash cũng không tự gửi lại.
- Bot Token vẫn DPAPI, không hiện lại, không log/export. Lỗi HTTP loại bỏ URI có token; lỗi Telegram che token. `retry_after` chặn gọi lại trong thời gian cooldown, không tự gửi lặp.
- SQLite Admin nâng schema v1 → v2, giữ nhân viên/quyền/nhóm/Topic/gán cũ. Thêm metadata discovery, Bot checkpoints và lịch sử gửi thử. Backup database không chứa session/token DPAPI.

## Cách chạy trên máy này

1. Mở `E:\toolDL\TelegramControl.Client.exe` → bấm **Đăng nhập Telegram (QR)** ngay trên đầu cửa sổ. Khi đã kết nối, nút đổi thành **Tài khoản Telegram** để mở quản lý kết nối.
2. Hoặc vào **Bot Telegram** → **Đăng nhập Telegram (QR)** → quét và xác nhận trong Telegram; nhập 2FA trong app nếu được yêu cầu. Tool không tự lấy phiên Telegram Desktop/Web. Tài khoản Reader phải có quyền vào nhóm nguồn.
3. Bấm **Lấy nhóm từ Reader**, chọn một nhóm. Topic đã lưu hiện ngay; bấm **Lấy Topic từ Reader** nếu cần làm mới. Có thể nhập nhóm/Topic hoặc private link thủ công.
4. Tab **Nhân viên** tạo/sửa nhân viên. Quay lại **Bot Telegram**, chọn nhóm → Topic → nhân viên, chọn loại thông báo và **Lưu gán nhân viên**. Topic không tạo quyền đọc riêng trong cùng nhóm.
5. Nhập Bot Token tại PasswordBox → **Lưu Token an toàn** → **Kết nối / Kiểm tra Bot**. Thêm Bot vào nhóm và cấp quyền gửi phù hợp trong Telegram.
6. Chọn nhóm → **Kiểm tra nhóm bằng Bot**. Chọn lại Topic/nhân viên nếu thao tác làm mới thay đổi lựa chọn.
7. Bấm **Gửi thử đúng Topic**. Để checkbox tắt để preview không gửi mạng. Muốn kiểm tra thật: bật **Cho phép gửi thử THẬT**, kiểm tra nội dung/đích rồi xác nhận. Mỗi lần xác nhận gửi tối đa một tin, không gửi hàng loạt cho toàn bộ nhân viên.
8. Kiểm tra kết quả trong dialog và **Nhật ký & Cài đặt**. `sent` chỉ là Telegram cấp Message ID; không có nghĩa nhân viên đã đọc hoặc trả lời.

Nếu chỉ dùng Bot và không có Reader: nhập nhóm thủ công rồi kiểm tra quyền Bot. **Nhận cập nhật Bot riêng** chỉ dùng token dành riêng cho app và sau khi đọc cảnh báo; không dùng token webhook hoặc polling của GAS. API không có chức năng lấy toàn bộ danh sách nhóm/Topic lịch sử cho Bot.

Đóng app sẽ dừng Reader. Chưa có Windows Service 24/24 hoặc polling Bot tự chạy nền. Reader có tự phục hồi transport trong tiến trình qua WTelegramClient; nếu phiên lỗi/mạng không phục hồi thì trạng thái báo chưa online và cho kết nối lại. Discovery lấy theo yêu cầu, không quét lịch sử nội dung khách hoặc kích hoạt nhận diện AI trong Admin.

Nút **Hủy yêu cầu hiện tại** dừng thao tác mạng đang chờ mà không bắt buộc đóng app. Nếu hủy giữa lúc gửi tin thì kết quả có thể chưa rõ; kiểm tra Telegram và nhật ký trước khi tạo yêu cầu gửi mới.

## Kiểm thử và giới hạn nghiệm thu

Từ `E:\toolDL\Project`:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\test-personal.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build-personal.ps1
```

Test dùng HTTP handler giả lập hoàn toàn, database tạm và session giả; không dùng Bot Token thật, không đăng nhập Telegram thật và không gửi tin thật. Có các ca: ID conversion, migration giữ dữ liệu, Topic nhầm nhóm, discovery/checkpoint atomic, webhook conflict, 401/403/429/5xx, timeout/unknown, redaction, bật/tắt gửi thật, idempotency, và gán DƯƠNG/KIỀU/HIẾU đúng Topic. Giữ toàn bộ test M1/cá nhân và render sáu tab.

Kết quả ngày 16/11/2026: **179 kiểm tra đã qua**, tại `test-results/personal-20261116-124804-a93d05/`; các ảnh `admin-v3-tab-0.png` đến `admin-v3-tab-5.png` là UI WPF thật với dữ liệu tổng hợp, không phải dữ liệu production.

Build toàn solution: **0 warning, 0 error**. Kiểm tra script/đường dẫn đã qua. EXE nén tự chứa xuất tại `E:\toolDL\TelegramControl.Client.exe`, dung lượng khoảng 67 MB; không cần cài thêm .NET.

### Giao diện cơ bản Sáng / Tối

Giao diện WPF dùng màu phẳng, cửa sổ Windows tiêu chuẩn, viền nhẹ và bảng dữ liệu gọn. Đã bỏ neon, gradient, glow, logo trang trí và thanh trạng thái dạng thẻ. Giữ sáu tab, panel chi tiết nhân viên và toàn bộ nghiệp vụ M2.

Chọn **Giao diện → Sáng / Tối** ở góc trên bên phải. Mặc định Sáng; chuyển theme tại chỗ, giữ dữ liệu/lựa chọn hiện tại và tự lưu cho lần mở sau. Hộp thoại cấu hình và đăng nhập Reader dùng cùng theme. Không thay đổi session hoặc token khi đổi giao diện.

Test render sáu tab ở cả hai theme, kiểm tra độ tương phản, lựa chọn trong dropdown và lưu/khôi phục theme. Ảnh nằm trong thư mục test-results, dùng dữ liệu kiểm thử riêng; app production không seed dữ liệu minh họa.

Kết quả giao diện đơn giản: **188 checks pass**, `test-results/personal-20261116-135019-b3905b/`. Ảnh theme tối: `admin-v3-tab-*.png`; theme sáng: `admin-light-tab-*.png`. Chọn theme không thay đổi dữ liệu hoặc lựa chọn nhân viên/Topic hiện tại.

**Cần nghiệm thu live tại máy Admin:** xác nhận QR/2FA bằng tài khoản của bạn, Bot Token hợp lệ, quyền nhóm thật và một lần gửi thử đã duyệt. Kết quả giả lập không thay thế việc kiểm tra quyền hoặc phản hồi Telegram thật.

Chưa triển khai M3 Balance/ACK/hạn mức/lệnh nhân viên, M5 Windows Service/reliability 24/24. Sheets dùng Apps Script, hỗ trợ nhiều nguồn Balance và hai đích log mẫu 6 cột; xem [hướng dẫn Sheets](GOOGLE_SHEETS_3_LINK.md). Apps Script có khóa tuần tự theo deployment; chưa có outbox/khóa phân tán đầy đủ của M4 cho mọi app. Không ghi công thức, số dư, hạn mức Sheets; không có AI tự trả lời.

Tham chiếu chính thức: [Bot API](https://core.telegram.org/bots/api), [QR login](https://core.telegram.org/api/qr-login), [WTelegramClient](https://github.com/wiz0u/WTelegramClient).

Kiểm tra nút đăng nhập luôn hiện trên header và phần kết nối mở sẵn: **190 checks pass**, `test-results/personal-20261116-141623-e7a6c2/`.

Cửa sổ đăng nhập chỉ giữ QR và hướng dẫn quét ngắn; đã bỏ nút mở app/Web cùng phần giải thích/footer. Bấm X để hủy, mã hết hạn vẫn tự đổi và 2FA vẫn được yêu cầu nếu tài khoản bật.
