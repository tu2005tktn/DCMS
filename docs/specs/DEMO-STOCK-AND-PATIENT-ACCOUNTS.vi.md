# Seed tồn kho vật liệu và tài khoản khách cho server demo

Ngày: 30/11/2026. Bổ sung cho [CLINIC-CATALOG-SYNC.vi.md](CLINIC-CATALOG-SYNC.vi.md): sau khi đồng bộ danh mục, server có 63 dụng cụ/vật liệu nhưng chưa có lần nhập hàng nào (tồn kho 0), và các bệnh nhân đã có hồ sơ chưa có tài khoản để thử cổng khách hàng/ứng dụng di động.

- Dữ liệu và logic: `infrastructure/seed/demo-stock-and-patient-accounts.sql` (psql, một giao dịch).
- Script chạy: `infrastructure/scripts/seed-demo-stock-accounts.ps1` (Docker trên máy này hoặc qua SSH lên server).

## Nội dung

| Phần | Bảng | Quy tắc |
|---|---|---|
| Nhà cung cấp vật liệu | `CATALOG_PROVIDER` (`Type = Supplier`) | Thêm `NCC-01` Công ty Vật tư Nha khoa Minh An, `NCC-02` Công ty Thiết bị Y tế Phương Nam, `NCC-03` Công ty Dược phẩm - Vật tư Hòa Bình nếu chưa có mã hoặc tên trùng. Tên là tên giả cho demo |
| Nhập kho | `MATERIAL_PURCHASE` | Với mỗi vật liệu đang dùng (theo tên, không phân biệt hoa thường) **chưa có lần nhập nào**: 2 lô. Lô 1 nhập khoảng 75 ngày trước, đã nhận, đã trả đủ. Lô 2 nhập khoảng 12 ngày trước, đã nhận, trạng thái trả luân phiên chưa trả / trả một nửa / trả đủ. Đơn vị mua và hệ số quy đổi theo bảng trong tệp SQL (ví dụ găng tay: hộp 100 cái; composite: tuýp 4 g). Hạn dùng = ngày nhận + 18 đến 60 tháng; dụng cụ cầm tay, mũi khoan, mắc cài không có hạn. Nhà cung cấp gán luân phiên cho các công ty `Supplier`/`Both` đang hoạt động. Số lô dạng `LyyMMdd-NNN`. Giá là giá tham khảo cho demo |
| Tài khoản khách | `USER_ACCOUNT`, `PATIENT_ACCOUNT_LINK` | Tổng cộng `-Accounts` tài khoản do seed này tạo (đếm theo ghi chú xác minh "Tạo sẵn cho demo (seed-demo-stock-accounts)"; chạy lại chỉ tạo phần còn thiếu), chọn bệnh nhân theo thứ tự tạo hồ sơ: chưa lưu trữ, số điện thoại di động 10 số không trùng bệnh nhân khác, chưa có liên kết `VERIFIED`/`PENDING`, số điện thoại chưa là tên đăng nhập hay số điện thoại của tài khoản nào. Mỗi bệnh nhân: tài khoản `Public`, vai trò `Patient`, tên đăng nhập = số điện thoại (như khách tự đăng ký), họ tên theo hồ sơ, không email; liên kết hồ sơ trạng thái `VERIFIED` (mã `LK-yyMMdd-XXXXXX`) |

Tồn kho = tổng số lượng đã nhận (đơn vị sử dụng) trừ số đã dùng trong buổi điều trị ([MATERIAL-STOCK.md](MATERIAL-STOCK.md)), nên sau khi seed màn "Tồn kho" hiện ngay.

## Mật khẩu tài khoản khách

Mọi tài khoản tạo trong một lần chạy dùng chung một mật khẩu: tham số `-Password`, nếu bỏ trống thì lấy `DEV_SEED_PASSWORD` trong `.env` (cùng mật khẩu với tài khoản demo). Script tính hash PBKDF2 theo định dạng ASP.NET Core Identity V3 (HMAC-SHA512, 100.000 vòng, salt 16 byte) ngay trên máy chạy và chỉ gửi hash; không ghi mật khẩu vào tệp, không in ra. Đã kiểm tra hash bằng `PasswordHasher` của ASP.NET Core: đúng mật khẩu ra `Success`, sai ra `Failed`.

Đăng nhập: tên đăng nhập là số điện thoại của bệnh nhân (script in danh sách mã BN, họ tên, tên đăng nhập). Khách có thể đổi mật khẩu trong ứng dụng.

## Cách chạy

```powershell
# Chạy thử trên server (in số lượng, không ghi)
& .\infrastructure\scripts\seed-demo-stock-accounts.ps1 -SshHost root@192.168.10.251 -Accounts 10
# Ghi thật
& .\infrastructure\scripts\seed-demo-stock-accounts.ps1 -SshHost root@192.168.10.251 -Accounts 10 -Apply
```

- `-NoStock`: chỉ tạo tài khoản. `-Accounts 0`: chỉ nhập kho.
- Bỏ `-SshHost` để chạy vào container `dcms-postgres-1` trên máy này; `-Database <tên>` để thử trên database khác.
- Chạy lại an toàn: vật liệu đã có lần nhập và bệnh nhân đã có liên kết sẽ bị bỏ qua.
- Nên sao lưu trước khi ghi trên server: `docker exec dcms-postgres-1 sh -c 'pg_dump -Fc -U $POSTGRES_USER -d $POSTGRES_DB' > /opt/dcms/backups/before-demo-seed-<ngày>.dump`.

## Chạy trên server không cần WireGuard (GitHub Actions)

Workflow `.github/workflows/seed-demo-data.yml` (Actions > **Seed demo data** > Run workflow) chạy trên runner self-hosted `dcms-prod` của server, gọi `psql` trong container `postgres` của compose production. Chỉ chạy khi bấm tay.

- Tham số: `apply` (bỏ chọn = chạy thử, ROLLBACK), `accounts` (mặc định 10), `stock`, `reset_passwords`.
- Khi `apply`: sao lưu trước vào `~github-runner/dcms-backups/before-demo-seed-<thời điểm>/dcms.dump` (`pg_dump -Fc`, quyền 700). User của runner không ghi được `/opt/dcms/backups` (lượt chạy 46366409417 ngày 30/11/2026 lỗi ở bước này, chưa ghi gì).
- Mật khẩu: secret `DEMO_PASSWORD_HASH` (hash Identity V3, không phải mật khẩu thô). Tạo bằng script `infrastructure/scripts/set-demo-password-secret.ps1`.
- Repo công khai nên workflow đặt `show_accounts=0`: log chỉ có số lượng, không có tên, mã bệnh nhân hay số điện thoại. Xem danh sách tài khoản mới trên màn Quản lý tài khoản hoặc truy vấn DB.

## Đặt lại mật khẩu mọi tài khoản (`reset_passwords` / `-ResetAllPasswords`)

Chỉ dùng cho server thử nghiệm: đặt `PasswordHash` của **mọi** tài khoản hiện có (nhân viên và khách) bằng hash trên, đặt `AccessFailedCount = 0`, `LockoutEnd = null`. Phiên đăng nhập đang mở không bị thu hồi. Không thể hoàn tác ngoài cách khôi phục bản sao lưu. Đã thử trên bản sao `dcms_dev`: 66 tài khoản nhân viên + 23 tài khoản khách được đặt lại; `owner.demo`, `dentist.demo`, `patient.demo` và tài khoản khách mới đều đăng nhập được bằng mật khẩu mới; chạy lại ra 0.

## Đã chạy trên server (30/11/2026, khoảng 13:28 giờ server)

Theo yêu cầu người dùng: workflow chạy thử trên runner (lượt 46366323753) ra 3 nhà cung cấp, 124 lô cho 62 vật liệu, 10 tài khoản khách, đặt lại mật khẩu 7 tài khoản nhân viên và 13 tài khoản khách. Lượt ghi thật bằng workflow lỗi ở bước sao lưu (xem trên), nên chạy qua SSH:

1. Sao lưu `/opt/dcms/backups/before-demo-seed-20261130-132802/dcms.dump` (308K).
2. `seed-demo-stock-accounts.ps1 -SshHost root@192.168.10.251 -Accounts 10 -ResetAllPasswords -Apply`: số lượng đúng như chạy thử, COMMIT. Tài khoản khách mới: BN000005 đến BN000014, tên đăng nhập là số điện thoại.
3. Kiểm tra qua `https://nhakhoangockhang.id.vn`: tài khoản khách mới và `owner.demo` đăng nhập được bằng mật khẩu demo, khách có liên kết hồ sơ đã xác minh; màn nhập hàng có 125 lần nhập, tồn kho có 125 dòng.

Khôi phục nếu cần: `docker exec -i dcms-postgres-1 pg_restore --clean --if-exists -U <user> -d <db> < dcms.dump`.

## Giới hạn

- Ghi thẳng bằng SQL nên không có dòng lịch sử thao tác (audit nhập hàng, audit tài khoản, audit duyệt liên kết) như khi làm trên giao diện.
- Vật liệu không có trong bảng của tệp SQL (ví dụ mục do người dùng tự thêm trên server) không được nhập kho; script in số mục trong bảng chưa có trên DB.

## Kiểm thử đã chạy (30/11/2026, máy dev, bản sao `dcms_dev`, không ghi vào `dcms_dev`)

1. Bản sao `dcms_seed_test` (`pg_dump -n public`): chạy thử in 3 nhà cung cấp, 78 lô cho 39 vật liệu (dev chỉ có bộ 46 vật liệu cũ, 17 mục trong bảng chưa có trên DB), 10 tài khoản. `-Apply` rồi chạy lại: mọi số bằng 0.
2. API tạm trỏ vào bản sao: tài khoản khách tạo bởi seed đăng nhập được bằng số điện thoại + mật khẩu demo, `roles = [Patient]`, `hasVerifiedPatientLink = true`, `/api/patients/me` trả đúng hồ sơ; chủ phòng khám thấy 85 lần nhập (tổng, đã trả, còn lại) và tồn kho theo lô qua `/api/system-settings/material-stock`.
3. Hash mật khẩu do script tạo (Windows PowerShell 5.1) được `PasswordHasher` của ASP.NET Core xác nhận.
