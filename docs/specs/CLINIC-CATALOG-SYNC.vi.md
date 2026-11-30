# Đồng bộ danh mục khám/điều trị lên server (SQL idempotent)

Ngày: 30/11/2026. Thay cho tệp cũ `infrastructure/seed/clinic-catalog.seed.sql` (xem [CLINIC-CATALOG-SQL-SEED.md](CLINIC-CATALOG-SQL-SEED.md)): tệp cũ không còn chạy được với lược đồ hiện tại (bảng `TREATMENT_TEMPLATE_ITEM` và cột `NormalizedName` đã bỏ ở các migration `Simplify*`) và tìm chi nhánh theo tên demo cũ, trong khi server đã đổi tên chi nhánh.

## Mục tiêu

Đưa bộ danh mục dùng cho khám và điều trị từ máy dev lên server (`infrastructure/docker/compose.prod.yaml`) mà không cần build/deploy lại image, không chạy job `seed` (job đó tạo lại chi nhánh, lịch, bệnh nhân demo) và không đụng tài khoản/mật khẩu.

- Tệp dữ liệu và logic: `infrastructure/seed/clinic-catalog-sync.sql` (psql, một giao dịch).
- Script chạy: `infrastructure/scripts/sync-clinic-catalog.ps1` (Docker trên máy này hoặc qua SSH lên server).

## Danh mục và nguồn dữ liệu

| Danh mục | Bảng | Số mục trong tệp | Nguồn |
|---|---|---|---|
| Dịch vụ / bảng giá (theo chi nhánh) | `SCHEDULING_SERVICE` | 71 | Danh mục đang dùng trên `dcms_dev` (chi nhánh "S09 - Chi nhánh thử nghiệm"), bỏ mục kiểm thử (`DEMO - …`, `SYNTHETIC …`, "Điều trị thử nghiệm", "Chụp phim panaroma" viết sai, bản "Khám" trùng không giá). Gồm 49 dịch vụ của `--seed-clinic-catalog` và 22 dịch vụ bổ sung (che tủy MTA, máng chống nghiến, minivis, ghép xương, cầu Zirconia, hàm nhựa dẻo…) |
| Kế hoạch điều trị mẫu (item plans) | `TREATMENT_TEMPLATE.Items` | 35 | Bộ kế hoạch "[Nhóm A] … [Nhóm E] …" trên `dcms_dev` (thay cho 17 kế hoạch cũ của seeder C#) |
| Dụng cụ - vật tư | `MATERIAL_CATEGORY`, `MATERIAL_CATALOG_ITEM` | 11 nhóm, 63 mục | 46 mục của [MATERIAL-CATALOG-SEED.md](MATERIAL-CATALOG-SEED.md) + 17 mục mới (Biodentine, Calcium hydroxide, vecni fluor, chất chống ê buốt, đá đính răng, đê cao su, bột xương, màng collagen, chỉ co nướu, khay lấy dấu, sáp cắn, gel bảo vệ nướu; nhóm mới "Chỉnh nha": mắc cài kim loại/sứ, dây cung NiTi, thun buộc, minivis) |
| Chẩn đoán | `REFERENCE_ENTRY` kind `diagnoses` | 57 (48 có mã) | 33 tên đã có sẵn từ migration `SystemSettingsFoundation` (giữ nguyên chữ, gắn mã) + 24 chẩn đoán mới theo ICD-10 chương K00–K14 (và S02.5 gãy răng). Mô tả ghi tên ICD-10 tiếng Việt. Tên không ứng với đúng một mã (ví dụ "Răng bị lung lay", "Chấn thương răng") để trống mã, mô tả gợi ý mã theo nguyên nhân |
| Thuốc | `CATALOG_MEDICINE` | 23 | 10 thuốc khởi tạo `MED-STARTER-001…010` + 13 thuốc mới (Cefuroxime, Cephalexin, Azithromycin, Paracetamol + Codein, Paracetamol + Ibuprofen, Meloxicam, Celecoxib, Diclofenac, Methylprednisolone, Acid tranexamic, Omeprazole, Triamcinolone 0,1% bôi miệng, Povidone-iodine 1% súc miệng). Giá tham khảo VNĐ theo đơn vị gốc, quy cách đóng gói, cách dùng |
| Loại công việc labo | `LAB_WORK_TYPE` | 17 | `LW-01…07` của [LAB-CATALOG-SEED.md](LAB-CATALOG-SEED.md) + `LW-08…17` (Emax, Inlay/Onlay, cầu Zirconia, hàm khung, hàm nhựa dẻo, máng chống nghiến, máng tẩy trắng, mão Titanium, cùi giả đúc, khí cụ giữ khoảng). Giá labo tham khảo và thời hạn bảo hành; gán cho công ty `LAB-01`/`LAB-02` nếu có |
| Nguồn khách, nghề nghiệp, loại chăm sóc | `REFERENCE_ENTRY` | 7 + 10 + 5 | Viết mới (Facebook, Zalo, người quen giới thiệu…; học sinh - sinh viên, nhân viên văn phòng…; nhắc tái khám, nhắc cạo vôi 6 tháng…) |
| Công ty labo | `CATALOG_PROVIDER` | 0 | Không thêm: server đã có `LAB-01` "Labo Minh Phát", `LAB-02` "Labo An Khang" |

Giá là giá tham khảo cho demo, nằm trong khoảng phổ biến của phòng khám tư nhân, không phải bảng giá hay khuyến cáo điều trị chính thức. Thuốc trong danh mục không thay thế chỉ định của bác sĩ.

## Quy tắc

- **Chỉ thêm, không ghi đè.** Khóa tự nhiên, không phân biệt hoa thường: dịch vụ theo (chi nhánh, tên); kế hoạch theo (chi nhánh, tên, chưa xóa); nhóm vật tư theo tên; vật tư theo (nhóm, tên); chẩn đoán/tham chiếu theo (loại, tên) hoặc (loại, mã); thuốc theo mã hoặc tên; loại công việc labo theo mã hoặc tên. Mục đã có thì giữ nguyên, kể cả giá.
- **Kế hoạch mẫu** gắn với dịch vụ cùng tên trong chi nhánh đích; giá từng dòng = giá dịch vụ của chi nhánh đó x số lượng (ví dụ "Trám bít hố rãnh" 2 răng), nên luôn khớp bảng giá trên server. Dịch vụ chưa có giá thì dòng có giá 0. Người tạo là tài khoản Chủ phòng khám (hoặc Bác sĩ) đang hoạt động có Id nhỏ nhất.
- **Dịch vụ mới** được thêm với `Active`, không phải dịch vụ khám ban đầu; "Khám" mới (nếu chi nhánh chưa có) không cho đặt lịch online để không trùng dịch vụ khám ban đầu.
- **Tùy chọn có sửa dữ liệu, phải bật rõ ràng:**
  - `-FillEmpty`: chỉ điền ô đang trống: mã ICD-10 và mô tả của chẩn đoán cùng tên, giá/quy cách/cách dùng của thuốc cùng mã, giá/bảo hành của loại công việc labo cùng tên. `Version` tăng 1. Không ghi lịch sử chỉnh sửa trên giao diện (sửa thẳng bằng SQL).
  - `-RetireSeedPlans`: ẩn (`DeletedAt`) 17 kế hoạch mẫu cũ của `--seed-clinic-catalog` (đúng 17 tên đó) trên chi nhánh đã chọn, để danh sách không lẫn bản cũ và bản "[Nhóm …]". Hồ sơ đã áp dụng kế hoạch cũ không bị ảnh hưởng (hồ sơ giữ bản sao dòng điều trị).
- Một giao dịch, khóa `pg_advisory_xact_lock(90403)` (lịch/dịch vụ) và `6462362001` (danh mục). Lỗi giữa chừng thì không ghi gì.
- **Mặc định chạy thử:** in bảng số mục sẽ thêm/điền rồi `ROLLBACK`. Chỉ `-Apply` mới `COMMIT`.
- Thiếu hoặc sai tên chi nhánh thì dừng và in danh sách chi nhánh đang hoạt động.
- Không tạo tài khoản, mật khẩu, bệnh nhân, lịch, phiếu, đơn, giao dịch; không đổi lược đồ, không migration, không sửa API.

## Cách chạy

```powershell
# 1. Xem chi nhánh đang hoạt động (script dừng và liệt kê)
& .\infrastructure\scripts\sync-clinic-catalog.ps1 -SshHost root@192.168.10.251
# 2. Chạy thử trên server: chỉ in số lượng, không ghi
& .\infrastructure\scripts\sync-clinic-catalog.ps1 -SshHost root@192.168.10.251 -Branch '*' -FillEmpty -RetireSeedPlans
# 3. Ghi thật (nên sao lưu trước, xem dưới)
& .\infrastructure\scripts\sync-clinic-catalog.ps1 -SshHost root@192.168.10.251 -Branch '*' -FillEmpty -RetireSeedPlans -Apply
```

- `-Branch`: một hoặc nhiều tên chi nhánh (`-Branch 'Nha khoa Ngọc Khang - Cơ sở 1','Nha khoa Ngọc Khang - Cơ sở 2'`) hoặc `'*'` cho mọi chi nhánh đang hoạt động. Danh mục dùng chung (chẩn đoán, thuốc, vật tư, labo, tham chiếu) không phụ thuộc chi nhánh.
- Bỏ `-SshHost` để chạy vào container `dcms-postgres-1` trên máy này; `-Database <tên>` để thử trên một database khác (ví dụ bản sao).
- Script đẩy tệp SQL qua stdin vào `docker exec dcms-postgres-1 psql`; tên người dùng và database lấy từ biến `POSTGRES_USER`/`POSTGRES_DB` bên trong container, không đọc hay in mật khẩu. SSH dùng khóa (`BatchMode`).
- Chạy tay không cần script: `docker exec -i dcms-postgres-1 sh -c 'psql -U $POSTGRES_USER -d $POSTGRES_DB -v ON_ERROR_STOP=1 -v "branches=*" -v fill_empty=1 -v retire_seed_plans=1 -v apply=1' < clinic-catalog-sync.sql`. Nếu Git trên Windows đã đổi tệp sang CRLF thì bỏ `\r` trước (`tr -d '\r' < clinic-catalog-sync.sql | docker exec -i …`), vì psql không nhận `\if`/`\endif` có `\r` ở cuối; script PowerShell tự làm việc này.
- Sao lưu trước khi ghi trên server, theo cách đã dùng ngày 30/11/2026 ([DEPLOY-SERVER-WIREGUARD.vi.md](../implementation/DEPLOY-SERVER-WIREGUARD.vi.md)): `docker exec dcms-postgres-1 sh -c 'pg_dump -Fc -U $POSTGRES_USER -d $POSTGRES_DB' > /opt/dcms/backups/before-catalog-sync-<ngày>.dump`.
- API không cần khởi động lại: danh mục được đọc trực tiếp từ database ở mỗi yêu cầu.

## Kiểm thử đã chạy (30/11/2026, máy dev, không ghi vào `dcms_dev`)

1. **Bản sao `dcms_dev`** (`dcms_catalog_test`, `pg_dump -n public`), chi nhánh "S09 - Chi nhánh thử nghiệm" + "S09 - Chi nhánh B", `-FillEmpty`: lần 1 thêm 70 dịch vụ và 35 kế hoạch cho chi nhánh B (chi nhánh chính đã đủ), 24 chẩn đoán, 13 thuốc, 10 loại labo, 17 vật tư, 22 mục tham chiếu; điền mã cho 33 chẩn đoán, giá cho 10 thuốc và 7 loại labo. Lần 2: mọi số bằng 0. Mọi dòng kế hoạch trỏ tới dịch vụ cùng chi nhánh; cấu trúc JSON dòng kế hoạch trùng với bản ghi do API tạo.
2. **Mô phỏng server** (`dcms_server_sim`: database trống → `--migrate --seed-demo` → `--seed-clinic-catalog` → đổi tên chi nhánh thành "Nha khoa Ngọc Khang - Cơ sở 1/2" và labo thành "Labo Minh Phát"/"Labo An Khang"), `-Branch` hai cơ sở, `-FillEmpty -RetireSeedPlans`: thêm 22 + 69 dịch vụ, ẩn 17 kế hoạch cũ, thêm 35 kế hoạch mỗi cơ sở, các danh mục còn lại như trên. Lần 2 không thêm gì. Một API tạm trỏ vào database này đọc đúng qua `/api/treatment-templates/item-plans` (35 kế hoạch mỗi cơ sở, giá dòng theo bảng giá cơ sở), `reference-options?kind=diagnoses` (mã K04.x), danh mục thuốc (23), loại công việc labo (17, đúng tên labo đã đổi), nghề nghiệp (10), vật tư (63).
3. Script PowerShell chạy trên Windows PowerShell 5.1: tên chi nhánh có dấu truyền đúng, thiếu `-Branch` thì báo lỗi kèm danh sách chi nhánh.

Ghi chú: trên dữ liệu mô phỏng, dịch vụ "Khám" của server không có giá nên dòng "Khám" trong kế hoạch mẫu hiện 0 đ; đặt giá "Khám" trên màn Bảng giá thì các kế hoạch mới tạo sau đó mới lấy giá mới (kế hoạch đã lưu giữ giá lúc tạo).

## Đã chạy trên server (30/11/2026, 09:47)

Theo đồng ý của người dùng, qua SSH khóa `root@192.168.10.251`, `-Branch '*' -FillEmpty -RetireSeedPlans`:

1. Chạy thử: chi nhánh "Nha khoa Ngọc Khang - Cơ sở 1 | Cơ sở 2", số lượng khớp mô phỏng.
2. Sao lưu `pg_dump -Fc` vào `/opt/dcms/backups/before-catalog-sync-20261130-0947*/dcms.dump` (thư mục quyền 700). Khôi phục: `docker exec -i dcms-postgres-1 pg_restore --clean --if-exists -U <user> -d <db> < dcms.dump`.
3. `-Apply`: thêm 91 dịch vụ, ẩn 17 kế hoạch cũ, thêm 70 kế hoạch (35 mỗi cơ sở), 1 nhóm + 17 vật tư, 24 chẩn đoán (điền mã/mô tả 33), 22 mục tham chiếu, 13 thuốc (điền 10), 10 loại labo (điền 6). COMMIT.
4. Kiểm tra: chạy thử lần nữa ra toàn 0; Cơ sở 1/2 có 72/71 dịch vụ và 35/35 kế hoạch đang dùng; không dòng kế hoạch nào trỏ dịch vụ khác chi nhánh; chẩn đoán 57 (48 có mã), thuốc 23 (đều có giá), loại labo 17 (đều có giá và công ty), vật tư 63; `/health` 200.

Dịch vụ "Khám" (khám ban đầu) của cả hai cơ sở chưa có giá nên dòng "Khám" trong kế hoạch mẫu là 0 đ.

## Giới hạn

- Seeder C# (`--seed-clinic-catalog`) vẫn là bộ 49 dịch vụ / 17 kế hoạch cũ; tệp SQL này là bộ mới hơn.
- Sửa bằng SQL không tạo dòng lịch sử chỉnh sửa danh mục (audit) như khi sửa trên giao diện.
