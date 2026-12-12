# Xác minh app Telegram cá nhân độc lập

Ngày 16/11/2026, Windows x64, workspace `E:\toolDL`.

## Kết quả đã chạy

Cập nhật QR + mở app/Web: **110 checks pass** tại `test-results/personal-20261116-024933-df1588/`. Đã bỏ lựa chọn số điện thoại khỏi luồng UI; bấm Kết nối mở QR trực tiếp. Nút app dùng token mới nhất, không có handler thì mở Web; nút Web không đưa token vào URL trình duyệt. Test chặn mở ứng dụng ngoài bằng delegate, xác minh target và xóa token ở bước 2FA. Chưa kiểm thử chấp nhận link qua app/Web thật; mở Web không được xem là hoàn thành đăng nhập.

Cập nhật phát hành: đã tạo ứng dụng Telegram và cấu hình khóa thật cục bộ (Git ignore), nhúng cấu hình vào EXE; không commit khóa. Đã bật `EnableCompressionInSingleFile`: EXE giảm từ 143.935.853 xuống 66.717.533 byte (53,6%), build thành công và quan sát được cửa sổ app sau khởi động. Chưa xác minh đăng nhập tài khoản Telegram thật. Dự án/Git đã chuyển vào `E:\toolDL\Project`; build và launcher trỏ tới EXE tại thư mục cha. Các ghi nhận thiếu khóa dưới đây mô tả trạng thái trước khi cấu hình.

Cập nhật đóng gói một EXE: **107 checks pass** tại `test-results/personal-20261116-022458-2cca1f/`. Publish self-contained/single-file thành công; `artifacts/Personal/` chỉ còn `TelegramControl.Client.exe`, bao gồm thư viện native tự giải nén. Cấu hình ứng dụng được nhúng bằng EmbeddedResource khi nhà phát hành cung cấp khóa thật. Đã dọn các thư mục publish Admin/Client/Server và ZIP cũ trong artifacts, giữ mã nguồn và dữ liệu người dùng. Workspace vẫn chưa có API ID/hash thật nên EXE hiện tại chưa thể đăng nhập Telegram.

Cập nhật luồng đăng nhập đầy đủ: **107 checks pass** tại `test-results/personal-20261116-021734-22c069/`; build toàn solution thành công. Nhân viên chọn số điện thoại/OTP/2FA hoặc QR; không còn trường nhập API ID/hash trong UI. Test đã kiểm tra prompt được phép, hủy prompt đang chờ, nhận diện session hết hiệu lực, hai nút chọn cách đăng nhập thật, DPAPI/temp cleanup, yêu cầu tải bù sau mất mạng, checkpoint theo chat và migration DB v1→v2 không mất task.

Tải bù mới phân trang 100 tin, xử lý từng trang và ghi checkpoint sau thành công; đã bỏ giới hạn tổng 5.000 tin và bộ đệm toàn bộ lịch sử. Sau nối lại, app không tiếp tục nhắc cho tới khi đồng bộ xong. Auto-resume khi mở app không hỏi lại OTP; mạng chưa có thì thử lại mỗi 30 giây với phiên đã lưu. Người dùng chủ động Ngắt kết nối sẽ dừng timer, không bị tự nối lại ngay.

Release mặc định yêu cầu cấu hình ứng dụng thật từ nhà phát hành (`scripts/configure-telegram-app.ps1` → `scripts/build-personal.ps1`). Hiện workspace chỉ có file mẫu, không có khóa thật. Do đó chưa thể chạy auth live hoặc tạo bản phát hành nhân viên đã cấu hình; gói `DEV-UNCONFIGURED` chỉ phục vụ kiểm tra giao diện. Đây là dữ liệu còn thiếu, không phải yêu cầu nhân viên nhập API.

Các ghi nhận 83/73/61 checks bên dưới là lịch sử các bản trước. Phần "Nâng cao" nhập API và giới hạn 5.000 tin đã được thay thế như mô tả trên. Chưa kiểm thử OTP/2FA/QR, server-side logout, gap recovery qua Telegram thật; không tuyên bố các luồng live đã chạy.

Cập nhật đăng nhập QR: **83 checks pass** tại `test-results/personal-20261116-020140-8cfe9c/`. Kiểm tra mới: cho phép đăng nhập QR không có số điện thoại; nạp cấu hình khóa ứng dụng đóng gói; chỉ xuất ApiId/ApiHash, không danh tính/session nhân viên; từ chối cấu hình sai; tạo bitmap QR cục bộ, từ chối URL khác, token mới thay bitmap, bước 2FA xóa QR cũ, đóng QR hủy yêu cầu. Token trong ảnh test là chuỗi tổng hợp không thể đăng nhập. Không kiểm thử xác nhận QR/2FA live vì chưa có API ID/hash thật và người dùng chưa đăng nhập trực tiếp.

QR là luồng mới trong WTelegramClient, không tự lấy API ID/hash từ Telegram Web/Desktop. Khóa ứng dụng là điều kiện bắt buộc trước khi xin QR; phần này chuyển vào thiết lập nâng cao và file đóng gói, không gán khóa giả. Phiên hết hiệu lực được bỏ cục bộ khi Telegram báo SESSION_REVOKED/SESSION_EXPIRED/AUTH_KEY_UNREGISTERED để người dùng quét lại.

Cập nhật giao diện theo ảnh tham chiếu: theme tối, sidebar sáu mục, thẻ tin nhắn, chip lọc, trạng thái Online/Offline thật và Cài đặt chứa setup Telegram. **73 kiểm tra đã pass** tại `test-results/personal-20261116-014649-1ac5c3/`. Kiểm tra mới bao gồm truy vấn tổng hợp theo phạm vi, dữ liệu Khách hàng/Lịch sử/Báo cáo, render cả sáu trang, độ tương phản chữ và thao tác Done từ nút trên card thực sự đổi trạng thái DB rồi bỏ card khỏi danh sách active. Ảnh render có ba tin tổng hợp chỉ nằm trong thư mục test; app thật không seed dữ liệu đó.

Các mục Khách hàng/Cảnh báo/Báo cáo dùng công việc Telegram cục bộ, không tuyên bố đã tích hợp số dư/khách từ GAS. Phần dưới là ghi nhận kiểm thử ở các phiên trước khi đổi giao diện.

- Build toàn `TelegramControl.slnx` Release thành công: **0 warning, 0 error**.
- `scripts/test.ps1` / `scripts/test-personal.ps1`: **61 checks pass** với dữ liệu Telegram tổng hợp, không đăng nhập hoặc gửi tin Telegram.
- Rules: câu hỏi, nhắc tên, từ khóa tiếng Việt không dấu; bỏ qua bot/tin của chính mình/tin thường.
- Scoping: chỉ chat/topic đã bật, bỏ lịch sử trước thời điểm bắt đầu, tắt chat/topic sẽ ẩn và dừng nhắc.
- SQLite: dedupe update, nhắc 5 phút, không nhắc trùng trong cùng deadline, Snooze/Ignore/Done, restart giữ dữ liệu, DB riêng từng tài khoản.
- Reply evidence: chỉ own direct reply đúng chat/topic/message; không auto-resolve khi mở link, reply nhầm topic, khác chat, sửa tin của mình, hoặc gửi tin không Reply. Replayed original sau reply vẫn xử lý đúng; replay cũ không ghi đè nội dung đã sửa.
- Deleted messages ngừng nhắc; lịch sử công việc giữ qua reopen.
- DPAPI: ciphertext không chứa chuỗi secret test, đọc lại được bằng Windows user hiện tại, roundtrip settings đúng.
- Mapping TL: forum root/nested reply, General=1, account sender, anonymous channel sender, mention metadata, private correspondent và bỏ Saved Messages.
- WPF: render hai tab thật với dispatcher, bảng công việc hiển thị, không có màn hình đăng nhập Server/Admin. Ảnh layout là dữ liệu test tổng hợp.
- Lần test cuối: `test-results/personal-20261116-012655-ac7378/`.
- `scripts/build-personal.ps1`: publish self-contained win-x64, runtime **Microsoft.NETCore.App / Microsoft.WindowsDesktop.App 10.0.14**; native SQLite có trong thư mục publish.
- ZIP `artifacts/TelegramControl-Personal-win-x64.zip`: 411 entries, khoảng 65 MB; kiểm tra không có `.db`, `.bin`, `.session` hoặc thư mục data/test-results.
- Các script PowerShell parse thành công. Launcher mặc định chuyển sang app cá nhân; chế độ legacy chỉ chạy khi chủ động yêu cầu `-Legacy`.
- Server M1 local cũ đã dừng bằng `scripts/stop-local.ps1`, database cũ vẫn giữ nguyên.
- App publish đã mở trên desktop tại tab **Thiết lập Telegram & Chat**. Đã xem trực tiếp qua computer-use; ô API ID/hash/phone đang trống, trạng thái Chưa kết nối Telegram. Không nhập thông tin Telegram của người dùng qua automation.

## Chưa xác minh live

Chưa được cung cấp/cấu hình API ID/hash và chưa có người dùng đăng nhập trực tiếp, nên **chưa thể tuyên bố Telegram live hoạt động end-to-end**. Luồng OTP/2FA, nhận update thật, reconnect thật, quyền chat/forum và mở đúng tin trong Telegram Desktop cần thực hiện checklist ở `HUONG_DAN_APP_CA_NHAN.md`.

Không chỉnh sửa hoặc chạy lại GAS/trigger Balance. Không có AI provider bên ngoài, không tự gửi tin, không có Server/VPN/tên miền trong app độc lập. Đóng app hoặc sleep máy dừng theo dõi; nhắc việc là popup trong app. Công việc giữa các máy không đồng bộ.

Tải bù bổ sung giới hạn 5.000 tin/chat/lần và báo lỗi/tạm dừng nhắc khi chưa tải đủ. DB preview lưu cục bộ không mã hóa; chỉ cấu hình/session/checkpoint được DPAPI bảo vệ. Các giới hạn này được ghi trong hướng dẫn bàn giao.
