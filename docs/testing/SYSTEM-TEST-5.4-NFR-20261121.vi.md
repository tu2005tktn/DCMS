# System test 5.4 (NFR): kết quả và lỗi, 21/11/2026

Người chạy: Ngô Minh Trí, nhánh TriNM, commit `80d3c74` cộng các thay đổi chưa commit nêu bên dưới.

Nguồn test case là `Report-5.4_System Test_NFRs_DCMS.xlsx`: 74 ca, gồm Security 31, Performance 15, Reliability 13, Usability 9 và Compatibility 6.

Bằng chứng nằm trong thư mục `5.4 System test NFRs\<nhóm>\<mã ca>` gửi kèm:
- `evidence.txt` ghi request và response thật; mật khẩu và token đã được che.
- Ảnh chụp màn hình, cùng ảnh `00 - API evidence.png` được dựng từ `evidence.txt`.
- Ca Round 1 không đạt có thêm thư mục riêng, hậu tố `- False Test Case`.

## Môi trường

Tất cả chạy trên một laptop: AMD Ryzen 5 4600U, GPU tích hợp, RAM 14 GB, Windows 11, Docker Desktop.

| Thành phần | Thiết lập |
|---|---|
| API | .NET 10 Development tại `:5080` trên `dcms_dev`. Instance Production tại `:5081` chỉ dùng cho TC-SEC-027. |
| ClamAV | Chạy thật, `clamav/clamav:stable`. |
| Database cho ca tải và dữ liệu lớn | `:5082` chạy trên `dcms_nfr`. Đây là bản sao schema public của `dcms_dev`, thêm 10.000 bệnh nhân và 1.000 thuốc tổng hợp, để không làm bẩn `dcms_dev`. |
| Web | Bản build production phục vụ bằng `vite preview` (tương đương nginx phục vụ file tĩnh). |
| Tài khoản và dữ liệu | Chỉ dùng tài khoản demo và dữ liệu tổng hợp. Không dùng BN000001, không dùng tenant oDental. |
| Site public | Với `https://nhakhoangockhang.id.vn` chỉ đọc trang, không tạo dữ liệu. |

Những điểm khác với test case:
- **k6:** máy test không cho tải và chạy file thực thi bên ngoài. Tải được tạo bằng `load.py` (Python, nhiều luồng, giữ kết nối), có think time như kịch bản.
- **payOS:** không có khóa merchant. Một payOS giả chạy cục bộ thay thế, qua cấu hình mới `PayOs:BaseUrl`; không request nào đi ra payOS thật.
- **ai-service:** không chạy được trên máy (thiếu PyTorch, trọng số mô hình nằm ngoài Git). TC-REL-005 mô phỏng "container AI bị tắt" bằng cách trỏ `DentalAi:BaseUrl` tới một cổng không có dịch vụ.
- **Mobile:** không có APK, JDK hay điện thoại kết nối. Các ca chỉ chạy được trên Android/iOS ghi **Blocked**.
- **Ngưỡng production:** API test chạy với ngưỡng production cho khôi phục mật khẩu (5 lần/tài khoản, 20 lần/IP mỗi giờ) và cho giới hạn đăng nhập (5 lần/15 phút). SMTP tắt.

## Tổng kết

74 ca. Round 1: 51 Đạt, 16 Không đạt (10 do kịch bản, 6 lỗi thật), 7 Blocked. Round 2 (sau khi sửa): **63 Đạt, 4 Không đạt, 7 Blocked**. Số theo từng tab nằm trong sheet "Test Statistics (21-11-2026)".

Blocked (cần thiết bị hoặc người thật): TC-SEC-021, TC-PERF-008, TC-PERF-013, TC-REL-013, TC-USE-008, TC-COM-002, TC-COM-003.

| Mã lỗi | Test case | Mức độ | Trạng thái |
|---|---|---|---|
| NFR54-01 | TC-SEC-022 | Cao | Đã sửa, chạy lại: Đạt |
| NFR54-02 | TC-SEC-002 | Cao | Đã sửa trong repo, cần deploy lại rồi chạy lại |
| NFR54-03 | TC-SEC-029 | Cao | Sửa một phần (.NET, `node-forge`); phần còn lại cần nâng Expo |
| NFR54-04 | TC-SEC-030 | Trung bình | Mở, cần nhóm xác nhận |
| NFR54-05 | TC-PERF-010 | Trung bình | Mở, cần quyết định thiết kế |
| NFR54-06 | TC-COM-006 | Thấp | Đã sửa, chạy lại: Đạt |

---

## NFR54-01: Đăng nhập không giới hạn số lần thử (TC-SEC-022)

**Thực tế (Round 1):**
- Gửi 20 mật khẩu sai liên tiếp tới `POST /api/auth/sign-in` đều nhận 401 MSG09.
- Ngay sau đó, mật khẩu đúng vẫn đăng nhập được.
- Có thể đoán mật khẩu không giới hạn.

**Đã sửa:**
- Spec ở `docs/specs/SIGN-IN-THROTTLE.md`.
- `SignInThrottle` đếm số lần sai theo tên đăng nhập (đã trim và chuyển chữ hoa). Sai 5 lần trong 15 phút thì trả **429** với cùng nội dung **MSG09**, kể cả khi mật khẩu đúng.
- Tên không tồn tại bị đếm như tên có thật, nên không dò được tài khoản.
- Có thể chỉnh qua `SignIn:MaxFailures` và `SignIn:WindowMinutes`. Môi trường dev đặt 50 lần để test trình duyệt không bị chặn.

**Chạy lại:** 5 lần đầu nhận 401, từ lần thứ 6 nhận 429; mật khẩu đúng cũng bị chặn trong cửa sổ 15 phút. **Đạt.**

## NFR54-02: Site public phục vụ cả HTTP (TC-SEC-002)

**Thực tế:**
- `http://nhakhoangockhang.id.vn/` và `http://nhakhoangockhang.id.vn/api/auth/policy` đều trả 200 qua HTTP thường.
- Không có chuyển hướng sang https và không có header HSTS.
- Ai gõ `http://` thì token và mật khẩu đi qua mạng dạng rõ.
- Các request phát sinh từ trang https đều là HTTPS, không có mixed content.

**Đã sửa:**
- `web/nginx.conf` đọc header `X-Forwarded-Proto` mà Cloudflare gửi kèm:
  - `http`: trả 301 sang https.
  - `https`: thêm `Strict-Transport-Security`.
  - Không có header (truy cập qua VPN): giữ HTTP như trước.
- API nhận đúng `X-Forwarded-Proto` gốc.
- Tài liệu cập nhật trong `docs/implementation/DEPLOY-SERVER-WIREGUARD.vi.md`.

**Đã kiểm tra trên nginx local:** không header thì 200, `http` thì 301 (kể cả `/api`), `https` thì 200 kèm HSTS.

**Cần làm:** build lại image web, deploy lên server, rồi chạy lại TC-SEC-002. Nên bật thêm "Always Use HTTPS" trên Cloudflare.

**Chưa làm:** luồng đặt lịch → tiếp nhận → khám → PayOS trên production không chạy, để tránh tạo dữ liệu thật. Cần môi trường staging hoặc tài khoản thử được thống nhất trước.

## NFR54-03: Thư viện có lỗ hổng High (TC-SEC-029)

**Đã sửa:**
- `System.Security.Cryptography.Pkcs` ghim bản 10.0.15 (GHSA-846f-f764-76mx, bản vá từ 10.0.13).
- Unit test dùng `SQLitePCLRaw.bundle_e_sqlite3` 2.1.14 (GHSA-2m69-gcr7-jv3q).
- Mobile thêm `overrides` để dùng `node-forge` 1.4.3.
- Kết quả: `dotnet list package --vulnerable` sạch; npm audit của web không còn mức High.

**Còn mở:** mobile còn 5 lỗ hổng High, gồm `@expo/cli`, `@expo/config`, chuỗi `expo-router`/`query-string`/`decode-uri-component`, và `zod`. Chỉ sửa được bằng cách nâng **Expo SDK 55 lên 58** (thay đổi phiên bản lớn). Nhóm cần lên kế hoạch và kiểm tra lại trên thiết bị thật.

## NFR54-04: Khóa ký JWT dev còn trong lịch sử Git (TC-SEC-030)

- Gitleaks quét toàn bộ lịch sử Git, đã che giá trị.
- Phát hiện `SigningKey` trong `backend/src/DCMS.Api/appsettings.Development.json` ở commit `2b7df2b`. Khóa này sau đó đã bị xóa khỏi file và khác khóa dev hiện tại.
- Ngoài ra có 5 kết quả là `requestKey` dạng GUID trong docs; đây là báo nhầm.
- Bundle web không chứa secret nào, và chỉ các file `.env*.example` được đưa vào Git.

**Cần nhóm làm:**
- Xác nhận khóa production chưa từng dùng giá trị này; nếu không chắc thì đổi khóa.
- Không tự viết lại lịch sử Git của repo dùng chung.

## NFR54-05: Lịch mới không đến lễ tân theo thời gian thực (TC-PERF-010)

**Thực tế:**
- Khi khách đặt lịch, trang Tiếp nhận đang mở thấy lịch mới sau **19,4 giây**. Mục tiêu là dưới 2 giây.
- Việc tạo lịch hẹn không được đẩy qua SignalR. Theo spec S12, chỉ cập nhật của yêu cầu hỗ trợ mới được đẩy. Trang Tiếp nhận tự tải lại mỗi 20 giây.
- Cơ chế đẩy hiện có hoạt động tốt: sự kiện yêu cầu hỗ trợ tới đúng nhân viên chi nhánh sau 294 ms (TC-SEC-026).

**Đề xuất (cần quyết định spec trước khi làm):** sau khi giao dịch đặt lịch commit, phát sự kiện tới `staff:branch:{id}`. Trang Tiếp nhận và trang Lịch hẹn nhận sự kiện thì tải lại dữ liệu, giống cách hộp thư hỗ trợ đang làm.

## NFR54-06: Solution không build được từ bản clone sạch (TC-COM-006)

**Thực tế (Round 1):**
- API và web build được.
- `DCMS.UnitTests` có 17 lỗi biên dịch, do test cũ còn dùng các cột đã bị xóa (`NormalizedName`, `CreatedAt`...) và chữ ký cũ của `CreateAppointmentRequest` và `AppointmentService`.

**Đã sửa:**
- Cập nhật `MaterialCatalogCreateTests`, `LabWorkTypeCreateTests` và `AppointmentCreateTests`.
- `CreateTestKit` đăng ký hàm `upper()` theo Unicode cho SQLite, giống cách PostgreSQL xử lý tên tiếng Việt.

**Chạy lại:** clone sạch build toàn bộ solution, 0 lỗi, 16 cảnh báo. **Đạt.**

**Ghi nhận thêm:** 18 test unit (ItemPlan, ItemPlanRow, TreatmentDossier) lỗi khi chạy. Trước đây các test này chưa từng biên dịch nên chưa từng chạy; chúng nằm ngoài phạm vi NFR.

---

## Lỗi do kịch bản (Round 1 không đạt, không phải lỗi sản phẩm)

| Test case | Nguyên nhân | Xử lý |
|---|---|---|
| TC-SEC-008 | `pageSize=5` không hợp lệ (400 MSG04). | Đổi thành 20. |
| TC-SEC-016 | Kịch bản đòi bỏ dấu "=" đầu chuỗi; spec S58-DCMS-132 chỉ yêu cầu ghi ô dạng chuỗi. | Kiểm tra ô kiểu chuỗi và không có thẻ `<f>`. |
| TC-SEC-017 | Chuỗi EICAR nằm giữa file PDF nên ClamAV không nhận diện. | Nhúng EICAR vào stream PDF; ClamAV phát hiện và đánh dấu Rejected. |
| TC-SEC-024 | API đăng ký bắt buộc email; UC33 quy định MSG04 (không phải MSG109) cho xác nhận mật khẩu không khớp. | Sửa kịch bản theo spec. |
| TC-SEC-026 | Kịch bản chờ sự kiện "tạo lịch" trên kênh chi nhánh. | Dùng yêu cầu hỗ trợ, đúng sự kiện mà spec quy định. |
| TC-SEC-031 | Test case giả định ai-service nằm trong mạng Docker. | Kiểm tra theo cách triển khai thực tế: dịch vụ riêng, bind 127.0.0.1. |
| TC-USE-005, TC-USE-006, TC-REL-001, TC-COM-001 | Chọn sai phần tử giao diện, phân trang, hoặc đếm danh sách. | Sửa script. |

## Thay đổi mã trong lần test này (chưa commit)

- `SignInThrottle` mới, kèm `docs/specs/SIGN-IN-THROTTLE.md` và phần đăng ký cấu hình `SignIn`.
- `web/nginx.conf`: bắt buộc HTTPS cho đường public, cập nhật tài liệu triển khai.
- `PayOs:BaseUrl` là tùy chọn, mặc định vẫn là payOS thật (`docs/implementation/PAYOS-TRANSFER-BILL.vi.md`).
- Nâng gói `System.Security.Cryptography.Pkcs` và `SQLitePCLRaw`; thêm `overrides` `node-forge` cho mobile.
- Sửa 3 test unit cũ và `CreateTestKit`.

## Dữ liệu phát sinh

**Trong `dcms_dev`:**
- Tài khoản nhân viên `nfr.*`, tài khoản khách hàng `09xxxxxxxx`/`nfr-*@example.invalid`.
- Nhóm quyền `NFRREC*`/`NFRAUD*`, thuốc `SYNTHETIC`.
- Tài liệu tổng hợp trên hồ sơ BN-DEMO-0001 và BN000005.
- Lịch hẹn tổng hợp của `patient.demo`/`patient2.demo`.
- Lịch làm việc của Nha sĩ demo cho tuần 23/11 và 30/11.
- Người thân "Lê Minh Châu" (BN-DEMO-0003) đã cấp rồi thu hồi quyền.

**Database bản sao:** `dcms_nfr` và `dcms_nfr_restore` có thể xóa sau khi xem xong.

**Cấu hình:** thời gian hết phiên của nhân viên và tùy chọn in phiếu đã được trả về giá trị ban đầu.
