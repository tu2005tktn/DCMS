# Tự đăng xuất khi không thao tác (nhân viên và khách hàng)

Ngày: 30/11/2026. Thay cho quy tắc cũ "chỉ áp dụng cho phiên nhân viên trên web; ứng dụng bệnh nhân có chính sách riêng".

## Vấn đề trước đây

- Phiên khách hàng (cổng khách hàng trên web, ứng dụng di động) bị gán hạn bằng hạn access token (15 phút) ở cả lúc đăng nhập lẫn mỗi lần làm mới. Khách để yên quá 15 phút rồi thao tác là bị đăng xuất, dù refresh token còn 30 ngày (trái GBR-002).
- Ứng dụng di động không dùng refresh token: luôn bị đăng xuất 15 phút sau khi đăng nhập, kể cả đang dùng. Vòng kiểm tra phiên 30 giây trong `SessionProvider` còn giữ closure của lần render đầu nên thực tế không chạy.
- Thiết lập "Tự đăng xuất khi không thao tác" (Thiết lập chung) chỉ tác động phiên nhân viên.

## Quy tắc hiện tại

- Phiên nhân viên và phiên khách hàng đều có hạn bằng refresh token (`Jwt:RefreshTokenDays`, mặc định 30 ngày); access token vẫn 15 phút và được làm mới (xoay vòng refresh token) như GBR-002.
- Cả hai loại phiên kết thúc khi không thao tác quá thời gian trong Thiết lập chung (5 đến 120 phút, mặc định 20). Máy chủ kiểm tra ở mỗi request có đăng nhập và mỗi lần làm mới token; hết hạn thì thu hồi phiên, trả 401 `MSG06`.
- Cách tính "thao tác":
  - Nhân viên trên web: như cũ, web báo hoạt động qua `POST /api/auth/session/idle` khi người dùng thao tác.
  - Khách hàng: mọi request có đăng nhập do người dùng tạo ra (mở trang, đặt lịch, xem hồ sơ...) cập nhật `LastInteractiveActivityAt`, tối đa 30 giây một lần. Không tính: `GET /api/auth/me`, `/api/auth/session*`, `/api/auth/sign-out`, mọi `GET /api/notifications*`, `/api/notifications/devices`, `/hubs/*` (ứng dụng gọi định kỳ hoặc ngầm). Danh sách nằm ở `backend/src/DCMS.Api/Features/Authentication/SessionActivity.cs`.
- Ứng dụng di động lưu refresh token trong SecureStore (web Expo: sessionStorage), làm mới khi access token còn dưới 2 phút (kiểm tra mỗi 30 giây và khi app trở lại foreground), và khi gặp 401 thì làm mới một lần rồi thử lại. Chỉ một lượt làm mới tại một thời điểm, vì dùng lại refresh token cũ sẽ làm máy chủ thu hồi cả phiên.
- Cổng khách hàng trên web vẫn dùng cơ chế làm mới sẵn có của `web/src/services/api.ts`.

## Giới hạn

- Nhân viên đăng nhập trên ứng dụng di động: ứng dụng chưa báo hoạt động qua `/api/auth/session/idle`, nên phiên nhân viên trên di động hết sau thời gian tự đăng xuất tính từ lúc đăng nhập (trước đây là 15 phút).
- Phiên khách hàng đã tạo trước bản cập nhật vẫn mang hạn 15 phút cũ; đăng nhập lại để có phiên mới. Ứng dụng di động cần cài bản APK mới.
- Hạn tối đa của thiết lập là 120 phút.

## Kiểm thử

Unit test `AuthenticationServiceTests`: phiên khách hàng có hạn 30 ngày; request ngầm không gia hạn, request thao tác thì gia hạn; quá thời gian thiết lập thì bị thu hồi; phiên nhân viên không bị gia hạn bởi request thường (`ValidateSession_customer_idle_...`, `UT_AUT_21`, `UT_AUT_32`).
