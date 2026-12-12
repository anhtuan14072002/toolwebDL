# Chạy ba app trên máy Windows này

Workspace: `E:\toolDL`. Máy đã có SDK `10.0.400` và Desktop Runtime 10. Windows x64.

## 1. Lần đầu / sau khi lấy source

Mở PowerShell và chạy:

```powershell
cd E:\toolDL
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/setup-local.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/test.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/run-local.ps1
```

`scripts/setup-local.ps1` tin cậy chứng chỉ HTTPS localhost trong tài khoản Windows của bạn. Nếu Windows hỏi xác nhận chứng chỉ, chấp nhận để sử dụng HTTPS local. Không tắt xác minh TLS. Restore/build cần Internet tới NuGet lần đầu.

Đã có `artifacts/` thì chỉ cần chạy `scripts/run-local.ps1`. Có thể double-click `MO_APP_CA_NHAN.cmd`.

## 2. Ba ứng dụng

| Thành phần | File / địa chỉ | Cách dùng |
|---|---|---|
| Server | `artifacts\Server\TelegramControl.Server.exe` | Script chạy ẩn; API `https://localhost:7243` |
| Admin | `artifacts\Admin\TelegramControl.Admin.exe` | Quản trị nhân viên, nguồn/quyền, task, audit, health |
| Client | `artifacts\Client\TelegramControl.Client.exe` | Nhân viên chỉ thấy tin thuộc nguồn/quyền được cấp |

Giữ nguyên cả thư mục publish; không copy riêng `.exe`. Server kèm runtime, Admin/Client cần Desktop Runtime 10. Chạy bằng script để `DataDir` luôn là `E:\toolDL\data`; chạy Server.exe thủ công từ chỗ khác có thể tạo DB khác.

Admin/Client nhập Server `https://localhost:7243`. Có thể mở thêm Client.exe để thử tài khoản khác.

## 3. Đăng nhập DEMO

- Admin: `admin` / `DemoAdmin!2026`.
- Client: `duong`, `hieu`, `kieu` / `DemoStaff!2026`.
- Lần đầu bắt buộc đổi mật khẩu. Trong dialog nhập lại mật khẩu tạm hiện tại, nhập mật khẩu mới và xác nhận. Quy tắc: 12–128 ký tự, có hoa/thường/số, khác mật khẩu cũ.
- Sau lần đổi, dùng mật khẩu mới; script chạy lại không ghi đè mật khẩu đã lưu.
- Mỗi nhân viên ban đầu chỉ có nguồn tương ứng và 4 quyền AI: xem, mở link, nhắc sau, đã xử lý.
- Sai mật khẩu 5 lần khóa đăng nhập tạm 5 phút; còn giới hạn 30 lần đăng nhập/phút/IP. Admin reset mật khẩu có thể xóa lockout nhân viên.

## 4. Bài thử nhanh

1. Client đăng nhập `duong`: chỉ thấy DƯƠNG.
2. Admin vào **Nhân viên & Quyền**, chọn `duong`; tick thêm KIỀU, bấm **Xem quyền hiệu lực**, rồi **Lưu quyền**. Client tự tải lại và thấy KIỀU.
3. Bỏ KIỀU, lưu; Client xóa danh sách cũ rồi tải lại. Request tới task KIỀU bị API chặn ngay khi quyền đã lưu.
4. Admin bỏ `ai.resolve`: nút **Đã xử lý** của Client ẩn; có thể thử override Từ chối riêng DƯƠNG.
5. Admin vào **Tin cần trả lời** → **Thêm tin DEMO**, chọn nguồn. Client đúng nguồn nhận cập nhật, không cần refresh tay.
6. Chọn tin → **Nhắc sau**, chọn 1 phút. Sau deadline worker đưa tin về `new` (chu kỳ kiểm tra 5 giây). Chọn **Đã xử lý** để lưu `done`.
7. Admin chọn tin → **Gắn link Telegram** → dán link tin nhắn thật bạn có quyền xem. Client chọn tin → **Đi tới tin nhắn**. Chưa có link sẽ báo lỗi, không crash. Link ví dụ trong test chỉ là dữ liệu tổng hợp, không phải tin thật.
8. Xem **Audit log**: người thao tác, UTC, đối tượng, trước/sau, thiết bị. Thời gian deadline/audit hiển thị UTC; giờ kết nối ở đầu app là giờ máy Windows.
9. Đóng hai app: Server vẫn chạy. Mở lại app và đăng nhập bằng mật khẩu đã đổi, trạng thái vẫn còn.
10. Chạy `scripts/stop-local.ps1`, sau đó `scripts/run-local.ps1`: dữ liệu và deadline vẫn còn. Trong M1 chưa đăng ký service tự khởi động cùng Windows.

Quyền cấu hình khách hàng/Balance/report dành cho M2; tick quyền đó chưa tạo dữ liệu Balance thật. Gán người xử lý dùng ID tài khoản (Admin thấy ID trong phần nhân viên); người nhận phải có quyền xem nguồn.

## 5. Dừng / reset / sao lưu

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/stop-local.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/reset-demo.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/run-local.ps1
```

`scripts/reset-demo.ps1` dừng Server do script quản lý rồi **đổi tên giữ lại cả thư mục data** thành `data-backup-...`, không xóa DB. Đóng cửa sổ desktop cũ rồi mở lại. Database mới sẽ seed lại mật khẩu tạm.

Sao lưu thủ công: dừng Server trước, copy cả `data/` (gồm DB/WAL nếu có) tới nơi an toàn. Khôi phục: dừng Server, giữ bản sao hiện tại, đặt bản backup trở lại `data/`, bỏ file `server.pid` cũ nếu có, chạy script lại. Không copy riêng file SQLite khi server đang ghi.

## 6. Migration / cấu hình

Server tự áp dụng EF migration khi startup; migration và snapshot được commit trong `src/TelegramControl.Server/Migrations`. Không dùng `EnsureCreated`. Seed chỉ chạy khi DB chưa có user và `Demo=true`.

Để thêm migration khi phát triển:

```powershell
dotnet tool restore
dotnet ef migrations add TenThayDoi --project src/TelegramControl.Server --configuration Release
```

Cấu hình mẫu: `appsettings.Local.example.json` (không tự nạp). `DataDir`, `Urls`, `Demo` có thể truyền bằng command line hoặc environment của server. Desktop đọc biến `TELEGRAM_CONTROL_URL` nếu đặt, ngoài ra có ô nhập URL.

## 7. Khi gặp lỗi

- Không kết nối HTTPS: bảo đảm Server đang chạy, chạy lại `scripts/setup-local.ps1` trong đúng tài khoản Windows, dùng đúng `localhost` thay vì IP, xem `data\server.log` và `server-error.log`.
- Không thấy tin: kiểm tra nguồn **và** `ai.notification.view`; bấm Tải lại. Nếu lọc trạng thái/nguồn, chọn Tất cả rồi Lọc.
- Offline: app xóa nội dung đang hiển thị; không thao tác offline. Khi server trở lại, tự tải lại tối đa khoảng 15 giây hoặc bấm Tải lại.
- Mất quyền/mật khẩu bị reset: đăng nhập lại. Reset hoặc khóa tài khoản thu hồi phiên cũ.
- Link mở trình duyệt: đây là handler mặc định của `https://t.me`; chọn mở Telegram khi trình duyệt đề nghị. `tg://` cần Telegram Desktop. Quyền nhóm/tin bị xóa do Telegram thông báo, server M1 chưa truy vấn được.
- Build không ghi đè DLL/EXE: đóng Admin/Client, dừng Server bằng `scripts/stop-local.ps1`, rồi build lại.
- Test lỗi cổng 7343: dừng tiến trình test cũ, không thay database `data/`.

## Checklist nghiệm thu M1

- [ ] Build/publish thành công ba bộ artifacts; unit + integration checks pass.
- [ ] Đăng nhập và đổi mật khẩu tạm ở Admin/Client.
- [ ] Thử grant/revoke nguồn và quyền, override theo nguồn.
- [ ] Tạo task, nhận realtime, Snooze/Done và kiểm tra audit.
- [ ] Tắt desktop không dừng server; restart giữ trạng thái.
- [ ] Test link Telegram **thật do bạn nhập** trên tài khoản có quyền vào nhóm/topic.

Checklist thao tác trực tiếp ở trên dành cho tester; kết quả kiểm tra tự động/thực tế đã chạy được ghi riêng trong `M1_VALIDATION.md`.
