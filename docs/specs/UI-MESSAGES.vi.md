# Hiển thị thông báo trên web (29/11/2026)

Áp dụng cho web staff và customer portal (`web/src`).

## Quy tắc

1. Người dùng chỉ thấy **nội dung tiếng Việt**. Không ghép mã vào chuỗi hiển thị: không `MSG41: …`, không `(403 MSG05)`,
   không mã màn/use case (`S11`, `S17-S18`, `UC-05`, `DCMS-112`, `GBR-014`) trong tiêu đề, nhãn, tab, breadcrumb, thông báo.
   Mã chỉ dùng trong code để rẽ nhánh (`error.code === 'MSG41'`) và trong comment/tài liệu.
   Mã nghiệp vụ người dùng cần (mã lịch `LH-yyMMdd-XXXX`, trước 30/11/2026 là `AP-…`; mã hồ sơ `HS-yyMMdd-XXXX`; lượt khám dùng mã lịch của lượt, mã bệnh nhân, mã ICD của chẩn đoán) vẫn hiển thị.
2. Backend trả `SystemMessage { code, message }`; web dùng `message`. Nếu server không trả nội dung dùng được
   (body rỗng như `Results.NotFound()`, HTML của proxy, ProblemDetails/validation tiếng Anh, chuỗi `"Forbidden"`),
   web hiện câu tiếng Việt theo mã HTTP:

   | HTTP | Nội dung |
   |---|---|
   | 0 (mất mạng) | Không thể hoàn tất thao tác. Vui lòng kiểm tra kết nối và thử lại. (MSG49) |
   | 400, 422 | Dữ liệu chưa hợp lệ. Vui lòng kiểm tra lại các trường đã nhập. |
   | 401 | Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại. |
   | 403 | Bạn không có quyền thực hiện thao tác này. |
   | 404 | Không tìm thấy dữ liệu yêu cầu hoặc dữ liệu đã bị xóa. |
   | 409 | Dữ liệu đã được cập nhật bởi thao tác khác. Vui lòng tải lại và kiểm tra trước khi xác nhận. |
   | 413 | Tệp hoặc dữ liệu gửi lên quá lớn. |
   | 429 | Bạn thao tác quá nhanh. Vui lòng chờ một lát rồi thử lại. |
   | 5xx | Hệ thống đang bận hoặc gặp sự cố. Vui lòng thử lại sau. |

   Trước đây mọi lỗi không có body đều hiện "…kiểm tra kết nối…", kể cả 404/403, gây hiểu nhầm.
3. Không bao giờ hiện `undefined`, `[object Object]`, JSON thô, lỗi runtime JS (`Failed to fetch`, `Cannot read properties…`).
4. Dữ liệu trước/sau của nhật ký hiển thị bằng bảng (`components/AuditDiff.tsx`), không in JSON.

## Cách dùng trong code

- `services/errors.ts`: `errorMessage(error, fallback?)` cho mọi `catch`; `statusMessage(status)`; `stripInternalCodes(text)`.
- `ApiError` (services/api.ts) tự làm sạch `message` khi được tạo; `apiErrorFrom(response)` đọc body lỗi an toàn.
  Các client `api`, `apiBlob`, `customerApi`, `documentsApi` đều dùng nó.
- Không viết `(e as Error).message` hay `` `${error.code}: ${error.message}` ``; dùng `errorMessage(e)` / `error.message`.
- Unit test: `web/src/services/errors.test.ts` (`npm.cmd run test:unit`; vitest chỉ chạy `src/**/*.test.ts(x)`).
