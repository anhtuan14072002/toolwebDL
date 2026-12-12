# Google Sheets qua Apps Script

App chỉ dùng Apps Script; đã bỏ lựa chọn đăng nhập Google và không nhúng OAuth JSON vào exe.

## Dán các bảng

- Balance: A tên khách, C số dư, H follow/unfollow, I hạn mức. Đọc từ hàng 3, giữ nguyên công thức và bot GAS hiện có.
- Bấm **+ Thêm Balance** để thêm nhiều nguồn cùng mẫu. **Bỏ bảng này** để gỡ nguồn bổ sung; sau đó **Lưu các link**.
- Log hoạt động và Lưu thông báo dùng chung mẫu 6 cột. Không tạo log giả và không tự coi nhân viên đã đọc/trả lời.
- Xem trước có cột nguồn để phân biệt khách trùng tên ở các bảng.

## Thiết lập cầu nối một lần

1. Dán các link và lưu. Bấm **Sao chép mã Apps Script**.
2. Tạo project Apps Script riêng, dán mã vào Code.gs. Không dùng project bot Balance đang chạy.
3. Thêm dịch vụ nâng cao Google Sheets API v4, mã nhận dạng Sheets.
4. Chạy configureBridge; chủ tài khoản tự cấp quyền Google. Hàm chỉ kiểm tra mẫu và tạo khóa, không ghi Balance.
5. Project Settings → Script properties: lấy TC_BRIDGE_TOKEN, không gửi vào chat/GitHub.
6. Deploy → New deployment → Web app: Execute as Me, Who has access Anyone. Endpoint có thể gọi từ Internet nhưng đọc/ghi yêu cầu khóa 64 ký tự; Log/Thông báo chỉ ghi vào hai tab cố định. Balance nhận ID/gid từ app sau khi xác thực khóa và chỉ trả dữ liệu nếu đúng mẫu. Không ghi Balance.
7. Dán URL /exec và khóa vào app, **Lưu cầu nối** rồi **Kiểm tra / Đồng bộ**. Khóa lưu bằng Windows DPAPI.

Sau khi cầu nối được nâng cấp lên bản Balance động, thêm/đổi Balance chỉ cần **+ Thêm Balance → dán link → Lưu các link → Kiểm tra / Đồng bộ**. Không sửa mã, chạy configureBridge hay triển khai lại. Khi đổi đích Log/Thông báo mới cần cập nhật mã và deployment. Chủ script phải có quyền xem tất cả Balance, quyền chỉnh sửa Log và Thông báo.

Mỗi lần đọc kiểm tra tất cả nguồn trước khi ghi log; tối đa 100 dòng mới cho mỗi đích trong một lần đồng bộ. Ghi chú Event ID giúp tránh ghi trùng khi mất kết nối. Không bật trigger cho bridge; app gọi khi mở hoặc mỗi phút nếu bật tự đồng bộ. Apps Script vẫn có quota và có thể cần cấp quyền lại khi thay phạm vi hay bị thu hồi quyền.

## Cấu hình trên máy chủ tool · 18/11/2026

- Project Apps Script riêng: Telegram Control DL - Sheets Bridge.
- Project: https://script.google.com/home/projects/1IWoZXz-sXiy6Faq3QTk3e-cdWUjzHTc4HSxjwKeyfJBJjILGcOQcIBcn/edit
- Đã triển khai Web app phiên bản 1; chủ tài khoản xác nhận quyền Sheets và endpoint Anyone có khóa.
- URL và token đã lưu bằng Windows DPAPI trên máy hiện tại, không nhúng token vào exe. Máy nhân viên cần cấu hình cầu nối một lần; không sao chép file DPAPI sang máy khác.
- Đã kiểm tra từ exe: 36 khách từ Balance Realtime, ghi 7 dòng audit thật vào Log, 0 dòng Thông báo do chưa có sự kiện. Không tạo thông báo giả để thử.
- 239 standalone checks và 22 Apps Script mock checks đạt. Luồng nhiều Balance được kiểm tra bằng UI persistence/mã allowlist và dịch vụ giả lập; mới có một bảng Balance thật được cung cấp.

## Quyền của khóa kết nối khi dùng Balance động

Ai có khóa cầu nối có thể yêu cầu đọc các bảng Balance đúng mẫu mà tài khoản chủ script có quyền xem, kể cả bảng chưa từng được dán trước đó. Chỉ cấp khóa cho người được phép; nếu lộ khóa, chạy rotateBridgeToken rồi cập nhật trên các máy được phép. Không nhúng khóa vào exe hoặc đưa vào Git. Đích Log/Thông báo không thể thay từ yêu cầu của client. Bảng sai mẫu hoặc không có quyền sẽ báo lỗi; không bỏ qua âm thầm, không ghi Log khi chưa đọc xong mọi nguồn.

## Một link BOT-CONTROL

Bật **Lấy danh sách Balance từ BOT-CONTROL**, dán link tab **LinkSheet**, lưu rồi đồng bộ. App đọc lại danh sách mỗi lần đồng bộ, không giữ nguồn Enabled cũ khi danh sách thay đổi. Mẫu A:G: ID, Tên, Link, Topic ID, Data Sheet, Enabled, Owner User ID. Chỉ đọc dòng Enabled TRUE. Nếu Data Sheet có tên thì phải tìm đúng tab đó; để trống thì dùng gid trong Link. Nguồn lặp, tab không tồn tại, link sai hoặc thiếu quyền đều báo lỗi, không tự chọn bảng khác.

Thêm/tắt nguồn bằng các dòng LinkSheet; không sửa mã hoặc triển khai lại. Bot dự phòng trong Apps Script gắn BOT-CONTROL được giữ nguyên: cầu nối nằm ở project riêng, chỉ đọc LinkSheet, không tạo hay đổi trigger hoặc webhook của bot. Chế độ này chỉ quản lý nguồn Balance; Topic ID/Owner User ID chưa tự tạo phân công nhân viên hoặc gửi thông báo. Hai đích Log/Thông báo vẫn cấu hình riêng một lần.

## Trạng thái sau yêu cầu hoàn tác · 18/11/2026

Đã cập nhật project cầu nối riêng lên deployment v2, giữ URL và khóa. Test thật qua BOT-CONTROL trả WRONG_TARGET, chưa đồng bộ thành công. Theo yêu cầu người dùng, đã tắt chế độ BOT-CONTROL trong app, lưu lại nguồn Balance trực tiếp cũ và tắt tự đồng bộ. Không sửa dữ liệu BOT-CONTROL, mã Apps Script gắn với BOT-CONTROL, trigger hay webhook của bot dự phòng. Deployment v2 của project cầu nối riêng vẫn tồn tại; không khẳng định đã rollback deployment về v1. Chưa tiếp tục test sau yêu cầu dừng/hoàn tác.

## Cập nhật thực tế · 18/11/2026

Đã rollback deployment AKfycbxYMPBtcslUFDSj6PTkM9dey2jcrYi9Kx-iHnqgkla80Wfr1nIaurH5vNF9jFvg3rY3 về phiên bản 1 (00:35). Apps Script xác nhận cập nhật thành công; URL giữ nguyên, không sửa Script properties/khóa. Editor source vẫn là bản mới; rollback chỉ đổi phiên bản phục vụ. Chưa sửa mã, trigger hay webhook bot dự phòng.

Nguồn BOT-CONTROL-Server mới: https://docs.google.com/spreadsheets/d/12U_BTfSC0TGJaVZO24Wh01V_aDBGC7EKO2LM7w14ViI/edit?gid=0#gid=0 . Đã đọc tab LinkSheet: Dương, Kiều, Hiếu, đều Enabled TRUE; Topic ID trong bảng vẫn là các ID cũ và chưa được thay bằng ID nhóm mới.

Đã tạo bot @botmonitor_dl_bot và nhóm DL Balance Monitor, chat ID -1004308160274, có chủ nhóm và bot. Đã bật Topics và tạo global_balance, Dương_balance, Dương_CSKH, Kiều_balance, Kiều_CSKH, Hiếu_balance, Hiếu_CSKH. Chưa nâng bot làm admin, chưa nối token vào app, chưa nối nguồn mới vào app hoặc kiểm tra gửi thật. Cửa sổ native app vẫn không nhận click do coordinate input geometry is unavailable. Phiên bản bridge v1 không hỗ trợ operation sources; cần cấu hình bridge riêng cho nguồn mới trước khi bật đồng bộ registry. Không coi việc tạo topic là đã có worker cảnh báo Balance tự động.

Ảnh xác nhận: artifacts/bridge-rollback-v1.jpg và artifacts/dl-monitor-topics.jpg.

## Luồng Balance trong app · 18/11/2026, chưa bật live

Đã nối SyncSheets vào BalanceMonitor. Quy tắc được đối chiếu từ Git b77d908: 04_BalanceMonitor.gs.txt và 05_AlertState.gs.txt, không dùng các hằng cảnh báo cũ còn sót trong 00_Config. Thứ tự: âm, bằng 0, dưới Limit, bằng Limit; số dư dương thiếu Limit không cảnh báo. Follow hỗ trợ các tên tiếng Việt như GAS. Ba lần đầu cách ít nhất 2 phút, sau đó 120 phút; ACK chuyển sang 120 phút tính từ hoạt động gần nhất. Balance/Limit/loại cảnh báo đổi tạo chu kỳ mới. Khôi phục hoặc unfollow xóa chu kỳ; ô Balance thiếu không bị coi là đã khôi phục.

Đích: nhóm -1004308160274, topic Tên_balance và global_balance; đọc tên từ LinkSheet, không sử dụng Topic ID cũ của nhóm dự phòng. Tên topic thiếu hoặc trùng báo lỗi trước khi gửi. App đọc đủ mọi nguồn thành công trước khi gửi. Nhật ký SQLite ghi pending/sent/unknown; trạng thái và checkpoint lưu DPAPI riêng theo Bot ID/Chat ID. Kết quả gửi không rõ không tự retry. Một app trên một máy là writer; không vận hành hai app cùng bot. Đóng app dừng quét. Chu kỳ quét một phút, nên ACK có thể được xử lý ở lần quét tiếp theo.

Nút ACK kiểm tra Telegram User ID bằng Owner User ID trong LinkSheet hoặc tài khoản Admin Reader; lưu người, topic và giờ ACK, cập nhật nút của hai tin gần nhất. Mã cầu nối được bổ sung ownerUserId. Không chạy đồng thời chức năng Nhận cập nhật Bot riêng khi Balance đang bật.

260 standalone checks và 42 Apps Script mock checks đạt. Bao gồm phân loại GAS, ranh giới nhắc 2/120 phút, trạng thái sau restart, routing, người không được ACK, Owner ACK hai đích, không sửa nút lặp, số thập phân cùng giá trị và lỗi gửi chưa rõ. Log: artifacts/balance-monitor-checks.log.

Đã lưu link BOT-CONTROL-Server mới bằng DPAPI và chọn chế độ registry. Đã lưu nhóm nhận nhưng Enabled=false, auto sync=false. Chưa bật gửi live, chưa test đọc thật ba nguồn bằng cầu nối mới. Editor project cầu nối đã lưu mã mới, deployment cũ vẫn v1. Đã chuẩn bị hộp Tùy chọn triển khai mới, mô tả DL Monitor - nguồn Balance mới + Owner ACK, chạy bằng owner và Anyone. Chờ chủ tài khoản xác nhận trước khi bấm Triển khai; sau đó phải lưu URL mới vào app, thử đồng bộ tắt gửi và mới bật Balance. Khóa cũ được giữ nguyên, không sửa bot dự phòng.

## Đã bật theo dõi thật · 18/11/2026 02:43 (Asia/Bangkok)

Đã xác minh LinkSheet của BOT-CONTROL-Server đúng gid=0. Lỗi WRONG_TARGET do nguồn Dương ghi Data Sheet=Realtime trong khi tab thật tên Trang tính1; đã để trống E2 để dùng gid trong link. Kiều/Hiếu giữ Realtime. Không sửa dữ liệu hoặc công thức ở ba Balance, không sửa bảng backup.

Mẫu Kiều/Hiếu dùng B1 Total spend/C1 Balance; đã bổ sung nhận chính xác cặp tiêu đề này trong bridge và parser app. Kiểm tra mẫu lạ vẫn bị từ chối. 262 standalone checks và 44 Apps Script mock checks đạt; exe đã build và mở lại trên máy.

Deployment riêng hiện v4 lúc 02:34, URL https://script.google.com/macros/s/AKfycbzccg-rV04faspR2lDqKlrnhYs-X7Vgl8Zgqt189UO9_sqIfmdujQwvD2k5OnAEa5vd/exec . Khóa cũ giữ nguyên; deployment cũ vẫn v1. Chủ tài khoản đã xác nhận deployment riêng Anyone chạy bằng owner. Mã và quyền của bot dự phòng không bị sửa.

Đã chạy qua exe: 115 khách từ 3 nguồn (Dương 36, Kiều 41, Hiếu 38). Bật balance-monitor.Enabled=true và sheets-registry-enabled=true, lưu bằng DPAPI; timer tự quét mỗi phút khi app mở. Đã xác minh Bot @botmonitor_dl_bot và quan sát lượt tự động tiếp theo thành công lúc 02:42:56. Lượt live gửi 0 tin vì cả ba nguồn đều có 0 khách follow; không tự bật follow thay người dùng. Khi cần theo dõi, chọn follow ở cột H của dòng khách. Mọi cảnh báo đủ điều kiện sẽ đi vào topic nguồn và global_balance theo lịch GAS. Đóng app sẽ dừng theo dõi.

Bằng chứng: artifacts/balance-live-enabled.png, balance-deployed-v4.png, balance-live-sources.json, balance-live-follow-summary.json. Chưa thực hiện ACK thật trên cảnh báo khách vì hiện không có khách follow; ACK đã được kiểm tra bằng Bot API giả lập. Tin test thật trước đó đã gửi thành công vào Dương_balance.
