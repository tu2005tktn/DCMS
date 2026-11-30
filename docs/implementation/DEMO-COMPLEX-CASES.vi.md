# Kịch bản demo: 7 ca bệnh phức tạp theo swimlane

Ngày soạn: 30/11/2026. Bổ sung cho [CLINICAL-WORKFLOW-SWIMLANES.vi.md](../specs/CLINICAL-WORKFLOW-SWIMLANES.vi.md). Mỗi ca được chọn để đi qua **các nhánh rẽ** của sơ đồ (hoãn, chuyển hướng, thất bại, chờ, làm lại Labo, chuyển khám, lỡ hẹn), không chỉ luồng thuận.

> Toàn bộ là **dữ liệu giả lập để demo**: tên, SĐT `0900000xxx`, bệnh sử và đơn thuốc chỉ minh họa thao tác trên hệ thống, **không phải phác đồ điều trị**. Không nhập thông tin người thật.

## Chuẩn bị chung

- Chạy `start-api.ps1 -Migrate -SeedDemo` trong tuần demo (để có lịch làm việc của `dentist.demo` tuần này) và `-SeedClinicCatalog` (dịch vụ, kế hoạch mẫu, vật tư, Labo, thuốc).
- `owner.demo` đặt giá ở `/commercial/treatment` cho các dịch vụ seed chưa có giá mà các ca dưới đây dùng: Khám, Mở tủy giảm đau, Chụp phim quanh chóp, Chụp CT Cone Beam, Tái khám, Lấy dấu thử khung phục hình, Gắn phục hình giao hàm, Tái khám siết niềng răng, Điều trị ê buốt răng. Hoặc nhập giá trực tiếp trên dòng của phiếu.
- Tạo hồ sơ bệnh nhân bằng `assistant.demo` ở `/patients` (Thêm hồ sơ), hoặc ngay khi xếp lịch vãng lai. Phần **Tiền sử (bệnh nhân tự khai)** nhập lúc tạo hồ sơ. Phần **bệnh sử / dị ứng / thuốc đang dùng** do bác sĩ ghi ở dải cảnh báo y khoa của phiếu khám.
- **Một buổi = một lần check-in hôm nay.** Check-in chỉ nhận lịch của ngày hiện tại. Với ca nhiều buổi, đặt các buổi demo vào các slot khác nhau **trong cùng ngày** (08:00–17:00, nghỉ 12:00–13:00). Ngày dự kiến thật của hạng mục (sau 7 ngày, 3 tháng…) ghi ở cột Ngày trên phiếu.
- Vai trò: lễ tân/thu ngân là `assistant.demo`, bác sĩ là `dentist.demo`, khách hàng là `patient.demo`. Dùng `owner.demo` khi cần làm cả hai việc.

## Hồ sơ đã nạp sẵn (30/11/2026)

7 hồ sơ được tạo qua API `POST /api/patients` bằng `assistant.demo` (có audit, mã yêu cầu ổn định nên chạy lại không sinh bản trùng). Tìm ở `/patients` bằng mã hoặc từ khóa `DEMO3011`. Ghi chú hành chính của mỗi hồ sơ ghi rõ "Dữ liệu giả lập để demo".

| Mã | Ca | Họ tên | Tiền sử tự khai đã chọn | Tiền sử khác |
| --- | --- | --- | --- | --- |
| `DEMO3011-01` | 1 | Phạm Văn Hùng, 1958 | Bệnh tim, Chảy máu lâu, Huyết áp cao, Tiểu đường | Stent mạch vành 2024, thuốc chống kết tập tiểu cầu |
| `DEMO3011-02` | 2 | Lê Thu Trang, 1994 | Phản ứng thuốc | Mang thai khoảng 20 tuần; dị ứng Penicillin |
| `DEMO3011-03` | 3 | Nguyễn Gia Bảo, 2019 | — | Người giám hộ: mẹ Nguyễn Thị Hạnh |
| `DEMO3011-04` | 4 | Trần Đức Minh, 1981 | — | Hút thuốc lá; mất răng 36 khoảng 2 năm |
| `DEMO3011-05` | 5 | Võ Thị Lan, 1971 | Phản ứng thuốc | Loãng xương, bisphosphonate; dị ứng Niken |
| `DEMO3011-06` | 6 | Đỗ Khánh Linh, 2010 | — | Người giám hộ: bố Đỗ Văn Khánh; nhổ 4 răng theo kế hoạch chỉnh nha |
| `DEMO3011-07` | 7 | Hoàng Quốc Tuấn, 1988 | Bệnh phổi, Phản ứng thuốc | Hen phế quản; dị ứng NSAIDs |

- Danh mục "Tiền sử" của phòng khám chỉ có 9 mục (Bệnh gan, Bệnh phổi, Bệnh tim, Chảy máu lâu, Huyết áp cao, Huyết áp thấp, Phản ứng thuốc, Thấp khớp, Tiểu đường). Vì vậy mang thai, loãng xương và hút thuốc được ghi ở ô "Tiền sử khác".
- **Chưa nạp**: lượt khám, cảnh báo y khoa trên phiếu khám, phiếu điều trị. Đây là các bước người demo tự làm trên màn hình theo từng ca. Ca 2 (vãng lai) có thể dùng hồ sơ đã có thay vì tạo mới.
- Nạp lại khi đổi database (API phải đang chạy): `node .tools/seed-demo-complex-cases.mjs .` (thư mục `.tools` không đưa vào Git).

### Trên server `nhakhoangockhang.id.vn` (30/11/2026)

Server dùng mã tự sinh và không có ghi chú giả lập (xem `DEPLOY-SERVER-WIREGUARD.vi.md`, mục làm sạch dữ liệu). Ca 1–7: `BN000005` Phạm Văn Hùng, `BN000006` Lê Thu Trang, `BN000007` Nguyễn Gia Bảo, `BN000008` Trần Đức Minh, `BN000009` Võ Thị Lan, `BN000010` Đỗ Khánh Linh, `BN000011` Hoàng Quốc Tuấn. Thêm 5 ca thường: `BN000012` Nguyễn Hoàng Long (cạo vôi định kỳ), `BN000013` Bùi Thị Ngọc Ánh (ê buốt, tẩy trắng), `BN000014` Huỳnh Gia Hân (trẻ em, bố giám hộ), `BN000015` Trương Văn Sơn (mất nhiều răng, hàm tháo lắp), `BN000016` Lý Thanh Tâm (răng khôn hàm dưới). Server chưa có lịch hẹn cho các hồ sơ này.

### Lịch hẹn đã đặt sẵn cho ngày 30/11/2026 (database local)

Đặt qua `POST /api/appointments` bằng `assistant.demo`, giống màn Đặt lịch tại quầy: loại Thường, nguồn Điện thoại, dịch vụ Khám 15 phút, Nha sĩ demo, chi nhánh "S09 - Chi nhánh thử nghiệm". Tất cả ở trạng thái Đã xác nhận và hiện ở `/reception` khi tìm `DEMO3011`.

| Giờ | Mã | Ca | Dùng để |
| --- | --- | --- | --- |
| 10:00 | `DEMO3011-06` | 6 | **Không check-in**: sau 10:00 mở lịch → **Khách không tới** → **Đặt lịch thay thế**. CareTask lỡ hẹn xuất hiện ở `/customer-care` từ ngày 01/12 |
| 14:00 | `DEMO3011-01` | 1 | Check-in "Khám mới" |
| 14:30 | `DEMO3011-03` | 3 | Check-in "Khám mới" (bước đặt hộ online vẫn có thể demo bằng slot khác) |
| 15:00 | `DEMO3011-04` | 4 | Check-in "Khám mới" |
| 15:30 | `DEMO3011-05` | 5 | Check-in "Khám mới" |
| 16:00 | `DEMO3011-06` | 6 | Check-in "Khám mới" |
| 16:30 | `DEMO3011-07` | 7 | Check-in "Khám mới" |

- Ca 2 không đặt trước vì đó là khách **vãng lai**: demo bằng **Xếp lịch khách vãng lai** ở `/reception`.
- Check-in nhận lịch bất kỳ giờ nào **trong ngày 30/11**, không cần đợi đúng giờ hẹn. Sang ngày khác thì đặt lại: `node .tools/seed-demo-complex-appointments.mjs . YYYY-MM-DD` (bỏ qua lịch đã có đúng giờ).
- Các buổi sau (điều trị tiếp) đặt trên màn hình từ "Hạng mục kế tiếp cần hẹn" để demo UC-19.

## Bảng chọn nhanh

| Ca | Bệnh nhân | Sơ đồ đi qua | Nhánh đặc biệt cần nhấn mạnh |
| --- | --- | --- | --- |
| 1 | Ông Phạm Văn Hùng, 68t: tăng huyết áp, đái tháo đường, uống thuốc chống kết tập tiểu cầu | 00 → 01 → 02 → A, B, C | AI trên panorama; C **hoãn** vì huyết áp cao tại ghế; phiếu nhiều nhóm, thu nợ dần |
| 2 | Chị Lê Thu Trang, 32t: mang thai 20 tuần, dị ứng Penicillin mức nặng | 00 (vãng lai đau cấp) → 01 → 02 → B, C, A | Đau cấp làm trong ngày; A tẩy trắng **⇄ không làm**; hệ thống **không tự cảnh báo** dị ứng khi kê đơn |
| 3 | Bé Nguyễn Gia Bảo, 7t, mẹ giám hộ | 00 (phụ huynh đặt hộ online) → 01 → 02 → B (răng sữa), C, A | Người giám hộ; đặt lịch hộ người thân; CareTask nhắc 3–6 tháng |
| 4 | Anh Trần Đức Minh, 45t: hút thuốc, viêm nha chu, mất răng 36 | 01 → 02 → A → D (Implant) | Tiền đề nha chu; **chờ tích hợp xương**, "chưa tích hợp → chờ thêm"; Labo **Làm lại**; quy tắc thu ≥30% phí Labo |
| 5 | Cô Võ Thị Lan, 55t: loãng xương đang dùng bisphosphonate | 01 → 02 → B → D, 01 Chuyển khám | B **⇄ lộ tủy khi trám**; B **✖ chữa tủy thất bại**; **Chuyển khám** ca nguy cơ cao |
| 6 | Em Đỗ Khánh Linh, 16t, bố giám hộ | 02 → A, B, C → E, 00 lỡ hẹn | E **⇄ làm tiền đề trước**; nhiều buổi siết niềng; **NoShow → CareTask → hẹn lại**; Labo hàm duy trì |
| 7 | Anh Hoàng Quốc Tuấn, 38t: hen phế quản, dị ứng NSAIDs | 01 (Chuyển khám + điều trị) → 02 → C (luồng cắt chỉ) | Răng khôn độ 3 **chuyển viện**, răng độ 2 nhổ tại chỗ; **biến chứng** viêm ổ răng khô ở buổi cắt chỉ |

---

## Ca 1 — Bệnh nhân cao tuổi nhiều bệnh nền, phiếu nhiều nhóm

**Hồ sơ:** Phạm Văn Hùng, nam, 1958, SĐT 0900000101. Tiền sử tự khai: tăng huyết áp, đái tháo đường, "đặt stent mạch vành 2024".
**Bác sĩ ghi ở dải cảnh báo y khoa:** Bệnh sử: Tăng huyết áp; Bệnh tim mạch / Van tim; Đái tháo đường. Thuốc đang dùng: Chống đông / Kháng tiểu cầu; Thuốc tim mạch / Hạ huyết áp; Thuốc đái tháo đường. Dị ứng: không ghi nhận.
**Bệnh cảnh:** cao răng nhiều, túi nha chu 4–5 mm; 46 viêm tủy (đau về đêm); 36 lung lay độ 3, không giữ được.

| Buổi | Ai | Thao tác | Sơ đồ / nhánh |
| --- | --- | --- | --- |
| Đặt lịch | assistant | `/appointments` → Đặt lịch tại quầy, dịch vụ Khám, Nha sĩ demo, slot sáng nay | 00: UC-16 |
| 1 – Khám | assistant | `/reception` → đối chiếu → Lý do đến "Khám mới" → **Xác nhận Check-in** | 01: check-in |
| | dentist | Mở lượt khám → Bắt đầu khám. Ghi các mục cảnh báo y khoa ở trên. Sơ đồ răng: 46 "Viêm tủy răng", 36 "Răng bị lung lay", toàn hàm "Viêm nha chu", "Răng bám vôi/cao" | 01: khám |
| | dentist | **Thêm chỉ định** "Chụp phim panorama" → Tải tệp kết quả → mở ảnh → **Phân tích AI** → **Đọc kết quả**, cập nhật chẩn đoán | 01: CLS + AI |
| | dentist | Hướng xử trí "Tiếp tục điều trị" → **Hoàn tất khám** → **Lập kế hoạch điều trị** | 01 → 02 |
| 1 – Lập phiếu | dentist | **+ TẠO PHIẾU MỚI**. Thêm hạng mục theo thứ tự: Chụp phim panorama; Cạo vôi răng nhiều; Nạo túi nha chu ×4 túi; Mở tủy giảm đau (46); Điều trị tủy răng hàm lớn (46); Nhổ răng đơn giản (36); Cắt chỉ, tái khám sau nhổ. Ghi chú: "Nhổ 36 sau khi huyết áp ổn định, hỏi ý kiến bác sĩ tim mạch về thuốc chống kết tập tiểu cầu" | 02: UC-31 |
| | dentist | Panorama và Mở tủy 46 → **Thực hiện** (B: mở tủy giảm đau, kê đơn). Thêm vật tư cho dòng mở tủy | 02 → B |
| | assistant | **Trả tiền** → tiền mặt chỉ một phần, phần còn lại để nợ | 02: thu một phần |
| | assistant | Tab Lịch hẹn → "Hạng mục kế tiếp cần hẹn" → **Đặt lịch** (tick đồng ý) | 02 → 00: UC-19 |
| 2 – Nha chu + nhổ | assistant | Check-in "Điều trị tiếp", chọn phiếu đang mở. Hệ thống mở thẳng phiếu, không qua khám | 01 → 02 |
| | dentist | Cạo vôi răng nhiều + nạo túi → Thực hiện (A) | A: ✔ |
| | dentist | Đến hạng mục nhổ 36: đo huyết áp tại ghế 180/100 → **không thực hiện**. Sửa ngày dự kiến hạng mục nhổ, ghi lý do hoãn | C: "Safe to operate today? No → ⏭ hoãn" |
| | assistant | Thu tiền buổi 2 + nợ buổi 1; đặt lịch buổi 3 cho hạng mục nhổ | 02: thu nợ dần |
| 3 – Nhổ | dentist | Mở dải cảnh báo, nhắc lại thuốc chống kết tập → Nhổ 36, khâu, cầm máu → Thực hiện; kê đơn (Paracetamol, Chlorhexidine) | C: ✔ |

**Nói khi demo:**
- Dải cảnh báo y khoa luôn hiện trên phiếu khám, nhưng **hệ thống không bắt nhập bệnh sử và không tự chặn tiểu phẫu**. Quyết định hoãn nằm ở lane Dentist, đúng như sơ đồ C.
- Một phiếu chứa cả nhóm A, B, C. Thứ tự hạng mục và ngày dự kiến do bác sĩ sắp xếp.
- Phiếu vẫn ghi nhận được công nợ giữa các buổi.

## Ca 2 — Đau cấp ở thai phụ dị ứng Penicillin

**Hồ sơ:** Lê Thu Trang, nữ, 1994, SĐT 0900000102.
**Cảnh báo y khoa:** Bệnh sử: Đang mang thai (ghi chi tiết "20 tuần"). Dị ứng: Penicillin / Amoxicillin, mức **Nặng / Sốc phản vệ**.
**Bệnh cảnh:** 26 đau dữ dội, sưng lợi vùng 26 có ổ áp xe khu trú. Bệnh nhân hỏi thêm về tẩy trắng.

1. **Vãng lai (00):** assistant → `/reception` → **Xếp lịch khách vãng lai** → chọn hồ sơ `DEMO3011-02` (hoặc tạo hồ sơ mới ngay tại đây để cho xem bước tạo hồ sơ tại quầy) → slot gần nhất → Check-in "Khám mới".
2. **Khám (01):** dentist ghi cảnh báo. Chẩn đoán 26 "Viêm tủy răng" và "Nhiễm trùng ổ răng". Thêm chỉ định "Chụp phim quanh chóp" (ghi chú: có che chắn chì), đọc kết quả. Hướng xử trí "Tiếp tục điều trị".
3. **Phiếu (02):** áp kế hoạch mẫu **"Đau cấp: viêm tủy hoặc áp xe"**. Thực hiện "Mở tủy giảm đau" (B) và "Rạch dẫn lưu áp xe lợi" (C). Ở C, kết quả là "⏭ tái khám 24–48 giờ".
4. **Kê đơn:** bác sĩ nhìn dải cảnh báo, **không** chọn Amoxicillin hay Amoxicillin + Acid clavulanic. Chọn Paracetamol 500 mg và Chlorhexidine 0,12% (minh họa). Nhấn mạnh: **hệ thống không tự đối chiếu dị ứng với đơn thuốc**, bác sĩ phải tự kiểm tra.
5. **Tẩy trắng (A):** thêm hạng mục "Tẩy trắng răng tại ghế" để báo giá. Sau đó Sửa/Xóa hạng mục và ghi "hoãn đến sau sinh". Đây là nhánh A: tiền đề chưa đạt → ⇄ chuyển hướng.
6. **Thu tiền:** ghi nhận cọc một phần cho các bước tiếp theo, dùng cọc trả buổi hôm nay. Đặt lịch FollowUp 24–48 giờ (UC-19).
7. Buổi 2 (slot chiều): check-in "Điều trị tiếp" → hết sưng → tiếp tục "Điều trị tủy răng hàm lớn" trên cùng phiếu.

## Ca 3 — Trẻ em, phụ huynh đặt lịch hộ

**Hồ sơ:** Nguyễn Gia Bảo, nam, 2019. Người giám hộ: mẹ, SĐT 0900000103.
**Bệnh cảnh:** sâu răng sữa 74, 84; 85 viêm tủy; 61 lung lay sắp thay.

1. **Đặt hộ (00):** `patient.demo` → `/customer/family-members` → thêm người thân "Nguyễn Gia Bảo" (quan hệ: con) → `/customer/book` → đặt khám **cho người thân**.
2. **Check-in (01):** assistant đối chiếu. Hồ sơ chưa có thì tạo mới, nhập phần **người giám hộ**. Check-in "Khám mới".
3. **Khám:** chẩn đoán 74, 84 "Sâu răng"; 85 "Viêm tủy răng"; 61 "Răng bị lung lay". Không cần cận lâm sàng: nhánh "Need investigations? No".
4. **Phiếu:** áp **"Trẻ em: sâu răng sữa"**, thêm "Nhổ răng sữa" (61). Thực hiện:
   - Trám răng sữa 74, 84 (B: trám, không lộ tủy → ✔).
   - Lấy tủy răng sữa và trám 85 (B: nhánh răng sữa, hoàn tất trong 1 buổi).
   - Nhổ răng sữa 61 (C).
   - Bôi fluor (A).
5. **Thu tiền:** người nộp là mẹ, thu đủ bằng tiền mặt → đóng phiếu (**Chưa xong ⌄ → Hoàn tất**).
6. **Nhắc định kỳ:** `/customer-care` → tạo việc chăm sóc "Tái khám răng sữa sau 3 tháng" (UC-26). Hệ thống **không tự sinh** nhắc tái khám định kỳ.
7. **Phía khách:** `patient.demo` xem hồ sơ của người thân (nếu đã được duyệt quyền xem) và đơn thuốc, nếu có.

## Ca 4 — Implant ở người hút thuốc có viêm nha chu (vòng Labo làm lại)

**Hồ sơ:** Trần Đức Minh, nam, 1981, SĐT 0900000104. Cảnh báo: Bệnh sử "Hút thuốc lá".
**Bệnh cảnh:** mất 36 từ 2 năm trước; viêm nha chu, túi 5 mm; muốn cấy Implant.

| Buổi (slot hôm nay) | Thao tác | Sơ đồ / nhánh |
| --- | --- | --- |
| 1 | Khám: 36 "Mất răng", "Viêm nha chu". Chỉ định "Chụp CT Cone Beam" → tải ảnh → đọc. Hướng xử trí "Tiếp tục điều trị" | 01 |
| 1 | Phiếu: thêm "Cạo vôi răng nhiều" và "Nạo túi nha chu" trước, rồi áp mẫu **"Mất 1 răng: làm implant đơn lẻ"**. Báo giá tổng. Thu **cọc lớn** (tiền mặt, hoặc **Tạo QR cọc** để cho xem bill PayOS) | 02 + A (tiền đề của D) |
| 1 | Thực hiện cạo vôi + nạo túi (A ✔) | A |
| 2 | "Điều trị tiếp": D → xem CBCT, tiền đề nha chu đã xong → **Cắm trụ Implant** → Thực hiện, chọn vật tư (Trụ Implant, chỉ khâu), kê đơn. **Dùng cọc** trả hạng mục | D: cbct → cay |
| — | Giải thích **sự kiện chờ** tích hợp xương (hàm dưới khoảng 3 tháng): ngày dự kiến của Abutment ghi +3 tháng; đặt lịch FollowUp | D: ⏱ chờ |
| 3 | Tái khám: trụ chưa ổn định → **không làm** Abutment, ghi chú, dời ngày dự kiến | D: "Integrated? No → ⏭ chờ thêm" |
| 4 | Abutment → Lấy dấu, thử khung → trên dòng việc đã làm, bấm biểu tượng Labo → lập **Phiếu labo** "Mão trên Implant": xưởng, răng 36, màu A2, chất liệu, **Tổng phí**, **Bảo hành** 5 năm, ngày hẹn | D: lay_dau → labo (NotSent) |
| 4 | assistant → **Trả tiền**: thấy "Phí labo cần thu riêng"; thử thu dịch vụ trước sẽ bị cảnh báo **"Cần thu đủ ít nhất 30% phí labo trước khi thu dịch vụ"** → thu Labo trước | 02: ưu tiên ≥30% Labo |
| 4 | assistant → `/lab-orders` → **Gửi xưởng** | D: Sent |
| 5 | assistant → **Đã nhận về**. dentist thử mão: **màu không khớp** → assistant đánh dấu **Làm lại** → **Gửi xưởng** lại → **Đã nhận về** | D: "Fit & shade OK? No → Rework → Sent" |
| 6 | Gắn mão trên Implant → Thực hiện → `/lab-orders` **Đã giao** → thu nốt → đóng phiếu → tạo CareTask kiểm tra sau 1–2 tuần | D: ✔ |

**Nói khi demo:** trạng thái Labo bắt buộc đi đúng thứ tự `NotSent → Sent → Received → Delivered`. Sau `Rework` phải gửi lại (`Sent`) rồi mới được nhận. Tiền thu Labo không tính vào doanh thu dịch vụ.

## Ca 5 — Loãng xương dùng bisphosphonate: chuyển hướng, thất bại, chuyển khám

**Hồ sơ:** Võ Thị Lan, nữ, 1971, SĐT 0900000105. Cảnh báo: Bệnh sử "Loãng xương"; Thuốc "Chống hủy xương / Loãng xương (Bisphosphonate, Denosumab)"; Dị ứng "Kim loại (Niken / Crom)".
**Bệnh cảnh:** 24 sâu sâu; 11 vỡ lớn, đã chữa tủy ở nơi khác, có "Viêm quanh chóp răng"; 37 "Răng bị nứt/tét".

1. **Khám (01):** chụp quanh chóp 11, 24, 37 → đọc. Hướng xử trí "Tiếp tục điều trị".
2. **24 — B ⇄ chuyển hướng:** phiếu có "Trám răng composite" (24) → khi Thực hiện thấy **lộ tủy** → ghi việc đã làm "trám tạm, lộ tủy" → **Sửa phiếu**: thêm "Điều trị tủy răng hàm nhỏ" ngay sau. Kết quả B: "⇄ Add endodontic item".
3. **11 — B → D:** điều trị lại tủy 11 → trám bít → **tải phim kiểm tra** lên hồ sơ (hệ thống lưu và tự đánh dấu đã xem cho bác sĩ phụ trách, UC-29) → răng mất nhiều mô → "Chốt sợi, cùi giả" → ✔ sang D. Bọc mão chọn **"Mão răng toàn sứ Zirconia"** thay cho sứ kim loại vì dị ứng kim loại (sửa hạng mục, giá đổi theo).
4. **37 — B ✖ thất bại:** mở tủy thấy đường nứt dọc chân → không giữ được → ghi kết quả → **Sửa phiếu**: xóa hạng mục nội nha 37. Kết quả B: "✖ Switch to Group C".
5. **Chuyển khám:** vì đang dùng bisphosphonate, bác sĩ không nhổ 37 tại phòng khám. Mở **lượt khám mới** (lịch Khám), hướng xử trí **"Chuyển khám"**, bắt buộc ghi nơi chuyển (ví dụ "khoa Răng Hàm Mặt bệnh viện") và lý do. Nhấn mạnh: **hệ thống không gửi hồ sơ liên viện**.
6. Phiếu vẫn mở cho mão 11 và nội nha 24, các buổi tiếp đặt FollowUp như thường.

## Ca 6 — Chỉnh nha tuổi teen: tiền đề, nhiều buổi, lỡ hẹn

**Hồ sơ:** Đỗ Khánh Linh, nữ, 2010. Người giám hộ: bố, SĐT 0900000106.
**Bệnh cảnh:** "Răng bị nhô (vẩu, hô)", cao răng, sâu 16 và 26; chỉ định nhổ 4 răng 14, 24, 34, 44.

1. **Khám (01):** chụp panorama → AI (nếu có) → đọc → "Tiếp tục điều trị".
2. **Phiếu (02):** áp **"Niềng răng ca đơn giản"**. Thêm "Trám răng composite" ×2 và "Nhổ răng đơn giản" ×4 **trước** dòng gắn mắc cài.
3. **E ⇄ tiền đề:** bác sĩ chọn dòng gắn mắc cài, thấy tiền đề (cạo vôi A, trám B, nhổ C) chưa xong → làm tiền đề trước. Kết quả E: "⇄ Do prerequisite items first". Nhấn mạnh: **hệ thống không tự chặn theo tiền đề**, chỉ lưu thứ tự.
4. Làm cạo vôi, trám, nhổ (đặt nhiều slot hôm nay) → **Gắn mắc cài** → thu theo đợt (cọc + trả góp từng buổi, nợ phần còn lại).
5. **Siết niềng:** mỗi buổi dùng **Sao chép** dòng "Tái khám siết niềng răng" hoặc **+ Thêm việc đã làm**. Giải thích: mẫu có 20 lần, mỗi lần là một dòng việc đã làm.
6. **Lỡ hẹn (00):** đặt một buổi siết niềng cho hôm nay ở slot đã qua (hoặc demo vào hôm sau) → không check-in → `/appointments` → **Khách không tới** → **Đặt lịch thay thế** cho khách vãng lai khác vào chỗ trống. Hôm sau, `/customer-care` có việc "MissedAppointment" → **Lưu liên hệ** (gọi bố) → hẹn lại → **Đánh dấu đã xong**. Lưu ý: CareTask chỉ xuất hiện sau khi hết ngày ghi nhận lỡ hẹn, nên phải chuẩn bị từ hôm trước.
7. **Kết thúc (E):** "Ortho goal achieved? Yes" → tháo mắc cài, lấy dấu → Phiếu labo "Hàm duy trì sau niềng" → Gửi xưởng → Đã nhận về → Đã giao → đóng phiếu → CareTask theo dõi duy trì.

## Ca 7 — Răng khôn độ 3 chuyển viện, răng độ 2 nhổ tại chỗ có biến chứng

**Hồ sơ:** Hoàng Quốc Tuấn, nam, 1988, SĐT 0900000107. Cảnh báo: Bệnh sử "Hen phế quản / COPD"; Dị ứng "NSAIDs (Ibuprofen, Aspirin...)" mức Trung bình.
**Bệnh cảnh:** 38 "Răng khôn mọc lệch/ngầm" độ 3 sát ống thần kinh; 18 mọc lệch độ 2.

1. **Khám (01):** chụp panorama → AI → đọc. Ghi rõ: 38 ngoài phạm vi phòng khám.
2. **Hai hướng trong cùng lượt khám:** chọn "Tiếp tục điều trị" cho 18 và ghi chú chuyển 38 ở phần chẩn đoán, **hoặc** tách ra: lượt này "Tiếp tục điều trị" (18), lượt khám sau "Chuyển khám" (38, ghi nơi chuyển). Khi demo nên làm cách thứ hai để thấy ô bắt buộc nhập nơi chuyển.
3. **Phiếu (02):** áp **"Nhổ răng khôn mọc lệch nhẹ"**, đổi dịch vụ thành "Nhổ răng khôn hàm trên độ 1-2" (18). C: kiểm tra an toàn → nhổ → dặn dò → kê đơn **không dùng NSAIDs** (Paracetamol + Chlorhexidine, minh họa). Kết quả: ✔ "cắt chỉ sau".
4. **Buổi cắt chỉ (C, luồng thứ hai của sơ đồ):** check-in "Điều trị tiếp" → "Cắt chỉ, tái khám sau nhổ" → **lành thương không tốt** (đau, ổ răng trống) → chẩn đoán "Viêm ổ răng khô" → xử lý, kê đơn → đặt lịch tái đánh giá. Kết quả C: "Inflamed / pain → ⏭ Book re-evaluation".
5. Buổi tái đánh giá: lành tốt → "Need prosthesis? No" → ✔ → đóng phiếu.

---

## Gợi ý sắp xếp khi chỉ có 15–20 phút

- **Ca 1** cho luồng chính đầy đủ: 00 → 01 (có AI) → 02 → thu nợ và hoãn tiểu phẫu.
- **Ca 4, buổi 4–5** cho Labo, quy tắc 30% và vòng làm lại.
- **Ca 5, bước 2 và 4** cho hai nhánh ⇄ và ✖ (sửa phiếu).
- Một câu chốt: *hệ thống ghi nhận và nhắc, quyết định lâm sàng (hoãn, tiền đề, dị ứng, chuyển khám) luôn thuộc về bác sĩ.*

## Những gì hệ thống không làm (để trả lời khi bị hỏi)

- Không tự chặn thủ thuật khi thiếu tiền đề, chưa ký cam kết, hoặc chưa nhập bệnh sử.
- Không tự đối chiếu dị ứng hay chống chỉ định với đơn thuốc.
- Không tự sinh nhắc tái khám định kỳ. Nhân viên tạo CareTask bằng tay. Riêng CareTask lỡ hẹn được tạo tự động sau khi hết ngày.
- Không gửi hồ sơ khi chuyển khám.
- Không có trạng thái "hủy" hay "chuyển hướng" riêng cho hạng mục. Mọi thay đổi đều làm bằng cách sửa phiếu.
