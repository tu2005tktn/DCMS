# In phiếu thu nội bộ, mẫu gọn cho hộ kinh doanh — 08/12/2026

## Mục đích và phạm vi

Mỗi lần phòng khám thu tiền của bệnh nhân, nhân viên có thể in một **phiếu thu nội bộ**. Phiếu thu chỉ là chứng từ thu tiền nội bộ của phòng khám. Nó **không phải hóa đơn điện tử hay hóa đơn GTGT**, và DCMS không tích hợp phần mềm hóa đơn nào. Khi khách cần hóa đơn, phòng khám xuất hóa đơn bên ngoài hệ thống.

Chưa làm trong đợt này:
- In phiếu cho phần phí khám/cận lâm sàng của lượt khám (`/visits/{id}/payments`).
- Lưu nhật ký mỗi lần in (print event).
- Lưu người nộp tiền thực tế khi người nộp khác bệnh nhân.
- In dòng "Giảm giá" (tùy chọn `discount`).

## Vì sao dùng mẫu gọn, không dùng Mẫu 01-TT

Phòng khám hoạt động dưới dạng **hộ kinh doanh**. Mẫu 01-TT của Thông tư 99/2025/TT-BTC dành cho doanh nghiệp. Mẫu này có Quyển số, dòng Nợ/Có, "Kèm theo chứng từ gốc" và 5 chữ ký (Giám đốc, Kế toán trưởng, Người nộp, Người lập, Thủ quỹ), nên quá nặng với hộ kinh doanh.

Từ 01/01/2026, hộ kinh doanh và cá nhân kinh doanh áp dụng **Thông tư 152/2025/TT-BTC**, thay Thông tư 88/2021. Thông tư 152:
- Chỉ ban hành mẫu sổ (S1a-HKD, S2a–S2e-HKD, S3a-HKD), không ban hành mẫu phiếu thu. Chứng từ kế toán là "Hóa đơn và các chứng từ khác".
- Cho phép người quản lý, thủ kho hoặc thủ quỹ kiêm làm kế toán cho hộ.

Vì vậy phiếu dùng mẫu gọn tự thiết kế. Lưu ý: chưa đọc được bản gốc trên công báo, chỉ đọc qua trang đăng lại. Văn bản cũng không nói rõ hộ kinh doanh có bắt buộc lập phiếu thu hay không, nên cần kế toán hoặc cơ quan thuế xác nhận.

## Nội dung phiếu

| Phần | Trên phiếu DCMS |
| --- | --- |
| Đầu phiếu (trái) | Tên chi nhánh, cùng địa chỉ và điện thoại nếu có (`SCHEDULING_BRANCH`). |
| Đầu phiếu (phải) | **Số** là `PT` + `ReceiptNo` (6 chữ số); ẩn khi tắt `showReceiptNumber`. Số được đánh liên tục, không trùng, riêng từng chi nhánh, cấp trong cùng transaction với khoản thu (`PaymentLedger.NextReceiptNoAsync`); nếu giao dịch rollback thì số được trả lại. Bên dưới là **ngày thu** (`PaidOn`). |
| Người nộp tiền | Hệ thống không lưu người nộp riêng. Nếu bật `defaultPayerToPatient` thì in tên bệnh nhân, nếu không thì để dòng chấm. Dòng Địa chỉ và Điện thoại chỉ in khi bật `patientAddress` / `patientPhone`. |
| Lý do nộp | "Thu tiền điều trị, phiếu {mã phiếu}" hoặc "Thu tiền nhận trước (đặt cọc) điều trị, phiếu {mã phiếu}". |
| Bệnh nhân | Tên, mã bệnh nhân. Bác sĩ in khi bật `dentistAssistant`, hình thức thu in khi bật `paymentMethod`. |
| Nội dung và số tiền | Bảng các dòng thu, số tiền và số tiền bằng chữ. Bằng chữ do `VietnameseAmountWords.Vnd` sinh ra, ví dụ 105.000 → "Một trăm linh năm nghìn đồng". |
| Chữ ký | **2 chữ ký: Người nộp tiền và Người thu tiền**, mỗi ô ghi "(Ký, ghi rõ họ tên)". Dưới Người nộp in tên bệnh nhân khi bật `defaultPayerToPatient`; dưới Người thu in tên tài khoản đã ghi nhận khoản thu (`ActorId`). Khối chữ ký in khi bật `signatureLines`. |
| Số liên | Chọn 1 hoặc 2 liên. Khi in 2 liên, mỗi liên một trang, ghi "Liên 1: Lưu tại phòng khám" và "Liên 2: Giao người nộp tiền". |
| Ghi chú nội bộ | In khi bật `internalUseNote`: "Chứng từ thu nội bộ của phòng khám, không phải hóa đơn." |

Từ 08/12/2026, giá trị mặc định là `signatureLines = true` (trong `GeneralSettings.Default` và `ReceiptPrintPolicy`). Giá trị mặc định chỉ áp dụng khi phòng khám chưa từng lưu Thiết lập chung. Nếu phòng khám đã lưu một phiên bản (ví dụ `dcms_dev` đang ở v6 với `false`), phiên bản đó vẫn giữ nguyên: chủ phòng khám cần tích **Dòng ký tên** ở Thiết lập chung › Mẫu in phiếu thu nội bộ rồi lưu. Khi tùy chọn này tắt, hộp in hiện cảnh báo nhắc bật.

## Khoản nào có phiếu thu

Chỉ hai loại `PAYMENT` có tiền thật đi vào phòng khám mới có `ReceiptNo`:
- `TreatmentPayment`: thu tiền mặt, hoặc chuyển khoản PayOS khi lệnh được chốt.
- `AdvanceReceived`: nhận cọc.

`AdvanceApplied` (dùng cọc để trả) và `AdvanceForfeited` (giữ cọc khi không đến) không có tiền mới nên không có phiếu. Dữ liệu cũ chuyển sang (`Source = Legacy`) không có số phiếu nên không hiện trong danh sách.

## Số liệu trên phiếu

- **Nội dung thu**: mỗi dòng là một phân bổ của khoản thu, gồm tên dịch vụ hoặc "Phí labo: {tên}". Riêng phiếu cọc có thêm dòng "Tiền nhận trước (đặt cọc) chưa sử dụng" cho phần chưa phân bổ.
- **Tổng phí phiếu (đến lần thu này)**: tổng chi phí của các việc điều trị và labo có ngày thực hiện trước thời điểm ghi nhận khoản thu. Khi in lại phiếu cũ, phần tổng phí và "còn lại" giữ nguyên như lúc thu, không bị thay bằng công nợ hiện tại (S58 §5.4).
- **Đã thanh toán trước**: tổng phân bổ của các khoản ghi nhận trước khoản này trên cùng phiếu điều trị, cùng bệnh nhân và chi nhánh.
- **Còn lại sau lần thu**: `max(0, tổng phí − đã trả trước − phần khoản này đã thanh toán)`.
- **Công nợ bệnh nhân tại thời điểm in** (`patientTotalOutstanding`): tổng nợ còn lại của mọi phiếu điều trị chưa xóa, chưa hủy của bệnh nhân. Dòng này ghi kèm giờ in để tách khỏi số liệu lịch sử của phiếu.
- Các tùy chọn trong Thiết lập chung chỉ ẩn hoặc hiện thông tin. Số tiền, số phiếu và người lập không bao giờ thay đổi theo tùy chọn.

## API

Cả hai API thuộc nhóm `/api/dossiers/{dossierId}/payments` và có cùng quyền với `GET …/context`: chủ phòng khám, hoặc nhân viên có quyền `finance.read`. Thiếu quyền thì trả MSG05 (403). Phiếu không tồn tại hoặc không thuộc phiếu điều trị thì trả 404. Hai API chỉ đọc, không ghi gì.

- `GET /api/dossiers/{dossierId}/payments/receipts` trả `[{ paymentId, receiptNo, receiptCode, kind, method, amountVnd, paidOn, recordedAt, collectorName }]`, mới nhất trước.
- `GET /api/dossiers/{dossierId}/payments/receipts/{paymentId}` trả dữ liệu in đầy đủ: `amountInWords`, chi nhánh, bệnh nhân, `dossierCode`, `dentistName`, `collectorName`, `reason`, `note`, `lines[]`, `dossierTotalVnd`, `paidBeforeVnd`, `settledByThisVnd`, `remainingVnd`, `patientOutstandingVnd`. Trường `print` là các tùy chọn `receiptPrint` của Thiết lập chung tại lúc gọi API, nên web không dùng giá trị mặc định riêng.

Code liên quan: `PaymentReceiptService` (Infrastructure/Features/Finance), `VietnameseAmountWords` (Application/Common), `ReceiptPrintModal.tsx` và `receiptPrint.css` (web/features/treatment).

## Giao diện

Trong hồ sơ bệnh nhân, vào tab **Điều trị & Thanh toán**, bấm **Trả tiền** để mở popup. Popup có thêm tab **Phiếu thu (n)**, liệt kê số phiếu, ngày thu, loại, hình thức, người lập và số tiền. Danh sách tự tải lại sau mỗi lần thu.

Nút **In phiếu thu** mở hộp xem trước, có nút chọn số liên và nút in. Khi in, trang chỉ in nội dung phiếu, khổ A4 dọc, mỗi liên một trang. Phiếu được in ngay trong cửa sổ hiện tại, không mở tab mới, vì token đăng nhập chỉ có trong phiên.

## Kiểm thử 08/12/2026

Dữ liệu thử được tạo trên một bản sao tạm của `dcms_dev`, kiểm thử xong đã xóa bản sao. `dcms_dev` không bị ghi dữ liệu.

- Thu tiền mặt 150.000 và 100.000, sau đó nhận cọc 105.000. Các phiếu được đánh số PT000001, PT000002, PT000003. Phiếu thứ hai ghi tổng phí 450.000, đã trả trước 150.000, còn lại 200.000. Phiếu cọc có dòng "chưa sử dụng" 105.000.
- Gọi chi tiết với id ngẫu nhiên trả 404. Tài khoản trợ lý demo có `finance.read` thì đọc được.
- Mẫu gọn trên giao diện: phiếu có số, ngày, người nộp, lý do, bảng nội dung, số tiền bằng chữ, tổng phí, đã trả, còn lại, công nợ tại thời điểm in, 2 chữ ký và ghi chú nội bộ. Không còn Quyển số, Nợ/Có hay "Kèm theo". Hộp in chỉ cho chọn 1 hoặc 2 liên. API chi tiết không còn trả `bookNo`.
- Hàm đọc số tiền thành chữ được kiểm với 18 trường hợp (0, 15, 21, 25, 105, 1.005.000, 1.000.000.005, 1.000 tỷ, …) và đều đúng. Project `DCMS.UnitTests` hiện không build được vì lỗi có sẵn ở `WorkingScheduleServiceTests.cs`, nên chưa thêm test vào project đó.
- Chưa kiểm tra hộp thoại in thật của trình duyệt (`@media print`). Quy tắc print dùng cùng cách với phiếu labo.
