# Rút gọn lưu trữ dữ liệu DCMS

Ngày cập nhật 13/11/2026. Yêu cầu của chủ dự án là giảm số bảng và gom các dòng chi tiết vào bản ghi chính, bắt đầu từ đơn thuốc và áp dụng cho các màn hình khác.

## Thiết kế lưu trữ

- `COMMAND_RECEIPT` dùng chung cho kết quả chống gửi trùng của các module. `ReceiptType` phân biệt loại lệnh. Mỗi loại giữ phạm vi khóa duy nhất hiện có, fingerprint, kết quả và các liên kết đang sử dụng. Quyền được kiểm trước khi replay. Việc lưu receipt và thay đổi nghiệp vụ nằm trong cùng giao dịch.
- `AUDIT_LOG` dùng chung cho lịch sử tài khoản, bệnh nhân, liên kết hồ sơ, khám, gia đình, tài chính, đơn thuốc, thiết lập và lượt khám. `AuditType` phân biệt nguồn. Giữ ID lịch sử của từng nguồn, người thực hiện, thời điểm và nội dung trước/sau. API đọc lịch sử tiếp tục lọc đúng nguồn và phạm vi quyền. Từ 08/12/2026, hai bảng này dùng chung cột theo ý nghĩa, xem [AUDIT_LOG và COMMAND_RECEIPT gọn cột](#audit_log-và-command_receipt-gọn-cột--08122026).
- `PRESCRIPTION` lưu đơn trực tiếp từ hồ sơ, các phiên bản đơn theo lượt khám và mẫu đơn cũ bằng `PrescriptionKind`. Danh sách thuốc của từng bản ghi nằm trong JSONB. `CATALOG_MEDICINE` tiếp tục là danh mục dùng chung. Hai bảng kỹ thuật dùng chung lưu audit và receipt của chức năng. Các API cũ đọc/ghi cùng kho lưu trữ này.
- Chi nhánh lưu thống nhất trong `SCHEDULING_BRANCH` (11 cột từ 18/11/2026: `Id`, `Code`, `Name`, `Address`, `Phone`, `Email`, `Active`, `SlotIntervalMinutes`, `Version`, cùng nhân sự `Members` và ghế `Chairs` trong JSONB; bỏ tách đôi `BranchProfile`, `Assets`, logo, ngân hàng, `Website`, `TimeZoneId`, `StorageStamp` và `BookingSettingsVersion`). Tên, liên hệ, trạng thái, cấu hình đặt lịch và `Version` dùng một nguồn dữ liệu duy nhất.
- Lịch tuần và phiên công bố lịch lặp/ngoại lệ lưu trong `WORKING_SCHEDULE`, gồm các khoảng thời gian JSONB. Kiểm tra khoảng thời gian, xung đột lịch và phiên bản thực hiện khi ghi.
- `VISIT` lưu tiếp nhận, phiếu khám và các chỉ định JSONB. `CLINICAL_DOCUMENT` lưu metadata tệp cùng các lần bác sĩ đọc tài liệu trong JSONB. Bảng tham chiếu cũ có snapshot phục hồi trong audit chuyển đổi dùng chung.
- `MATERIAL_PURCHASE` giữ 17 cột từ 18/11/2026: bỏ bản chụp `MaterialName`, `CategoryName`, `SupplierName`, `UsageUnit` (đọc từ danh mục qua `MaterialId`/`SupplierId`) và `CreatedBy`, `UpdatedAt`, `UpdatedBy` (đã có trong receipt `SystemCatalogChange`). Xem [MATERIAL-PURCHASE-TABLE-SIMPLIFICATION.vi.md](MATERIAL-PURCHASE-TABLE-SIMPLIFICATION.vi.md).
- Grant của nhóm quyền nằm trong JSONB của `ACCESS_GROUP`. Các quyền hiệu lực và phạm vi chi nhánh tiếp tục được tính ở server.
- Các dòng lựa chọn của đơn PayOS nằm trong JSONB của `TREATMENT_PAYOS_ORDER`. Giữ nguyên ID hoạt động, số tiền, thứ tự và nội dung dùng đối chiếu webhook.

Các dòng tiền, phân bổ thanh toán, dòng hóa đơn và hoạt động điều trị đang được chứng từ khác tham chiếu tiếp tục có khóa quan hệ riêng. Thiết lập legacy vẫn được bảo toàn theo hợp đồng chuyển dữ liệu S58 hiện có.

## Hợp đồng dữ liệu và API

Route, DTO, quyền, phân trang, lỗi version và quy tắc retry giữ hành vi hiện hành. Mỗi dòng thuốc JSONB giữ ID, ID thuốc danh mục và snapshot tên, hàm lượng, đơn vị, số lượng, cách dùng. Đơn cũ tiếp tục đọc đúng snapshot sau khi sửa danh mục. Thứ tự dòng được lưu rõ ràng.

Các collection JSONB thuộc bản ghi cha được thay đổi qua bản ghi cha. Kiểm tra và cập nhật version của cha áp dụng cho thao tác sửa dòng. Các truy vấn thống kê và kiểm tra tác động phải đi qua bản ghi cha hoặc truy vấn JSONB có thể dịch sang SQL.

## Chuyển dữ liệu

Migration chuyển từng dòng nguồn sang cấu trúc mới trước khi thu hồi bảng nguồn, trong cùng giao dịch PostgreSQL. Giữ nguyên ID nghiệp vụ, thứ tự dòng, snapshot, fingerprint, kết quả replay và nội dung audit. Các kiểu audit dùng ID số giữ giá trị ID cũ và có bộ sinh ID tiếp nối giá trị lớn nhất. Mỗi receipt có khóa lưu trữ mới và giữ khóa duy nhất theo nguồn cũ.

Giữ hai cờ legacy `RequiresExternalPurchase` và `IsExternalPurchase` để hỗ trợ rollback dữ liệu. Lịch sử tiếp nhận giữ cả `Reason` và `DecidingDentistId`, gồm quan hệ đến nhân sự nha sĩ. Migration đọc được các schema lịch sử có hoặc thiếu hai cột lịch sử tiếp nhận này. Bộ kiểm chứng digest tài khoản đọc được cả `ACCOUNT_AUDIT` và `AUDIT_LOG`.

Phát hiện ID đơn hoặc mẫu trùng giữa các nguồn phải làm migration thất bại và rollback. Dữ liệu phụ không có bản ghi cha cũng phải làm migration thất bại. Bản Down chỉ thực hiện khi có thể khôi phục đầy đủ các cấu trúc nguồn.

## Kiểm chứng

- So sánh số bảng từ relational model trước/sau và kiểm tra snapshot khớp model.
- Kiểm tra migration trên schema riêng có dữ liệu tổng hợp thuộc cấu trúc cũ, đối chiếu ID, nội dung, thứ tự và số lượng sau chuyển đổi.
- Kiểm tra đăng nhập, phân quyền, lưu/sửa/replay/version đơn thuốc, lịch làm việc, nhóm quyền, chi nhánh, ghế, PayOS và lịch sử audit qua API.
- Chạy build backend bằng .NET 10, các bộ kiểm thử liên quan và build web.

## Kết quả triển khai ngày 12-13/11/2026

| Hạng mục | Trước | Sau |
| --- | --- | --- |
| Bảng trong relational model EF | 130 | 32 (31 sau rút gọn, thêm `PUSH_DEVICE` khi gộp `main`) |
| Base table trong schema `public` của DB phát triển | 132 | 33 |
| Tài khoản và phân quyền | 15 | 2 |
| Điều trị (phiếu, kế hoạch, quá trình, mẫu, sự kiện) | 14 | 4, sự kiện nằm trong kho audit chung |
| Chăm sóc bệnh nhân | 3 | 1 |
| Labo (phiếu, lịch sử, danh mục) | 3 | 2 |
| Tài chính | 18 | 0, đã gỡ để đặc tả lại |
| Thiết lập và danh mục | 6 | 3, lịch sử danh mục nằm trong kho receipt chung |
| Thông báo | 3 | 1, lượt gửi và việc xử lý là loại dòng riêng |
| Kho receipt theo module | 18 | 1 |
| Kho audit theo module | 10 | 1 |
| Kho đơn và mẫu đơn | 3 | 1 |
| Bảng chi tiết thuốc, khoảng lịch, grant và lựa chọn PayOS | 7 | 0, dữ liệu nằm trong JSONB của cha |
| Kho hồ sơ chi nhánh và ghế bổ sung | 2 | 0, dữ liệu nằm trong dòng Scheduling |

Migration đầu tiên `20261112083713_SimplifyScreenStorage` đưa DB về 95 bảng vật lý và 93 bảng model. Các bước tiếp theo gộp tài khoản, chi nhánh/lịch hẹn rồi phần khám. Sau bước gộp điều trị, `public` có 58 bảng, gồm 57 bảng model và `__EFMigrationsHistory`. Bản sao lưu trước bước đầu nằm tại `.tools/database-simplification/backups/before-simplification.dump`, được Git ignore.

Đã phục hồi bản sao lưu vào database kiểm chứng, chạy Up rồi Down trong giao dịch và đối chiếu 1.783 dòng của cả 40 bảng nguồn. Số lượng và digest khớp ở tất cả các bảng. Các cột chứa JSON được chuẩn hóa sang JSONB trước khi tính digest để so sánh nội dung JSON. Các database kiểm chứng đã được thu hồi sau kiểm tra.

Backend restore/build bằng .NET 10 và web install/build thành công. Tổng hợp theo từng test case từ lượt toàn bộ và các lượt chạy lại đạt 102 unit test và 552 integration test. Hai NFR tùy chọn được skip theo cấu hình hiện có. Một test `ClinicalWorkApiTests.ReviewSaveDoesNotPostActivityAndActivityRetryUsesOneId` trả 503; cùng lỗi đã được tái hiện trên checkout HEAD `1febcd7` trước thay đổi. Fixture giả lập Visit trong cổng clinical, còn cổng ghi phí kiểm tra Visit trong PostgreSQL.

`GET http://localhost:5080/health` đã trả cả `api` và `database` là `healthy` sau migration. Script đọc digest tài khoản đã được kiểm tra với kho audit mới.

Thiết kế JSONB và bảng phân loại dùng các cơ chế của [Npgsql](https://www.npgsql.org/efcore/mapping/json.html) và [EF Core](https://learn.microsoft.com/en-us/ef/core/modeling/inheritance).

Migration tiếp theo `20261112095901_ConsolidateAccountStorage` giảm phần tài khoản/phân quyền từ 15 xuống hai bảng, đưa `public` từ 95 xuống 82 bảng. Xem [thiết kế tài khoản](ACCOUNT-TWO-TABLES.vi.md).

Sau bước gộp tài khoản: 102 unit test và 556 integration test đạt khi tổng hợp lượt hồi quy và lượt chạy lại lớp kiểm thử danh mục. Hai NFR tùy chọn skip; test ClinicalWork lỗi cũ nêu trên được loại khỏi lượt hồi quy. Backend/web build thành công, model/migration khớp và API/DB healthy; đăng nhập rồi đăng xuất tài khoản demo trên DB phát triển đã được kiểm tra.

Migration `20261112132059_ConsolidateSchedulingStorage` đã gộp chi nhánh, lịch làm việc và lịch hẹn về ba bảng nghiệp vụ, dùng chung danh mục dịch vụ điều trị. `public` giảm tiếp từ 82 xuống 72 bảng; model EF từ 80 xuống 70. Đã kiểm chứng Up/Down trên bản sao và đối chiếu trực tiếp sau khi áp dụng vào DB phát triển: 1.689 bản ghi của 15 nguồn đều khớp số lượng và digest. Xem [hợp đồng gộp lịch](SCHEDULING-STORAGE-REVIEW.vi.md) và [danh sách bảng hiện tại](../architecture/DATABASE-TABLE-INVENTORY.vi.md).

Sau bước gộp lịch, tổng hợp lượt hồi quy và lượt chạy lại lớp khám đạt 102 unit test và 561 integration test. Hai NFR tùy chọn skip, test ClinicalWork lỗi cũ nêu trên được loại khỏi lượt hồi quy. Backend/web build thành công, model/migration khớp, API và DB healthy. Các API đăng nhập, đọc chi nhánh, ghế và tùy chọn giờ trống đã được kiểm tra trên DB phát triển sau migration.

Migration `20261112143714_ConsolidateExaminationStorage` đã gộp sáu bảng khám về `VISIT` và `CLINICAL_DOCUMENT`. DB phát triển giảm từ 72 xuống 68 bảng, model EF còn 67 bảng. Đã đối chiếu 1.294 bản ghi của 9 nguồn cả trên bản sao Up/Down và trực tiếp sau áp dụng. Tổng hợp kiểm thử liên quan đạt 102 unit test và 201 integration test. Backend/web build thành công, model/migration khớp, API và DB healthy. Xem [thiết kế và bằng chứng hai bảng khám](EXAMINATION-TWO-TABLES.vi.md).

Migration `20261113013443_ConsolidateTreatmentStorage` đã gộp mười bảng điều trị về `TREATMENT_DOSSIER`, `TREATMENT_PLAN_ITEM`, `CLINICAL_ACTIVITY` và `TREATMENT_TEMPLATE`; sự kiện phiếu và sự kiện tiến độ chuyển vào `AUDIT_LOG` với cột `EventActorId` riêng vì tác vụ hệ thống ghi actor `0`. DB phát triển giảm từ 68 xuống 58 bảng, model EF còn 57 bảng. Đã đối chiếu 2.160 dòng của 24 nguồn cả trên bản sao (Up, Up rồi Down, Down rồi Up) và trực tiếp sau áp dụng. Tổng hợp kiểm thử đạt 102 unit test và 568 integration test; hai NFR tùy chọn skip và test ClinicalWork lỗi cũ nêu trên vẫn trả 503. Backend/web build thành công, model/migration khớp, API và DB healthy. Xem [thiết kế và bằng chứng bốn bảng điều trị](TREATMENT-FOUR-TABLES.vi.md).

Ngày 13/11/2026, migration `20261113022238_ConsolidateCareAndLabStorage` gộp chăm sóc bệnh nhân về `CARE_TASK` và labo về `LAB_ORDER` cùng danh mục `LAB_WORK_TYPE`; migration `20261113072340_RemoveFinanceStorage` gỡ 18 bảng tài chính theo yêu cầu chủ dự án, chức năng sẽ đặc tả và thêm lại sau. DB phát triển giảm từ 58 xuống 37 bảng, model EF còn 36 bảng. Đã đối chiếu 2.743 dòng của 39 nguồn được giữ trên bản sao (Up, Down, Up lại) và trực tiếp sau áp dụng. Lượt integration toàn bộ đạt 504/507, 2 skip; lỗi còn lại ở bước xóa phiếu labo đã sửa và chạy lại đạt. Có 100 unit test đạt. Xem [chăm sóc, labo và tài chính](CARE-LAB-FINANCE-STORAGE.vi.md).

Migration `20261113081111_ConsolidateSettingsStorage` rút nhóm thiết lập và danh mục từ 6 xuống 3 bảng: lịch sử và chống gửi trùng của danh mục chuyển vào `COMMAND_RECEIPT`, hai bảng của module `/api/settings` cũ được lưu snapshot trong `AUDIT_LOG` rồi bỏ. DB phát triển giảm từ 37 xuống 34 bảng, model EF còn 33 bảng. Đã đối chiếu 2.740 dòng của 36 nguồn trên bản sao (Up, Down, Up lại) và trực tiếp sau áp dụng. Lượt integration toàn bộ đạt 509/511, 2 skip; 100 unit test đạt. Xem [thiết lập và danh mục trong ba bảng](SETTINGS-CATALOG-STORAGE.vi.md).

Migration `20261113084455_ConsolidateNotificationStorage` gộp thông báo về `IN_APP_NOTIFICATION`: lượt gửi theo kênh và việc nhân viên xử lý thành các loại dòng của bảng, giữ khóa ngoại và index (lọc theo loại dòng). Nhóm bệnh nhân và gia đình giữ bốn bảng theo quyết định của chủ dự án. DB phát triển giảm từ 34 xuống 32 bảng, model EF còn 31 bảng. Đã đối chiếu 2.708 dòng của 33 nguồn trên bản sao (Up, Down, Up lại) và trực tiếp sau áp dụng. Lượt integration toàn bộ đạt 511/513, 2 skip; 100 unit test đạt. Xem [thông báo trong một bảng](NOTIFICATION-STORAGE.vi.md).

### Gộp `main` ngày 13/11/2026

`main` thêm push Firebase và thông báo cho bệnh nhân. Migration `20261110090642_FirebasePushDevices` tạo bảng `PUSH_DEVICE`, nên model EF có 32 bảng và `public` có 33 bảng. Migration `20261110093606_PatientNotificationRecipients` đổi index duy nhất của `APPOINTMENT_REMINDER` sang thêm `AccountId`; trên schema đã gộp, bảng này không còn nên migration chỉ chạy khi bảng tồn tại, và quy tắc một lịch nhắc cho mỗi (phiên bản lịch hẹn, số phút, tài khoản) được kiểm khi lập lịch nhắc. Down của `ConsolidateSchedulingStorage` dựng lại index có `AccountId`. Phần thanh toán trong tóm tắt điều trị của bệnh nhân và thông báo "thanh toán đã được ghi nhận" tạm ngưng vì tài chính đã bị xóa. Đã áp dụng vào DB phát triển sau khi sao lưu `public` (`.tools/main-merge-push/before-main-merge-20261113.dump`, Git ignore, SHA-256 `f5ceec91198a4aa47bc19e26f3d8f30bf62603337fd5611959460eded331a0d7`); 31 nguồn với 2.710 dòng khớp số lượng và digest trước và sau. Model EF khớp migration; 100 unit test và 512/514 integration đạt, 2 NFR tùy chọn skip; web build và type-check mobile đạt; `GET /health` healthy.

## AUDIT_LOG và COMMAND_RECEIPT gọn cột — 08/12/2026

Migration `20261208081708_NarrowAuditAndReceiptColumns` giảm `AUDIT_LOG` từ 50 xuống **19 cột** và `COMMAND_RECEIPT` từ 25 xuống **11 cột**.

Trước đây EF chỉ cho hai loại bản ghi dùng chung cột khi thuộc tính trùng cả tên lẫn kiểu. Vì vậy cùng ý nghĩa "người thực hiện" mà có ba cột `ActorId`, `ActorAccountId`, `EventActorId`, và mỗi loại chỉ dùng 6–12 trong 50 cột. Nay `SharedStorageModel.ColumnFor` ánh xạ thuộc tính vào cột theo ý nghĩa. Tên thuộc tính trong domain và các câu LINQ giữ nguyên, nên service không phải sửa. EF báo lỗi khi khởi động nếu hai thuộc tính khác kiểu rơi vào cùng một cột.

### AUDIT_LOG (19 cột)

| Cột | Ý nghĩa | Thuộc tính theo loại |
| --- | --- | --- |
| `StorageId`, `AuditType` | Khóa, loại nhật ký | giữ nguyên |
| `LegacyNumber`, `LegacyId` | Id riêng của loại (số hoặc uuid) | `Id` |
| `OccurredAt` | Thời điểm | `OccurredAt`; `At` (đơn thuốc, thiết lập) |
| `ActorId` | Người thực hiện, `0` là hệ thống | `ActorId`, `ActorAccountId` |
| `ActorKind` | Kiểu người thực hiện | lịch hẹn, yêu cầu hỗ trợ |
| `Action` (80) | Hành động | `Action`; `Kind` (sự kiện điều trị, tiến độ) |
| `Reason` (1000) | Lý do, ghi chú | `Reason`; `Note` (tài liệu); `Notes` (yêu cầu hỗ trợ) |
| `BeforeJson` | Trạng thái trước | `BeforeJson`; `Old` của đổi lịch: `{Start, End, DentistId, ChairId}` |
| `AfterJson` | Trạng thái sau | `AfterJson`; `ChangesJson` (bệnh nhân); `PayloadJson` (sự kiện); `New` của đổi lịch (null khi hủy hoặc vắng mặt) |
| `SubjectId` (uuid) | Đối tượng chính | `DocumentId`, `AccessId`, `VisitId` (lượt khám, đơn thuốc), `AppointmentId` (đổi lịch), `RequestId` (yêu cầu hỗ trợ), `DossierId`, `AggregateId` |
| `SubjectNo` (int) | Đối tượng chính | `TargetId` (tài khoản, khôi phục), `PatientId` |
| `RefId` (uuid) | Tham chiếu phụ | `AppointmentId` (yêu cầu hỗ trợ), `TemplateId` (đơn thuốc), `RequestKey` (đổi lịch) |
| `RefNo` (int) | Tham chiếu phụ | `BranchId` (đơn thuốc), `DecidingDentistId` (lượt khám), `Version` (thiết lập), `DossierVersion` (sự kiện phiếu) |
| `Code` (160) | Mã ngắn | `ChannelType` (khôi phục), `Section` (thiết lập), `StableKey` (tiến độ) |
| `Detail` (500) | Chi tiết ngắn | `Result` (khôi phục), `Target` (thiết lập), `RequesterVerification` (đổi lịch) |
| `LinkId` | Liên kết hồ sơ | `PatientLinkAudit.LinkId` |
| `BranchIds` | Chi nhánh áp dụng | `SettingsAudit.BranchIds` |

Index:
- `(SubjectId, OccurredAt)` và `(SubjectNo, OccurredAt)` thay các index riêng theo `VisitId`, `DocumentId`, `PatientId`, `TargetId`… cũ.
- `(Code, OccurredAt)` cho lịch sử thiết lập theo mục.
- Hai index duy nhất có điều kiện: `(ActorId, RefId)` khi `AuditType = 'AppointmentChange'` (chống trùng `RequestKey`), và `Code` khi `AuditType = 'TreatmentProgressionEvent'`.
- `(AuditType, LegacyId)`, `(AuditType, LegacyNumber)` và `(LinkId, OccurredAt)` giữ nguyên.

Khóa ngoại: chỉ còn `LinkId → PATIENT_ACCOUNT_LINK`. Lý do: nhật ký liên kết được lưu cùng lần với liên kết mới tạo, nên cần quan hệ để EF điền id của liên kết. Mười khóa ngoại còn lại bị bỏ vì một cột dùng chung không thể trỏ tới nhiều bảng. Nhật ký là lịch sử, nên không cần chặn xóa bản ghi gốc. Đổi lại, cơ sở dữ liệu không còn kiểm tra id ghi vào nhật ký có tồn tại hay không.

Trong domain, `AppointmentChange` nay giữ `Old` và `New` kiểu `AppointmentSlotSnapshot`. Tám thuộc tính cũ (`OldStart` … `NewChairId`) vẫn còn và đọc/ghi qua hai đối tượng này, EF bỏ qua chúng. Câu truy vấn lịch sử lịch hẹn của khách lấy `Old`/`New` rồi đổi sang `MyAppointmentChange` sau khi đọc.

### COMMAND_RECEIPT (11 cột)

| Cột | Thuộc tính theo loại |
| --- | --- |
| `StorageId`, `ReceiptType`, `RequestKey`, `Fingerprint`, `ResultJson` | giữ nguyên |
| `ActorId` | `ActorId`, `ActorAccountId`, `OwnerAccountId` |
| `SubjectId` | `AppointmentId`, `SupportRequestId`, `VisitId`, `AccessId`, `PrescriptionId`, `ResultId`, `DossierId`, `ResourceId`, `SessionId` |
| `RefNo` | `PatientId` (tạo bệnh nhân), `ExpectedVersion` (hoạt động nhân viên) |
| `Code` (96) | `Command`; `ActorScope` (đặt lịch) |
| `OccurredAt` | `OccurredAt` (danh mục); `CreatedAt` (người thân, tạo bệnh nhân) |
| `BeforeJson` | giữ nguyên (danh mục) |

- Bỏ thuộc tính `StaffActivityCommandReceipt.Id` và index `UX_RECEIPT_Id`, vì không nơi nào dùng.
- Ba index duy nhất theo người thực hiện gộp thành `UX_RECEIPT_ActorId_RequestKey (ReceiptType, ActorId, RequestKey)`. Index `(SessionId, RequestKey)` trở thành `(SubjectId, RequestKey)`, chỉ áp dụng cho `StaffActivityCommandReceipt`.
- Khóa ngoại chỉ còn `ActorId → USER_ACCOUNT`, gộp từ ba khóa ngoại về tài khoản. Các khóa ngoại sang lịch hẹn, lượt khám, quyền xem hồ sơ, bệnh nhân, đơn thuốc và phiếu điều trị bị bỏ.

### Chuyển dữ liệu

Migration làm theo thứ tự: bỏ khóa ngoại và index cũ, đổi tên một cột nguồn thành cột mới (ví dụ `VisitId` thành `SubjectId`), chép các cột nguồn khác bằng `COALESCE`, rồi mới xóa cột cũ. Riêng yêu cầu hỗ trợ ghi `RequestId` vào `SubjectId` và `AppointmentId` vào `RefId`. Thời điểm trong JSON đổi lịch ghi theo UTC.

`Down` chép ngược từng giá trị về đúng cột của loại bản ghi, xóa giá trị khỏi cột dùng chung không thuộc loại đó, rồi dựng lại index và khóa ngoại. `StaffActivityCommandReceipt.Id` được sinh mới.

Script `infrastructure/scripts/verify-s04-migration.ps1` đọc `SubjectNo` khi bảng đã gọn cột. Script `archive-legacy-finance.ps1` chỉ dùng cho schema trước `RemoveFinanceStorage`, nên không sửa.

### Kiểm thử

Kiểm trên bản sao `dcms_dev` (CSDL tạm), không chạy trên `dcms_dev`:

- `Up` chép đủ giá trị sang cột mới, không lệch dòng nào. `Down` trả lại đúng dữ liệu cũ. Chạy `Up → Down → Up` vẫn đúng.
- `dotnet ef migrations has-pending-model-changes` báo model khớp snapshot.
- Toàn bộ integration test: 520 qua, 11 lỗi, 1 bỏ qua. Hai lỗi do `RecoveryApiTests` đọc cột cũ bằng SQL; đã sửa sang `Code`, `Detail`, `SubjectNo`, và nhóm test khôi phục tài khoản qua hết. Chín lỗi còn lại cũng lỗi trên code trước thay đổi: hai test không đến (CARE_TASK), bốn test xếp lịch (MSG117), một test thu tiền mặt, một test PayOS, một test quyền danh mục thuốc.

