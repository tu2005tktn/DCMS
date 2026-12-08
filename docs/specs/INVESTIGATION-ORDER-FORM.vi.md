# In phiếu chỉ định cận lâm sàng — 08/12/2026

## Mục đích và phạm vi

Khi bác sĩ chỉ định chụp phim, xét nghiệm hoặc giải phẫu bệnh (S19, [S19-INVESTIGATIONS.vi.md](S19-INVESTIGATIONS.vi.md)), người bệnh thường phải mang **phiếu chỉ định** tới nơi thực hiện, có khi là cơ sở bên ngoài. DCMS in phiếu này từ các chỉ định đã lưu của lượt khám.

Hệ thống **không lưu** phiếu, không cấp số phiếu và không đổi trạng thái chỉ định khi in. Luồng nhận kết quả / bác sĩ đọc kết quả giữ nguyên như S19.

Chưa làm trong đợt này:
- Số phiếu chỉ định riêng, nhật ký in.
- Gắn phí cận lâm sàng lên phiếu (phần tài chính cận lâm sàng đã gỡ ngày 13/11/2026).
- Mẫu theo Bộ Y tế cho từng loại xét nghiệm.

## Cách dùng (web)

Màn **Lượt khám › tab Cận lâm sàng**: nút **In phiếu chỉ định** hiện khi lượt khám có ít nhất một chỉ định chưa hủy (cả khi lượt đã kết thúc, để in lại).

Trong hộp thoại:
- **Chỉ định đưa vào phiếu**: danh sách tích chọn các chỉ định chưa hủy, kèm trạng thái. Mặc định chọn các chỉ định đang **Chờ kết quả**; chỉ định đã có kết quả hoặc đã đọc có thể tích thêm để in lại. Không chọn chỉ định nào thì không in được.
- **Ghi chú cho nơi thực hiện** (không bắt buộc, tối đa 500 ký tự): chỉ dùng cho bản in, không lưu.
- **1 liên** (mặc định) hoặc **2 liên** (Liên 1 lưu tại phòng khám, Liên 2 giao người bệnh / nơi thực hiện). Mỗi liên một trang A4 dọc.

## Nội dung bản in

| Phần | Nội dung | Nguồn dữ liệu |
|---|---|---|
| Đầu phiếu | Tên, địa chỉ, điện thoại chi nhánh; mã lượt khám (mã lịch hẹn); mã khách hàng; ngày khám | `SCHEDULING_BRANCH`, `APPOINTMENT.Code`, `VISIT.ArrivalAt` |
| I. Thông tin người bệnh | Họ tên, ngày sinh (tuổi), giới tính, điện thoại, địa chỉ | Hồ sơ bệnh nhân |
| II. Lâm sàng | Lý do khám / triệu chứng; chẩn đoán sơ bộ; dị ứng (chỉ khi phiếu khám ghi "Có") | Phiếu khám **đã lưu** (nháp hoặc đã xác nhận); phần đang sửa chưa lưu trên màn hình không được in |
| III. Nội dung chỉ định | Bảng: STT, tên chỉ định + nhóm, răng/vùng, lý do | Các chỉ định đã chọn của lượt |
| Ghi chú | Ghi chú cho nơi thực hiện (nếu có) và lời nhắc mang kết quả quay lại phòng khám | Hộp thoại |
| Chữ ký | Ngày in; "Bác sĩ chỉ định" (ký, ghi rõ họ tên) với tên bác sĩ phụ trách lượt | `VISIT.DentistId` |

Phần trống được in thành dòng chấm để ghi tay.

## API

`GET /api/visits/{visitId}/investigations/print-form` → `InvestigationPrintForm`

- Quyền: như xem danh sách chỉ định (`examinations.read`, đúng chi nhánh qua `ClinicalAccess.VisitAsync`). Lượt không tồn tại trả `MSG42` (404).
- Chỉ đọc, không cần `RequestKey`. Trả **mọi** chỉ định của lượt (cả đã hủy) kèm `state`; web lọc và cho chọn.
- Trường chính: `appointmentCode`, `arrivalAt`, `visitStatus`, thông tin chi nhánh và bệnh nhân, `dentistName`, `symptoms`, `diagnoses[]`, `allergies[]`, `allergyDetail`, `items[]` (`id`, `kind`, `name`, `region`, `reason`, `requiredForDiagnosis`, `state`, `createdAt`).

## Mã nguồn

- Backend: `backend/src/DCMS.Infrastructure/Features/Examinations/InvestigationPrintForm.cs` (partial của `InvestigationService`), contract trong `DCMS.Application/Features/Examinations/InvestigationContracts.cs`, endpoint trong `DCMS.Api/Features/Examinations/ExaminationEndpoints.cs`.
- Web: `web/src/features/examinations/InvestigationOrderPrintModal.tsx`, nút trong `InvestigationsPanel.tsx`. Nhãn nhóm chỉ định `investigationKindLabels` chuyển sang `examinations/types.ts` để dùng chung.
- Khung in dùng chung với phiếu đồng ý điều trị: `web/src/components/printSheet.tsx` (đầu phiếu, dòng thông tin, ngày, tuổi) và `printSheet.css` (khổ A4, quy tắc `@media print`).

## Kiểm tra (08/12/2026)

Trên bản sao `dcms_dev`, tài khoản Chủ phòng khám demo: API trả đúng dữ liệu cho các lượt có chỉ định (đang khám và đã kết thúc). Xuất PDF bằng Chrome ở chế độ in với một chỉ định Panorama răng 38: 2 liên ra đúng 2 trang A4, mỗi trang đủ phần chữ ký.
