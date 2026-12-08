# Workflow khám và điều trị theo nhóm dịch vụ (swimlane)

Ngày: 26/11/2026. Tài liệu mô tả **luồng đang chạy** trong hệ thống, không phải thiết kế mục tiêu. Sơ đồ nằm ở [diagrams/swimlane/](diagrams/swimlane/), sinh bằng `python gen_swimlanes.py` trong thư mục đó. Không sửa tay file `.drawio`: sửa script rồi sinh lại.

Nguồn đối chiếu: [luồng DCMS-110](CLINIC-FLOW-DCMS-110.vi.md), [S17–S18 tiếp nhận](S17-S18-RECEPTION.md), [S19–S20 khám](S19-S20-DCMS-112.md), [cận lâm sàng](S19-INVESTIGATIONS.vi.md), [đổi/hủy lịch UC-06](UC06-APPOINTMENT-CHANGES.md), [đặt buổi kế tiếp](TREATMENT-NEXT-VISIT-BOOKING.md), [bỏ hướng dẫn tái khám](FOLLOW-UP-INSTRUCTION-REMOVAL.vi.md), [thanh toán theo phiếu](TREATMENT-DOSSIER-PAYMENTS.md), [Labo](LAB-ORDER-MANAGEMENT.md), [danh mục mẫu](TREATMENT-CATALOG-SEED.md), [phân quyền động](ALL-SCREENS-DYNAMIC-PERMISSIONS.vi.md).

## Bộ sơ đồ (8 sơ đồ)

| File | Nội dung |
| --- | --- |
| `swimlane-00-dat-lich.drawio` | Đặt lịch & quản lý lịch hẹn: đặt online (`Standard`, cả `Guest` và `Patient`), đặt tại quầy / vãng lai (`WalkIn`), đặt buổi điều trị tiếp (`FollowUp`), thông báo & nhắc lịch 24h / 2h, khách tự đổi/hủy (`≥12h`) hoặc gửi hỗ trợ (`<12h`), nhân viên chủ động đổi/hủy (`UC-17`, `UC-18`), lỡ hẹn (`NoShow`), đặt lịch thay thế và xử lý `CareTask` |
| `swimlane-01-kham-lam-sang.drawio` | Tiếp nhận & khám lâm sàng: check-in / tạo hồ sơ tại quầy (khám mới hoặc điều trị tiếp chuyển thẳng sang `02`), khám lâm sàng, chỉ định – tải – đọc cận lâm sàng kèm gợi ý AI sâu răng, hoàn tất khám 1 bước (kê đơn nếu cần), hướng xử trí |
| `swimlane-02-dieu-tri-thanh-toan.drawio` | Phiếu dịch vụ, điều trị & thanh toán: lập phiếu (gồm cả ca chỉ thu phí khám / chụp phim lẫn ca điều trị), thu cọc (tiền mặt / QR PayOS), vòng lặp hạng mục nhóm A–E, ghi việc đã làm & trừ kho, thu tiền / dùng cọc / QR PayOS / ghi nợ (ưu tiên ≥30% Labo, đối soát Webhook / 15 giây), đóng phiếu và tạo `CareTask` tái khám |
| `swimlane-a-phong-ngua.drawio` | Nhóm A: phòng ngừa, nha chu, thẩm mỹ không xâm lấn |
| `swimlane-b-phuc-hoi-noi-nha.drawio` | Nhóm B: phục hồi và nội nha (răng vĩnh viễn và răng sữa) |
| `swimlane-c-tieu-phau.drawio` | Nhóm C: tiểu phẫu |
| `swimlane-d-phuc-hinh-implant.drawio` | Nhóm D: phục hình và cấy ghép Implant, có Labo |
| `swimlane-e-chinh-nha.drawio` | Nhóm E: chỉnh nha cơ bản, có Labo hàm duy trì |

## Quy tắc lane (cập nhật 26/11/2026)

Lane là **actor có trong [USE-CASE-CATALOG](USE-CASE-CATALOG.md)** cộng lane **Hệ thống DCMS** cho việc hệ thống tự làm. Mỗi bước trong script đều được ánh xạ mã use case để kiểm tra tự động (không in mã UC lên hình cho gọn; sơ đồ dùng phong cách đen trắng). Script đọc catalog và dừng nếu: lane không phải actor (trừ lane Hệ thống DCMS); bước thiếu mã UC; actor của lane không phải Actor / Secondary Actor của UC đó (hay bảng Actors không ghi actor đó cho UC); hoặc bước của Hệ thống DCMS không nối ngay sau một bước của actor cùng UC (hệ thống chỉ phản ứng với lệnh của actor hoặc tác vụ nền).

| Lane | Actor trong catalog | Có mặt ở |
| --- | --- | --- |
| Patient | Patient — trên sơ đồ `00` đại diện chung cho cả `Guest` (khách mới chưa liên kết hồ sơ) và `Patient` khi đặt lịch online, đổi/hủy, gửi hỗ trợ, nhận thông báo & nhắc lịch (UC-07, 08, 09) | Đặt lịch (00) |
| Clinic Assistant | Lễ tân / phụ tá: đặt lịch, chủ động đổi/hủy lịch, hộp thư hỗ trợ, check-in & tạo hồ sơ tại quầy, thu tiền / cọc / dùng cọc (`finance.payments.create`), CareTask, theo dõi Labo (`treatment.lab.track`) (UC-16–20, 23, 24, 26, 36, 39) | Đặt lịch (00), Khám (01), Điều trị & TT (02), D, E |
| Dentist | Khám, CLS, AI X-quang, lập phiếu, ghi việc đã làm, kê đơn, Phiếu Labo (UC-24, 27–33, 35–38) | Khám (01), Điều trị & TT (02), A–E |
| AI Service | Phát hiện sâu răng trên X-quang (UC-30) | Khám (01) |
| Payment Gateway | Nhận chuyển khoản QR PayOS (UC-39) | Điều trị & TT (02) |
| Notification Service | Chuyển phát thông báo trạng thái & nhắc lịch 24 giờ, 2 giờ (UC-07) | Đặt lịch (00) |
| Hệ thống DCMS | Việc hệ thống tự làm, gồm tác vụ nền của System (Timer): kiểm tra ghế / lịch làm việc và lên lịch nhắc 24h / 2h, cập nhật lịch đổi/hủy và hủy nhắc lịch cũ, tạo CareTask lỡ hẹn mỗi giờ, tạo lượt khám, chuyển Completed, lưu tệp phim kiểm tra, trừ kho và sinh khoản cần thu, xác nhận thanh toán qua Webhook / đối soát nền 15 giây, tạo và cập nhật lịch sử Phiếu Labo (UC-08, 09, 16–20, 23, 27, 29, 32, 35–37, 39) | Đặt lịch (00), Khám (01), Điều trị & TT (02), B, D, E |

Lưu ý phân quyền động ([ALL-SCREENS-DYNAMIC-PERMISSIONS](ALL-SCREENS-DYNAMIC-PERMISSIONS.vi.md)): từ 19/11/2026, cả 4 thao tác thanh toán theo phiếu (thu tiền mặt, thu cọc, tạo QR PayOS, dùng cọc phân bổ) dùng chung quyền `finance.payments.create`, và theo dõi trạng thái Labo dùng `treatment.lab.track`. `Clinic Assistant` thực hiện các bước này khi được gán nhóm quyền có grant tương ứng (UC-06); nhân viên chưa gán nhóm giữ quyền mặc định (thu tiền / cọc / dùng cọc thuộc `Clinic Owner`, theo dõi Labo thuộc `Dentist` / `Clinic Owner`). Với `UC-19` (đặt buổi điều trị tiếp chuyển từ lane `Dentist` ở `02` sang `00`), mặc định `Dentist` thực hiện; `Clinic Assistant` thực hiện trên web khi được cấp `appointments.create` và `treatment.progress.manage`. Với `UC-17`, `UC-18` (đổi/hủy lịch chủ động hoặc đánh dấu `NoShow`), cả `Clinic Assistant` và `Dentist` (trong phạm vi lịch phân công) đều thực hiện được.

Không vẽ lane cho:

- **Bệnh nhân tại ghế**: tư vấn, đồng ý, nhận dặn dò không phải thao tác trên hệ thống; Dentist ghi các việc này.
- **Xưởng Labo**: đối tác ngoài, không có tài khoản. Thời gian xưởng làm vẽ bằng sự kiện chờ (tròn đôi ⏱) trong lane Clinic Assistant; chờ tích hợp xương Implant cũng là sự kiện chờ.
- **Clinic Owner**: không vẽ lane riêng vì không có bước bắt buộc riêng trong luồng khám–điều trị; khi chưa phân quyền động cho nhân viên, `Clinic Owner` trực tiếp thực hiện các bước `UC-39` / `UC-36`.
- **Sơ đồ A và C** là các quy trình con chuyên môn của `Dentist` (sub-process gọi từ ô `⊞ Perform Group A–E` của `02`), nên chỉ có lane `Dentist`; sơ đồ B có thêm lane `Hệ thống DCMS` cho phản hồi lưu tệp phim kiểm tra (`UC-29`); phần ghi việc đã làm, trừ kho và sinh khoản cần thu nằm tập trung ở `02`.

## Phân nhóm dịch vụ

Bao phủ đủ 49 dịch vụ của `DevelopmentTreatmentCatalogSeeder.cs` cộng dịch vụ Khám ban đầu (`IsInitialExamination`) có sẵn ở chi nhánh. Script dừng với lỗi nếu một dịch vụ trong seeder không thuộc nhóm nào, thuộc hai nhóm, hoặc nhóm có tên dịch vụ không có trong seeder.

| Nhóm | Số | Dịch vụ |
| --- | --- | --- |
| Tiếp nhận & Khám (`01`) | 4 (+ Khám) | Khám ban đầu; Chụp phim panorama, Chụp phim quanh chóp, Chụp CT Cone Beam; Tái khám |
| A. Phòng ngừa, nha chu và thẩm mỹ không xâm lấn | 8 | Cạo vôi răng, đánh bóng; Cạo vôi răng nhiều; Bôi fluor; Trám bít hố rãnh; Điều trị ê buốt răng; Nạo túi nha chu (≤ 5 mm); Tẩy trắng răng tại ghế; Tẩy trắng răng tại nhà |
| B. Phục hồi và nội nha | 12 | Trám GIC; Trám composite; Trám composite thẩm mỹ răng trước; Hàn cổ răng; Đóng khe thưa bằng composite; Mở tủy giảm đau; Điều trị tủy răng 1 chân / hàm nhỏ / hàm lớn; Chốt sợi, cùi giả; Trám răng sữa; Lấy tủy răng sữa và trám |
| C. Tiểu phẫu | 7 | Nhổ răng đơn giản; Nhổ răng khôn hàm trên độ 1–2; Nhổ răng khôn hàm dưới độ 1–2; Nhổ răng sữa; Cắt chỉ, tái khám sau nhổ; Rạch dẫn lưu áp xe lợi; Cắt lợi trùm, tạo hình lợi nhỏ |
| D. Phục hình và Implant | 15 | Mão sứ kim loại / Titanium / toàn sứ Zirconia / Emax; Cầu răng sứ kim loại; Inlay/Onlay sứ; Mặt dán sứ Veneer; Hàm tháo lắp nhựa / khung kim loại; Tháo mão, phục hình tạm; Lấy dấu, thử khung phục hình; Gắn phục hình, giao hàm; Cắm trụ Implant; Abutment Implant; Mão răng trên Implant |
| E. Chỉnh nha cơ bản | 3 | Niềng răng mắc cài kim loại (ca đơn giản); Tái khám siết niềng răng; Hàm duy trì sau niềng |

Mão, cầu, veneer… thuộc Nhóm D kể cả khi đi sau nội nha; Nhóm B kết thúc ở chốt sợi, cùi giả (riêng răng sữa lấy tủy và trám hoàn tất riêng, không đóng chốt sợi). Vòng làm lại (`Rework → Sent`) của Labo vẽ ở D. Chuỗi "điều trị tủy rồi bọc mão" là B nối D trên cùng phiếu.

## Luồng đặt lịch và quản lý lịch hẹn (`swimlane-00-dat-lich.drawio`)

1. **Tạo lịch hẹn (2 nguồn):**
   - Khám mới hoặc tái khám định kỳ: khách hàng (`Guest` hoặc `Patient`) tự đặt online cho bản thân / người thân (`UC-08`, dịch vụ Khám) hoặc lễ tân đặt tại quầy / xếp lịch vãng lai (`UC-16`, chỉ nhận dịch vụ `IsInitialExamination`).
   - Buổi điều trị tiếp theo (từ `swimlane-02-dieu-tri-thanh-toan`): nha sĩ hoặc lễ tân được phân quyền đặt lịch `FollowUp` (`UC-19`) gắn `APPOINTMENT.DossierId` (phiếu đang `Open`), giao diện gợi ý khung ngày trong khoảng `±4 ngày` quanh ngày dự kiến (hoặc quét 30 ngày nếu hạng mục chưa có ngày dự kiến), và bắt buộc tick **"Đã có sự đồng ý của bệnh nhân"**.
2. **Xác nhận & nhắc lịch:** Hệ thống kiểm tra lịch làm việc bác sĩ, ghế trống và thời lượng trong cùng giao dịch, lưu lịch `Confirmed`, giữ chỗ, ghi sự kiện outbox và lên kế hoạch nhắc lịch (JOB-01 / JOB-02). `Notification Service` chuyển phát thông báo xác nhận / cập nhật lịch và nhắc lịch trước 24 giờ, 2 giờ lên ứng dụng di động / cổng web bệnh nhân (`UC-07`) theo nhánh bất đồng bộ độc lập.
3. **Đổi / hủy trước giờ hẹn (3 nhánh):**
   - Khách tự thao tác (còn từ 12 giờ trở lên): tự đổi hoặc hủy trực tiếp trên web / app (`UC-09`).
   - Khách gửi hỗ trợ (còn dưới 12 giờ): gửi yêu cầu đổi / hủy (có thể rút yêu cầu khi đang `Pending`, `UC-09`); lễ tân xử lý 1 bước trong Hộp thư hỗ trợ (`UC-20`) để áp dụng đổi / hủy hoặc từ chối.
   - Phòng khám chủ động: nhân viên đổi giờ / bác sĩ / ghế (`UC-17`) hoặc hủy lịch có lý do (`UC-18`, `clinicInitiated = true`) ngay từ lịch hẹn hoặc hồ sơ bệnh nhân.
   - Hệ thống cập nhật giờ/ghế mới hoặc chuyển `Cancelled`, giải phóng ghế, hủy nhắc lịch cũ và phát thông báo cập nhật trạng thái (`JOB-01`).
4. **Đến giờ hẹn:**
   - Bệnh nhân đến: chuyển sang **`swimlane-01-kham-lam-sang.drawio`** để Check-in (`UC-23`).
   - Bệnh nhân không đến: nhân viên ghi nhận `NoShow` (`UC-18`). Nếu khung giờ hẹn chưa qua, lễ tân có thể xếp lịch vãng lai thay thế ngay trong khoảng trống (`UC-16`). Đồng thời tác vụ nền chạy mỗi giờ (JOB-04) tự tạo `CareTask` lỡ hẹn (`MissedAppointment`) để nhân viên gọi chăm sóc (`UC-26`): nếu bệnh nhân đồng ý hẹn lại thì đặt lịch mới (`UC-16` / `UC-19`), đóng `CareTask` và quay về bước xác nhận lịch qua Link Event `①`; nếu không hẹn lại thì đóng `CareTask`.

## Luồng tiếp nhận và khám lâm sàng (`swimlane-01-kham-lam-sang.drawio`)

1. **Check-in (`UC-23`, `UC-24`):** Bệnh nhân có lịch từ `swimlane-00-dat-lich` đến quầy; lễ tân đối chiếu (hoặc tạo hồ sơ bệnh nhân mới tại quầy nếu chưa có) và bấm **Xác nhận Check-in** (chọn mục đích Khám mới hoặc Điều trị tiếp). Hệ thống tạo `Visit` và đưa vào hàng chờ.
   - Nếu mục đích là **Điều trị tiếp** (phiếu đang `Open`): bỏ qua khám mới, chuyển thẳng sang **`swimlane-02-dieu-tri-thanh-toan.drawio`** mở phiếu đang làm.
2. **Khám (`UC-27`) & Cận lâm sàng (`UC-28`–`UC-30`):** Lý do, tiền sử / dị ứng / thuốc đang dùng (tùy chọn, hiện ở dải cảnh báo y khoa), sơ đồ răng 2D/3D, chẩn đoán. Nếu cần cận lâm sàng: thêm chỉ định & tải tệp ảnh (`UC-28`, `UC-29`) → với phim X-quang, `AI Service` chạy phát hiện vùng nghi ngờ sâu răng kèm độ tự tin (`UC-30`) để gợi ý ngay trong màn đọc kết quả → bác sĩ đọc phim và tự quyết định chẩn đoán cuối cùng.
3. **Hoàn tất khám một bước (`UC-27`, `UC-38`):** Bác sĩ có thể kê đơn thuốc (`UC-38`) ngay từ phiếu khám nếu cần. Khi bấm hoàn tất, còn chỉ định chưa đọc kết quả thì bị chặn (MSG56); đủ điều kiện thì `Visit` và lịch hẹn chuyển `Completed`.
4. **Hướng xử trí (`Disposition`) & thu phí khám / chụp phim:**
   - **Có điều trị (`ProceedToTreatment`) hoặc có phát sinh phí khám / chụp X-quang:** chuyển sang **`swimlane-02-dieu-tri-thanh-toan.drawio`**. Trong code DCMS hiện tại (sau đợt gộp tài chính ngày 13/11/2026), mọi khoản thu kể cả dịch vụ `Khám` hay `Chụp phim...` đều lập qua `TreatmentDossier` và thu bằng `UC-39`.
   - **Không điều trị & không thu phí khám:**
     - `ConsultationOnly` Chỉ tư vấn và `DeferredDecision` Hoãn quyết định: kết thúc lượt.
     - `FollowUp` Hẹn tái khám (bắt buộc ghi nhu cầu quay lại): chuyển sang `swimlane-00-dat-lich` đặt lịch thường `Standard` (dịch vụ Khám).
     - `Referral` Chuyển khám (bắt buộc ghi nơi / lý do): kết thúc lượt cho ca ngoài phạm vi (răng khôn độ 3, cần ghép xương lớn, lệch khớp cắn nặng…). Hệ thống không gửi hồ sơ liên viện.

## Luồng phiếu dịch vụ, điều trị và thanh toán (`swimlane-02-dieu-tri-thanh-toan.drawio`)

1. **Lập Phiếu (`UC-31`) & Thu cọc (`UC-39`):** Nhận chuyển tiếp từ `swimlane-01-kham-lam-sang` (từ `ProceedToTreatment` hoặc tạo phiếu nhanh `/dossiers/quick` cho ca chỉ thu phí khám / chụp phim), áp kế hoạch mẫu (`from-item-plan`) nếu cần, xếp thứ tự hạng mục, báo giá; thu cọc bằng tiền mặt hoặc QR PayOS nếu có thỏa thuận (ghi vào **Tiền nhận trước**, chưa tính doanh thu dịch vụ).
   - Nếu hẹn buổi khác mới bắt đầu làm: chuyển sang `swimlane-00-dat-lich` đặt lịch buổi đầu (`FollowUp` gắn phiếu).
   - Nếu **chỉ thu phí khám / chụp X-quang** (không làm thủ thuật A–E): đi thẳng tới bước ghi nhận dịch vụ đã thực hiện để tính phí và thu tiền (`UC-39`).
2. **Vòng lặp thực hiện hạng mục A–E:** Bác sĩ chọn hạng mục đến lượt (gồm cả ca *Điều trị tiếp* từ `01`) và **tự kiểm tiền đề** (hệ thống chỉ lưu thứ tự và ngày dự kiến, không tự chặn), rồi thực hiện theo sơ đồ nhóm A–E (kê đơn thuốc `UC-38` và lập đơn Labo `UC-35` nằm ngay trong bước chuyên môn của các nhóm B, C, D, E):
   - Nếu **chưa thực hiện thủ thuật** (hoãn tiểu phẫu vì lý do an toàn hoặc cần làm hạng mục tiền đề trước): bỏ qua ghi việc, trừ kho và thu tiền; đi thẳng tới xử lý kết quả.
   - Nếu **có thực hiện thủ thuật (hoặc ghi phí khám / chụp phim)**: ghi việc đã làm (lưu trực tiếp vào `CLINICAL_ACTIVITY`, trạng thái `Posted`), hệ thống tự trừ kho vật tư (`UC-37`) và sinh khoản cần thu theo đơn giá thỏa thuận; nhân viên thu tiền mặt, phân bổ tiền cọc, tạo mã QR PayOS (`UC-39`, xác nhận qua Webhook PayOS hoặc tác vụ nền đối soát mỗi 15 giây), hoặc giữ công nợ thu tiếp ở buổi sau — bắt buộc ưu tiên thu tối thiểu 30% phí Labo trước.
3. **Kết quả hạng mục:**
   - Chuyển hướng hoặc thất bại: sửa trực tiếp hạng mục trên phiếu (`SheetItemEdited` / `SheetItemDeleted` / `PlanCommitted`), nối vòng lại chọn hạng mục qua Link Event `①`.
   - Còn hạng mục hoặc còn buổi trên phiếu `Open`: chuyển sang `swimlane-00-dat-lich` đặt lịch `FollowUp` gắn `DossierId`.
   - Hết hạng mục (hoặc chỉ thu phí khám / chụp phim trong ngày): đóng phiếu (`UC-33`, phiếu đã đóng vẫn thu được công nợ còn lại nếu có). Nhân viên tạo tay `CareTask` nhắc khám định kỳ 3–6 tháng (`UC-26`) nếu cần; đến kỳ đặt lịch thường dịch vụ Khám ở `swimlane-00-dat-lich`.

**Đau cấp** (viêm tủy, áp xe): không có loại phiếu cấp cứu. Khám như thường ở `01`, hướng xử trí Tiếp tục điều trị sang `02`, lập phiếu và áp mẫu "Đau cấp: viêm tủy hoặc áp xe", làm ngay trong ngày (mở tủy ở B hoặc rạch áp xe ở C), kê đơn, thu tiền, hẹn 24–48 giờ qua `swimlane-00-dat-lich`.

## Sơ đồ nhóm (A–E)

Mỗi sơ đồ bắt đầu từ "Hạng mục đến lượt trên phiếu" và kết thúc bằng một trong các sự kiện, đều quay về `swimlane-02-dieu-tri-thanh-toan` để ghi việc, thu tiền và xử lý bước tiếp theo:

| Ký hiệu | Ý nghĩa | Luồng chung xử lý |
| --- | --- | --- |
| ✔ Hoàn thành | Hạng mục xong | Ghi việc đã làm, thu tiền; còn hạng mục thì đặt buổi tiếp ở `swimlane-00`, hết thì đóng phiếu |
| ⏭ Còn buổi | Hạng mục làm tiếp ở buổi sau (hoặc hoãn) | Nếu đã làm thì ghi & thu tiền rồi đặt lịch `FollowUp`; nếu hoãn chưa làm thì đặt lịch lại trực tiếp ở `swimlane-00` |
| ⇄ Chuyển hướng | Cần hạng mục khác trước hoặc thay thế | Nếu chưa làm tiền đề thì quay lại chọn tiền đề; nếu đang làm phải đổi thì ghi việc tạm, thu tiền (nếu có) rồi sửa phiếu |
| ✖ Thất bại | Không đạt, phải đổi phương án | Ghi kết quả, thu tiền (nếu có), sửa phiếu thay hạng mục |

Các điểm nối giữa nhóm:

| Tình huống | Vẽ ở |
| --- | --- |
| Đang trám thì lộ tủy → nội nha | B: ⇄ thêm hạng mục nội nha |
| Chữa tủy thất bại → nhổ | B: ✖ thay bằng nhổ răng (C) |
| Chữa tủy xong, răng mất nhiều mô → mão | B: chốt sợi, cùi giả, ✔ rồi D |
| Nhổ xong, lành thương 4–8 tuần → phục hình | C: ✔ rồi D |
| Tẩy trắng cần cạo vôi, trám trước | A: ⇄ làm tiền đề trước |
| Niềng cần cạo vôi (A), trám (B), nhổ theo chỉ định (C) | E: ⇄ làm tiền đề trước |
| Implant cần cạo vôi / nha chu ổn trước | D: bước kiểm tiền đề |

## Hệ thống làm gì và không làm gì

Hệ thống tự làm (lane Hệ thống DCMS, ngay sau bước của actor kích hoạt): kiểm tra lịch làm việc / ghế trống và lên lịch nhắc 24h / 2h khi đặt lịch, cập nhật lịch và giải phóng ghế khi đổi/hủy, tạo `CareTask` lỡ hẹn bằng tác vụ nền mỗi giờ sau khi ghi `NoShow`, tạo lượt khám khi check-in, chuyển trạng thái lượt / lịch hẹn khi hoàn tất khám, lưu tệp phim kiểm tra và tự đánh dấu đã xem (`UC-29`), trừ vật tư và sinh khoản cần thu khi ghi việc đã làm, xác nhận chuyển khoản QR PayOS (Webhook / đối soát nền 15 giây), tạo Phiếu Labo `NotSent` kèm bảo hành (`Spec.Warranty`) và tính quá hạn, cập nhật trạng thái Phiếu Labo cùng lịch sử (`NotSent → Sent → Received → Delivered`; `Rework` bắt buộc chuyển lại `Sent` trước khi `Received`).

Hệ thống **không**: tự chặn theo hạng mục tiền đề; chặn thủ thuật khi chưa ký cam kết (phiếu đồng ý điều trị được in từ phiếu điều trị theo [TREATMENT-CONSENT-FORM.vi.md](TREATMENT-CONSENT-FORM.vi.md), bản ký tải lên với loại ConsentForm; hệ thống không lưu hay kiểm tra việc đã ký); bắt nhập tiền sử / bệnh nền; bắt chụp phim theo từng bước; tự sinh nhắc tái khám định kỳ; có trạng thái hủy / chuyển hướng riêng cho hạng mục (dùng sửa phiếu). Các quyết định này nằm ở lane Dentist.

Bảo hành ghi trên Phiếu Labo lúc lập / sửa phiếu (`UC-35`, `Spec.Warranty`); hạng mục kế hoạch không còn cột bảo hành. Với hạng mục nhiều buổi lặp lại (nội nha nhiều buổi, 18–24 lần siết niềng), mỗi buổi bổ sung được ghi bằng dòng việc đã làm mới hoặc sao chép dòng kế hoạch trên phiếu.
