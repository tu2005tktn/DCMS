# Kế hoạch điều trị dùng lại trong chi nhánh

## Cập nhật 05/12/2026: kế hoạch mẫu không còn ngày, răng, bác sĩ và phụ tá

Màn `/treatment-templates` và menu đổi tên thành **Kế hoạch điều trị mẫu** (thẻ "Danh sách kế hoạch mẫu", nút "Tạo kế hoạch mẫu"; nút trên phiếu điều trị và hộp chọn cũng thêm chữ "mẫu"). Một mẫu dùng cho nhiều bệnh nhân nên hạng mục chỉ còn: **Điều trị/dịch vụ, Thời gian dự kiến (phút), Ghi chú, Chi phí**. Bỏ các cột/trường Ngày, Răng, Bác sĩ & phụ tá ở bảng mẫu, ô nhập, so sánh phiên bản và bảng xem trước khi áp dụng.

- API: `GET /options` trả `{services:[...]}` (bỏ `members`). `POST/PUT .../items` nhận `{serviceId, estimatedMinutes?, note?, costVnd, expectedVersion, requestKey}`; hạng mục trả `{id, position, serviceId, serviceName, estimatedMinutes, note, costVnd}`. Trường cũ client gửi thừa bị bỏ qua.
- Áp dụng vào phiếu: mỗi hàng tạo hạng mục với bác sĩ của phiếu, không ngày, không răng, không phụ tá; nha sĩ nhập các giá trị này trên phiếu sau khi áp dụng. Dịch vụ, phút, ghi chú, chi phí vẫn lấy từ mẫu.
- DB: migration `20261205074729_SampleItemPlanGenericRows` xóa các khóa `Date`, `TeethJson`, `DentistId`, `DentistName`, `AssistantId`, `AssistantName` khỏi từng phần tử JSONB `TREATMENT_TEMPLATE.Items` (Down chỉ thêm lại `TeethJson = "[]"`, không khôi phục giá trị đã xóa). Đã áp dụng lên `dcms_dev` ngày 05/12/2026 (189 hạng mục).
- Các mục cũ bên dưới nói về ngày/răng/bác sĩ/phụ tá của kế hoạch mẫu đã bị thay bởi mục này.

Cập nhật lưu trữ ngày 12/11/2026 theo [thiết kế bốn bảng điều trị](TREATMENT-FOUR-TABLES.vi.md). Kế hoạch mẫu chứa danh sách hạng mục và phiên bản trong JSONB. Áp dụng vào phiếu tạo các hạng mục riêng cho bệnh nhân trong `TREATMENT_PLAN_ITEM`, cho phép nha sĩ chỉnh sửa theo quy trình hiện tại.

## Áp dụng vào phiếu — 02/11/2026
Gỡ màn hình/link Mẫu tiến trình cũ và picker legacy trong tab Steps; route legacy redirect trang kế hoạch, giữ API/dữ liệu cũ và quản lý bước bệnh nhân. Bỏ Lịch sử phiếu trên TreatmentSheet, giữ audit backend/lịch sử thanh toán. Nút Kế hoạch điều trị ở đầu bảng mở Modal tìm/phân trang theo đúng branch, xem snapshot và tổng; Áp dụng thêm toàn bộ cuối bảng, không thay hàng cũ. Không mở khi đang sửa hàng; giữ ghi chú cuối phiếu đang nhập. Ngày/răng/phút/note/assistant/cost lấy nguồn, dentist dùng bác sĩ của phiếu, quantity1/discount0. Không thay giá theo catalog. Nguồn inactive/sai branch/dữ liệu không phù hợp phiếu chặn toàn bộ, chỉ rõ hàng lỗi.

POST `/api/dossiers/{dossierId}/sheet-items/from-item-plan` nhận `{itemPlanId,expectedItemPlanVersion,expectedVersion,requestKey}`, trả `{dossier,createdItemIds,itemPlanId,itemPlanVersion}`. Chung SheetCommand transaction/lock/receipt, kiểm quyền trước replay; version nguồn/phiếu kiểm khi chưa replay. Tạo ClinicianEntry/Proposed, một lần tăng version phiếu/plan, carry-forward progression một lần. Event lưu snapshot và source-row→item mapping; không dùng SourceTemplateId legacy. Không actual/booking/charge/payment. Retry cùng key/payload cùng ID, khác payload conflict. Chủ động áp lại là lần mới. Không migration. Test cách ly rollback/concurrency/role/snapshot/no side effects; UI mock picker/stale/menu/notes/responsive.

## Điều chỉnh nhân sự tùy chọn — 02/11/2026
Bác sĩ, phụ tá và ghi chú đều có thể để trống khi lưu hạng mục. Bỏ chọn bác sĩ gửi dentistId=null, snapshot dentistName=null; không tự gán người đang đăng nhập. Nếu chọn bác sĩ/phụ tá vẫn kiểm danh mục, vai trò và chi nhánh như cũ; phụ tá có thể chọn độc lập khi chưa chọn bác sĩ. API/DTO và FK DentistId của TreatmentTemplateItem nullable, migration additive giữ nguyên ID/nhân sự dữ liệu cũ. UI allowClear bác sĩ, không chặn ✓ khi thiếu nhân sự/ghi chú; ô đã lưu thiếu hiển thị “—”. Thay đổi chỉ cho kế hoạch dùng lại, không thay điều kiện nhân sự trong phiếu/actual. Quyết định này thay yêu cầu bác sĩ bắt buộc ở các mục bên dưới. Migration development tiếp tục cần duyệt riêng. Test round-trip tạo/sửa/xóa lựa chọn với dentistId/assistantId/note null và bác sĩ không hợp lệ.

## Quyết định 02/11/2026
Menu Mẫu điều trị đổi thành Kế hoạch điều trị tại `/treatment-templates`. Dentist active và được phân công trong chi nhánh quản lý kế hoạch dùng lại, chưa gắn Patient/dossier. Tạo tên trim 1–160 ký tự trước, cho kế hoạch rỗng. Bảng: Ngày, Răng, Điều trị/dịch vụ, Thời gian dự kiến (phút), Ghi chú, Bác sĩ & phụ tá, Chi phí, thao tác. Ngày/răng/phút/ghi chú/bác sĩ/phụ tá tùy chọn; nhiều răng FDI; phút nguyên 1–480; ghi chú tối đa 1000; chi phí VND nguyên không âm, không nhân số răng. Dịch vụ bắt buộc chọn từ danh mục chi nhánh, không dùng public-bookable; bác sĩ/phụ tá tùy chọn, khi chọn phải hợp lệ trong chi nhánh. Gợi ý giá chỉ khi chọn dịch vụ. ✓ lưu ngay từng hàng, × hủy; không autosave, không bước xác nhận bổ sung. Sửa/xóa tên và hàng, xóa có Đồng ý/Không đồng ý; dirty khi rời trang/đổi chi nhánh/hủy hàng hỏi trước. Giữ bản nhập khi lỗi và MSG111; cho đọc/so sánh version mới trước retry.

## Dữ liệu và tương thích
Tái dùng TREATMENT_TEMPLATE với DefinitionKind mặc định LegacySteps, DeletedAt nullable; bản mới ItemPlan. Bảng con TREATMENT_TEMPLATE_ITEM chứa ID ổn định, TemplateId FK restrict, thứ tự, ngày, răng JSON, service/dentist/assistant ID và tên snapshot, phút, ghi chú, tiền và xóa mềm. Không tạo version bước giả cho bản mới. Mỗi write tăng version cấp kế hoạch, audit trước/sau và receipt cùng transaction. Dùng receipt/event progression hiện có; kiểm Staff/role/branch trước replay, kiểm namespace/actor/fingerprint. Xóa nguồn không đụng snapshot trong dossier. Các API template cũ chỉ nhận LegacySteps; item-plan không vào danh sách áp dụng cũ. Màn cũ giữ tại `/treatment-templates/legacy`, có lối vào Mẫu tiến trình cũ. Không chuyển đổi dữ liệu cũ, không tự suy dịch vụ/giá.

## API
Nhóm `/api/treatment-templates/item-plans`, require TreatmentDentist và kiểm branch server:
- GET `?branchId=&keyword=&page=1&pageSize=20`: `{items:[{id,name,branchId,version,itemCount,totalCostVnd}],total,page,pageSize}`.
- GET `/options?branchId=`: `{services:[{id,name,referenceUnitPriceVnd}],members:[{id,name,canDentist,canAssistant}]}`; chỉ active và đúng chi nhánh.
- POST `{branchId,name,requestKey}`; GET `/{id}`; PUT `/{id}` `{name,expectedVersion,requestKey}`; DELETE `/{id}` JSON `{expectedVersion,requestKey}`.
- POST `/{id}/items`, PUT `/{id}/items/{itemId}`: `{date?,teeth:[],serviceId,estimatedMinutes?,note?,dentistId?,assistantId?,costVnd,expectedVersion,requestKey}`. DELETE item nhận JSON version/key. Command trả chi tiết kế hoạch mới; delete plan trả `{id,version,deleted:true}`.
- Mỗi item trả ID/thứ tự, dữ liệu nhập và tên snapshot; detail thêm items. Không tin tên từ client. Chỉ chọn mới danh mục active; sửa note/giá không tự thay snapshot hoặc chặn vì nguồn giữ nguyên đã inactive. Các ID thay đổi kiểm lại nguồn. RequestKey cùng payload replay, khác payload conflict; stale MSG111; 404 không tồn tại/đã xóa; validation field riêng, dùng envelope hiện có, không tự cấp MSG mới. Giới hạn danh sách pageSize1–100, page1–1000000; tối đa100 hạng mục active/kế hoạch; tiền tối đa999999999999 VND. Không unique tên kế hoạch.

## Ranh giới và kiểm chứng
Không tạo Appointment/reservation/actual/charge/payment, không thay bảng phiếu điều trị. Ngày chỉ là mặc định, không giữ ghế. Không discount/quantity/perform/complete ở đây. Migration additive, không seed hoặc đổi hồ sơ cũ. Test PostgreSQL cách ly CRUD/validation/role/branch/replay/race/snapshot/migration và bảo vệ legacy; UI mock nhập/sửa/hủy/xóa/error/MSG111/responsive390/768/1440/keyboard, backend+Web build. Migration dcms_dev và từng lệnh Git cần duyệt riêng.

## Bố cục phiếu điều trị khi thu nhỏ màn hình (05/11/2026)
Hai bảng **Kế hoạch điều trị/dịch vụ** và **Quá trình điều trị/dịch vụ** phải xem được đủ mọi cột mà không cần kéo thanh trượt ngang ở bất kỳ độ rộng nào. Từ 901 px trở lên: bảng chiếm đúng chiều rộng khung, cột chia theo phần trăm, chữ tự xuống dòng, riêng số tiền không xuống dòng. Từ 900 px trở xuống: mỗi dòng hiện thành một thẻ xếp dọc, mỗi trường có nhãn cột ("Ngày", "Răng", "Chi phí"…) ở bên trái và giá trị ở bên phải; dòng nhập/sửa dùng cùng cách xếp. Dòng thông báo trống/đang tải giữ nguyên một khối. Chỉ đổi giao diện: dữ liệu, API và quyền không đổi; bản in giữ dạng bảng.

## Vật liệu dùng trừ tồn kho (06/11/2026)
Dòng "Quá trình điều trị/dịch vụ" nhận thêm `materials: [{ materialId, quantity }]` (trong `row` của confirm actual, perform, sửa hoạt động). Hộp "Vật liệu dùng" vẫn ghi ghi chú văn bản như trước và gửi thêm danh sách có cấu trúc; máy chủ trừ tồn kho theo `MATERIAL-STOCK.md`, thiếu tồn thì chặn lưu (409 `MATERIAL_STOCK_INSUFFICIENT`). Sửa hoạt động gửi `materials` = thay thế toàn bộ dòng đã trừ (`null` giữ nguyên); xóa hoạt động hoàn lại tồn. Hộp vật liệu trên dòng đã lưu tự gộp số lượng đã trừ trước đó với phần mới chọn.

## Bảng hạng mục ở màn Kế hoạch điều trị khi thu nhỏ (06/11/2026)
Bảng hạng mục của màn **Kế hoạch điều trị** (`/treatment-plans`, thẻ tên kế hoạch) áp dụng đúng quy tắc bố cục ở mục trên: **không có thanh cuộn ngang** ở mọi độ rộng. Từ 901 px trở lên bảng chiếm đúng chiều rộng khung (bỏ độ rộng tối thiểu cố định), cột co theo khung, chữ tự xuống dòng, số tiền không xuống dòng. Từ 900 px trở xuống mỗi hạng mục là một thẻ xếp dọc, mỗi trường có nhãn cột (Ngày, Răng, Điều trị/dịch vụ, Thời gian dự kiến (phút), Ghi chú, Bác sĩ & phụ tá, Chi phí) bên trái và giá trị bên phải; dòng nhập/sửa dùng cùng cách xếp, ô Thao tác nằm cuối thẻ. Chỉ đổi giao diện: dữ liệu, API, quyền không đổi.

Bảng **Danh sách kế hoạch** cùng màn cũng không có thanh cuộn ngang: bỏ độ rộng cuộn cố định, cột co theo khung và chữ tự xuống dòng. Từ 600 px trở xuống mỗi kế hoạch là một thẻ xếp dọc với nhãn Tên kế hoạch, Số hạng mục, Tổng chi phí; nút Mở ở cuối thẻ. Chỉ đổi giao diện.


## Bỏ dòng mô tả dưới tiêu đề (07/11/2026)

Màn "Kế hoạch điều trị" (danh sách kế hoạch dùng lại) không còn dòng mô tả "Quản lý kế hoạch dùng lại trong chi nhánh." dưới tiêu đề. Chức năng không đổi.


## Bảng danh sách kế hoạch có viền (08/11/2026)

Bảng danh sách kế hoạch có viền ngoài bo góc, đường kẻ giữa các hàng và các cột. Từ 600px trở xuống (dạng thẻ) giữ viền từng thẻ như cũ.
