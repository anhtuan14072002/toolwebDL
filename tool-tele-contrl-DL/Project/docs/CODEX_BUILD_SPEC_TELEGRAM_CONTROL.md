# CODEX BUILD SPEC — Telegram Control (Server / Admin / Client)

> Ngôn ngữ sản phẩm: tiếng Việt. Nền tảng: Windows. Đây là **đặc tả triển khai** để mở trong Codex PC và phát triển phần mềm thật, **không phải tuyên bố hệ thống đã hoàn thiện**.
>
> Ưu tiên: phần mềm chạy thử end-to-end trên một máy Windows trước, sau đó triển khai server 24/7 và client ở các máy khác.

## 0. Chỉ thị cho Codex

Bạn là kỹ sư .NET full-stack. Hãy xây dựng một solution C# có **3 ứng dụng riêng**: Server, Admin, Client; backend dùng chung. Không chỉ tạo mockup. Làm theo các milestone bên dưới, mỗi milestone có hướng dẫn chạy, migration, unit/integration tests, và checklist nghiệm thu. Nếu thiếu bí mật/ID thật, sử dụng cấu hình placeholder, dữ liệu giả lập, và mô tả rõ tính năng nào chưa thể kết nối. **Không tự suy đoán logic Google Apps Script gốc hoặc tự bịa Telegram ID**.

**Yêu cầu đặc biệt:** Đầu tiên kiểm tra mã nguồn được cung cấp trong thư mục dự án (nếu có), lập báo cáo phần tái sử dụng được, lỗi build, và khác biệt giữa demo và bản thật. Không được coi bản HTML demo là backend sản xuất. Giữ 2 bot Telegram độc lập (Balance và AI) nếu cấu hình thực tế dùng 2 token.

## 1. Mục tiêu sản phẩm

- **Server App** trên Windows Server: chạy các worker 24/7 không phụ thuộc cửa sổ UI, xử lý Google Sheets, Telegram, AI, trạng thái và phân quyền.
- **Admin App**: đăng nhập từ máy quản trị, xem toàn bộ nguồn, quản lý tài khoản nhân viên, gán nguồn DƯƠNG/HIẾU/KIỀU và bật/tắt **từng quyền** trong giao diện, quản lý bot và tình trạng dịch vụ.
- **Client App**: nhân viên đăng nhập, chỉ xem dữ liệu và thực hiện chức năng đã được Admin cấp; nhận thông báo khách cần trả lời, bấm **Đi tới tin nhắn** để mở đúng tin nhắn Telegram trong topic, Nhắc sau, Đã xử lý theo quyền.
- App Admin/Client có thể đóng mà Server vẫn hoạt động. Cảnh báo Telegram vẫn được gửi khi không ai mở app.

## 2. Kiến trúc đề xuất

```text
Windows Server
  TelegramControl.Server.Host       ASP.NET Core HTTPS API + SignalR
  TelegramControl.Workers           Windows Service (Balance, AI, callbacks, schedules)
  TelegramControl.Data              EF Core + SQLite (dev/small production), migrations
  TelegramControl.Domain            business rules, permission model
  TelegramControl.Integrations      Telegram.Bot, WTelegramClient, Google Sheets, AI provider

Windows desktop
  TelegramControl.Admin.Wpf         WPF Admin.exe
  TelegramControl.Client.Wpf        WPF Client.exe
  TelegramControl.Contracts         API DTOs, shared contracts

Tests
  TelegramControl.UnitTests
  TelegramControl.IntegrationTests
```

- C# .NET LTS có SDK trên máy; dùng cùng phiên bản toàn solution. Nếu giữ .NET 10 từ dự án cũ, kiểm tra SDK/runtime/NuGet compatibility trước khi build.
- Admin/Client **chỉ giao tiếp API HTTPS**, không kết nối SQLite, Google credentials hoặc MTProto session trực tiếp.
- SignalR push cập nhật thông báo, quyền, trạng thái; fallback refresh khi mất kết nối.
- Môi trường test local: server `localhost` + Admin/Client trên cùng máy; production: server qua HTTPS/VPN (ví dụ Tailscale), không công khai SQLite/API quản trị.
- Windows Service khởi động cùng Windows, auto-restart khi lỗi, logs có cấu trúc, health checks. Server UI có thể chỉ là tiện ích giám sát/khởi tạo; worker không phụ thuộc GUI.
- Database ban đầu SQLite WAL, transaction, index, backup; nếu nhiều người dùng đồng thời hoặc tải tăng, thiết kế repository để chuyển PostgreSQL.

## 3. Server App — chức năng bắt buộc

### 3.1 Dashboard vận hành
- Trạng thái Balance Worker, AI Reader, Telegram bot gateways, Google Sheets, API, database.
- Thời điểm đồng bộ gần nhất, số lượng khách theo nguồn, số cảnh báo đang mở, số lỗi, queue length.
- Nhật ký có lọc, retry, và health diagnostics; không log token/mật khẩu/nội dung riêng tư không cần thiết.
- Cấu hình thời gian quét, múi giờ Việt Nam, dry-run/test mode, start/stop các worker có kiểm soát.

### 3.2 Balance Monitor
- Ba nguồn ban đầu: **DƯƠNG, KIỀU, HIẾU**, có thể thêm nguồn trong Admin.
- Mỗi nguồn có Spreadsheet ID, worksheet/range, ánh xạ cột: CustomerKey ổn định, khách hàng, Follow, Balance, Limit, Topic ID; validate trước khi kích hoạt.
- Chỉ theo dõi khách được đánh dấu Follow.
- Điều kiện cảnh báo theo yêu cầu cũ: số dư `< 0`, `= 0`, hoặc `<= hạn mức`; **không tự thêm ngưỡng dung sai $200**. Cần đối chiếu lại thứ tự ưu tiên/chi tiết với GAS gốc.
- Quy tắc cũ mong muốn: gửi 3 lần đầu cách nhau 2 phút; tiếp theo 120 phút/lần, kể cả sau ACK; triển khai state machine có dedupe, restart-safe và trạng thái gửi riêng theo đích General/Topic.
- Telegram Balance Bot gửi tới General và Topic nguồn tương ứng; ACK inline button, kiểm tra người thao tác, lưu ai ACK/khi nào, đồng bộ thông tin ACK trên các thông báo liên quan.
- Today Report theo phút `05,20,35,50` theo giờ Việt Nam; idempotency, không gửi lặp khi restart.
- Có dry-run để so sánh kết quả C# với GAS trước cutover.
- **Chưa thể cam kết tương đương GAS 100% khi chưa nhận toàn bộ source GAS gốc**.

### 3.3 AI Assistant — tin cần trả lời
- Đọc Telegram bằng **tài khoản Telegram cá nhân** qua WTelegramClient/MTProto, chỉ những chat/nhóm được cấu hình và có quyền truy cập hợp lệ.
- Quy trình rule-first (nhắc tên, câu hỏi, tín hiệu cần phản hồi), tùy chọn AI classification; lưu lý do, confidence nếu có; giới hạn dữ liệu gửi tới AI provider.
- Lần nhắc đầu sau khoảng **5 phút** nếu chưa có trả lời hợp lệ; hỗ trợ nhắc lại, Snooze, Ignore, Done.
- Khi nhân viên trả lời trực tiếp đúng hội thoại/topic, server đối chiếu chat ID, topic/thread ID, message ID, người trả lời, thời gian và reply relationship để tự resolve **khi đủ bằng chứng**; không đánh dấu Done chỉ vì mở link.
- Phân tuyến thông báo theo **nguồn khách hàng** và quyền nhân viên. Có quy tắc ánh xạ khách/topic ↔ nguồn DƯƠNG/HIẾU/KIỀU; nếu không xác định được, đưa vào hàng đợi Admin phân loại, **không lộ dữ liệu cho Client khác**.
- Có thể tiếp tục gửi notification tới nhóm Telegram AI riêng, đồng thời push vào app.

### 3.4 Telegram deep link — bắt buộc
- Lưu nguyên các trường Telegram: `chat_id`, `message_id`, `topic_id`/`message_thread_id` (nếu có), `peer_type`, `username` nếu có, và link gốc nếu API trả về.
- Backend sinh/kiểm tra deep link phù hợp **public/private supergroup, forum topic, private chat**. Không giả định mọi loại chat đều có cùng định dạng URL; test với **link mẫu thật** do người dùng cung cấp.
- Client nút **Đi tới tin nhắn**: gọi API lấy link đã được server kiểm tra quyền, sau đó mở qua shell Windows/Telegram Desktop; hiển thị lỗi rõ nếu thiếu Telegram Desktop, không có quyền nhóm, tin đã bị xóa, hoặc link không hỗ trợ.
- Chỉ cho phép scheme `https://t.me/...` hoặc `tg://...` đã được kiểm tra; tránh mở URL tùy ý do người dùng nhập (open redirect).
- Khi bấm link, trạng thái tối đa là `opened/in_progress`, **không tự đánh dấu replied**.

## 4. Admin App — chức năng

### 4.1 Tổng quan
- Dashboard cả 3 nguồn, tổng khách, số dư/hạn mức theo quyền admin, cảnh báo, AI queue, Today Report, server health.
- Tìm kiếm/lọc theo nguồn, khách hàng, mức độ cảnh báo, thời gian, trạng thái ACK.

### 4.2 Nhân viên và phân quyền động (quan trọng nhất)
- Tạo/khóa/mở khóa tài khoản, reset mật khẩu, đổi tên, quản lý phiên đăng nhập.
- Gán **0..N nguồn** cho từng người: DƯƠNG, HIẾU, KIỀU, nguồn mới.
- Gán **quyền chi tiết** riêng từng nhân viên, có thể có override theo nguồn:
  - `customer.view`, `balance.view`, `customer.edit`, `customer.follow.toggle`
  - `alert.view`, `alert.ack`, `alert.history.view`
  - `report.today.view`, `report.export`
  - `ai.notification.view`, `ai.message.open`, `ai.snooze`, `ai.resolve`, `ai.ignore`, `ai.assign`
  - `source.config.view` / `source.config.edit` (mặc định Admin only)
  - `user.manage`, `permission.manage`, `system.manage` (Super Admin only)
- UI: chọn nhân viên → tick nguồn → tick từng quyền → Lưu; xem preview quyền hiệu lực; nút khôi phục; cảnh báo khi thu hồi quyền.
- Thay đổi có hiệu lực ngay tại **API request tiếp theo**; SignalR cập nhật UI đang mở.
- Không tin tưởng việc ẩn nút UI: API luôn kiểm tra `user + source + action + object ownership`.
- Super Admin mặc định toàn quyền; nhân viên không thể tự cấp quyền. Log ai sửa quyền, trước/sau, thời gian, thiết bị.

### 4.3 Sheet / Telegram / AI
- Quản lý kết nối nguồn, test read-only, mapping cột, xác thực dữ liệu; bật/tắt từng nguồn.
- Cấu hình bot, đích General/Topic, danh sách operator ACK, Today schedule, thời gian nhắc, dry-run.
- Gán topic/khách vào nguồn, xem các tin không phân loại được, sửa ánh xạ.
- Quản lý thông báo AI, mở link Telegram, phân công người xử lý, lịch sử phản hồi.
- Secrets chỉ nhập vào server qua kênh an toàn, mã hóa/DPAPI hoặc secret store; UI chỉ hiển thị masked status, không trả plaintext.

## 5. Client App — chức năng

- Đăng nhập bằng tài khoản riêng; chỉ thấy nguồn được cấp.
- Dashboard: số thông báo chưa xử lý, khách thuộc nguồn, Balance alerts (nếu được cấp).
- Danh sách **Tin cần trả lời** cập nhật realtime, có filter nguồn/topic/trạng thái; mỗi item gồm khách, nguồn, topic, preview tin, thời gian, mức độ ưu tiên, trạng thái.
- Nút **Đi tới tin nhắn** mở Telegram Desktop tới tin gốc trong topic (nếu Telegram account của nhân viên có quyền truy cập).
- Nút **Nhắc sau** chọn khoảng thời gian; **Đã xử lý** (nếu được phép); **Bỏ qua** (nếu được phép); phân công lại nếu Admin cấp quyền.
- Xem khách hàng, số dư/hạn mức, ACK, báo cáo, export, sửa thông tin, bật/tắt Follow **chỉ khi có quyền tương ứng**.
- Có toast/Windows notification khi tin mới đến; badge chưa đọc; không làm lộ nội dung nhạy cảm trên lock screen theo cấu hình.
- Mất kết nối: hiển thị offline, dữ liệu cache read-only phù hợp; không cho thao tác giả thành công, tự đồng bộ lại.
- Nếu Admin thu hồi quyền, Client tự ẩn chức năng, xóa cache dữ liệu không còn được phép và backend từ chối request.

## 6. Dữ liệu / database tối thiểu

- `Users`, `Roles` (optional), `Permissions`, `UserPermissions`, `Sources`, `UserSources`, `UserSourcePermissionOverrides`
- `Sessions`/refresh tokens, `AuditLogs`
- `Customers`, `CustomerSourceMappings`, `TelegramChats`, `TelegramTopics`, `CustomerTelegramMappings`
- `BalanceSnapshots`, `BalanceAlertEpisodes`, `BalanceDeliveries`, `BalanceAcks`, `TodayReportRuns`
- `IncomingMessages`, `AiClassificationResults`, `ReplyTasks`, `TaskEvents`, `TaskAssignments`, `Snoozes`, `TelegramMessageLinks`
- `IntegrationHealth`, `WorkerCheckpoints`, `OutboxEvents`
- Khóa duy nhất/idempotency cho từng source/customer/episode/destination và chat/message; indexes theo source, status, time, assignee.

## 7. API cần triển khai (ví dụ, điều chỉnh khi coding)

- `POST /api/auth/login`, `/refresh`, `/logout`, `GET /api/auth/me`
- `GET/POST/PATCH /api/admin/users`, `PUT /api/admin/users/{id}/sources`, `PUT /api/admin/users/{id}/permissions`
- `GET /api/sources`, `GET /api/customers?sourceId=...`, `GET /api/balance/alerts`, `POST /api/balance/alerts/{id}/ack`
- `GET /api/reply-tasks`, `GET /api/reply-tasks/{id}/open-link`, `POST /api/reply-tasks/{id}/snooze`, `/resolve`, `/ignore`, `/assign`
- `GET /api/admin/integrations`, `POST /api/admin/integrations/test`, `GET /api/admin/health`, `GET /api/admin/audit`
- SignalR hub `/hubs/notifications` với auth, group per user/source, **kiểm tra phân quyền trước khi subscribe và khi gửi**.
- API phân trang, validation, rate limit, CSRF considerations nếu dùng cookie, bảo vệ login brute-force, audit thao tác nhạy cảm.

## 8. Luồng kiểm thử cần có

1. Khởi động server local, migration tự động hoặc command rõ ràng; seed dữ liệu **DEMO** và tài khoản Super Admin test với mật khẩu đổi ngay.
2. Mở Admin.exe → tạo nhân viên `duong`, `hieu`, `kieu` → mỗi người gán đúng nguồn → tick quyền `ai.notification.view`, `ai.message.open`, `ai.snooze`, `ai.resolve`.
3. Mở Client.exe → đăng nhập Dương → chỉ thấy task nguồn DƯƠNG; chuyển sang Hiếu → chỉ thấy HIẾU.
4. Admin cấp thêm KIỀU cho Dương → Client Dương thấy KIỀU ngay hoặc sau refresh; thu hồi → request kế tiếp bị chặn.
5. Seed task với link Telegram **thật do tester nhập** → bấm Đi tới tin nhắn → Telegram Desktop mở tin gốc; không có link thì thông báo lỗi, không crash.
6. Nhấn Snooze/Done → trạng thái lưu DB, realtime tới Admin/Client; kiểm tra audit.
7. Thử giả mạo request từ Dương tới task Hiếu → HTTP 403, không lộ nội dung.
8. Tắt Client/Admin → server vẫn xử lý worker; restart server → state và lịch gửi không bị reset.
9. Bật Balance dry-run với Google Sheets test, đối chiếu kết quả và lịch gửi; **chỉ bật gửi thật sau khi xác nhận mapping và tắt GAS trigger cũ**.
10. Test mạng rớt, token hết hạn, Sheets 429, Telegram flood wait, trùng update, server restart, topic link private.

## 9. Milestones Codex nên thực hiện

### M1 — MVP chạy thật local, không cần credentials bên ngoài
- Solution build thành công; Server API + DB + seed; Admin.exe, Client.exe WPF.
- Login; phân quyền động theo nguồn + hành động; danh sách task demo lưu SQLite; SignalR; deep link nhập thủ công; Snooze/Done; audit.
- Publish Windows artifacts và script `scripts/run-local.ps1`, `scripts/reset-demo.ps1`, `scripts/test.ps1`.
- Không bắt buộc Google Sheets/Telegram/AI live ở M1.

### M2 — Balance integration
- Đọc Google Sheets service account, mapping 3 nguồn, rules, state, bot ACK, General/Topic, Today Report, dry-run, migration/cutover checklist.
- Đối chiếu GAS gốc trước production.

### M3 — Telegram AI integration
- WTelegramClient login an toàn; chọn chat/topic; lưu message IDs; classification rule-first + AI optional; 5-minute reminder; direct reply resolution; task routing; deep links tested.

### M4 — Production hardening
- TLS/VPN, installer/auto-update strategy, secrets, backup/restore, heartbeat external, monitoring, load/concurrency tests, Windows Service recovery, deployment guide.

## 10. Những thứ CHỦ DỰ ÁN cần cung cấp / làm

### Để chạy M1 (test UI và phân quyền)
- [ ] Máy Windows 10/11 hoặc Windows Server, quyền cài .NET SDK/Runtime theo hướng dẫn build.
- [ ] Mở repo trong Codex PC, yêu cầu triển khai **M1 trước**; không cần Telegram token hay Google credentials ở giai đoạn này.
- [ ] Nếu muốn test nút deep link: gửi **một link tin nhắn Telegram mẫu** của topic m có quyền xem (không gửi session/token/login code).
- [ ] Quyết định nhân viên được cài Client trên PC nào; Admin cài trên máy nào.

### Để kết nối dữ liệu thật M2/M3
- [ ] Cung cấp **toàn bộ mã GAS Balance gốc** (CONFIG, monitor, alert state, routing, ACK, Today report) để so sánh đúng logic.
- [ ] Cung cấp cấu trúc 3 Sheet: spreadsheet ID, worksheet, hàng tiêu đề, cột customer key, Follow, Balance, Limit; có thể che thông tin khách nhạy cảm trong mẫu.
- [ ] Cung cấp Telegram group/topic IDs hoặc link mẫu, mapping khách/topic ↔ DƯƠNG/HIẾU/KIỀU, danh sách ai có quyền ACK.
- [ ] Tạo Google Cloud service account, bật Sheets API, share Sheets cho email service account với quyền tối thiểu; giữ private JSON key trên server.
- [ ] Tạo/chuẩn bị token Balance Bot và AI Bot (nếu dùng), Telegram API ID/hash cho WTelegramClient; **chỉ cấu hình trực tiếp trên server**, không gửi secrets qua chat hoặc commit Git.
- [ ] Đăng nhập MTProto trên server bằng phiên riêng an toàn; không chia sẻ OTP hoặc session file.
- [ ] Xác nhận nhóm nguồn có forum topics hay private chats; test deep link trên Telegram Desktop của từng nhân viên.
- [ ] Trước khi bật Balance live: tắt GAS triggers/webhook/poller xung đột, backup trạng thái cũ, chạy dry-run và lên kế hoạch tránh thông báo trùng.
- [ ] Quyết định kết nối các máy qua LAN/VPN/Tailscale, DNS/HTTPS, backup database, và ai giữ tài khoản Super Admin.

## 11. Tiêu chí hoàn thành

- Có **ba entrypoint/app thực sự**: server service/API, Admin.exe, Client.exe; không chỉ 3 tab HTML.
- Admin thay đổi quyền, Client phản ánh ngay; mọi API có authorization theo nguồn và thao tác.
- Notification mới đến Client realtime; deep link mở đúng tin khi có quyền; mở link không tính là trả lời.
- Tắt Admin/Client không dừng Server; restart Server không mất dữ liệu.
- Có hướng dẫn `README.md`, `SETUP_WINDOWS.md`, `.env.example`/config mẫu không chứa secrets, test scripts và danh sách chức năng chưa kết nối.
- Không tuyên bố Balance/AI live hoạt động nếu chưa có credentials và chưa chạy integration tests.

## 12. Tài liệu và mã nguồn hiện có (nếu được đính kèm cho Codex)

1. `Telegram-Control-Demo.zip`: demo HTML offline với Server/Admin/Client role switch, phân quyền nguồn/quyền, task mẫu, gắn link Telegram thủ công, trạng thái Snooze/Done; dữ liệu `localStorage`, **không có backend, không có .exe**. Dùng làm **tham chiếu UX**, không làm cơ sở bảo mật.
2. `TelegramAI-Combined-CSharp-Balance-AI.zip`: bản source Worker C# tham khảo gồm Balance và AI; **chưa được build/test thực tế**, chưa có API phân quyền và chưa được đối chiếu GAS gốc. Codex phải audit/build/fix trước khi reuse.

## 13. Prompt ngắn để dán vào Codex PC

> Hãy đọc `CODEX_BUILD_SPEC_TELEGRAM_CONTROL.md` và toàn bộ file đính kèm. Triển khai **Milestone M1** thành một solution .NET có Server API + SQLite + SignalR, Admin WPF và Client WPF. Yêu cầu build/test được trên Windows, tạo script chạy local, seed dữ liệu DƯƠNG/HIẾU/KIỀU, đăng nhập, phân quyền động theo nguồn và hành động, thông báo realtime, nút mở deep link Telegram, Snooze/Done, audit log. Không tích hợp live Telegram/Sheets cho đến khi có credentials. Tự chạy build/tests, sửa lỗi, ghi rõ cách mở ba app và danh sách việc còn thiếu. Không hardcode secrets, không giả vờ các integration đã chạy.
