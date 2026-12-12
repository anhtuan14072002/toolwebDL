# Telegram Control – Admin | Đặc tả V3 cho Codex

> **Mục tiêu:** Cập nhật dự án C# Windows hiện có theo bản preview **6 tab tinh giản** đã được duyệt về hướng thiết kế. Đây là yêu cầu phát triển, **không phải mô tả tính năng đã hoạt động**. Codex phải kiểm tra source hiện tại trước khi sửa; giữ những nghiệp vụ Balance đang đúng và không phá dữ liệu.

## 0. Bối cảnh và quyết định đã chốt

- **Máy tính Admin là máy chạy chính 24/24**: chạy Telegram Reader, Balance Monitor, Notification Bot, lưu SQLite và đồng bộ Google Sheets. Không yêu cầu server thứ hai.
- **Giao diện:** Windows C# (ưu tiên WPF/.NET phù hợp source hiện có), dark navy + cyan neon, bảng dữ liệu rõ ràng, responsive khi thay đổi kích thước cửa sổ. Không làm lại thành HTML demo nếu đang có dự án WPF.
- **6 tab chính:** (1) Tổng quan, (2) Nhân viên, (3) Cảnh báo Balance, (4) Bot Telegram, (5) Google Sheets, (6) Nhật ký & Cài đặt.
- **Bỏ tab Phân quyền riêng** ở giai đoạn này: cấu hình quyền cần thiết nằm trong chi tiết nhân viên, có kiểm tra ở lớp nghiệp vụ.
- **Tạm bỏ tab Tin nhắn AI** và mọi chức năng AI tự động trả lời. Khách hàng **chỉ được con người trả lời**. Việc AI xác định tin cần trả lời sẽ thiết kế logic riêng sau; không tự suy đoán và không tự gửi trả lời.
- **Bỏ cột “Mã KH”** trên giao diện Khách hàng/Cảnh báo; hiển thị **tên khách hàng**, nhóm/Topic và số dư. Nội bộ vẫn phải có ID ổn định để tránh nhầm khách trùng tên.
- **Bỏ biểu đồ “cảnh báo theo nguồn”** và những thống kê rườm rà chưa có giá trị. Tập trung trạng thái vận hành, tên nhân viên và cảnh báo cần xử lý.
- **Chi tiết nhân viên** gộp vào tab Nhân viên; **nhật ký hệ thống và cài đặt** gộp một tab có subtab nếu cần.
- **Không tự ý thay đổi công thức Balance/Google Sheets:** Admin sẽ cung cấp logic và công thức sau. Đánh dấu rõ phần nào cần chờ thông số.

## 1. Tab Tổng quan

### Giao diện
- Header: Telegram Control – Admin; tình trạng Telegram, Bot thông báo, Google Sheets, SQLite.
- KPI gọn: số nhân viên, cảnh báo Balance đang chờ, đã xử lý hôm nay, tin cần trả lời **chỉ khi module này được bật sau này** (ẩn KPI nếu chưa có nguồn dữ liệu thật).
- **Bảng nhân viên dạng compact**, không dùng một card lớn cho mỗi nhân viên: Tên, Topic thông báo, việc đang xử lý, trạng thái; tìm kiếm và nút xem tất cả.
- Danh sách cảnh báo Balance gần đây: thời gian, **tên khách**, số dư, hạn mức, trạng thái, nút mở chi tiết.
- Trạng thái dịch vụ và thời điểm đồng bộ gần nhất; không hiển thị “online” giả.

### Hành vi
- Click nhân viên → tab Nhân viên, chọn đúng người.
- Click cảnh báo → tab Cảnh báo Balance, chọn đúng bản ghi.
- Số liệu lấy từ DB/service thật; khi chưa kết nối hiện trạng thái “Chưa cấu hình”/“Không có dữ liệu”, không tạo dữ liệu mẫu trong production.

## 2. Tab Nhân viên

### Danh sách
- Tìm theo tên/username; bảng nhiều dòng, phân trang hoặc virtualized list, hỗ trợ hàng chục/hàng trăm nhân viên.
- Cột tối thiểu: Tên nhân viên, Topic nhận thông báo, trạng thái, thao tác. Không ép hiển thị KPI không cần thiết.
- Thêm, sửa, tạm ngưng, xóa mềm; xác nhận thao tác quan trọng.

### Chi tiết nhân viên (panel bên phải hoặc dialog)
- Tên hiển thị, Telegram User ID (khi liên kết), username nếu có, ca làm việc (tùy chọn), ghi chú.
- Nhóm/Topic nhận thông báo; quyền sử dụng lệnh bot; danh sách nguồn/nhóm được theo dõi nếu nghiệp vụ yêu cầu.
- Lịch sử thao tác và log thay đổi cấu hình.
- Quyền điều chỉnh hạn mức chỉ có hiệu lực nếu Admin cấp, có xác thực người ra lệnh và audit log.
- Không coi tên hiển thị hoặc username là định danh bảo mật; dùng Telegram numeric User ID đã liên kết.

## 3. Tab Cảnh báo Balance

### Danh sách
- Bảng: thời gian, **tên khách hàng**, nguồn/nhóm nếu cần, số dư, hạn mức, trạng thái, thao tác.
- Lọc theo trạng thái, nhân viên/nguồn và tìm tên khách; nút làm mới.
- Chi tiết cảnh báo cho biết điều kiện kích hoạt, lịch sử gửi, ACK và người thao tác.
- Các điều kiện Balance và nhịp gửi hiện có phải được đối chiếu với code GAS/source thực tế trước khi thay đổi.

### Thông báo thủ công
- Nút **Tạo thông báo thủ công**: chọn khách hoặc nhập nội dung có kiểm soát, chọn nhóm/Topic đích, xem trước, gửi thử, xác nhận gửi thật.
- Có trạng thái pending/sent/failed, chống gửi trùng, retry có giới hạn, log ai gửi.
- Không gửi thật trong chế độ demo/test nếu chưa bật cấu hình rõ ràng.

### Chỉnh hạn mức
- Admin chỉnh trực tiếp trong app, thấy giá trị cũ/mới, xác nhận và ghi log.
- Nếu nhân viên được cấp quyền, có thể đề nghị chỉnh qua bot theo cú pháp **ví dụ** `/hanmuc <tên khách hàng> <số tiền>`; đây là cú pháp đề xuất, có thể đổi theo yêu cầu thực tế.
- **Không cập nhật ngay chỉ từ chuỗi tên khách**: bot phải xác định đúng khách bằng ID nội bộ/nguồn, xử lý trùng tên, kiểm tra quyền theo Telegram User ID, yêu cầu xác nhận trước khi ghi.
- Chỉ ghi về Google Sheets nếu mapping cột, phạm vi và công thức được Admin xác nhận; không ghi đè ô công thức. Lưu old/new value, actor, thời điểm, nguồn, kết quả đồng bộ.

## 4. Tab Bot Telegram

### Kết nối và vận hành
- Cấu hình Bot Token an toàn; kết nối, ngắt kết nối, kiểm tra bot, gửi thử; hiển thị lỗi cụ thể.
- Cho phép chỉnh thủ công từ app: bật/tắt loại cảnh báo, cấu hình lịch nhắc, mẫu nội dung, Topic đích, quyền lệnh bot, gửi thông báo thủ công.
- Không hiển thị đầy đủ token sau khi lưu; không ghi token vào log.

### Chọn nhóm → Topic (yêu cầu quan trọng)
- Cột trái: **Danh sách nhóm Telegram** mà tài khoản/bot có thể truy cập và đã được phát hiện/lưu.
- Click một nhóm → cột giữa **hiển thị Topic thuộc nhóm đang chọn**; tìm kiếm Topic, chọn một hoặc nhiều Topic nếu phù hợp.
- Cột phải: gán nhân viên → Topic, chọn loại thông báo (Balance, thông báo thủ công, nhắc việc, cảnh báo lỗi), bật/tắt và lưu.
- Có khả năng nhập link/ID Topic thủ công và kiểm tra gửi thử.
- **Giới hạn Telegram:** Bot API không cung cấp endpoint liệt kê đầy đủ mọi Topic trong một nhóm. Danh sách phải dựa trên Topic do bot tạo, Topic được quan sát/lưu, hoặc Admin nhập; ghi rõ “chưa phát hiện đủ Topic” nếu cần.
- Một nhóm Forum có nhiều Topic không có nghĩa mỗi nhân viên có quyền riêng trên Topic. Không hứa cô lập quyền xem giữa nhân viên trong cùng nhóm.

### Nút “Đi tới tin nhắn” và hành vi
- Khi có thông báo tin khách cần người xử lý (module này triển khai sau khi logic được duyệt), bot có thể đính kèm URL mở tin nhắn gốc trong Telegram nếu người nhận có quyền vào nhóm nguồn.
- Link phải được xây dựng/kiểm thử theo loại chat, forum topic và message ID thật; không giả định mọi link cùng một định dạng.
- Nếu cần log ai đã bấm nút, **nút URL thông thường không báo sự kiện click về bot**. Cần một bước callback xác thực người bấm rồi trả link, hoặc một endpoint chuyển hướng có xác thực; log là **“đã yêu cầu mở link”**, không phải bằng chứng đã đọc.
- **Không suy đoán nhân viên đã đọc hoặc cố tình bỏ qua** từ việc thiếu click/reply. Phản hồi thật chỉ được đánh dấu khi đối chiếu được tài khoản gửi, chat/topic, thời gian và ngữ cảnh; cho phép xử lý thủ công có lý do.

## 5. Tab Google Sheets

### Ba loại cấu hình tách biệt
1. **Nguồn dữ liệu Balance**: chọn Spreadsheet, worksheet, mapping cột tên khách/ID ổn định/theo dõi/số dư/hạn mức, chu kỳ đồng bộ.
2. **Đích log hành vi**: chọn Spreadsheet và worksheet riêng, ví dụ `EMPLOYEE_ACTIVITY_LOG`.
3. **Đích lưu thông báo/cảnh báo**: chọn Spreadsheet và worksheet riêng, ví dụ `NOTIFICATION_LOG` hoặc `BALANCE_ALERTS`.

### UI/Chức năng
- Nhập Spreadsheet URL/ID, chọn worksheet từ danh sách nếu có quyền, kiểm tra kết nối, xem trước cột và dữ liệu, lưu mapping, đồng bộ ngay.
- Cho phép chọn **bảng nào cần log, bảng nào cần nhận thông báo**, bật/tắt từng loại sự kiện và từng nguồn; không mặc định tất cả cùng một sheet.
- Hiển thị lịch sử đồng bộ, số hàng thành công/thất bại, lỗi quyền, retry.
- Tránh trùng log bằng Event ID ổn định; SQLite outbox trước, worker đồng bộ lên Sheets và ghi nhận kết quả. Không mất log khi mạng lỗi.
- Không tự ý thay đổi công thức hoặc vị trí cột trong sheet đang vận hành; chờ Admin cung cấp công thức và quy tắc cụ thể.
- Google service account credentials chỉ nằm trên máy Admin, bảo vệ file/quyền truy cập; không in bí mật ra log.

## 6. Tab Nhật ký & Cài đặt

### Nhật ký
- Subtab **Nhật ký hoạt động**: thời gian, nhân viên, khách (tên), sự kiện, kết quả, nguồn/Topic, người thao tác, ghi chú.
- Loại sự kiện: bot gửi thông báo, yêu cầu mở tin, ACK, trả lời được xác minh, nhắc lại, quá hạn, thay đổi hạn mức, thay đổi cấu hình, lỗi đồng bộ.
- Lọc theo nhân viên, loại sự kiện, thời gian; tìm kiếm, xem chi tiết, xuất Excel/CSV nếu có quyền.
- Log **append-only**, không cho nhân viên sửa/xóa; phân biệt event được xác minh với suy luận theo thời gian.

### Cài đặt
- Subtab **Chung**: giao diện, khởi động cùng Windows, ngôn ngữ, múi giờ, chế độ demo/dry-run.
- **Thông báo**: ngưỡng thời gian, nhắc lại, lịch làm việc, quy tắc escalation (chỉ khi module liên quan đã triển khai).
- **Sao lưu & Dữ liệu**: backup SQLite, khôi phục có xác nhận, retention logs, xuất cấu hình không chứa secret.
- **Kết nối**: Telegram Reader, Notification Bot, Google Sheets, trạng thái và lỗi.

## 7. Kiến trúc kỹ thuật và ranh giới module

Đề xuất cấu trúc (điều chỉnh theo code hiện có, tránh tạo project thừa):

```text
TelegramControl.sln
  TelegramControl.Admin.Wpf/       # 6 tab + MVVM
  TelegramControl.Core/            # Domain, business rules, interfaces
  TelegramControl.Infrastructure/  # SQLite, Google Sheets, Telegram clients
  TelegramControl.Workers/         # Balance polling, bot polling, Sheets outbox
  TelegramControl.Tests/           # Unit/integration tests
```

- Nếu app UI có thể đóng nhưng bot phải chạy 24/24, đặt worker trong **Windows Service** riêng trên **cùng máy Admin**. Không cần server từ xa; UI gọi service qua IPC/localhost có xác thực. Không nhét toàn bộ vòng lặp bot vào WPF UI thread.
- Nếu chủ đích chỉ chạy khi app mở, phải hiển thị rõ hệ thống sẽ dừng khi đóng app; ưu tiên Service để vận hành ổn định.
- SQLite dùng migrations và unique constraints cho message/event/alert ID, transaction cho thay đổi hạn mức và outbox.
- Mọi thao tác bot từ nhân viên kiểm tra quyền theo Telegram User ID; các quyền nhạy cảm phải kiểm tra ở service layer, không chỉ ẩn nút WPF.
- Không hardcode token, API hash, Google credentials; sử dụng Windows credential protection/DPAPI hoặc secret storage phù hợp. Telegram MTProto dùng API ID/Hash của ứng dụng đã đăng ký; người dùng cuối không phải nhập nếu được cấu hình sẵn, nhưng không thể tự suy ra API hash từ đăng nhập.
- Có cơ chế retry/backoff, rate-limit Telegram, idempotency, structured logging và trạng thái offline.

## 8. Định nghĩa dữ liệu tối thiểu

- `Employees`: EmployeeId, DisplayName, TelegramUserId, Status, Notes.
- `TelegramGroups`: ChatId, Title, Kind, LastSeenAt.
- `TelegramTopics`: ChatId, TopicId, Title, DiscoverySource, LastSeenAt.
- `EmployeeTopicAssignments`: EmployeeId, ChatId, TopicId, NotificationTypes, Enabled.
- `EmployeePermissions`: EmployeeId, PermissionKey, GrantedBy, UpdatedAt.
- `Customers`: CustomerId (stable internal key), DisplayName, SourceId, ChatId, TopicId.
- `BalanceAlerts`: AlertId, CustomerId, Balance, Limit, Rule, Status, CreatedAt.
- `NotificationDeliveries`: DeliveryId, AlertId/EventId, ChatId, TopicId, TelegramMessageId, Status.
- `ActivityEvents`: EventId, EmployeeId, CustomerId nullable, EventType, EvidenceLevel, OccurredAt, Metadata.
- `SheetsConnections` / `SheetsMappings` / `SheetsOutbox`: cấu hình nguồn/đích, mappings, trạng thái retry và event ID.
- `AuditLog`: ActorId, Action, OldValue, NewValue, Timestamp, Outcome.

Tất cả bảng cần indexes, foreign keys phù hợp, migration không phá dữ liệu hiện có. Không dùng tên khách hàng làm primary key.

## 9. Tiêu chí nghiệm thu / checklist test

- [ ] Build thành công trên Windows, không chỉ có ảnh preview.
- [ ] Có đúng **6 tab chính**, không có tab Phân quyền hoặc AI Reply riêng trong phiên bản này.
- [ ] Thêm 20+ nhân viên: danh sách vẫn dễ đọc, tìm kiếm nhanh, không cần kéo qua card lớn.
- [ ] Chọn một nhóm Telegram: danh sách Topic tương ứng đổi đúng; hỗ trợ Topic chưa phát hiện bằng nhập thủ công.
- [ ] Gán DƯƠNG → Topic DƯƠNG, KIỀU → Topic KIỀU, HIẾU → Topic HIẾU; gửi thử đến đúng Topic.
- [ ] Tạo thông báo Balance thủ công ở dry-run không gửi thật; bật gửi thật phải có xác nhận.
- [ ] Chỉnh hạn mức qua app và lệnh bot: kiểm tra quyền, xử lý khách trùng tên, yêu cầu xác nhận, audit old/new.
- [ ] Không có cột mã khách trên giao diện cảnh báo; dữ liệu nội bộ vẫn phân biệt được khách trùng tên.
- [ ] Chọn được 3 cấu hình Google Sheets độc lập: nguồn Balance, đích log, đích thông báo.
- [ ] Mất mạng Google Sheets: outbox giữ log và đồng bộ lại không trùng khi phục hồi.
- [ ] Click “Đi tới” không bị ghi sai thành “Đã đọc”; không đánh dấu “Đã trả lời” nếu chưa có bằng chứng.
- [ ] Không có AI tự động gửi tin nhắn trả lời khách.
- [ ] Đóng Admin UI nhưng Windows Service vẫn hoạt động (nếu chọn mô hình service).
- [ ] Không lộ bot token, Telegram session, Google credentials trong UI/log/export.

## 10. Các thông tin Admin cần chuẩn bị

1. Source code hiện tại (để Codex đọc và nâng cấp thay vì viết đè), bản GAS Balance gốc nếu cần giữ chính xác logic cũ.
2. Danh sách nguồn Google Sheets, spreadsheet IDs/URLs, tên worksheet, mapping cột, các công thức hiện tại và quyền truy cập service account.
3. Nhóm Telegram nguồn, nhóm nhận thông báo, Topic IDs/links hoặc cách phát hiện Topic; bot cần được thêm vào nhóm và cấp quyền phù hợp.
4. Danh sách nhân viên, Telegram User ID sau khi liên kết, nhóm/Topic nhận thông báo, quyền dùng lệnh bot.
5. Quy tắc Balance chính xác: điều kiện cảnh báo, hạn mức, lịch nhắc, ACK, báo cáo và ai được chỉnh sửa.
6. Thời gian làm việc/SLA nếu muốn theo dõi chậm xử lý; quy tắc xác định một tin nhắn đã được trả lời sẽ chốt **sau**, không suy đoán.
7. Thông tin bí mật (bot token, API hash, credentials) chỉ nhập vào app hoặc secret store cục bộ; **không dán vào tài liệu Markdown hay chat**.

## 11. Lộ trình triển khai Codex

**M1 — UI thật + dữ liệu cục bộ:** 6 tab WPF, navigation, MVVM, SQLite migration, quản lý nhân viên, bảng Balance và cấu hình Sheets/Bot có validation, dry-run. Build/test.

**M2 — Telegram groups/topics:** Kết nối Telegram Reader/Bot, discovery nhóm/Topic có giới hạn rõ ràng, gán Topic nhân viên, gửi thử đúng Topic. Build/test.

**M3 — Balance:** Giữ/đối chiếu logic nguồn thật, cảnh báo tự động, tạo thủ công, ACK, chỉnh hạn mức qua app và bot có xác thực. Build/test.

**M4 — Google Sheets:** Chọn bảng/tab/mapping, log và thông báo, outbox retry/idempotency, đối chiếu công thức Admin cung cấp. Build/test.

**M5 — Audit & reliability:** Nhật ký, báo cáo gọn, service 24/24, backup, xử lý offline, test lỗi và bảo mật. Build/test.

**M6 — Tương tác tin nhắn nhân viên (để sau):** Chỉ thiết kế sau khi Admin chốt logic nhận diện tin cần trả lời và xác minh phản hồi; **không làm AI auto-reply**.

## 12. Prompt dùng trong Codex PC

> Đọc `CODEX_TELEGRAM_CONTROL_V3_6_TABS.md` và kiểm tra toàn bộ source code trong thư mục hiện tại. Hãy cập nhật dự án theo **6 tab tinh giản**, không tạo UI HTML demo và không xóa nghiệp vụ đang hoạt động. Trước tiên lập bảng đối chiếu chức năng hiện có với đặc tả, nêu điểm chưa rõ và thực hiện M1: WPF thật, quản lý nhân viên, SQLite migration, cấu hình nhóm→Topic và Google Sheets ở chế độ dry-run. Build, chạy test và cung cấp hướng dẫn chạy trên Windows cùng danh sách tính năng đã hoàn thành/chưa hoàn thành. Không triển khai AI tự trả lời khách. Không ghi đè dữ liệu Google Sheets thật khi chưa được xác nhận.
