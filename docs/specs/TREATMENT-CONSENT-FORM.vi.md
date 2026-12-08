# In phiếu đồng ý điều trị — 08/12/2026

## Mục đích và phạm vi

Trước khi làm thủ thuật (nhổ răng, implant, nội nha, chỉnh nha…), bác sĩ giải thích kế hoạch, chi phí và rủi ro, rồi người bệnh ký **phiếu đồng ý điều trị**. DCMS in phiếu này từ **phiếu điều trị** (hồ sơ điều trị), dùng dữ liệu đã có sẵn trên hệ thống.

Hệ thống **không lưu** phiếu đồng ý và **không chặn** thủ thuật khi chưa ký, giống như trước đây (xem [CLINICAL-WORKFLOW-SWIMLANES.vi.md](CLINICAL-WORKFLOW-SWIMLANES.vi.md)). Bản giấy đã ký được scan và tải lên Tài liệu lâm sàng với loại **Phiếu đồng thuận** (`ConsentForm`).

Chưa làm trong đợt này:
- Lưu nội dung đã in, nhật ký in hoặc trạng thái "đã ký".
- Mẫu rủi ro riêng theo từng dịch vụ trong danh mục (hiện bác sĩ sửa đoạn văn trước khi in).
- Chặn thủ thuật khi chưa có phiếu đồng ý đã tải lên.
- Ký điện tử trên app mobile.

## Cách dùng (web)

Màn **Hồ sơ khách hàng › Điều trị & Thanh toán**: nút in (biểu tượng máy in) trên mỗi phiếu giờ là menu có 2 lựa chọn:
- **In phiếu điều trị**: như cũ, chỉ dùng được khi phiếu đang mở.
- **In phiếu đồng ý điều trị**: mở hộp thoại in, dùng được cả khi phiếu đang thu gọn.

Trong hộp thoại:
- Chọn **1 liên** hoặc **2 liên** (mặc định 2: Liên 1 lưu tại phòng khám, Liên 2 giao người bệnh). Mỗi liên in trên một trang A4 dọc.
- Ba đoạn văn bác sĩ có thể sửa trước khi in (chỉ dùng cho bản in, không lưu): **Rủi ro, biến chứng có thể gặp** (bắt buộc, để trống thì không in được), **Phương án khác**, **Điều khoản tiền đặt cọc** (để trống thì bỏ điều khoản này).
- Phiếu chưa có kế hoạch đã xác nhận: vẫn in được, bảng dịch vụ để trống để ghi tay, có cảnh báo trên màn hình.
- Phiếu đã hủy: vẫn in được, có cảnh báo.

## Nội dung bản in

| Phần | Nội dung | Nguồn dữ liệu |
|---|---|---|
| Đầu phiếu | Tên, địa chỉ, điện thoại chi nhánh; mã phiếu điều trị; mã khách hàng | `SCHEDULING_BRANCH`, `TREATMENT_DOSSIER`, `PATIENT` |
| I. Thông tin người bệnh | Họ tên, ngày sinh (tuổi), giới tính, điện thoại, địa chỉ | Hồ sơ bệnh nhân |
| Người đại diện hợp pháp | Họ tên, quan hệ, điện thoại. Hiện khi người bệnh **dưới 18 tuổi** (để dòng chấm nếu chưa khai) hoặc đã khai người giám hộ | `PATIENT` (Guardian*) |
| II. Tình trạng và chẩn đoán | Chẩn đoán của phiếu; tiền sử bệnh đã khai khi tiếp nhận (danh mục + ghi chú khác); dòng trống "Dị ứng, thuốc đang dùng"; bác sĩ điều trị | `TREATMENT_DOSSIER.Diagnosis`, `PATIENT` (IntakeHistory*), bác sĩ của phiếu |
| III. Kế hoạch và chi phí dự kiến | Bảng hạng mục kế hoạch **đã xác nhận** theo thứ tự: dịch vụ, răng/vùng, số lượng + đơn vị, đơn giá thỏa thuận, giảm giá, thành tiền; tổng sau giảm; số tiền bằng chữ; tiền đã đặt cọc (nếu có) | Hạng mục của phiếu (`TreatmentItem`), tiền cọc = tổng các khoản `AdvanceReceived` của phiếu |
| IV. Rủi ro và phương án khác | Hai đoạn văn bác sĩ đã sửa trong hộp thoại | Không lưu |
| V. Cam kết của người bệnh | 5 điều khoản cố định: đã được giải thích; chi phí là dự kiến, phát sinh phải được đồng ý; khai trung thực tiền sử; điều khoản tiền cọc (sửa được); quyền dừng điều trị | Cố định trong web |
| Chữ ký | Ngày in; "Người bệnh" (hoặc "Người bệnh / Người đại diện hợp pháp") và "Bác sĩ điều trị", in sẵn họ tên | |

Thành tiền mỗi dòng và tổng dùng cùng công thức giá với phiếu điều trị (`Gross` − giảm giá đã duyệt), nên khớp với ô "Thành tiền" trên phiếu.

## API

`GET /api/dossiers/{dossierId}/consent-form` → `TreatmentConsentForm`

- Quyền: như đọc phiếu điều trị (`treatment.read`, đúng chi nhánh qua kiểm tra bác sĩ/chi nhánh của `TreatmentDossierService`). Phiếu đã xóa trả `MSG42` (404).
- Chỉ đọc, không ghi gì vào database, không cần `RequestKey`.
- Trường chính: `dossierCode`, `dossierState`, `diagnosis`, `planVersion`, thông tin chi nhánh, bệnh nhân, người giám hộ, `medicalHistory[]`, `medicalHistoryOther`, `dentistName`, `items[]` (`order`, `serviceName`, `region`, `unit`, `quantity`, `unitPriceVnd`, `discountVnd`, `netVnd`, `estimatedStart`), `grossVnd`, `discountVnd`, `netVnd`, `netInWords`, `advanceReceivedVnd`.

## Mã nguồn

- Backend: `backend/src/DCMS.Infrastructure/Features/Treatment/TreatmentConsentForm.cs` (partial của `TreatmentDossierService`), contract trong `DCMS.Application/Features/Treatment/Contracts.cs`, endpoint trong `DCMS.Api/Features/Treatment/TreatmentEndpoints.cs`.
- Web: `web/src/features/treatment/ConsentFormPrintModal.tsx`; khung in dùng chung `web/src/components/printSheet.tsx` và `printSheet.css` (cũng dùng cho [phiếu chỉ định cận lâm sàng](INVESTIGATION-ORDER-FORM.vi.md)); nút in trong `DossierList.tsx`.

## Kiểm tra (08/12/2026)

Trên bản sao `dcms_dev` (đã chạy migration đang chờ), tài khoản Chủ phòng khám demo:
- API trả đúng dữ liệu cho phiếu có 3 dịch vụ + giảm giá (tổng 7.000.000 ₫, "Bảy triệu đồng"), phiếu chưa có kế hoạch (0 dòng) và phiếu của bệnh nhân có người giám hộ.
- Xuất PDF bằng Chrome ở chế độ in: 2 liên ra đúng 2 trang A4, mỗi trang đủ phần chữ ký.
