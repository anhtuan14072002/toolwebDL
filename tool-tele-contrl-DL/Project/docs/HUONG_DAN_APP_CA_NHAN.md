# Telegram Control — app độc lập cho từng nhân viên

Hướng triển khai hiện tại (16/11/2026): **Balance giữ nguyên bot GAS**; app Windows kết nối Telegram cá nhân để theo dõi tin cần trả lời và nhắc việc. Không cần Server/Admin, tên miền, VPN hoặc tài khoản app riêng.

## Cài và mở

Google Sheets trong Admin dùng Apps Script, hỗ trợ nhiều Balance qua nút + và hai đích Log/Thông báo dùng chung; xem [hướng dẫn kết nối](GOOGLE_SHEETS_3_LINK.md). Khóa cầu nối lưu bằng Windows DPAPI.

1. Nhận duy nhất file `TelegramControl.Client.exe` dành cho Windows x64.
2. Mở `TelegramControl.Client.exe`. Bản phát hành đã kèm .NET runtime, không cần tự cài SDK.
3. Trên máy phát triển này: mở `E:\toolDL\TelegramControl.Client.exe`. Mã nguồn, GAS, tài liệu và script nằm trong `E:\toolDL\Project`; launcher phụ là `Project\MO_APP_CA_NHAN.cmd`. Chạy script build tại `Project`, EXE mới được xuất ra thư mục cha.

Có thể copy riêng file `.exe` sang máy nhân viên. Runtime và thư viện đã gộp vào EXE; thư viện native được giải nén tự động khi chạy. Dữ liệu tài khoản vẫn lưu riêng trong LocalAppData, không nằm cạnh EXE. Các launcher mặc định đã chuyển sang app cá nhân.

Build đã bật nén single-file của .NET: bản hiện tại khoảng 66,7 MB thay cho 143,9 MB, vẫn kèm runtime và không cần cài thêm .NET. Dung lượng cài thực tế và bộ nhớ khi chạy không giảm tương ứng với dung lượng EXE.

## Thiết lập Telegram lần đầu

Vào mục **Cài đặt** ở menu bên trái:

1. Bấm **Kết nối Telegram** để mở QR; đã bỏ lựa chọn đăng nhập bằng số điện thoại.
2. Cửa sổ chỉ có mã QR và hướng dẫn ngắn. Không còn nút mở app/Web; đóng bằng X để hủy đăng nhập.
3. Với QR: mở Telegram trên điện thoại → **Cài đặt → Thiết bị → Liên kết thiết bị**, quét mã và xác nhận. Mã hết hạn tự đổi; nhập 2FA nếu được yêu cầu.
4. App tự tạo và lưu phiên DPAPI; lần sau dùng lại phiên còn hiệu lực. Giao diện nhân viên không có ô API ID/hash. Hủy hộp thoại sẽ hủy đăng nhập; app không lưu OTP hoặc mật khẩu 2FA.

Chỉ đăng nhập bằng QR từ Telegram trên điện thoại. Tool chỉ báo kết nối khi Telegram cấp phiên thành công. Không gửi ảnh QR thật, OTP, 2FA hoặc session qua chat hỗ trợ. QR được tạo hoàn toàn cục bộ.

### Chủ tool: cấu hình khóa ứng dụng một lần

**API ID/API hash là khóa ứng dụng, không phải khóa của nhân viên và không được Telegram cấp tự động sau khi quét QR.** Telegram yêu cầu chúng ngay khi xin token QR. Chủ tool phải tạo ứng dụng tại [my.telegram.org/apps](https://my.telegram.org/apps) một lần, dùng thông tin do Telegram cấp cho ứng dụng của mình; không lấy khóa của app khác hay trích xuất session Telegram Desktop/Web.

1. Trên máy phát triển/phát hành, chạy `scripts/configure-telegram-app.ps1`. Nhập API ID/hash của ứng dụng một lần ở script này. Đây không phải thao tác của nhân viên và không nằm trong giao diện app.
2. Script tạo `telegram-app.json` đã được Git ignore. File chỉ chứa khóa ứng dụng, không số điện thoại, phiên hoặc mật khẩu nhân viên. Không commit hoặc gửi khóa qua chat.
3. Đóng app trước khi publish, rồi chạy:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/configure-telegram-app.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-personal.ps1
```

4. Phát `TelegramControl.Client.exe` cho nhân viên. Cấu hình ứng dụng được nhúng lúc build; nhân viên đăng nhập bằng QR trên điện thoại, thêm 2FA nếu Telegram yêu cầu. Khóa ứng dụng trong phần mềm desktop có thể được trích xuất; phiên riêng vẫn được DPAPI bảo vệ.

`scripts/build-personal.ps1` mặc định dùng `telegram-app.json` và từ chối phát hành nếu thiếu cấu hình thật. Có thể truyền `-AppConfigPath` để chọn file khác. Chỉ khi phát triển giao diện/test mới dùng `-AllowUnconfigured`; EXE đó không thể đăng nhập và không phát cho nhân viên dùng thật. File `telegram-app.example.json` là mẫu trống. Khi chưa cấu hình, app báo liên hệ nhà phát hành, không yêu cầu nhân viên tự nhập API.

Đăng nhập tạo phiên Telegram riêng trên máy này, không đọc session của Telegram Desktop. Bạn có thể kiểm tra/thu hồi trong **Telegram → Settings → Devices**. Phiên lưu bằng Windows DPAPI; chỉ dùng lại được trên máy/tài khoản Windows đã tạo. Không chép session sang máy nhân viên khác.

## Chọn nhóm và topic

1. Bấm **Lấy danh sách chat** (sau khi đăng nhập app cũng tự lấy).
2. Tick **Theo dõi** cho những nhóm/supergroup/chat cá nhân bạn muốn app đọc.
3. Với forum: chọn dòng nhóm → **Xem topic của chat** để lấy ID. Nhập các ID vào cột **Topic IDs**, ngăn bằng dấu phẩy. Để trống = toàn bộ chat; General = `1`.
4. Bấm **Lưu chat đang theo dõi**. App bắt đầu từ thời điểm bật theo dõi, không quét toàn bộ lịch sử cũ trước đó.
5. Tắt tick theo dõi sẽ ẩn công việc của chat và dừng nhắc; dữ liệu cũ vẫn lưu cục bộ, không bị xóa. Bật lại bắt đầu nhận tin mới từ lúc bật lại.

App không theo dõi broadcast channel, bot hoặc Saved Messages. Telegram chỉ cấp dữ liệu chat mà tài khoản của bạn có quyền xem. Không có phân nguồn DƯƠNG/HIẾU/KIỀU hoặc phân quyền Admin tập trung trong chế độ độc lập.

## Tự chạy khi mở app

Giữ tick **Tự kết nối Telegram khi mở app**. Sau lần đăng nhập đầu, mở app sẽ dùng phiên đã lưu, tải danh sách chat, tải bù và bắt đầu theo dõi. Khi phiên bị thu hồi/hết hiệu lực, app yêu cầu bạn kết nối lại; không cam kết tránh được mọi lần xác minh Telegram.

Thu nhỏ cửa sổ vẫn theo dõi. **Đóng app, tắt máy hoặc sleep thì việc theo dõi/nhắc tại máy đó dừng.** App chưa có tray icon, autostart cùng Windows hoặc chạy nền khi đóng cửa sổ. Balance bot chạy trên GAS vẫn hoạt động riêng.

## Nhận diện và nhắc việc

Giao diện nền tối, thẻ tin nhắn và menu trái theo mẫu đã thống nhất:

- **Thông báo:** thẻ tin, bộ lọc Tất cả/Cần trả lời/Đang xử lý, nút Đi tới tin nhắn, Nhắc sau, Đã xử lý/Hoàn thành. Nút `···` mở chi tiết, lịch sử và Bỏ qua.
- **Khách hàng:** tổng hợp hội thoại/topic đã phát sinh yêu cầu, số tin và số chưa xử lý. Đây là dữ liệu Telegram cục bộ, không phải bảng khách/số dư từ Sheets.
- **Cảnh báo:** các công việc đang mở đã đến hạn nhắc hoặc đã từng được nhắc; không thay thế cảnh báo Balance của GAS.
- **Lịch sử:** sự kiện nhận diện/nhắc/xử lý thực tế đã lưu, phân trang 100 dòng.
- **Báo cáo:** tổng số việc và số lượng theo trạng thái của các chat/topic đang bật, lấy từ toàn bộ database cục bộ.
- **Cài đặt:** toàn bộ thiết lập Telegram, quy tắc nhắc, chat và topic.

Số badge/bộ lọc/footer lấy từ toàn bộ công việc thuộc phạm vi đang theo dõi, không chỉ trang đang xem. Màn hình đăng nhập thật không có tin DEMO được seed.

- Quy tắc chạy trên máy: câu hỏi (`?`/`？`), Telegram đánh dấu nhắc bạn, hoặc từ khóa yêu cầu hỗ trợ. Từ khóa sửa được, ngăn bằng dấu `;`, đối chiếu tiếng Việt không phân biệt hoa/thường/dấu.
- Đây là heuristic **rule-first**, chưa dùng mô hình AI hoặc gửi nội dung cho AI bên ngoài. Có thể nhận nhầm hoặc bỏ sót; dùng **Bỏ qua/Đã xử lý** và điều chỉnh từ khóa.
- Mặc định nhắc đầu sau **5 phút**, nhắc lại mỗi **15 phút**; chỉnh từ 1–1440 phút. Thời gian nhắc đầu tính từ lúc gửi tin. Thay đổi thiết lập áp dụng cho tin mới/lần nhắc kế tiếp; không đổi deadline các tin đang chờ.
- Timer kiểm tra mỗi 5 giây, có thể trễ khi Windows sleep, bận hoặc mạng mất. Popup trong app chỉ báo số lượng, không hiện nội dung nhạy cảm; chưa phải Windows Action Center toast. Chưa có badge/tray khi đóng app.
- App không gửi tin nhắn trả lời thay bạn, không đánh dấu đã đọc hộ bạn và không gửi cảnh báo Balance.

Trong **Tin cần trả lời**:

- **Đi tới tin nhắn** mở link supergroup/forum qua trình duyệt/Telegram. Mở link chỉ ghi `Đang xử lý`, vẫn nhắc nếu chưa trả lời.
- **Nhắc sau** dời deadline theo số phút đã chọn.
- **Đã xử lý/Bỏ qua** dừng nhắc cho tin đó trên máy này.
- App tự hoàn tất khi quan sát thấy **chính tài khoản đang đăng nhập Reply trực tiếp đúng message ID, cùng chat/topic, sau tin gốc**. Tin trả lời không dùng Reply, người khác trả lời, tin ở topic khác hoặc chỉ mở link sẽ không tự hoàn tất. Anonymous/send-as-channel không được tự coi là bạn.
- **Lịch sử** lưu nhận diện, nhắc việc, thao tác và bằng chứng auto-resolve trên máy này.

Link tới tin trong chat cá nhân/nhóm thường chưa được giả định: nếu không có định dạng hỗ trợ, nút mở sẽ vô hiệu; xem nội dung/người gửi/giờ trong app rồi mở chat thủ công. Tài khoản Telegram Desktop đang mở cần có quyền vào cùng nhóm; app không tự chuyển tài khoản Desktop. Telegram có thể báo tin đã xóa hoặc thiếu quyền. Cần thử link thật trên phiên của bạn.

## Mất mạng, mở lại và dữ liệu

WTelegramClient quản lý nối lại/gap recovery. App lưu checkpoint đã xử lý và dedupe theo loại chat + chat ID + message ID. Mở lại app sẽ dùng checkpoint và tải bù tin sau thời điểm bật theo dõi. Trước khi hoàn tất tải bù, app tạm dừng popup nhắc để tránh nhắc nhầm tin đã trả lời khi offline.

Sau mất mạng, app tạm dừng nhắc, tự nối lại rồi tải bù trước khi nhắc tiếp. Nếu mở app lúc offline nhưng có phiên đã lưu, app tự thử lại mỗi 30 giây mà không hỏi lại OTP. Tải bù phân trang 100 tin/lần từ checkpoint riêng của từng chat, có khoảng chồng 2 phút và dedupe; không còn giới hạn cố định 5.000 tin hoặc giữ toàn bộ lịch sử trong RAM. Chỉ lưu checkpoint sau khi xử lý trang thành công; đổi phạm vi topic sẽ làm mới mốc tải bù. Telegram vẫn có thể giới hạn lịch sử/FLOOD_WAIT; dữ liệu đã xóa hoặc không có quyền xem không thể khôi phục. Không nhắc khi chưa đồng bộ xong.

Dữ liệu nằm tại `%LOCALAPPDATA%\TelegramControl\Personal`:

- `settings.bin`, `telegram.session`, `updates-<id>.bin`: mã hóa Windows DPAPI CurrentUser, không chia sẻ.
- `account-<id>.db`: SQLite WAL riêng theo Telegram account, chứa preview công việc **không mã hóa database**. Bảo vệ tài khoản Windows và thiết bị của bạn. Chỉ lưu công việc/quan hệ reply của chat đã chọn, không tải file đính kèm hoặc toàn bộ lịch sử nội dung.
- Snooze/Done/Ignore độc lập trên mỗi máy. Nếu hai nhân viên theo dõi cùng nhóm, thao tác Done của người này không đồng bộ sang người kia.

**Ngắt kết nối** giữ phiên, dừng app đọc Telegram. **Đăng xuất / Đổi tài khoản** thu hồi phiên Telegram app và bỏ session hiện tại, giữ lịch sử DB riêng. Cần có kết nối để thu hồi phiên; khi không vào được app, thu hồi qua Telegram chính thức → Devices.

## Build/test cho người phát triển

```powershell
cd E:\toolDL
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/test-personal.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-personal.ps1
```

Test dùng dữ liệu tổng hợp và DB riêng trong `test-results/`, không gọi Telegram, không cần OTP. Build cần NuGet lần đầu và SDK .NET 10. EXE phát hành có cấu hình ứng dụng dùng chung, không có session/OTP/2FA/DB nhân viên. Bản build với AllowUnconfigured chỉ để kiểm tra giao diện.

## Checklist thử Telegram thật

- [ ] Chủ tool đóng gói cấu hình ứng dụng; nhân viên không thấy ô API ID/hash.
- [ ] Thử số điện thoại → OTP → 2FA và QR → xác nhận → 2FA nếu có.
- [ ] Chọn một nhóm/topic thử, gửi câu hỏi từ tài khoản khác; xuất hiện đúng việc.
- [ ] Chờ 5 phút hoặc chỉnh 1 phút trước khi gửi; kiểm tra popup nhắc.
- [ ] Mở link đúng tin/topic; xác nhận chưa tự Done.
- [ ] Reply trực tiếp bằng tài khoản đang kết nối; việc tự Done và không nhắc nữa.
- [ ] Thử Snooze/Ignore, đóng/mở lại app, mất mạng rồi nối lại.
- [ ] Xác nhận Balance GAS vẫn chạy riêng, app không gửi cảnh báo trùng.

Tài liệu tham khảo: [Telegram API credentials](https://core.telegram.org/api/obtaining_api_id), [WTelegramClient](https://github.com/wiz0u/WTelegramClient), [Telegram deep links](https://core.telegram.org/api/links).
