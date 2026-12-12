# Hướng dẫn sử dụng ứng dụng quản lý tài nguyên – phiên bản 1

## 1. Mở ứng dụng

1. Mở thư mục ứng dụng và nhấp đúp **start.cmd**.
2. Giữ cửa sổ lệnh màu đen mở trong khi sử dụng.
3. Mở trình duyệt và truy cập **http://127.0.0.1:8765**.
4. Để đóng ứng dụng, quay lại cửa sổ lệnh, nhấn **Ctrl + C**. Nếu được hỏi `Terminate batch job (Y/N)?`, nhập **Y** và nhấn Enter.

Máy cần cài Node.js 22 có hỗ trợ `node:sqlite`. Địa chỉ trên chỉ dùng trên máy đang chạy ứng dụng. Khi nhận được bản cập nhật có thay đổi máy chủ, hãy đóng và mở lại ứng dụng, sau đó nhấn **Ctrl + F5** trong trình duyệt.

## 2. Điều hướng

- **Nhập hàng:** nhập tài nguyên mới, xem các lần nhập, sửa hoặc xóa.
- **Tồn kho:** xem tài nguyên chưa cấp, lọc, chọn và xuất cho nhân viên.
- **Đã xuất:** xem tài nguyên đã cấp, tìm theo loại hoặc nhân viên, xem lịch sử, chuyển hoặc hoàn kho.

Ở góc trên bên phải, bấm **kính lúp** để tìm trong toàn bộ kho hoặc **hộp lưu trữ** để mở Backup dự phòng.

## 3. Nhập tài nguyên

Chọn **Nhập hàng**, sau đó chọn **Loại tài nguyên**. Nhập mỗi tài nguyên trên một dòng theo mẫu tương ứng dưới đây. Các thông tin chung cho cả lô được điền ở phía dưới danh sách.

**Scan:**

```text
ID|Tiền tệ Múi giờ|Quốc gia
123456789|USD -7|US
987654321|USD +6.5|MM
```

**BM:**

```text
ID BM|ID tài nguyên|Tiền tệ Múi giờ|Quốc gia
111111|123456789|USD -7|US
```

ID BM có thể trùng nhau. ID tài nguyên phải duy nhất trong kho.

**Page:**

```text
ID BM giữ Page|ID Page
111111|222222
```

Chọn **Loại Page** cho cả lô. Page không dùng Limit.

**Via và Via IG:**

```text
ID|Mật khẩu|2FA|Email|Mật khẩu email|Email backup|Cookie
123456|matkhau||email@example.com|||
```

ID, mật khẩu và email là bắt buộc. 2FA, mật khẩu email, email backup và cookie có thể để trống. Giữ dấu `|` ở các vị trí trống nằm giữa các trường. ID Via IG có thể chứa chữ.

Ứng dụng hỗ trợ tối đa 1.000 dòng mỗi lượt nhập. Các trường bắt buộc được đánh dấu `*`. Nếu một dòng sai hoặc ID đã tồn tại, ứng dụng báo lỗi và không lưu dở dang lô đó. **Giá bán được tính tự động bằng 110% giá gốc**, làm tròn đến hai chữ số thập phân. Giá hiển thị tối đa hai chữ số thập phân; giá gốc đầy đủ vẫn được giữ để tính toán.

Bạn có thể thêm hoặc xóa lựa chọn trong các danh sách loại tài nguyên, loại tài khoản Scan/BM và loại Page. Xóa một lựa chọn không xóa tài nguyên đã lưu.

### Xem, sửa và xóa

Phần **Tài nguyên đã thêm** nhóm các tài nguyên theo lần nhập. Bấm vào tên nhóm để mở hoặc thu gọn. Thời gian thêm được ghi tự động cho dữ liệu mới; dữ liệu cũ không có thời gian được hiển thị trong nhóm riêng.

- Bấm biểu tượng **bút chì** hoặc **Sửa**, thay đổi thông tin rồi xác nhận lưu.
- Bấm biểu tượng **thùng rác** và xác nhận để xóa một tài nguyên.
- **Xóa nhóm** xóa tất cả tài nguyên trong nhóm, kể cả tài nguyên đã xuất. Nhóm dữ liệu cũ có thể gồm nhiều lần nhập trước đây.
- Nút **con mắt** cho phép hiện hoặc ẩn thông tin Via trên giao diện.

Xóa trong ứng dụng không tự xóa dòng Google Sheets hoặc tin nhắn Telegram đã gửi.

## 4. Xem tồn kho và xuất tài nguyên

1. Vào **Tồn kho** và chọn loại tài nguyên. Tài nguyên cũ nhất xuất hiện trước.
2. Dùng **Bộ lọc** để thu hẹp bảng tồn kho. Để tìm theo ID, tiền tệ, múi giờ hoặc Via giữ trên toàn bộ kho, bấm kính lúp ở đầu trang.
3. Tích các dòng cần xuất. Ô tích ở đầu cột chọn tất cả các dòng đang hiển thị theo bộ lọc. Bỏ tích ở đầu cột để bỏ chọn tất cả. Mỗi lần xuất chỉ chọn một loại tài nguyên.
4. Mở **Chọn nhân viên** để chọn người nhận hoặc bấm **Thêm nhân viên**. Bấm **Quản lý** để xóa nhân viên khỏi lựa chọn hoặc dùng lại người đã ngừng. Lịch sử xuất hàng được giữ lại.
5. Chọn có gửi Google Sheets và Telegram theo các cấu hình đã bật hay không, rồi bấm **Xuất các dòng đã chọn** và xác nhận.
6. Đọc thông báo kết quả của từng nơi nhận. Chọn lại nhân viên cho lần xuất tiếp theo.

Bạn có thể chọn dòng và dùng **Sao chép ID** hoặc **Sao chép toàn bộ**. Với BM và Page, **Sao chép ID** lấy ID tài nguyên, không lấy ID BM giữ.

Xuất kho và gửi dữ liệu là các bước liên quan nhưng có kết quả riêng. Nếu mạng hoặc dịch vụ nhận gặp lỗi, hãy kiểm tra thông báo và nơi nhận; không giả định dữ liệu chưa tới nơi chỉ vì ứng dụng chưa xác nhận.

## 5. Quản lý tài nguyên đã xuất

Trong **Đã xuất**, chọn cách xem **Theo loại tài nguyên** hoặc **Theo nhân viên**. Dùng ô **Tháng / năm xuất** để lọc theo thời điểm xuất hoặc chuyển gần nhất. Khi danh sách rộng, dùng thanh cuộn ngang ở mép dưới bảng.

- **Lịch sử** trên mỗi dòng ghi các lần xuất, chuyển và hoàn kho mà ứng dụng đã theo dõi.
- **Lịch sử Sheet** và **Lịch sử Telegram** cho biết các lần gửi ứng dụng đã ghi nhận. Lịch sử không khôi phục được các lần gửi thủ công cũ chưa được ghi nhận.
- **Hoàn về kho** đưa tài nguyên về tồn kho.
- Chọn nhân viên khác rồi bấm **Chuyển** để chuyển tài nguyên; lịch sử ghi người chuyển, người nhận và thời gian mới.
- **Gửi Telegram** gửi thủ công các dòng đã chọn cho cùng một nhân viên qua cấu hình phù hợp. Có thể chọn chung Scan và BM trong nhóm **Tài khoản**, hoặc Page và Via trong nhóm **Page - Via**.

Chuyển hoặc hoàn kho không tự sửa/xóa dữ liệu đã gửi trước đó trên Google Sheets hoặc Telegram.

## 6. Cấu hình Google Sheets

### Chuẩn bị một lần

1. Trong Google Cloud, tạo dự án, bật Google Sheets API, tạo tài khoản dịch vụ và khóa JSON.
2. Mở tệp Google Sheets, chia sẻ quyền **Chỉnh sửa** cho địa chỉ email tài khoản dịch vụ trong JSON.
3. Từ liên kết `https://docs.google.com/spreadsheets/d/ID_CUA_BAN/edit`, lấy phần **ID_CUA_BAN** làm ID Google Sheet.

### Lưu cấu hình

1. Vào **Đã xuất → Cài đặt đồng bộ → Google Sheets** và chọn tạo cấu hình mới.
2. Đặt tên, chọn **loại tài nguyên**, chọn các trường và sắp xếp thứ tự bằng mũi tên. Cần chọn trường **ID** để kiểm tra trùng.
3. Nhập ID tệp, tên tab và dán JSON khóa tài khoản dịch vụ.
4. Chọn **Tự đồng bộ khi xuất tài nguyên** nếu muốn sử dụng khi xuất, rồi bấm **Lưu cấu hình**.
5. Dùng **Kiểm tra kết nối đã lưu** để kiểm tra quyền truy cập và tab.

Bạn có thể tạo nhiều cấu hình có tên riêng, trỏ đến các tệp hoặc tab khác nhau. Mỗi cấu hình thuộc một loại tài nguyên. Chọn cấu hình đã lưu để sửa, đổi tên hoặc xóa. Khi sửa cấu hình, để trống ô JSON nếu muốn giữ khóa đã lưu. Sau khi thay đổi, bấm **Lưu cấu hình**.

Trong **Tồn kho → Đồng bộ**, chọn hoặc thêm một cấu hình và chọn **Nhân viên**. Gắn các kết nối ở phần **Google Sheets** và **Telegram**, bật kênh cần dùng trong **Khi xuất tài nguyên**, rồi lưu. Khi xuất cho nhân viên đó, ứng dụng tự dùng cấu hình đã lưu. Sau khi gắn cấu hình đầu tiên, nhân viên chưa có cấu hình vẫn nhận hàng trong kho và chưa gửi tự động qua các kênh đồng bộ. Để gửi Sheet thủ công, chọn các dòng trong bảng rồi mở nút **Gửi các dòng đã chọn** trong phần Google Sheets của cấu hình. Dữ liệu mới được thêm xuống dưới bảng. Ứng dụng có thể tạo tab khi gửi thông thường.

Nếu tab đã có tiêu đề, các trường được chọn phải có tiêu đề tương ứng. Khi ID đã tồn tại ở một dòng, ứng dụng hỏi trước khi ghi đè các trường được chọn; các cột khác được giữ. Nếu cùng ID đã có ở nhiều dòng trong tab, ứng dụng dừng và báo các dòng để bạn xử lý trước.

### Đồng bộ toàn bộ một loại

Trong **Đã xuất → Theo loại tài nguyên**, chọn loại rồi mở **Đồng bộ → Đồng bộ toàn bộ**. Chọn cấu hình, kiểm tra tệp, tab và số lượng, nhập đúng tên tab và xác nhận.

**Thao tác này xóa toàn bộ giá trị và công thức trong tab được chọn, rồi ghi lại tất cả tài nguyên đã xuất của loại đó**, không phụ thuộc bộ lọc tháng. Các tab khác không bị thay đổi. Hãy kiểm tra kỹ tab và sao lưu nếu cần trước khi xác nhận.

## 7. Cấu hình và gửi Telegram

### Chuẩn bị bot và topic

1. Tạo bot với **@BotFather**, giữ token như mật khẩu và thêm bot vào nhóm Telegram có bật Topics.
2. Tạo topic cho từng nhân viên. Lấy **ID nhóm** và **ID topic** qua Bot API; ID nhóm thường bắt đầu bằng dấu trừ `-`.
3. Đảm bảo bot có quyền gửi tin vào nhóm và topic cần dùng.

### Lưu kết nối

1. Vào **Đã xuất → Cài đặt đồng bộ → Telegram → Thiết lập kết nối Telegram**.
2. Chọn tạo kết nối mới hoặc chọn cấu hình đã lưu. Đặt tên cấu hình.
3. Chọn nhóm gửi: **Tài khoản** cho Scan/BM hoặc **Page - Via** cho Page/Via/Via IG.
4. Nhập ID nhóm, token bot và ID topic tương ứng cho các nhân viên cần nhận.
5. Bật **Tự gửi khi xuất tài nguyên** nếu muốn, rồi bấm **Lưu cấu hình**. Khi sửa cấu hình đã lưu, để trống token để giữ token cũ.

Để gửi Telegram khi xuất, gắn cấu hình bot và bật **Gửi vào Telegram** trong phần **Khi xuất tài nguyên** của cấu hình đang dùng trong **Tồn kho → Đồng bộ**. Để gửi thủ công, chọn các dòng trong **Đã xuất** rồi mở **Đồng bộ → Gửi Telegram**.

Để kiểm tra bot và topic của một nhân viên, lưu cấu hình đã gắn nhân viên rồi bấm **Gửi thử Telegram** trong phần **Telegram**.

Tin **Tài khoản** có mẫu “Trả đơn”, danh sách tài khoản và khối ID riêng. Telegram có nút sao chép nhanh khi danh sách ID trong tin không vượt quá giới hạn của nút; danh sách dài nằm trong khối riêng và có thể được chia thành nhiều tin. Tin **Page - Via** chỉ thông báo số lượng và trạng thái Google Sheets, không kèm ID hoặc mật khẩu.

Nếu ứng dụng đã ghi nhận ID từng được gửi vào cùng topic, ứng dụng sẽ hỏi trước khi gửi lại. Những tin gửi trước khi có chức năng ghi lịch sử không được nhận diện đầy đủ. Nếu gửi bị gián đoạn, hãy kiểm tra topic và số lượng đã nhận trước khi gửi lại.

Dòng **Đã đồng bộ lên Google Sheets** chỉ xuất hiện khi ứng dụng đã ghi nhận kết quả đồng bộ phù hợp. Nếu chưa có kết quả được xác nhận tại thời điểm gửi, tin sẽ ghi **Chưa xác nhận đồng bộ Google Sheets**.

## 8. Sao lưu và bảo vệ dữ liệu

Dữ liệu kho nằm trong `inventory.sqlite`. Để sao lưu nhất quán, đóng ứng dụng trước, rồi sao chép tệp này cùng các tệp `inventory.sqlite-wal` và `inventory.sqlite-shm` nếu chúng còn trong thư mục. Lưu bản sao ở nơi an toàn và kiểm tra khả năng khôi phục.

Thông tin Via, mật khẩu, 2FA và cookie được lưu trong dữ liệu kho trên máy; hãy bảo vệ máy tính và bản sao lưu. Token Telegram và khóa Google đã lưu được Windows bảo vệ theo tài khoản Windows hiện tại. Khi chuyển sang tài khoản Windows hoặc máy khác, có thể cần nhập lại các khóa kết nối.

Ứng dụng không tự tải dữ liệu từ Google Sheets về kho. Google Sheets và Telegram là nơi nhận dữ liệu được gửi từ ứng dụng.

## 9. Xử lý nhanh khi gặp vấn đề

- **Không mở được ứng dụng:** kiểm tra cửa sổ `start.cmd` còn chạy, rồi mở lại địa chỉ `http://127.0.0.1:8765`.
- **Không thấy chức năng mới hoặc báo không tìm thấy chức năng:** đóng ứng dụng, mở lại `start.cmd` và nhấn **Ctrl + F5**.
- **Không gửi được Telegram:** kiểm tra cấu hình đúng nhóm tài nguyên, đã bật tự gửi nếu dùng lúc xuất, ID nhóm có dấu trừ, topic đúng nhân viên, bot có quyền gửi và ô gửi Telegram được chọn. Đọc thông báo cạnh nút; nếu chưa xác nhận, kiểm tra topic trước khi thử lại.
- **Không gửi được Google Sheets:** kiểm tra quyền chỉnh sửa của tài khoản dịch vụ, ID tệp, tên tab, các tiêu đề và trường ID. Đọc thông báo kết quả; nếu chưa xác nhận, kiểm tra Sheet trước khi thử lại.
- **Bảng bị khuất cột:** dùng thanh cuộn ngang ở mép dưới bảng để xem các cột còn lại.

## 10. Kiểm thử kỹ thuật

Từ thư mục ứng dụng, chạy:

```powershell
node --no-warnings --test inventory.test.js app.test.js
```

Các kiểm thử kết nối Google Sheets và Telegram dùng dịch vụ giả lập; không tự gửi dữ liệu thật.
