# Rà soát Report 3 (SRS) so với mã nguồn

Ngày rà: **27/11/2026**, nhánh `vinh`. Tài liệu: [Report-3_Software Requirement Specification.docx](https://docs.google.com/document/d/1GiVogyTiD7xJHiAuGkAtHpAIJkg0Pxb5/edit). Chưa sửa gì trên tài liệu và mã nguồn.

## Phạm vi kiểm tra

- Đã đọc toàn bộ phần chữ của tài liệu.
- Chưa xem hình, sơ đồ và các liên kết draw.io.
- Đối chiếu bằng cách đọc mã, chưa chạy ứng dụng.
- Bảng System Messages được so tự động. Các phần khác kiểm theo điểm: **mục không được nêu dưới đây chưa chắc đã đúng**, nhất là bảng trường của chương III, mục III.5 (mobile) và các chỉ tiêu hiệu năng.

## Kết luận

Tài liệu **chưa khớp**. Các mục 3.3, 4.1, 4.4, 5.1 và mục lục vẫn là bản thiết kế cũ (mục A). Chương II, III và phụ lục đã theo hệ thống hiện tại ở nhiều điểm, nhưng còn các chỗ sai và thiếu ở mục B và C.

## A. Phần cũ, nên viết lại cả mục

| Mục | Vấn đề | Cách sửa |
| --- | --- | --- |
| Mục lục | Còn BILL, PAYMENT, Follow-up Instruction, cấp phát/tồn kho thuốc, chatbot, VnPay/SePay, backup | Chuột phải mục lục → cập nhật trường |
| Change Log, 2. Main Business Flow | Change log ghi có luồng thanh toán và AI, thân bài chỉ có luồng 2.1 và 2.2 | Bổ sung hai luồng, hoặc sửa change log. Luồng 2.2 nên thay bằng các sơ đồ `docs/architecture/diagrams/flow-00` đến `flow-05` |
| 3.3 Data Business Rules | Có luật cấp phát thuốc và biến động tồn kho thuốc; hệ thống không có | Xóa hai dòng thuốc |
| 4.1 Actors | Trợ lý thu tiền, cấp phát và quản lý kho thuốc; bác sĩ ra "follow-up instructions"; chatbot AI/LLM; X-ray/PACS; cổng thanh toán hoàn tiền; chủ phòng khám quản lý kho thuốc | Thu tiền: chỉ Clinic Owner. AI chỉ phát hiện sâu răng trên phim X-quang. Không có PACS, hoàn tiền, kho thuốc, chatbot |
| 4.4 Permission Matrix | Bản cũ: trợ lý "Full" thu tiền, cấp phát, kho thuốc; còn dòng chatbot, follow-up; còn ghi chú nháp "suggested interpretations (confirm against…)". Thiếu labo, vật tư, thiết lập, chi nhánh | Lập lại theo bảng ở mục B7 và quyền trong mã |
| 5.1 Screen List | "30- or 60-minute slot"; có Follow-up Instruction/Queue, Notification Preferences, Failure Queue, Chatbot, các màn kho thuốc và cấp phát, Patient Bill, My Invoices. Thiếu labo, vật tư, thống kê, thiết lập, phân quyền, chi nhánh & ghế, cài đặt lịch, mẫu kế hoạch điều trị | Lập lại theo route trong `web/src/app/App.tsx` và `mobile/src/app` |

## B. Nội dung sai so với mã

### B1. Đặt lịch, vắng hẹn, tái khám

| Mục | Tài liệu ghi | Hệ thống thực tế | Câu thay thế đề xuất |
| --- | --- | --- | --- |
| UC-07 (bảng 4.2) | "the web app has no notification screen" | Cổng khách web có chuông thông báo | "Receive in-app notifications on the web portal and mobile app, and push notifications on mobile." |
| UC-08 | Không có giới hạn một lịch đang mở | Chặn bằng MSG118 | Thêm exception: "The person already has an open self-booked appointment that is not yet checked in: DCMS displays MSG118 and creates nothing." |
| UC-09 postcondition | "linked follow-up stays linked and Booked" | Không còn chỉ định tái khám | "A follow-up appointment keeps its link to the treatment sheet." |
| UC-18 bước 5, GBR-032 | Tạo việc gọi lại ngay; chỉ cho bệnh nhân đã có hồ sơ | Tạo sau khi hết ngày ghi vắng; không loại lịch chưa gắn hồ sơ | "Once both the appointment day and the day the no-show was recorded are over, DCMS creates one Missed appointment care task." |
| UC-18 A2 | Chỉ định chuyển "Needs booking" | Đã bỏ chỉ định tái khám | "A cancelled or missed follow-up makes the next plan item of the sheet available for booking again." |
| UC-18, GBR | Thiếu hoàn tác vắng hẹn và đổi lịch đã lỡ | Có cả hai | "Staff can undo a No-show on the day it was recorded (MSG119) if the time is still free (MSG120) and the treatment sheet was not deleted (MSG121). A missed appointment can also be moved to a new time; the person must not have another open booking (MSG118)." |
| UC-19 | Dùng follow-up instruction, trạng thái Booked của chỉ định | Gợi ý lấy hạng mục chưa làm gần nhất của phiếu điều trị đang mở; cần xác nhận bệnh nhân đồng ý (MSG65). Đặt trễ hơn kế hoạch thì đề xuất dời các hạng mục sau | Preconditions: "The patient has an open treatment sheet with a pending plan item." Flow: "DCMS suggests the nearest pending item; the user confirms the patient's consent and a free slot; DCMS may propose new planned dates for later items." Bỏ bước 6 và E1 |
| GBR-013 | "A dentist (and assistant)…" | Lịch hẹn không gắn trợ lý | Bỏ "(and assistant)" |

### B2. Lịch làm việc

| Mục | Tài liệu ghi | Thực tế | Sửa |
| --- | --- | --- | --- |
| UC-21, GBR-012, III.3.1 | "blocked time", chú giải "Nghỉ / block" | Chỉ còn giờ làm và giờ nghỉ; màn lịch hẹn không còn chú giải | Bỏ "blocked time" và dòng Legend |
| GBR-034 | Bước 15 phút | Bước **30 phút**, mỗi ngày một chi nhánh | "Work periods and breaks use 30-minute steps; each day belongs to one branch." |
| GBR-035, UC-21 | Ngoại lệ chỉ đổi một ngày | Nhập được nghỉ nhiều ngày, tối đa 31 ngày liên tiếp | "Leave can be entered for up to 31 consecutive days; each day is saved as an exception with a reason." |
| UC-21 exceptions | Thiếu giới hạn ghế | Công bố ca vượt số ghế bị chặn | Thêm: "More dentists than active chairs at the same time: DCMS displays MSG117." |
| III.3.2 | Thiếu trường | Có "Đến ngày (nghỉ nhiều ngày)", "Lý do ngoại lệ", chọn chi nhánh theo từng ngày | Bổ sung vào bảng trường |

### B3. Khám và cận lâm sàng

| Mục | Tài liệu ghi | Thực tế | Sửa |
| --- | --- | --- | --- |
| GBR-046, UC-28 postcondition 2 | Chỉ chỉ định cần cho chẩn đoán mới chặn kết thúc lượt | **Mọi** chỉ định chưa đọc hoặc chưa hủy đều chặn kết thúc; chỉ định cần cho chẩn đoán chặn bước hoàn tất phiếu khám | "Confirming the examination requires every investigation needed for the diagnosis to be reviewed or cancelled. Ending the visit requires every investigation of the visit to be reviewed or cancelled." |

### B4. Phiếu điều trị, labo, thu tiền

| Mục | Tài liệu ghi | Thực tế | Sửa |
| --- | --- | --- | --- |
| UC-33, GBR-054, GBR-055 | Người dùng chọn 1 trong 3 kết quả đóng phiếu, nhập lý do, xem lịch sử | API có đủ 3 kết quả, nhưng web chỉ có "Hoàn tất" (đúng thỏa thuận), "Chưa xong" (mở lại), "Hủy phiếu", "Xóa phiếu"; lý do mở lại và hủy được điền tự động; không có màn lịch sử | Sửa tài liệu theo giao diện, hoặc bổ sung giao diện (cần nhóm quyết định) |
| III.3.9 | Trạng thái "Chưa xong, Hoàn tất, Đã ngừng" | Menu có thêm "Hủy phiếu" | Bổ sung |
| III.3.14 | Có "Nhật ký trạng thái" | Đã bỏ khỏi giao diện (dữ liệu vẫn lưu) | Xóa hai dòng cuối bảng |
| UC-39 | Primary actor "Assistant" | Chỉ Clinic Owner | Đổi ở cả bảng 4.2 và đặc tả |

### B5. Chăm sóc khách hàng và tác vụ nền

| Mục | Tài liệu ghi | Thực tế | Sửa |
| --- | --- | --- | --- |
| III.4.5 | Bộ lọc "Loại chăm sóc" | Đã bỏ bộ lọc (cột vẫn còn) | Xóa dòng bộ lọc |
| 5.3 job 4, III.6.4 (JOB-04) | Chạy mỗi giờ, đọc sự kiện theo lô 500, bỏ qua lịch không có hồ sơ | Chạy mỗi giờ và ngay sau 0 giờ; lấy lịch No-show của các ngày trước, không ghi nhận trong hôm nay, chưa có việc | "Runs hourly and just after midnight (Vietnam time). Creates one Missed appointment task for each No-show appointment of an earlier day that was not recorded as no-show today and has no such task. Undoing or moving the appointment cancels the task." |

### B6. Thông báo hệ thống

- Bảng V.2 khớp nội dung mã cho MSG01–MSG116 (MSG21 chỉ khác cách viết tham số thời lượng).
- **Thiếu MSG117–MSG121**:

| Mã | Nội dung |
| --- | --- |
| MSG117 | Không đủ ghế để đăng ký khung giờ này. Vui lòng chọn khung giờ khác hoặc liên hệ quản lý phòng khám. |
| MSG118 | Người này đã có một lịch hẹn chưa được tiếp nhận. Vui lòng hủy lịch cũ hoặc đợi đến khi lịch đó được tiếp nhận trước khi đặt lịch mới. |
| MSG119 | Chỉ hoàn tác được trong ngày đã ghi nhận khách không tới. |
| MSG120 | Khung giờ này đã được đặt cho lịch khác nên không thể hoàn tác. |
| MSG121 | Phiếu điều trị của lịch này đã bị xóa do khách bỏ cọc nên không thể mở lại lịch. Vui lòng đặt lịch mới. |

- Chương III ghi **MSG111** cho lỗi "dữ liệu đã bị người khác sửa" (III.2.6 người thân, III.2.8 đổi lịch, III.3.13 bảng và hộp thoại kế hoạch). Mã dùng **MSG41**; MSG111 là "Phiếu còn QR chuyển khoản chưa đối soát". Đổi sang MSG41; ở III.2.8 đổi "MSG111 or MSG31" thành "MSG41 or MSG26".

### B7. Vai trò (theo quyền trong mã)

| Chức năng | Vai trò đúng | Tài liệu đang ghi sai ở |
| --- | --- | --- |
| Lập, sửa, theo dõi phiếu labo | Dentist, Clinic Owner (trợ lý không được cấp) | UC-35 bảng 4.2; UC-36; GBR-059 |
| Ghi vật liệu đã dùng | Dentist, Clinic Owner | UC-37, GBR-060 (có Clinic Assistant) |
| Nhập hàng, tồn kho | Clinic Owner, Admin, Dentist (trợ lý không được cấp) | UC-42, GBR-071 |
| Danh mục vật tư, nhà cung cấp, labo | Clinic Owner, Admin, Dentist | UC-41 |
| Thiết lập chung | Clinic Owner, Admin | UC-44 (actor "Admin", precondition "Clinic Owner") |
| Thu tiền, thống kê tài chính | Clinic Owner | UC-39 |

Riêng hủy phiếu điều trị: người có quyền `treatment.dossiers.update` cũng làm được.

### B8. Mô hình dữ liệu và yêu cầu phi chức năng

| Mục | Vấn đề | Sửa |
| --- | --- | --- |
| 3.2 | Không có thực thể phiếu khám, chỉ định cận lâm sàng, ghế điều trị, giao dịch thu tiền, yêu cầu hỗ trợ | Bổ sung (giao dịch thu tiền đang lưu trong bảng nhật ký `AUDIT_LOG`) |
| 3.2.13 Clinical_document | "safety check" | Đã bỏ quét virus; tệp mới sẵn sàng ngay sau kiểm tra loại và dung lượng |
| 3.2.19 Clinical_activity | Thiếu trạng thái phí | Bổ sung `NeedsAdjustment` |
| IV.2.3 Account lockout | Khóa tạm sau nhiều lần đăng nhập sai | **Chưa làm**: không đếm lần sai; chỉ Admin khóa thủ công. Xóa yêu cầu hoặc bổ sung chức năng. Tham chiếu "TDS §4" cũng cần kiểm tra |
| IV.2.3 Account recovery | Mã hết hạn sau 5 phút | Cấu hình Development là 5 phút; mặc định trong mã là 15 phút và API production trong compose không đặt lại. Đặt cấu hình 5 phút hoặc sửa tài liệu (chưa kiểm tra `.env` trên máy chủ) |

## C. Thiếu màn hình trong chương III

- Web nhân viên: chi tiết lịch hẹn, quản lý tài khoản, chi nhánh & ghế, thiết lập chung, các danh mục, lịch sử thiết lập.
- Mobile nhân viên: hộp thư hỗ trợ và chi tiết yêu cầu (5.28 chỉ nhắc menu).

## D. Lỗi trình bày

| Mục | Lỗi |
| --- | --- |
| III.3.1 | Còn ghi chú nháp ", when owner account" |
| III.3.3 | "Wwjen owner account" |
| III.3.5, III.3.6 | Trùng tiêu đề "Examination" |
| III.3.17, 3.19–3.22 | Tiêu đề tiếng Việt trong tài liệu tiếng Anh |
| III.2.2, 2.3, 2.8 | Nên đổi thành "Online booking form", "Booker and examinee information", "Appointment details" |
| III.2.5 | Lặp "Link Xem kết quả khám" |
| III.3.6, 3.8, 3.9, 3.17 | Câu cụt: "Opens the reception", "End", "delete dialog", "Opens the dialog edit mode" |
| III.3.9 | Hai nút sửa/xóa dòng để trống tên `""` |
| III.4.4 | Dấu ngoặc kép sai ở tab "Chờ staff" |
| Bình luận | Hai luồng bình luận "Đã sửa" còn mở |

## E. Lỗi trong mã (không phải lỗi tài liệu)

Lượt đến mục đích **"Điều trị tiếp"** không bắt đầu và kết thúc được (MSG73 nhắc tới "buổi điều trị" không còn tồn tại). GBR-044 và UC-23, UC-27 chỉ nên chốt sau khi sửa. Chi tiết: [phạm vi dịch vụ và quy trình](SERVICE-SCOPE-AND-FLOWS.vi.md).

## Thứ tự nên sửa

1. Mục A (hội đồng dễ phát hiện nhất).
2. B1, B4, B7: đúng các luồng thường được hỏi.
3. Quyết định hai điểm: UC-33 sửa tài liệu hay sửa giao diện; khóa đăng nhập sai bỏ hay làm.
4. Các mục còn lại, rồi cập nhật mục lục.
