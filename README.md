# Ứng dụng quản lý tài nguyên – phiên bản 1

Hướng dẫn đầy đủ dành cho người dùng: [Hướng dẫn sử dụng phiên bản 1](HUONG-DAN-SU-DUNG-v1.md).

## Chạy ứng dụng

Cần Node.js 22 có hỗ trợ `node:sqlite`. Chạy `npm ci` trong thư mục ứng dụng để cài gói Telegram Reader. Trên Windows, nhấp đôi `start.cmd`, giữ cửa sổ lệnh mở và truy cập `http://127.0.0.1:8765`. Dữ liệu kho lưu trong `inventory.sqlite`; đóng ứng dụng trước khi sao lưu cơ sở dữ liệu và các tệp WAL/SHM còn lại.

## Telegram Control – Tin cần trả lời

Mở **Telegram Control → Tin cần trả lời → Cài đặt theo dõi** trong thanh bên. Thêm bot riêng vào các nhóm cần theo dõi. Cho bot quyền quản trị nhóm hoặc tắt **Group Privacy** bằng BotFather để bot đọc được tin nhắn thường. Nếu Telegram yêu cầu, thêm lại bot vào nhóm sau khi đổi Group Privacy. Chế độ Nhận và gửi cần bot có quyền đọc nhóm nguồn và một ứng dụng duy nhất xử lý cập nhật. Chế độ Chỉ gửi dùng được khi bản Windows hoặc webhook vẫn xử lý cập nhật.

Dán token vào ô cấu hình. Nhập mỗi Group ID trên một dòng, ví dụ -1001234567890. Để chọn topic, nhập -1001234567890: 1, 25. Trong liên kết tin nhắn riêng dạng t.me/c/1234567890/25/80, Group ID là -1001234567890, Topic ID là 25. Topic General có ID 1. Nhóm cơ bản không có liên kết từng tin như supergroup.

Ứng dụng nhận tin mới ở các nhóm đã chọn khi máy chủ đang chạy. Dấu hỏi và danh sách từ khóa giúp nhận diện tin cần trả lời. Có thể mở tin gốc, nhắc sau, bỏ qua và đánh dấu đã xử lý ngay trên web. Đến hạn nhắc, danh sách hiển thị trạng thái **Đã đến hạn**. Luồng này dùng bot nhóm và xử lý trạng thái trên web. Khi nhân viên được gán trả lời trực tiếp tin gốc trong cùng nhóm và Topic, web đánh dấu tin đó đã xử lý.

Token và nội dung bản xem trước được mã hóa trong SQLite bằng cơ chế lưu trữ bảo mật của ứng dụng. Khi dùng qua Internet, triển khai với HTTPS và xác thực theo Caddyfile trong thư mục deploy.

## Nhận tin song song với Balance trên Windows

1. Giữ **@botmonitor_dl_bot** ở chế độ **Chỉ gửi**. Web đọc bằng tài khoản Telegram Reader qua MTProto. Balance tiếp tục dùng bot hiện tại trên Windows.
2. Mở **Telegram Control → Tin cần trả lời → Cài đặt theo dõi → Tài khoản Telegram Reader → Kết nối bằng QR**. Dùng tài khoản đang tham gia các nhóm nguồn để quét mã. Thông tin ứng dụng được lấy từ thiết lập Reader của tool Windows. Phiên web được lưu mã hóa riêng, không chép phiên đăng nhập giữa hai ứng dụng.
3. Cho bot gửi quyền gửi tin vào các đích đã cấu hình. Mở **Bot Telegram → Quản lý nhóm / Topic → Kiểm tra quyền Telegram** để kiểm tra nhóm nhận. Quyền gửi vào nhóm chưa xác nhận quyền của một Topic cụ thể.
4. Bật gửi trong **Cấu hình thông báo** sau khi kiểm tra quyền. Dùng một tin mới trong Topic nguồn đã gán để thử. Mục **Lượt gửi tự động gần nhất** hiển thị nhóm, Topic và Message ID khi Telegram xác nhận đúng đích. Chỉ dùng một Reader để chuyển tiếp tin khách, tránh hai ứng dụng gửi cùng một thông báo.

## Telegram Control – Bot Telegram và Nhân viên

- **Bot Telegram → Gán theo nhân viên** tìm theo tên hoặc username rồi chọn một hoặc nhiều Topic. Mục **Quản lý nhóm / Topic** cho phép nhập nhóm, dán link Topic, bật theo dõi, xem người quản lý, sửa quyền thông báo và gửi thử. Gửi thử mặc định tạo lượt xem trước. Bật gửi thật và xác nhận đích để gửi qua bot.
- **Nhân viên** lưu tên, Telegram User ID, username, quyền bot, trạng thái và Chat ID/Topic ID nhận thông báo. Khi nhân viên có Topic được gán, dùng **Xác minh thành viên** để kiểm tra quyền thành viên qua bot.
- **Cấu hình thông báo** trong mục quản lý nhóm dùng để bật gửi tin mới đến nhân viên có Telegram User ID. Bot ưu tiên đích của từng nhân viên và dùng đích CSKH - Chung nếu đã cấu hình. Các đích phải có trong danh sách nhóm/Topic. Tùy chọn gửi tự động tắt mặc định. Hộp cấu hình hiển thị đích định tuyến của từng nhân viên theo các thiết lập đã lưu.
- Nút **Đồng bộ tin mới** lấy các cập nhật mà bot nhận được để ghi nhận nhóm/Topic. Dùng danh mục đã nhập từ bản Windows hoặc nhập link cho Topic chưa có cập nhật. Mục xác minh hiển thị tư cách thành viên của nhóm qua Bot API.

Lệnh nhập dữ liệu từ bản Windows sau khi đã đóng ứng dụng desktop:

    node --no-warnings import-telegram-admin.js <đường-dẫn-admin-v3.db> inventory.sqlite

Lệnh sao chép nhân viên chưa xóa, nhóm, Topic, trạng thái theo dõi, cấu hình đích nhận và lượt gán. Cấu hình bot và phiên đăng nhập được thiết lập riêng trên web. Lượt nhập sau giữ các bản ghi đã tồn tại.

## Kiểm thử

```powershell
node --no-warnings --test *.test.js
```

Kiểm thử Google Sheets và Telegram dùng phản hồi giả lập, không gửi dữ liệu thật. Token Telegram và khóa tài khoản dịch vụ Google được bảo vệ bằng Windows DPAPI theo tài khoản Windows hiện tại; thông tin tài nguyên Via trong cơ sở dữ liệu không được mã hóa.
