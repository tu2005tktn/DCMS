# Đặt lịch theo hạ tầng phòng khám: đã làm và cần làm

Ngày cập nhật: **27/11/2026**, đối chiếu mã nguồn. Liên quan: [phạm vi dịch vụ và quy trình](SERVICE-SCOPE-AND-FLOWS.vi.md), [sức chứa ghế](CHAIR-CAPACITY-ANY-DENTIST-BOOKING.vi.md).

## 1. Một khung giờ được mở khi nào

Hệ thống tính khung giờ ngay lúc người dùng yêu cầu. Khung giờ dài bằng thời lượng dịch vụ và chỉ mở khi **đủ tất cả** điều kiện:

1. Nằm trọn trong ca làm việc đã công bố của nha sĩ (đã trừ giờ nghỉ).
2. Nha sĩ không có lịch khác trùng giờ.
3. Bệnh nhân không có lịch khác trùng giờ.
4. Chi nhánh còn ít nhất một ghế đang hoạt động chưa bị chiếm.
5. Khách tự đặt: bắt đầu sau ít nhất 60 phút.

Do đó số ca làm song song tại một thời điểm = **số nhỏ hơn** giữa số nha sĩ đang trong ca và số ghế hoạt động.

| Ví dụ | Số ca song song tối đa | Yếu tố giới hạn |
| --- | --- | --- |
| 2 nha sĩ, 4 ghế | 2 | Nha sĩ |
| 3 nha sĩ, 3 ghế | 3 | Cân bằng |
| 4 nha sĩ cùng ca, 3 ghế | Không công bố được ca (MSG117) | Ghế |

Ước tính công suất: 2 nha sĩ × 8 giờ × 60 / 30 phút = **32 lượt 30 phút mỗi ngày** (lý thuyết, chưa trừ vệ sinh ghế và trễ giờ).

## 2. Đã làm

| # | Chức năng | Chi tiết |
| --- | --- | --- |
| 1 | Ghế là sức chứa chi nhánh | Mỗi lịch giữ một ghế (ghế trống đầu tiên); hết ghế báo MSG23 |
| 2 | Lịch làm việc nha sĩ | Lịch tuần lặp, ngoại lệ theo ngày, giờ nghỉ; ngoài ca báo MSG21 |
| 3 | Chống trùng | Nha sĩ hoặc bệnh nhân bận báo MSG22; khóa giao dịch để hai người không giữ cùng một chỗ |
| 4 | "Bất kỳ nha sĩ" | Gán nha sĩ đang rảnh có ít lịch nhất trong ngày |
| 5 | Chặn đăng ký ca vượt số ghế | Công bố lịch làm việc báo MSG117 |
| 6 | Bảo vệ lịch đã hẹn | Đổi lịch làm việc ảnh hưởng lịch đã xác nhận bị chặn (MSG32), có xem trước danh sách |
| 7 | Bảo vệ ghế đang dùng | Không tạm ngừng được ghế còn lịch tương lai hoặc lượt khám đang mở |
| 8 | Thời lượng theo dịch vụ | Lịch tái khám lấy thời lượng dịch vụ, nhân viên chỉnh được (1–480 phút) |
| 9 | Bước giờ theo chi nhánh | Cấu hình 1–120 phút, mặc định 15 |
| 10 | Ràng buộc khách tự đặt | Chỉ đặt "Khám"; đặt trước ≥ 60 phút; mỗi người một lịch đang mở; tự đổi/hủy trước ≥ 12 giờ |
| 11 | Sau khi đặt | Nhắc lịch 24 giờ và 2 giờ; ghi vắng hẹn và tạo việc gọi lại |

Vì sao khách chỉ đặt "Khám": thời lượng và loại điều trị phụ thuộc chẩn đoán, nên các buổi điều trị do phòng khám xếp sau khi khám.

## 3. Cần làm

| # | Thiếu | Tình huống sai ngoài thực tế | Đề xuất | Ưu tiên | Khối lượng |
| --- | --- | --- | --- | --- | --- |
| 1 | Nha sĩ làm được dịch vụ nào | Xếp ca niềng răng hoặc implant cho nha sĩ không làm | Bảng nha sĩ–dịch vụ; lọc khi tính khung giờ và khi chọn "Bất kỳ nha sĩ" | Cao | Vừa |
| 2 | Loại ghế, phòng, máy (X-quang, CT Cone Beam, bộ implant) | Hai ca cùng cần một máy; tiểu phẫu xếp vào ghế thường | Khai báo tài nguyên và dịch vụ cần tài nguyên nào; kiểm tra như ghế | Cao | Lớn |
| 3 | Giờ mở/đóng của từng ghế | Dữ liệu có cột giờ ghế nhưng bước xếp lịch **không dùng** | Đưa vào điều kiện chọn ghế, hoặc bỏ cột | Cao | Nhỏ |
| 4 | Thời gian đệm khử khuẩn | Ca sau bắt đầu ngay khi ca trước kết thúc | Số phút đệm theo dịch vụ, cộng vào thời gian chiếm ghế | Trung bình | Nhỏ |
| 5 | Trợ lý | Lịch hẹn không gắn trợ lý; 1 trợ lý có thể bị cần ở hai ca phẫu thuật | Đánh dấu dịch vụ cần trợ lý, giới hạn số ca song song theo trợ lý trong ca | Trung bình | Vừa |
| 6 | Khoảng cách giữa các buổi | Hẹn gắn mão implant quá sớm | Số ngày tối thiểu trong kế hoạch, cảnh báo khi đặt | Trung bình | Vừa |
| 7 | Chỗ cho ca đau cấp | Kín lịch thì khách đến trực tiếp phải chờ không rõ thời gian | Cấu hình giữ chỗ mỗi buổi cho ca cấp cứu | Thấp | Vừa |
| 8 | Ca kéo dài quá giờ | Lịch sau không được báo trễ | Hiển thị ghế đang quá giờ, gợi ý đổi ghế | Thấp | Vừa |
| 9 | Lượt "Điều trị tiếp" không kết thúc được | Lịch tái khám kẹt "Đã check-in" | Xem mục 7 của [tài liệu quy trình](SERVICE-SCOPE-AND-FLOWS.vi.md) | Cao (lỗi) | Nhỏ–vừa |

Cột khối lượng và ưu tiên là đề xuất, chưa được nhóm thống nhất.

## 4. Câu trả lời ngắn khi bảo vệ

- **Số nha sĩ và ghế ảnh hưởng thế nào?** Khung giờ chỉ mở khi có đồng thời nha sĩ rảnh trong ca và một ghế trống.
- **Nhiều nha sĩ hơn ghế thì sao?** Hệ thống chặn ngay khi công bố lịch làm việc.
- **Máy điều trị thì sao?** Chưa quản lý; đây là hạng mục cần làm số 2.
- **Ai làm được ca nào?** Chưa ràng buộc; hạng mục cần làm số 1.
