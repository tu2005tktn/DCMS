# S58 — Công ty cung cấp/labo, Loại công việc labo, Thuốc (UC-51, đợt 4)

Nguồn: DCMS_Screen_Specifications_v2.5 "S58 Thiết lập hệ thống chi tiết" §2 (danh sách, Excel), §3 (grant), §6 (Công ty vật liệu, Công ty labo, Loại công việc labo, Thuốc), §6 Đơn vị; UC-51 chi tiết SET-01–06, §9.1, §9.3 (MSG257); SET-AT-15/17/18/30. Đợt trước: [Thiết lập chung](S58-GENERAL-SETTINGS.md), [Danh mục tham chiếu](S58-REFERENCE-CATALOGS.md), [Trường hồ sơ](S58-PATIENT-CATALOG-FIELDS.md).

Cập nhật lưu trữ 18/11/2026:
- Bảng `CATALOG_MEDICINE` rút gọn từ 22 xuống 10 cột (`Id`, `Code`, `Name`, `BaseUnit`, `ReferencePrice`, `PrescriptionEligible`, `InternalStockTracked`, `IsActive`, `Version`, `Spec` JSONB cho `ActiveIngredient`/`Strength`/`DosageForm`/`Packaging`/`Instructions`; bỏ audit trùng với `COMMAND_RECEIPT`, `NormalizedName` thay bằng `IX_CATALOG_MEDICINE_Name_Upper`, bỏ `Route`/`Contraindications`/`AllergyWarnings`). Xem [rút gọn bảng PRESCRIPTION và CATALOG_MEDICINE](PRESCRIPTION-AND-MEDICINE-TABLE-SIMPLIFICATION.vi.md).
- Hai bảng `CATALOG_PROVIDER` và `LAB_WORK_TYPE` rút gọn từ 14 xuống **9 cột** mỗi bảng (bỏ lớp cơ sở `SupplyEntity` với 5 cột `NormalizedName`, `CreatedAt`, `CreatedBy`, `UpdatedAt`, `UpdatedBy`; lịch sử thay đổi đọc từ `COMMAND_RECEIPT` / `SystemCatalogChange`; kiểm tra trùng tên bằng functional unique index `IX_CATALOG_PROVIDER_Name_Upper` và `IX_LAB_WORK_TYPE_Name_Upper`). `ProviderDto` và `LabWorkTypeDto` bỏ 4 trường `createdAt`, `createdByName`, `updatedAt`, `updatedByName` giống `MedicineDto`. Xem [rút gọn 9 bảng còn lại](REMAINING-NINE-TABLES-SIMPLIFICATION.vi.md).

## Phạm vi

CRUD typed (không dùng chung bảng REFERENCE_ENTRY), version, audit, deactivate/restore, không hard-delete:

### Công ty (Provider) — một bảng cho cả hai tab

| Trường | Ràng buộc |
|---|---|
| `code` | Bắt buộc ≤40, chữ hoa sau trim, unique |
| `name` | Bắt buộc 1–160, unique (chuẩn hóa) |
| `type` | `Supplier`, `Lab`, `Both` |
| `address` | ≤1000 |
| `phone` | ≤20, mẫu số điện thoại như hồ sơ bệnh nhân |
| `email` | ≤254, định dạng email |

Tab "Công ty cung cấp vật liệu" lọc `type ∈ {Supplier, Both}`; tab "Công ty labo" lọc `{Lab, Both}`. Một công ty Both là một ID, không nhân đôi. Đổi loại làm mất vai trò Lab khi còn Loại công việc labo (kể cả ngừng dùng) dùng công ty đó làm mặc định → 409 MSG205 kèm số mục. Không tạo công nợ khi lưu.

### Loại công việc labo (LabWorkType)

`code` (bắt buộc ≤40, unique), `name` (bắt buộc ≤160, unique), `providerId?` (công ty Lab/Both đang dùng; giữ được công ty đã gắn dù sau đó ngừng dùng), `unit` ∈ `Jaw` (hàm), `HalfJaw` (bán hàm), `Tooth` (răng), `Piece` (cái), `Set` (bộ), `referencePrice?` (số nguyên VND ≥0), `warranty?` (≤1000, chỉ là mô tả). Yêu cầu labo (S44/S45, chưa có) sẽ chụp giá/đơn vị/bảo hành tại lúc tạo.

### Thuốc (Medicine)

`code` (bắt buộc ≤40, unique), `name` (bắt buộc 1–200, unique), `activeIngredient?` ≤200, `strength?` ≤200, `dosageForm?` ≤200, `baseUnit` (bắt buộc ≤40, ví dụ viên), `packaging?` ≤160 (nhãn đóng gói, ví dụ hộp 10 vỉ × 10 viên), `instructions?` ≤1000 (lời dặn mặc định cho dòng đơn mới), `referencePrice?` (số nguyên VND ≥0), `prescriptionEligible`, `internalStockTracked` (độc lập). Không lô/FEFO; chưa có module kho nên chưa khóa đổi đơn vị gốc theo movement.

Development starter catalog (gọi tường minh qua `--seed-clinic-medicines`) chỉ thêm tên/mã/đơn vị của một số thuốc thông dụng để bác sĩ có dữ liệu chọn kê. Không điền liều, hướng dẫn sử dụng, giá hoặc tồn kho; không seed đơn thuốc gắn bệnh nhân. Cơ sở phải xác nhận và hoàn thiện danh mục trước khi dùng lâm sàng.

## Quy tắc chung

- SET-03: tên giữ dấu, trim + FormC; so trùng chữ hoa; code chữ hoa, mẫu `^[A-Z0-9][A-Z0-9._-]*$`. Trùng → 409 MSG201 kèm `field` (`code`/`name`), dùng chung câu chữ đợt 2. Unique tính cả mục đã ngừng dùng.
- SET-04: giá là số nguyên VND; `null` = chưa xác định, `0` = giá tham khảo 0. Giá âm → 400 **MSG257** ("Giá dịch vụ không được âm. Giảm giá, voucher hoặc khấu trừ vui lòng ghi nhận bằng chương trình khuyến mãi hoặc giảm trừ có lý do.") `field = referencePrice`. Giá > 1.000.000.000.000 → MSG04.
- SET-02: requestKey bắt buộc; replay cùng actor + lệnh + payload; khác → 409 MSG111; version lệch → MSG111. Sửa/đổi trạng thái bắt buộc `reason` 1–500. Sửa không đổi gì → `SETTINGS_NO_CHANGE`.
- Audit/receipt chung `SYSTEM_CATALOG_CHANGE` như đợt 2; xem lịch sử từng mục.
- Ngừng dùng chỉ ẩn khỏi lựa chọn mới. Ngừng công ty còn Loại công việc labo đang dùng làm mặc định: cho phép (loại công việc giữ liên kết), preview liệt kê số mục bị ảnh hưởng.

## Quyền

Quản lý danh mục thuốc dùng chung cần Staff active. Bác sĩ có quyền kê đơn nhận `catalog.medicines.read` và `catalog.medicines.create` theo role baseline nếu chưa bị giới hạn bởi access group; với access group, hai grant này phải được cấp rõ ràng. Bác sĩ chỉ được đọc/thêm thuốc, không được sửa, ngừng dùng, khôi phục hay xuất Excel. ClinicOwner có quyền quản lý đầy đủ; Admin chỉ có quyền theo grant được cấp. Các danh mục nhà cung cấp và loại công việc labo giữ quyền theo ma trận hiện hành. `capabilities` trả thêm `supplies`.

Projection lựa chọn qua `GET /api/reference-options?kind=`: `suppliers` (Supplier/Both) và `lab-providers` (Lab/Both), `lab-work-types` — ClinicAssistant hoặc Dentist hiệu lực; `medicines` — Dentist hiệu lực, chỉ thuốc `prescriptionEligible`. Trả `{ id, code, name }` của mục đang dùng; không trả giá.

## API

Với `{resource}` ∈ `providers`, `lab-work-types`, `medicines` (route cụ thể, ưu tiên hơn `{kind}` của đợt 2):

| Route | Hợp đồng |
|---|---|
| `GET /api/settings/catalogs/{resource}?q=&status=&page=&pageSize=` (+ `type=Supplier\|Lab` cho providers, lọc kèm Both) | Trang typed DTO |
| `GET …/{id}` · `POST …` · `PUT …/{id}` | `{ requestKey, entry }` / `{ expectedVersion, requestKey, reason, entry }` |
| `POST …/{id}/state-preview` · `POST …/{id}/state` | như đợt 2 |
| `GET …/{id}/history` | như đợt 2 |
| `GET /api/settings/catalogs/medicines/export?q=&status=` | xlsx, cùng bộ lọc, không đổi dữ liệu. Mọi ô ghi dạng chuỗi nên ô bắt đầu `=`, `+`, `-`, `@` không thành công thức. |

DTO trả kèm `version`, `active` (lịch sử `created/updated` đọc từ `GET …/{id}/history` qua `COMMAND_RECEIPT`); lab work type kèm `providerName`, `providerActive`.

## UI web

Tab **Vật tư, labo & thuốc** trong `/system-settings` với 4 mục: Công ty cung cấp vật liệu, Công ty labo, Loại công việc labo, Thuốc. Mỗi mục: tìm kiếm, lọc trạng thái, bảng, phân trang 20/50/100, thao tác được hiển thị theo quyền. Thuốc có nút "Xuất Excel" theo quyền. Giá nhập số nguyên, hiển thị định dạng VND; để trống = chưa xác định.

Trong form kê đơn, người có quyền `catalog.medicines.create` có thể mở popup **Thêm thuốc vào danh mục** cạnh đơn vị tính/đóng gói. Popup dùng cùng contract và ràng buộc tạo mới của danh mục này; khi bấm **LƯU LẠI**, thuốc được ghi ngay vào danh mục dùng chung và được chọn vào dòng đơn hiện tại. Đơn thuốc chỉ được lưu khi bấm **Lưu đơn thuốc**. Không tạo bảng mới, tồn kho hoặc khoản thu từ thao tác này.

## Nghiệm thu

Bổ sung 07/11/2026: bảng Thuốc có bộ lọc `Tất cả / Thuốc phòng khám / Thuốc mua ngoài` dựa trên `internalStockTracked`, mặc định 20 dòng/trang. API danh sách medicines chấp nhận `type=Clinic|External`; lựa chọn mới trong đơn bệnh nhân theo đúng nhóm, trong khi thuốc cũ giữ snapshot.

Bổ sung điều hướng: người có `catalog.medicines.read` thấy mục **Quản lý thuốc** trong nhóm Quản trị của menu nhân viên. Đường dẫn `/medicines` mở thẳng bảng thuốc, mặc định lọc Thuốc phòng khám và 20 mục/trang; vẫn giữ mục Thuốc trong Thiết lập hệ thống cho người dùng quen luồng cũ. Bác sĩ chỉ xem/thêm; quyền sửa/đổi trạng thái và xuất Excel giữ theo grant danh mục hiện hữu.

SET-AT-15 (công ty Both một ID ở hai tab; đổi về Supplier khi còn loại công việc labo bị chặn), 17 (loại công việc không có công ty mặc định vẫn lưu), 18 (thuốc kê mua ngoài không cần theo dõi tồn), 30 (export đúng lọc, ô công thức an toàn), 12 phần giá âm/NULL/0, quyền Owner. Integration test trên schema tạm; web build.

Tích hợp workspace 53d3e2e: các API `/api/settings/*` của module trong tài liệu này dùng tiền tố `/api/system-settings/settings/*`; API options dùng `/api/system-settings/reference-options`. Các API `/api/settings/*` hiện hữu tiếp tục dành cho module phân quyền/danh mục vận hành riêng. Xem [ghi chú tích hợp](../implementation/MAIN-INTEGRATION-20261027-53d3e2e.vi.md).
## Bổ sung Provider/vật liệu/đơn vị — 29/10/2026

Triển khai theo kế hoạch đã duyệt: Dentist hiệu lực được quản lý Provider, vật liệu, nhóm, đơn vị và loại công việc Labo; không mở quyền thuốc. Provider Both dùng một ID ở hai tab. Giữ mã/giá/đơn vị và nguồn vật liệu hiện có; không tạo nguồn thứ hai. Material thêm code, đơn vị gốc, supplier mặc định, giá tham khảo và định nghĩa chuyển đổi versioned; bản cũ thiếu cấu hình vẫn đọc được, không suy đơn vị từ tên. Hệ số là decimal string dương, quy đổi vật liệu tối đa 3 số lẻ và thuốc ra đơn vị nguyên, không làm tròn. Bản đã dùng giữ snapshot. Đổi đơn vị gốc cần kiểm movement/số dư; nguồn chưa có trả MSG144. Category manager lưu riêng không rollback khi hủy vật liệu.

API typed dưới /api/system-settings/settings/catalogs, đọc/thêm/sửa/state-preview/state/history; API material cũ đọc cùng ID và không bypass dependency khi ngừng. expectedVersion/requestKey, audit/receipt cùng transaction, quyền kiểm trước replay; lỗi field/currentVersion/blockers phân biệt MSG201/205/111/144. Không tạo ledger/đơn labo/payable; integration thật còn phụ thuộc DCMS-100/S48–50. Migration additive, giữ ID dữ liệu cũ. Kiểm PostgreSQL cách ly, UI mock và API thật được báo riêng. Không chạy Git hay migration development khi chưa được duyệt riêng.

## Màn hình hẹp: không cuộn ngang (06/11/2026)

Bảng của bốn tab (Công ty cung cấp vật liệu, Công ty labo, Loại công việc labo, Thuốc) không còn thanh cuộn ngang và không còn cột dính bên phải; chữ trong ô tự xuống dòng. Từ 1100px trở xuống, mỗi dòng là một thẻ, mỗi cột một dòng "nhãn: giá trị" (nhãn lấy từ tiêu đề cột), nút Sửa/Ngừng dùng/Lịch sử ở cuối thẻ. Không đổi dữ liệu hay API.

## Mã của dữ liệu mẫu labo (06/11/2026)

Dữ liệu mẫu labo (`LAB-CATALOG-SEED.md`) dùng mã không có chữ "DEMO": công ty `LAB-01`, `LAB-02`; loại công việc `LW-01..LW-07`.

## Giá tham khảo âm phải được báo lỗi — 20/11/2026

Phát hiện khi chạy system test SYS7-04: ô **Giá tham khảo (VND)** của Loại công việc labo và Thuốc / Dược phẩm tự đổi số âm thành 0 khi rời ô rồi vẫn lưu, nên người dùng không biết giá mình nhập bị thay. Từ nay ô không tự sửa giá trị: nhập số âm hoặc số lẻ thì hiện ngay dưới ô "Giá là số nguyên không âm (VND)." và không lưu. Máy chủ vẫn từ chối giá âm (MSG257) như trước; để trống vẫn là "chưa xác định", 0 vẫn là giá bằng 0.
