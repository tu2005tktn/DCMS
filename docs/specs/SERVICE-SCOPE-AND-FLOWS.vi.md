# Phạm vi dịch vụ và quy trình khám chữa răng

Ngày cập nhật: **27/11/2026**.

> **Trạng thái:** bản nháp, **chưa có bác sĩ xác nhận**. Nội dung chuyên môn (số buổi, khoảng cách, chống chỉ định, tiêu chí chuyển tuyến) tổng hợp từ catalog mẫu của dự án và kiến thức nha khoa phổ thông. Cần bác sĩ rà lại trước khi trình bày như nghiệp vụ của phòng khám (mục 8).

Liên quan: [phần đặt lịch và hạ tầng phòng khám](BOOKING-RESOURCE-GAP.vi.md), [catalog mẫu](TREATMENT-CATALOG-SEED.md).

## 1. Phạm vi

Phòng khám nha khoa cỡ nhỏ và vừa, làm các ca **đơn giản đến trung bình**. Ca vượt khả năng được ghi hướng xử trí "Chuyển tuyến" kèm nơi và lý do.

Hạ tầng cần chốt một con số thống nhất trong toàn bộ báo cáo: [CLINIC-FLOW-DCMS-110](CLINIC-FLOW-DCMS-110.vi.md) ghi **3 ghế**, còn phần giới thiệu dự án gần đây ghi **4 ghế, 2 bác sĩ, 1 trợ lý**.

## 2. Danh mục dịch vụ

Số trong ngoặc là **thời lượng một lượt (phút)** theo catalog mẫu (`DevelopmentTreatmentCatalogSeeder`, dữ liệu môi trường phát triển). Giá trong catalog chỉ là giá tham khảo.

| Nhóm | Dịch vụ thực hiện | Không nhận (chuyển tuyến) |
| --- | --- | --- |
| **A. Khám và phòng ngừa** | Khám; tái khám (20); phim panorama (10), quanh chóp (5), CT Cone Beam (15); cạo vôi đánh bóng (40), cạo vôi nhiều (60); bôi fluor (15); trám bít hố rãnh (20); điều trị ê buốt (20); trám răng sữa (25), nhổ răng sữa (15), lấy tủy răng sữa và trám (40); tẩy trắng tại nhà (25), tại ghế (75) | Trẻ không hợp tác cần gây mê |
| **B. Phục hồi, nội nha, nha chu** | Trám GIC (25), composite (35), composite thẩm mỹ (50); hàn cổ răng (25); đóng khe thưa (60); mở tủy giảm đau (30); điều trị tủy răng 1 chân (60), hàm nhỏ (75), hàm lớn (90); chốt sợi, cùi giả (30); nạo túi nha chu ≤ 5 mm (45) | Ống tủy tắc, gãy dụng cụ, điều trị tủy lại khó, cắt chóp, nha chu nặng cần phẫu thuật |
| **C. Phẫu thuật răng miệng** | Nhổ răng đơn giản (25); nhổ răng khôn độ 1–2 hàm trên (45), hàm dưới (60); cắt chỉ, tái khám (15); rạch dẫn lưu áp xe lợi (30); cắt lợi trùm (40) | Răng ngầm sâu sát dây thần kinh, u nang, phẫu thuật hàm mặt, rối loạn đông máu chưa kiểm soát |
| **D. Phục hình và Implant** | Mão sứ kim loại, Titanium, Zirconia, Emax (60); cầu răng sứ (60/đơn vị); inlay/onlay (50); veneer (75); hàm tháo lắp nhựa, khung kim loại (30); tháo mão, phục hình tạm (25); lấy dấu, thử khung (45); gắn phục hình (30); trụ implant (60), abutment (30), mão trên implant (45) | Ghép xương lớn, nâng xoang, implant toàn hàm |
| **E. Chỉnh nha** | Niềng mắc cài kim loại ca đơn giản (gắn 90); tái khám siết niềng (25); hàm duy trì (20) | Sai lệch xương cần phẫu thuật hàm, niềng trong suốt phức tạp |

Catalog hiện **chưa có phim sọ nghiêng** (cần cho chẩn đoán chỉnh nha). Cần bổ sung dịch vụ, hoặc ghi rõ phòng khám gửi bệnh nhân chụp ngoài.

## 3. Quy trình tổng

![Quy trình tổng](../architecture/diagrams/flow-00-main-treatment.png)

Khung đứt nét màu cam là bước nghiệp vụ cần có nhưng DCMS chưa bắt buộc hoặc chưa hoàn chỉnh (mục 7).

### 3.1 Lộ trình điều trị theo giai đoạn

Bác sĩ không làm các hạng mục theo thứ tự bệnh nhân yêu cầu mà theo mức độ ưu tiên:

| Giai đoạn | Mục tiêu | Việc điển hình | Điều kiện sang giai đoạn sau |
| --- | --- | --- | --- |
| 0. Cấp cứu | Hết đau, hết sưng, cầm máu | Mở tủy, dẫn lưu áp xe, nhổ răng gây nhiễm trùng | Không còn triệu chứng cấp |
| 1. Kiểm soát bệnh | Loại bỏ ổ bệnh | Cạo vôi, trám sâu, chữa tủy, nhổ răng không giữ được | Bệnh đã được kiểm soát, vệ sinh đạt |
| 2. Đánh giá lại | Xem đáp ứng và lành thương | Khám lại lợi, tủy, vết nhổ | Mô ổn định |
| 3. Phục hồi | Ăn nhai và thẩm mỹ | Mão, cầu, hàm tháo lắp, implant, chỉnh nha | Hoàn thành hạng mục đã đồng ý |
| 4. Duy trì | Phòng tái phát | Tái khám 6 tháng (3–4 tháng nếu nha chu) | Lặp định kỳ |

Cách chia giai đoạn theo tổng quan về lập kế hoạch điều trị ([PMC3467905](https://pmc.ncbi.nlm.nih.gov/articles/PMC3467905)). Thứ tự chỉnh nha và phục hình trong giai đoạn 3 tùy ca.

### 3.2 Điều kiện vào, kết quả ra của từng bước

| Bước | Người làm | Điều kiện vào | Kết quả | Trong DCMS |
| --- | --- | --- | --- | --- |
| Đặt lịch | Bệnh nhân, lễ tân | Có khung giờ còn bác sĩ và ghế | Lịch hẹn đã xác nhận | Có (web, app, quầy, khách đến trực tiếp) |
| Check-in | Lễ tân, trợ lý | Lịch đã xác nhận, đã xác minh người khám | Lượt khám, chọn lý do đến | Có |
| Khám | Nha sĩ | Lượt đang chờ | Triệu chứng, sơ đồ răng, chẩn đoán, dặn dò, hướng xử trí | Có; xác nhận phiếu bắt buộc đủ các mục này |
| Cận lâm sàng | Nha sĩ | Có chỉ định | Kết quả đã được bác sĩ đọc | Có; còn chỉ định chưa đọc hoặc chưa hủy thì không hoàn tất được lượt |
| Hướng xử trí | Nha sĩ | Phiếu khám | Chỉ tư vấn / Hẹn theo dõi / Chuyển tuyến / Chưa quyết / Chuyển điều trị | Có đủ 5 lựa chọn |
| Kế hoạch | Nha sĩ | Chọn chuyển điều trị | Hồ sơ gồm hạng mục, răng, số lượng, giá, giảm giá kèm lý do, ngày dự kiến | Có, kèm kế hoạch mẫu; chưa chia giai đoạn |
| Kiểm tra trước thủ thuật | Nha sĩ | Trước mỗi buổi | Rà tiền sử, phim, đồng ý | Có ô ghi tiền sử, dị ứng, thuốc và loại tài liệu phiếu đồng ý, **chưa bắt buộc** |
| Điều trị | Nha sĩ phụ trách hồ sơ | Hồ sơ đang mở | Việc đã làm, đơn thuốc, phiếu labo | Có ghi việc đã làm; **chưa kết thúc được lượt "Điều trị tiếp"** |
| Thu tiền | Chủ phòng khám | Có hạng mục hoặc cọc | Khoản thu tiền mặt / PayOS | Có, thu nhiều đợt |
| Hẹn buổi sau | Lễ tân, nha sĩ | Hồ sơ mở, bệnh nhân đồng ý | Lịch tái khám gắn hồ sơ | Có |
| Đóng hồ sơ | Nha sĩ | Không còn lịch hẹn đang chờ của hồ sơ | Hoàn thành đúng kế hoạch / Hoàn thành có điều chỉnh / Dừng dở dang | Có |

## 4. Quy trình theo từng nhóm

### 4.1 So sánh nhanh

| | Cạo vôi | Trám | Chữa tủy | Nhổ răng khôn | Mão, cầu | Implant | Niềng răng |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Số buổi | 1 | 1 | 2–3, thêm buổi phục hồi | 1 nhổ + 1 cắt chỉ | 2–3 | Nhiều buổi | Khoảng 18–24 lần điều chỉnh |
| Tổng thời gian | Trong ngày | Trong ngày | 1–3 tuần | 1–2 tuần | 1–3 tuần | 4–8 tháng | 18–24 tháng |
| Phim | Khi nghi nha chu | Quanh chóp nếu sâu lớn | Trước, trong, sau | Panorama | Quanh chóp | CT Cone Beam | Panorama, sọ nghiêng |
| Gây tê | Thường không | Khi sâu sâu | Có (trừ tủy đã hoại tử) | Có | Khi mài răng sống | Có | Không (trừ nhổ kèm) |
| Labo | Không | Không | Khi bọc mão | Không | Có | Có | Hàm duy trì |
| Điều kiện quan trọng | Hướng dẫn vệ sinh | Tủy chưa tổn thương không hồi phục | Ống tủy sạch mới trám bít | Không có chống chỉ định tạm thời | Răng trụ và nha chu ổn định | Đủ xương, trụ tích hợp mới gắn răng | Hết sâu răng, nha chu ổn định |
| Biến chứng cần theo dõi | Ê buốt, chảy máu lợi | Ê buốt, cộm khớp | Đau, sưng, gãy dụng cụ | Chảy máu, khô ổ răng, tê môi | Cộm khớp, sút mão | Viêm quanh trụ, trụ không tích hợp | Sâu răng, tiêu chân răng, tái phát |

### 4.2 A. Khám và phòng ngừa

![Khám và phòng ngừa](../architecture/diagrams/flow-01-exam-prevention.png)

- **Khám** gồm hỏi bệnh (lý do đến, bệnh toàn thân, dị ứng, thuốc), khám ngoài mặt, khớp cắn, niêm mạc, nha chu và từng răng; chỉ chụp phim khi có câu hỏi cần trả lời.
- **Trẻ em:** hướng dẫn phụ huynh; trám răng sữa; chỉ lấy tủy răng sữa khi viêm tủy; bôi fluor; tái khám 3–6 tháng.

### 4.3 B. Phục hồi và nội nha (chữa tủy)

![Chữa tủy](../architecture/diagrams/flow-02-endodontic.png)

- **Phân biệt chẩn đoán:** viêm tủy *còn hồi phục* (ê buốt khi kích thích, hết ngay) chỉ cần trám, che tủy; viêm tủy *không hồi phục* (đau tự phát, kéo dài) hoặc tủy hoại tử mới chữa tủy.
- **Các bước chính:** gây tê → đặt đê cao su → mở tủy → xác định chiều dài làm việc (máy định vị chóp hoặc phim) → sửa soạn, bơm rửa → đặt thuốc, trám tạm → trám bít → phim kiểm tra → phục hồi thân răng.
- Răng một chân còn sống, không nhiễm trùng có thể làm xong trong một buổi (bác sĩ quyết định).
- Răng hàm đã chữa tủy dễ vỡ nên thường cần bọc mão.

### 4.4 C. Nhổ răng

![Nhổ răng](../architecture/diagrams/flow-03-extraction.png)

- **Chống chỉ định tạm thời:** nhiễm trùng cấp lan rộng, huyết áp hoặc đường huyết chưa kiểm soát, đang dùng thuốc chống đông chưa hội chẩn, thai kỳ ở giai đoạn cần trì hoãn.
- **Nhổ đơn giản** khác **răng khôn lệch/ngầm** (rạch vạt, mở xương, chia răng, khâu).
- **Dặn dò:** cắn gạc khoảng 30 phút, không súc mạnh hay khạc nhổ trong ngày đầu, chườm lạnh, dùng thuốc theo đơn, quay lại ngay khi chảy máu không cầm, sốt hoặc đau tăng sau vài ngày.

### 4.5 D. Phục hình và Implant

![Phục hình và Implant](../architecture/diagrams/flow-04-prosthesis-implant.png)

| Phương án | Chọn khi | Đánh đổi |
| --- | --- | --- |
| Implant | Đủ xương, bệnh nền ổn định, muốn giữ răng bên cạnh | Chờ tích hợp xương (hàm dưới khoảng 3 tháng, hàm trên khoảng 6 tháng), chi phí cao |
| Cầu răng | Hai răng kề đủ khỏe làm trụ | Phải mài răng trụ |
| Hàm tháo lắp | Mất nhiều răng, chi phí thấp, không phẫu thuật được | Ăn nhai kém hơn, phải tháo vệ sinh |

### 4.6 E. Niềng răng

![Niềng răng](../architecture/diagrams/flow-05-orthodontic.png)

- **Trước khi gắn:** ảnh mặt và răng, phim panorama và sọ nghiêng, mẫu hàm hoặc scan; phân loại khớp cắn; quyết định có nhổ răng không.
- **Ba giai đoạn điều trị:** (1) sắp đều và làm phẳng cung răng; (2) đóng khoảng, chỉnh tương quan cắn; (3) hoàn thiện.
- **Mỗi lần tái khám (4–6 tuần):** thay hoặc chỉnh dây cung, thay thun, kiểm tra vệ sinh và mắc cài bung.
- **Sau tháo:** bắt buộc đeo hàm duy trì, nếu không răng dễ di chuyển lại.
- **Thu tiền** theo đợt, tách khỏi tiến độ chuyên môn.

## 5. Ví dụ lộ trình một bệnh nhân (dùng khi trình bày)

Bệnh nhân 30 tuổi, đau răng hàm dưới về đêm, vôi răng nhiều, mất một răng hàm đã lâu.

| Lần đến | Giai đoạn | Việc làm | Hẹn tiếp |
| --- | --- | --- | --- |
| 1 | Khám, cấp cứu | Khám, phim quanh chóp, chẩn đoán viêm tủy không hồi phục, mở tủy giảm đau, lập kế hoạch | Vài ngày |
| 2 | Kiểm soát bệnh | Sửa soạn ống tủy, đặt thuốc; cạo vôi | 1 tuần |
| 3 | Kiểm soát bệnh | Trám bít ống tủy, phim kiểm tra | 1–2 tuần |
| 4 | Đánh giá lại, phục hồi | Hết triệu chứng; chốt, cùi, lấy dấu, răng tạm; gửi labo | Khi labo trả |
| 5 | Phục hồi | Gắn mão răng đã chữa tủy; tư vấn răng mất (CT Cone Beam) | Theo kế hoạch implant |
| 6 trở đi | Phục hồi | Cắm trụ → cắt chỉ → chờ tích hợp → abutment, mão | Theo mốc lành thương |
| Sau cùng | Duy trì | Đóng hồ sơ, tái khám 6 tháng | 6 tháng |

## 6. Dữ liệu mẫu trong DCMS

Catalog phát triển có **17 kế hoạch điều trị mẫu** (sâu răng, chữa tủy và bọc mão, cạo vôi, răng khôn, implant, cầu răng, hàm tháo lắp, tẩy trắng, răng sữa, niềng răng, đau cấp, duy trì…). Bác sĩ chọn mẫu làm khung rồi sửa theo bệnh nhân.

## 7. Điểm DCMS còn thiếu logic nghiệp vụ

Đối chiếu mã nguồn ngày 27/11/2026.

| # | Vấn đề | Hệ quả | Đề xuất | Ưu tiên |
| --- | --- | --- | --- | --- |
| 1 | Lượt check-in lý do **"Điều trị tiếp" không bắt đầu và không kết thúc được**. Chỉ phiếu khám đổi trạng thái lượt, mà phiếu khám từ chối lượt điều trị (MSG73); chức năng "buổi điều trị" mà thông báo nhắc tới không tồn tại | Lượt kẹt "Đang chờ", lịch hẹn kẹt "Đã check-in"; hồ sơ có lịch này không đóng được; lịch không hủy được; ghế bị coi là còn lượt nên không tạm ngừng được | Thêm thao tác bắt đầu / hoàn tất lượt điều trị | Cao (lỗi) |
| 2 | Màn check-in mặc định lý do "Khám mới" kể cả với lịch tái khám gắn hồ sơ | Dễ chọn sai, bác sĩ phải điền lại phiếu khám | Tự chọn "Điều trị tiếp" khi lịch có hồ sơ (sau khi sửa #1) | Trung bình |
| 3 | Thứ tự hạng mục chỉ để hiển thị và dời ngày | Ghi được "gắn mão" khi chữa tủy chưa xong | Cho khai báo hạng mục phụ thuộc, cảnh báo khi làm sai thứ tự | Trung bình |
| 4 | Kế hoạch chưa có giai đoạn 0–4 | Không thấy lộ trình trên hệ thống | Thêm trường giai đoạn cho hạng mục và kế hoạch mẫu | Trung bình |
| 5 | Tiền sử, dị ứng, phiếu đồng ý không bắt buộc trước thủ thuật | Thiếu chốt an toàn | Cảnh báo khi ghi phẫu thuật mà thiếu các mục này | Trung bình |
| 6 | Không có khoảng chờ tối thiểu giữa các bước (cắt chỉ, tích hợp xương) | Có thể hẹn quá sớm | Khai báo số ngày tối thiểu trong kế hoạch mẫu, cảnh báo khi đặt lịch | Thấp |
| 7 | Chưa có phiếu theo dõi chỉnh nha (giai đoạn, dây cung, thun) | Chỉ ghi được bằng ghi chú | Bổ sung nếu giữ niềng răng trong phạm vi | Thấp |
| 8 | Catalog thiếu phim sọ nghiêng | Quy trình chỉnh nha thiếu bước chẩn đoán | Thêm dịch vụ hoặc ghi rõ chụp ngoài | Thấp |

## 8. Việc cần bác sĩ xác nhận

1. Phạm vi dịch vụ và danh sách ca chuyển tuyến ở mục 2.
2. Số buổi, khoảng cách và thời gian ở mục 4.
3. Chống chỉ định và dặn dò sau nhổ răng.
4. Phòng khám có chụp được CT Cone Beam và sọ nghiêng tại chỗ không.
5. Số ghế, số bác sĩ, trợ lý thực tế.

Người xác nhận: ………………  Ngày: ………………

## 9. Nguồn

- Bộ Y tế, [Quyết định 3634/QĐ-BYT ngày 24/11/2025](https://luatvietnam.vn/y-te/quyet-dinh-3634-qd-byt-2025-ban-hanh-huong-dan-quy-trinh-ky-thuat-rang-ham-mat-tap-1-419683-d1.html): 320 quy trình kỹ thuật Răng Hàm Mặt, thay thế QĐ 3207/QĐ-BYT (2013) và 2121/QĐ-BYT (2020). **Chưa đọc được nội dung từng quy trình**; cần tải phụ lục và đối chiếu mục 4 với văn bản này.
- [PMC3467905](https://pmc.ncbi.nlm.nih.gov/articles/PMC3467905): trình tự lập kế hoạch điều trị.
- [Nghiên cứu kế hoạch điều trị của dự án](../research/reports/Kế%20hoạch%20điều%20trị%20nha%20khoa%20nhỏ.md).

Sơ đồ có bản chỉnh sửa được (`.drawio`) và `.svg` cùng tên trong `docs/architecture/diagrams/`.
