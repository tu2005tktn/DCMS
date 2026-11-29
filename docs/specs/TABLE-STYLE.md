# Kiểu bảng dùng chung (cập nhật 29/11/2026)

Thay kiểu viền đậm 2px ngày 08/11 và 14/11/2026 (người dùng thấy bảng trông nặng, kiểu bảng tính).
Kiểu mới theo pattern bảng của Ant Design Pro (ProTable) nhưng không thêm thư viện: chỉ dùng `Table`
của Ant Design 5 với theme token và một file CSS chung. Áp dụng cho cả khu vực nhân viên và customer portal.

## Quy ước

- Khung: một viền nhạt `#eaecf0`, bo góc 10px quanh cả bảng; không viền đậm từng ô.
- Tiêu đề cột: nền `#f8fafc`, chữ `#475467` cỡ 13px, đậm 600 (mặc định của antd), không xuống dòng; ẩn vạch phân cách mặc định.
- Dòng: kẻ ngang nhạt, chữ thường màu `#344054`; hover nền `#f5f8ff`. Kẻ dọc mảnh `#f0f2f5` giữa các cột ở màn rộng (≥ 1001px) để vẫn dò được cột.
- Mật độ: padding ô 12×14px (mặc định), 10×12px (`size="middle"`), 7×10px (`size="small"`).
- Cột số tiền/số lượng: `align: 'right'`; thêm `className: 'table-number'` để chữ số cùng độ rộng.
- Cột mã/ngày/tiền không được ngắt giữa chữ: `className: 'table-nowrap'` (cần khi CSS của màn có `overflow-wrap: anywhere`).
- Trạng thái rỗng: "Chưa có dữ liệu" (ảnh nhỏ) qua `renderEmpty` của `ConfigProvider`; màn nào cần câu riêng thì dùng `locale.emptyText`.
- Phân trang căn phải, cách bảng 12px. Trạng thái tải: prop `loading` của `Table`.
- Màn hẹp: giữ dạng thẻ riêng của từng màn (reception, labo, thiết lập…); viền thẻ 1px nhạt.
- Bảng nằm trong `Card` không padding (danh sách bệnh nhân): bỏ khung thứ hai để không lặp viền.

## Vị trí mã

- Token: `components.Table` trong `web/src/main.tsx`.
- CSS bổ sung: `web/src/app/table.css` (đã bỏ khối viền đậm cũ ở cuối `web/src/app/staffWorkspace.css`).
- Màn riêng chỉ thêm CSS khi bố cục thật sự khác (dạng thẻ trên màn hẹp, bảng điều trị tự dựng).
- Dữ liệu trước/sau trong nhật ký hiển thị bằng `web/src/components/AuditDiff.tsx` (bảng Thông tin | Trước | Sau), không in JSON thô.
