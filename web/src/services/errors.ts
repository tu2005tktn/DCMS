/**
 * Quy ước hiển thị thông báo lỗi trên web (staff + customer portal).
 *
 * Người dùng chỉ thấy NỘI DUNG tiếng Việt. Mã nội bộ (MSGxx, GBR-xx, UC-xx, DCMS-xx…) chỉ
 * dùng trong code để rẽ nhánh (`error.code === 'MSG41'`), không bao giờ ghép vào chuỗi hiển thị.
 * Khi server không trả SystemMessage (body rỗng, HTML của proxy, ProblemDetails tiếng Anh,
 * chuỗi tiếng Anh) thì dùng câu tiếng Việt theo mã HTTP.
 */

// Trùng nội dung MSG49 của đặc tả khi không gọi được máy chủ.
export const connectionMessage = 'Không thể hoàn tất thao tác. Vui lòng kiểm tra kết nối và thử lại.';
export const genericMessage = 'Không thể hoàn tất thao tác. Vui lòng thử lại.';

/** Câu tiếng Việt cho từng mã HTTP khi server không gửi nội dung dùng được. */
export function statusMessage(status: number): string {
  if (status === 0) return connectionMessage;
  if (status === 400 || status === 422) return 'Dữ liệu chưa hợp lệ. Vui lòng kiểm tra lại các trường đã nhập.';
  if (status === 401) return 'Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.';
  if (status === 403) return 'Bạn không có quyền thực hiện thao tác này.';
  if (status === 404) return 'Không tìm thấy dữ liệu yêu cầu hoặc dữ liệu đã bị xóa.';
  if (status === 405) return 'Thao tác này không được hỗ trợ.';
  if (status === 408 || status === 504) return 'Máy chủ phản hồi quá lâu. Vui lòng thử lại.';
  if (status === 409) return 'Dữ liệu đã được cập nhật bởi thao tác khác. Vui lòng tải lại và kiểm tra trước khi xác nhận.';
  if (status === 413) return 'Tệp hoặc dữ liệu gửi lên quá lớn.';
  if (status === 415) return 'Định dạng dữ liệu không được hỗ trợ.';
  if (status === 429) return 'Bạn thao tác quá nhanh. Vui lòng chờ một lát rồi thử lại.';
  if (status >= 500) return 'Hệ thống đang bận hoặc gặp sự cố. Vui lòng thử lại sau.';
  return genericMessage;
}

// Mã nội bộ: MSG05, MSG112a, GBR-014, GBR014, UC-05, DCMS-112, BR-3, S11, S17-S18.
const code = String.raw`(?:MSG\d+[a-z]?|GBR-?\d+|UC-?\d+(?:\/\d+)*|DCMS-\d+|BR-\d+|S\d{1,2}(?:\s*[-–/]\s*S?\d{1,2})?)`;
const leadingCode = new RegExp(String.raw`^\s*(?:\[?(?:\d{3}\s+)?${code}\]?\s*[:·\-–|]\s*)+`, 'i');
const bracketedCode = new RegExp(String.raw`\s*[([]\s*(?:\d{3}\s+)?${code}(?:\s*[,;/]\s*${code})*\s*[)\]]`, 'g');

/** Bỏ mã nội bộ khỏi chuỗi hiển thị: "MSG05: Bạn…" → "Bạn…", "Bạn… (403 MSG05)." → "Bạn…". */
export function stripInternalCodes(text: string): string {
  return text.replace(leadingCode, '').replace(bracketedCode, '').replace(/\s+([.,;:!?])/g, '$1').replace(/\s{2,}/g, ' ').trim();
}

/** Chuỗi toàn ASCII có từ tiếng Anh, ví dụ "Forbidden", "Failed to fetch", "One or more validation errors occurred." */
function looksUntranslated(text: string): boolean {
  return /^[\x20-\x7E\s]*$/.test(text) && /[A-Za-z]{3,}/.test(text);
}

/** Làm sạch nội dung lỗi; trả fallback nếu rỗng, là mã thuần, hoặc là tiếng Anh chưa dịch. */
export function cleanMessage(raw: unknown, fallback: string): string {
  if (typeof raw !== 'string') return fallback;
  const text = stripInternalCodes(raw);
  if (!text || text === 'undefined' || text === 'null' || text.startsWith('[object') || looksUntranslated(text)) return fallback;
  return text;
}

type ErrorBody = { code?: unknown; message?: unknown; field?: unknown; currentVersion?: unknown; blockers?: unknown; errors?: unknown };

/** Đọc body lỗi một cách an toàn: SystemMessage, ProblemDetails, chuỗi JSON, HTML hoặc rỗng. */
export async function readErrorBody(response: Response): Promise<ErrorBody> {
  const text = await response.text().catch(() => '');
  if (!text) return {};
  try {
    const parsed = JSON.parse(text) as unknown;
    if (typeof parsed === 'string') return { message: parsed };
    if (parsed && typeof parsed === 'object') {
      const body = parsed as ErrorBody;
      // ProblemDetails (validation của ASP.NET): title/detail tiếng Anh → bỏ, chỉ giữ dấu hiệu lỗi dữ liệu.
      if (body.message === undefined && body.errors && typeof body.errors === 'object') return { ...body, message: undefined };
      return body;
    }
  } catch { /* HTML của proxy hoặc text thuần: không hiển thị nguyên văn. */ }
  return {};
}

/** Nội dung hiển thị cho mọi lỗi bắt được trong catch. Không bao giờ trả mã nội bộ, JSON, undefined hay tiếng Anh. */
export function errorMessage(error: unknown, fallback = genericMessage): string {
  if (error == null) return fallback;
  if (typeof error === 'string') return cleanMessage(error, fallback);
  if (error instanceof DOMException && error.name === 'AbortError') return fallback;
  // Lỗi runtime của JS (TypeError "Failed to fetch", "Cannot read properties…") không phải nội dung cho người dùng.
  if (error instanceof TypeError || error instanceof SyntaxError || error instanceof RangeError || error instanceof ReferenceError) {
    return error instanceof TypeError && /fetch|network/i.test(error.message) ? connectionMessage : fallback;
  }
  if (error instanceof Error) return cleanMessage(error.message, fallback);
  if (typeof error === 'object' && 'message' in error) return cleanMessage((error as { message: unknown }).message, fallback);
  return fallback;
}
