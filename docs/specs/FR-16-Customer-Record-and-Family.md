# III. Functional Requirements

## 16. Customer: Medical Record and Family Members

Wireframes: https://www.figma.com/design/pqJcfUUOdMXZvXmx0gnxHi (frames "16.1" to "16.4"; the screen and the drawer of 16.2 are frames "16.2" and "16.3", the window 16.3 is frame "16.4").

### 16.1 Medical Record

This screen (`/customer/treatment-records`, navigation item "Hồ sơ điều trị", title "Hồ sơ bệnh án") allows the customer to see their own medical record that the clinic has linked to the account: basic information, examinations, treatment and payments, images and prescriptions. Everything is read-only.

When the account is not yet linked to a patient record the screen shows "Hãy xác minh liên kết hồ sơ để xem bệnh án." with a link "Đến trang Liên kết hồ sơ". A loading spinner ("Đang tải hồ sơ…") is shown until the data is loaded; on error the message is shown with the button "Thử lại". Dates are shown as dd/mm/yyyy (Vietnam time). Layout updated on 29/11/2026; it adapts to phone width.

| Field Name | Description |
|---|---|
| **Header banner** | |
| Initials, Họ tên, Mã bệnh nhân | Read-only. Phone and birth date are added when known. |
| Tiles "Lượt khám", "Đợt điều trị", "Hình ảnh", "Đơn thuốc" | Number of items of each section. Selecting a tile opens its tab. |
| **Tab "Thông tin cơ bản"** | |
| Card "Thông tin cá nhân" | Read-only. Mã bệnh nhân, Họ tên, Ngày sinh, Giới tính (Nam, Nữ, Khác), Số điện thoại, Địa chỉ. "—" when empty. |
| Card "Người giám hộ" | Read-only. Họ tên, Quan hệ, Số điện thoại. Empty: "Chưa khai báo người giám hộ." |
| **Tab "Khám"** | |
| Visit list | Read-only. One card for each visit: date, branch, a status tag in Vietnamese, "Bác sĩ [name]", and "Chẩn đoán: …" when there is one. Empty: "Chưa có lượt khám". |
| Button "Xem kết quả khám" / "Ẩn kết quả khám" | Shows or hides the result under the visit: "Lời dặn của bác sĩ", Triệu chứng, Chẩn đoán, Kết luận (only when it differs from the diagnoses), Hướng xử trí, Tái khám, Chuyển khám; "Kết quả tại răng / vùng" ("Răng n" or the region, diagnoses · condition, tooth surfaces) and "Cận lâm sàng" (name, result or state, interpretation). Empty fields other than Chẩn đoán are not shown. |
| **Tab "Điều trị & Thanh toán"** | |
| Card of a treatment sheet | Title is the diagnosis, then "[code] · Bắt đầu dd/mm/yyyy", a tag "Đang điều trị", "Đã hủy" or "Đã kết thúc", and a progress bar "Đã hoàn thành x/y hạng mục". A sheet is listed when it has planned items or the patient has paid on it; a sheet removed after a forfeited deposit is not listed. Empty: "Chưa có hồ sơ điều trị đã xác nhận". |
| Hạng mục bác sĩ đã làm | Read-only. Date, service name · region, "Số lượng: …", and "Kết quả: …". Empty: "Chưa có hạng mục đã ghi nhận". |
| Kế hoạch đã đồng ý | Read-only. Service name · region, "Số lượng: …", with a tag "Đã hoàn thành" or "Chưa hoàn thành". Empty: "Chưa có hạng mục đã đồng ý". |
| Thanh toán đã ghi | Read-only. Date, method (Tiền mặt or Chuyển khoản, preceded by "Tiền cọc" for a deposit), amount in đ, and two totals: "Đã thanh toán" (money used for services and lab fees: direct payments plus the deposit already applied or taken for lab fees) and "Tiền cọc còn lại" (the deposit not used yet; shown only when above zero, in another colour, and never counted in "Đã thanh toán"). Lists the money received from the patient: payments and deposits recorded in cash, and PayOS transfers once confirmed (an unpaid QR is not listed; a deposit later applied to services is not counted again). Empty: "Chưa có khoản thanh toán trên phiếu điều trị". |
| **Tab "Hình ảnh"** | |
| Image grid | Read-only. File name, document type, date, with the button "Xem ảnh" that opens the image in a window. Only images that the clinic has published are shown. Empty: "Chưa có hình ảnh đã công bố". Error "Không mở được hình ảnh." |
| **Tab "Đơn thuốc"** | |
| Prescription list | Read-only. Date, "Bác sĩ [name]", the diagnosis, each medicine (name, instructions, quantity unit) and the link "Xem đơn thuốc" to the prescription screen. Empty: "Chưa có đơn thuốc". |

### 16.2 My Family Members

This screen (`/customer/family-members`, navigation item "Người thân của tôi") allows the customer to keep a list of family members and to book or see the record for them.

The drawer ("Thêm người thân" or "Sửa người thân") allows the customer to enter the information of a family member. The browser asks "Bỏ các thay đổi chưa lưu?" when the drawer is closed with unsaved changes.

| Field Name | Description |
|---|---|
| **Header** | |
| Button "Thêm người thân" | Opens the drawer below. |
| **Search** | |
| Tìm theo họ tên | Text, up to 100 characters, clearable. The search runs when the user presses Enter or clicks "Tìm kiếm". |
| Alert (error) | Read-only. The error message, with the button "Thử lại". |
| **Table** (cards on a phone) | |
| Họ tên | Read-only. |
| Quan hệ | Read-only. Bố, Mẹ, Vợ/Chồng, Con, Anh/Chị/Em, Ông/Bà or Khác. |
| Ngày sinh | Read-only. dd/mm/yyyy or "Chưa cung cấp". |
| Giới tính | Read-only. "Chưa cung cấp" when empty. |
| Số điện thoại liên hệ | Read-only. "Chưa cung cấp" when empty. |
| Link "Đặt lịch" | Opens the booking wizard (2.3) with this family member already chosen. |
| Button "Xem hồ sơ" | Opens the window 16.3. |
| Button "Sửa" | Opens the drawer below with the member. |
| Button "Xóa" | Asks "Bạn có muốn xóa người thân này khỏi danh sách không?" (Đồng ý / Không đồng ý). Sending again after an error does not delete twice. |
| Empty | "Chưa có người thân phù hợp. Bạn có thể thêm người thân mới." ("Chưa tải được danh sách." when loading failed). |
| Paging | 20 members per page. |
| **Drawer "Thêm người thân" / "Sửa người thân"** | |
| Alert (error) | Read-only. The error message. |
| Xem phiên bản mới | Button, shown when the member was changed elsewhere (MSG111). Shows "Thông tin mới nhất" (Họ tên, Quan hệ, Ngày sinh, Giới tính, Số điện thoại liên hệ) with the buttons "Dùng thông tin mới" and "Giữ bản nhập để lưu lại". |
| Họ tên | Required, up to 100 characters. Messages "Nhập họ tên người thân." and "Họ tên tối đa 100 ký tự." |
| Quan hệ | Required select, placeholder "Chọn quan hệ". Message "Chọn quan hệ." |
| Ngày sinh (không bắt buộc) | Date, cannot be after today. Message "Ngày sinh không hợp lệ hoặc sau ngày hiện tại." |
| Giới tính | Required select, placeholder "Chọn giới tính". Message "Chọn giới tính." |
| Số điện thoại liên hệ | Required, 10 digits of a Vietnamese mobile number, placeholder "Ví dụ: 0912345678". Messages "Nhập số điện thoại liên hệ." and "Nhập số di động Việt Nam gồm 10 chữ số." |
| Buttons "Hủy", "Lưu" | Close the drawer, or save. |

### 16.3 Family Member Record

This window ("Hồ sơ của [name]") opens from "Xem hồ sơ". It allows the customer to see the appointments booked for the family member and, when the clinic has granted access, the record of that person, shown in the same layout as the customer's own record (16.1), payments included. The family member does not need a DCMS account. The window checks the access status when it gets the focus and every 15 seconds; the record content is loaded when the window opens and again with "Tải lại trạng thái". Layout updated on 29/11/2026; it adapts to phone width.

| Field Name | Description |
|---|---|
| **Header banner** | |
| Initials, name | Read-only. Without a granted access the relationship and "Sinh ngày dd/mm/yyyy" are added when known; with access, "Mã bệnh nhân", the phone and the birth date. |
| Tiles "Lượt khám", "Đợt điều trị", "Hình ảnh", "Đơn thuốc" | Only with access, one for each granted scope: the number of items. Selecting a tile opens its tab. |
| **Access status** | |
| Tag | Read-only. Chưa có hồ sơ liên kết, Chờ phòng khám xác minh, Đã được cấp quyền, Bị từ chối, Đã thu hồi, Đã rút yêu cầu or Đã hết hạn. |
| Quan hệ, Chi nhánh, "Có hiệu lực đến …" | Read-only, only with access. When the access expires, the content is hidden and the status is loaded again. |
| Tải lại trạng thái | Button. Loads the status and the record content again. |
| **Notices** | |
| Notice "Người thân không cần tài khoản DCMS" | Shown while no access is granted: the record is shown by default after the clinic has received the right family member from an appointment booked by the customer. With no request yet it adds "Nếu đã có hồ sơ từ trước, bạn có thể yêu cầu phòng khám liên kết bên dưới." |
| Alert (error) | Read-only. The error message, with the button "Thử lại". |
| Clinic note | Read-only. The public note of the clinic, when there is one; not shown once the access is granted. |
| Notice (pending request) | "Yêu cầu đã gửi. Khi người thân đến khám, vui lòng phối hợp với phòng khám để đối chiếu danh tính và xác nhận phạm vi chia sẻ." |
| Liên kết hồ sơ đã có tại phòng khám | A collapsible block, shown only when a request can be sent. |
| Mã hồ sơ người thân (nếu biết) | Text, up to 40 characters. |
| Thông tin giúp phòng khám đối chiếu | Text, up to 1,000 characters, with a counter. |
| Yêu cầu quyền xem hồ sơ | Button. Sends the request. |
| **Tabs** | |
| Thông tin cơ bản | Only with access; opened first. The cards "Thông tin cá nhân" and "Người giám hộ" as in 16.1. |
| Khám | Only when the scope "Lịch sử khám" is granted. The same visit cards and results as the tab "Khám" of 16.1, for the granted branch. |
| Điều trị & Thanh toán | Only when the scope "Điều trị & Thanh toán" is granted. The same as the tab of 16.1, for the granted branch: progress, items done, agreed plan, payments recorded, "Đã thanh toán" and "Tiền cọc còn lại". Item prices are not shown. |
| Hình ảnh | Only when the scope "Ảnh và tài liệu" is granted. One card for each image with the button "Xem ảnh". Other files (for example PDF) are listed under "Tài liệu khác" with file name, type, date, size in KB and the button "Tải tài liệu". Error "Không thể tải tài liệu. Quyền truy cập có thể đã thay đổi, vui lòng tải lại." |
| Đơn thuốc | Only when the scope "Đơn thuốc" is granted. Per prescription: date, "Bác sĩ [name]", the diagnosis, each medicine (name with strength, instructions, quantity unit) and "Lời dặn" when there is one. No link to the prescription screen. |
| Lịch đặt hộ | Always shown (the only tab without access). One card for each appointment: date, time, status tag (Đã đặt, Đã đến khám, Chờ khám, Đang khám, Đã hoàn thành, Đã hủy, Không đến), dentist, branch and the code (a link to Appointment Detail). 10 per page. Empty: "Chưa có lịch đặt hộ được liên kết với người thân này." |
| Empty (record tabs) | The same messages as in 16.1. |
| **Footer** | |
| Rút yêu cầu | Button (red text), shown only for a pending request. Asks "Rút yêu cầu xác minh?" (Xác nhận / Hủy). Since 29/11/2026 the web has no button to end a granted access; the clinic revokes it. The mobile app follows the same rule. |
| Button "Đóng" | Closes the window. |
