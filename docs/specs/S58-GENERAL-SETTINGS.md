# S58 — Thiết lập chung (UC-51, đợt 1)

Nguồn: DCMS_Screen_Specifications_v2.5 mục "S58 Thiết lập hệ thống chi tiết" (bổ sung 27/10/2026) §2, §3, §5 và DCMS_Use_Cases_Business_Rules_Messages_v2.5 "UC51 chi tiết" SET-01–08, §9.1–9.3; GBR-176/177/183/184; SET-AT-05/06/07/08/26/31. Phần Dụng cụ/Vật liệu giữ nguyên theo [SYSTEM-SETTINGS-MATERIAL-CATALOG.md](SYSTEM-SETTINGS-MATERIAL-CATALOG.md).

## Phạm vi đợt này

Có: nhóm **Thiết lập chung** gồm bốn khối Tự đăng xuất, Hồ sơ bắt buộc, Mã bệnh nhân, Mẫu in phiếu thu; version bất biến, preview, lịch sử, khôi phục bằng version mới; áp dụng Hồ sơ bắt buộc và Mã bệnh nhân vào lưu hồ sơ bệnh nhân (S05/S06, Hồ sơ của tôi).

Chưa có (ghi rõ trên UI, không giả lập):

- ~~Tự đăng xuất chỉ lưu giá trị~~ — DCMS-129 (Triển) đã áp dụng idle theo phiên từ giá trị này; xem [S58-STAFF-WEB-IDLE.vi.md](S58-STAFF-WEB-IDLE.vi.md).
- ~~Mẫu in chỉ lưu toggle~~ — DCMS-130 (Triển) đọc mẫu in khi in phiếu thu; bộ đếm số phiếu theo chi nhánh thuộc module tài chính.
- ~~Sửa next sequence mã bệnh nhân chưa làm~~ — có từ DCMS-122, xem mục "Sequence mã bệnh nhân" dưới đây.
- ~~Ba trường bắt buộc `profileDate`, `customerGroup`, `source` chưa có trên hồ sơ bệnh nhân~~ — đã bật được từ [đợt 3](S58-PATIENT-CATALOG-FIELDS.md).
- Các nhóm khác của S58 (dịch vụ, nhóm quyền, chi nhánh/ghế, export) và `GET /api/settings/audit` chung. Danh mục tham chiếu ở [đợt 2](S58-REFERENCE-CATALOGS.md).

## Quyền

Không có hệ thống grant tường minh trong code hiện tại, nên `settings.general.read`, `settings.general.manage` và `settings.audit.read` chỉ thuộc Staff active có role gán **ClinicOwner** (AT90: non-owner không có grant bị chặn). Admin, Dentist, ClinicAssistant không suy ra quyền này. `/api/auth/me` trả thêm permission `settings.general.manage` cho Owner. Mọi API kiểm lại tài khoản/role tại server ở từng request.

Đọc chính sách form bệnh nhân (`GET /api/patients/form-policy`) là projection nghiệp vụ theo quyền đọc bệnh nhân hiện có, không cần quyền settings (UC-51 A5).

## Dữ liệu

`CLINIC_SETTINGS_VERSION`: `Version` (PK, tăng 1), `EffectiveAt` (giờ server tại commit), `ActorId`, `Reason` (1–500), `RestoredFromVersion?`, `ContentJson` (jsonb, nội dung typed bên dưới). Bản ghi không bao giờ sửa/xóa; version hiện hành là version lớn nhất. Chưa có bản ghi nào thì hệ thống dùng mặc định với `version = 0` (không seed bằng GET).

Mặc định (giữ hành vi đang chạy): `staffIdleTimeoutMinutes = 20`; mọi `requiredFields` = false; `patientCode = { mode: AutoWithManualOverride, prefix: "BN" }` (thuật toán hiện hành `BN` + sequence 6 chữ số); `receiptPrint`: bật `showReceiptNumber`, `paymentMethod`, `totalFee`, `discount`, `previouslyPaid`, `remaining`, `paymentNote`, `signatureLines` (bật từ 08/12/2026), tắt phần còn lại.

### Nơi đọc mẫu in hiện nay — 08/12/2026

Trang `/payments/{id}/print` và API `/api/finance/payments/{id}/print` mô tả ở mục dưới đã bị bỏ. Hiện mẫu in được đọc ở `GET /api/dossiers/{id}/payments/receipts/{paymentId}`: trường `print` trả về các tùy chọn `receiptPrint` tại lúc in. Bản in dùng mẫu gọn cho hộ kinh doanh, xem [INTERNAL-RECEIPT-PRINT.vi.md](INTERNAL-RECEIPT-PRINT.vi.md). Tùy chọn `discount` chưa được dùng.

### Bản sửa trang in phiếu thu — 02/11/2026 (SET-AT-26/27)

Trang `/payments/{id}/print` phải đọc `settings` từ chính DTO in phiếu thu (`GET /api/finance/payments/{id}/print`); không dùng mặc định phía web hoặc chỉ ẩn bằng CSS. `paymentMethod=false` phải loại bỏ cả nhãn “Phương thức” và giá trị khỏi trang xem/in. Tương tự, `previouslyPaid`, `remaining`, `paymentNote` điều khiển các dòng đã thanh toán trước phiếu này, còn lại tại thời điểm phiếu và ghi chú; `showReceiptNumber` điều khiển mã trên tiêu đề. `internalUseNote` bật dòng “Phiếu thu dùng nội bộ”; `signatureLines` bật khu vực ký của người nộp/người thu.

Số tiền thực nhận, bệnh nhân, người nộp, người thu và thời điểm phát hành vẫn lấy từ DTO phiếu đã phát hành. `defaultPayerToPatient`/`defaultCollectorToActor` là chính sách điền mặc định lúc ghi nhận, không được dùng để thay tên trên phiếu đã phát hành khi in lại. DTO hiện chưa cung cấp địa chỉ/điện thoại bệnh nhân, bác sĩ/trợ thủ, tổng phí/giảm giá/tổng công nợ; bản sửa này không suy diễn hoặc tạo số liệu cho các trường đó, cũng không coi các toggle đó đã có consumer đầy đủ.

Khi bấm “In phiếu”, dùng DTO trả về từ `POST /api/finance/payments/{id}/print` để cập nhật nội dung trước khi gọi hộp thoại in, vì mẫu có thể đã đổi sau lúc mở trang. Gửi lại sau lỗi mạng dùng cùng `requestKey` cho đến khi có phản hồi thành công; khóa thao tác khi đang gửi. Lỗi ghi nhận in giữ nội dung phiếu và hiển thị lỗi để thử lại, không mở hộp thoại in. Nút/link thao tác phải ẩn trong print media. Không đổi số phiếu, số tiền, phân bổ, sequence hoặc schema.

Kiểm tra hồi quy gồm hai trạng thái bật/tắt, Cash/Transfer, đổi mẫu sau khi mở trang rồi in, lỗi/retry và print media. Bằng chứng API thật phải dùng schema kiểm thử riêng; browser mock và API thật được báo riêng.

Receipt/audit lệnh ghi dùng chung `SYSTEM_CATALOG_CHANGE` (requestKey, actor, command, resource cố định của Thiết lập chung, fingerprint, before/result JSON, thời điểm) trong cùng transaction với version mới.

## Nội dung và validation

```json
{
  "staffIdleTimeoutMinutes": 20,
  "requiredFields": { "profileDate": false, "gender": false, "birthDate": true, "address": false,
                      "phone": false, "customerGroup": false, "source": false },
  "patientCode": { "mode": "AutoWithManualOverride", "prefix": "BN" },
  "receiptPrint": { "internalUseNote": false, "showReceiptNumber": true, "patientAddress": false, "patientPhone": false,
                    "paymentMethod": true, "dentistAssistant": false, "totalFee": true, "discount": true,
                    "previouslyPaid": true, "remaining": true, "patientTotalOutstanding": false, "signatureLines": true,
                    "defaultPayerToPatient": false, "defaultCollectorToActor": false, "paymentNote": true }
}
```

- `staffIdleTimeoutMinutes` ∈ {5, 10, 20, 30, 60, 90, 120}; không có lựa chọn tắt.
- `patientCode.mode` ∈ `AutoWithManualOverride`, `AutoOnly`, `ManualOnly`. `prefix` 0–12 ký tự `A–Z`, `0–9`, `-`; server trim và chuyển chữ hoa. Mã sinh = prefix + sequence ≥ 6 chữ số, luôn ≤ 40 ký tự.
- `settings` và bốn object con bắt buộc; toggle thiếu được hiểu là `false`. Giá trị sai enum/range hoặc object thiếu trả 400 MSG04 kèm `field` (ví dụ `patientCode.prefix`).
- (Đợt 1) Bật `requiredFields.profileDate|customerGroup|source` trả 400 `SETTINGS_FIELD_UNAVAILABLE`. Từ đợt 3 các trường này có trên hồ sơ nên được bật; mã lỗi được giữ cho trường chưa hỗ trợ trong tương lai.
- `reason` bắt buộc 1–500 ký tự cho lưu và khôi phục (MSG02/MSG03).

## API

Tất cả trả lỗi dạng `SystemMessage {code,message,field?}`.

| Route | Hợp đồng |
|---|---|
| `GET /api/settings/capabilities` | Staff đăng nhập. `{ sections: [{ key, canManage }] }` chỉ gồm nhóm được phép: `general` (Owner), `materials` (Dentist hiệu lực, theo module Dụng cụ/Vật liệu). Không trả dữ liệu từng nhóm. |
| `GET /api/settings/general` | Owner. `{ version, effectiveAt?, actorName?, reason?, settings }`. |
| `POST /api/settings/general/preview` | Owner. `{ expectedVersion, settings }` → `{ currentVersion, stale, changes: [{ field, label, before, after }], warnings: [string], missingPatients: [{ field, label, count }] }`. Không ghi gì, không cấp mã. `missingPatients` chỉ cho trường bắt buộc vừa bật, đếm hồ sơ chưa ngừng sử dụng đang thiếu. |
| `PUT /api/settings/general` | Owner. `{ expectedVersion, requestKey, reason, settings }` → DTO như GET. Version lệch 409 MSG111; payload không đổi so với hiện hành 400 `SETTINGS_NO_CHANGE` ("Thiết lập không có thay đổi để lưu."). |
| `GET /api/settings/general/history?page=&pageSize=` | Owner. Trang 20/50/100, mới nhất trước: `{ items: [{ version, effectiveAt, actorName, reason, restoredFromVersion?, settings }], total, page, pageSize }`. |
| `POST /api/settings/general/restore-preview` | Owner. `{ sourceVersion, expectedVersion }` → cùng shape preview, so nội dung version nguồn với hiện hành. |
| `POST /api/settings/general/restore` | Owner. `{ sourceVersion, expectedVersion, requestKey, reason }` → version mới có `restoredFromVersion`; validate lại theo ràng buộc hiện hành; không lùi sequence/mã đã cấp. Version nguồn không tồn tại 404 MSG113. |
| `GET /api/patients/form-policy` | Quyền đọc bệnh nhân. `{ version, requiredFields, patientCode: { mode, prefix } }`. |

Lệnh ghi (SET-02): requestKey bắt buộc; cùng actor + lệnh + payload trả kết quả đã commit; khác actor/lệnh/payload 409 MSG111. Quyền kiểm trước khi replay. Lệnh ghi giữ khóa advisory độc quyền của Thiết lập chung; preview không giữ khóa.

## Áp dụng vào hồ sơ bệnh nhân (SET-07, SET-AT-05/06/07/08)

- `POST /api/patients` và `PUT /api/patients/{id}` nhận thêm `policyVersion?`. Lưu bệnh nhân giữ khóa advisory dùng chung (shared) với Thiết lập chung, đọc chính sách hiện hành trong transaction. Có `policyVersion` mà khác version hiện hành → 409 MSG111 với `field = "policyVersion"`; client tải lại chính sách và giữ bản nhập. Không gửi `policyVersion` (client cũ, ứng dụng bệnh nhân) thì validate theo chính sách hiện hành.
- Trường bắt buộc đang bật mà trống → 400 MSG02 với `field` là tên trường form (`birthDate`, `gender`, `address`, `phone`). Áp dụng cho tạo mới, sửa hành chính và "Hồ sơ của tôi"; không áp dụng cho đọc, ngừng/khôi phục hồ sơ, tiếp nhận hoặc khám. Không tự điền, không backfill.
- Mã bệnh nhân khi tạo: `AutoWithManualOverride` — trống thì sinh, có thì kiểm định dạng/unique (MSG201); `AutoOnly` — bỏ qua mã client, luôn sinh; `ManualOnly` — thiếu trả MSG02 `field = patientCode`, trùng MSG201. Đổi chế độ/prefix không đổi mã cũ. Sequence tăng nguyên tử và bỏ qua giá trị đã có người dùng.

## Sequence mã bệnh nhân (DCMS-122, GBR-177, SET-AT-08)

Mã sinh tự động = prefix hiện hành + số lấy từ sequence PostgreSQL `patient_code_seq` (≥ 6 chữ số). Sequence dùng chung cho mọi prefix và toàn phòng khám; đổi prefix không đặt lại số.

| Route | Hợp đồng |
|---|---|
| `GET /api/system-settings/settings/patient-code-sequence` | Owner. `{ prefix, nextNumber, nextCode, lastIssued?, highestExisting? }`. Chỉ đọc trạng thái sequence, **không cấp số** (không gọi `nextval`). `highestExisting` là số lớn nhất trong các mã hiện có dạng `prefix + chữ số`, gồm cả mã nhập tay. |
| `POST /api/system-settings/settings/patient-code-sequence/preview` | Owner. `{ expectedNextNumber, nextNumber }` → `{ stale, allowed, nextCode, issues: [string], skippedCodes }`. Không ghi. `skippedCodes` là số mã đã tồn tại có số ≥ `nextNumber` với prefix hiện hành; khi sinh mã, server bỏ qua các mã này. |
| `PUT /api/system-settings/settings/patient-code-sequence` | Owner. `{ expectedNextNumber, requestKey, reason, nextNumber }` → DTO như GET. |

Quy tắc:
- Chỉ tiến lên: `nextNumber` phải lớn hơn số tiếp theo hiện tại, nếu không trả 400 MSG04 `field = nextNumber`. Bằng số hiện tại trả `SETTINGS_NO_CHANGE`.
- `nextNumber` là số nguyên dương; mã sinh ra (prefix + số) không dài quá 40 ký tự. Vi phạm trả MSG04.
- `expectedNextNumber` khác số tiếp theo hiện tại → 409 MSG111 (đã có người tạo bệnh nhân hoặc sửa sequence).
- Lệnh ghi giữ khóa độc quyền của Thiết lập chung, nên không chạy xen với lưu bệnh nhân (khóa dùng chung). Receipt/audit ghi vào `SYSTEM_CATALOG_CHANGE` (command `PatientCodeSequence`), cùng quy tắc retry như lệnh general.
- Restore Thiết lập chung không đụng sequence (SET-06/AT-31). Không có lệnh lùi sequence hay tái dùng số.

## Tạo bệnh nhân an toàn khi gửi lại (DCMS-122)

`POST /api/patients` nhận thêm `requestKey?` (UUID); client cũ không gửi vẫn chạy như trước.
- Cùng nhân viên + cùng `requestKey` + cùng nội dung: trả lại đúng bệnh nhân đã tạo, không sinh mã và không tạo hồ sơ thứ hai.
- Cùng key nhưng nội dung khác: 409 MSG111 `field = requestKey`.
- Biên nhận lưu trong bảng `PATIENT_CREATE_RECEIPT` (ActorId, RequestKey, Fingerprint, PatientId), cùng transaction với hồ sơ và audit.
- Form web giữ key khi lỗi kết nối hoặc chưa rõ kết quả; đổi key sau khi server trả lỗi xác định.

## UI web

`/system-settings` hiển thị tab theo `capabilities`: **Thiết lập chung** (Owner) và các tab Dụng cụ/Vật liệu hiện có (Dentist). Menu "Thiết lập hệ thống" hiện khi có ít nhất một nhóm. Deep link `/system-settings?tab=general`.

Tab Thiết lập chung: bốn Card theo thứ tự Tự đăng xuất (Select), Hồ sơ bắt buộc (Checkbox; ba trường chưa có bị disable kèm chú thích), Mã bệnh nhân (Radio chế độ + Input prefix + ví dụ `PREFIX000001`), Mẫu in phiếu thu (Checkbox nhãn tiếng Việt). Mỗi khối chưa áp dụng ghi rõ "Đã lưu cấu hình; chưa áp dụng cho …". Đầu tab hiển thị version/hiệu lực/người lưu.

Luồng lưu: "Xem trước và lưu" → gọi preview → Modal liệt kê thay đổi, cảnh báo, số hồ sơ đang thiếu, ô Lý do bắt buộc → "Lưu" gửi PUT với requestKey giữ nguyên khi retry cùng payload. Không tự lưu khi tick. Đang gửi khóa submit. MSG111 giữ bản nhập, cho "Tải phiên bản mới". Rời tab khi có thay đổi chưa lưu phải xác nhận. Loading, lỗi tải, 403 tách biệt; lỗi không hiển thị như dữ liệu mặc định.

Lịch sử: bảng version/thời điểm/người lưu/lý do/khôi phục từ; nút "Khôi phục" → restore-preview → Modal lý do → restore.

Form bệnh nhân (S05/S06): tải `form-policy` khi mở; trường bắt buộc có dấu và rule; ô mã theo chế độ (AutoOnly disable, ManualOnly bắt buộc, gợi ý theo prefix); gửi `policyVersion`; nhận 409 `policyVersion` thì tải lại chính sách, giữ dữ liệu, báo "Thiết lập hồ sơ vừa thay đổi. Vui lòng kiểm tra lại các trường bắt buộc." Khi tạo mới, form gửi `requestKey` và giữ key cho lần thử lại sau lỗi kết nối.

Khối Mã bệnh nhân có thêm phần "Số tiếp theo": hiển thị mã sẽ được sinh tiếp (chỉ để xem, không giữ chỗ), số lớn nhất đã có; nút "Đổi số tiếp theo" mở Modal nhập số mới → xem trước (cảnh báo mã sẽ bị bỏ qua) → lý do → lưu. Số nhỏ hơn hoặc bằng hiện tại bị chặn ngay trên form và tại server.

## Nghiệm thu đợt này

SET-AT-05, 06, 07 (gồm tạo đồng thời ra mã duy nhất và gửi lại cùng `requestKey` không tạo hồ sơ thứ hai), 08 (mode/prefix, GET không cấp số, sequence lùi bị từ chối, mã cũ bất biến), 31 (restore tạo version mới), SET-02/03 retry/stale cho lệnh general, quyền Owner-only (AT90). Integration test trên schema PostgreSQL tạm; web build. Không tạo dữ liệu thử trong `dcms_dev`; migration vào `dcms_dev` cần người dùng duyệt riêng.

Tích hợp workspace 53d3e2e: các API `/api/settings/*` của module trong tài liệu này dùng tiền tố `/api/system-settings/settings/*`; API options dùng `/api/system-settings/reference-options`. Các API `/api/settings/*` hiện hữu tiếp tục dành cho module phân quyền/danh mục vận hành riêng. Xem [ghi chú tích hợp](../implementation/MAIN-INTEGRATION-20261027-53d3e2e.vi.md).
