import { describe, expect, it } from 'vitest';
import { ApiError, apiErrorFrom } from './api';
import { errorMessage, statusMessage, stripInternalCodes } from './errors';

const response = (status: number, body: string, type = 'application/json') =>
  new Response(body || null, { status, headers: { 'Content-Type': type } });

describe('stripInternalCodes', () => {
  it('bỏ mã nội bộ ở đầu và trong ngoặc', () => {
    expect(stripInternalCodes('MSG29: Lịch hẹn cũ vẫn được giữ nguyên.')).toBe('Lịch hẹn cũ vẫn được giữ nguyên.');
    expect(stripInternalCodes('Bạn không có quyền thực hiện thao tác này (403 MSG05).')).toBe('Bạn không có quyền thực hiện thao tác này.');
    expect(stripInternalCodes('Đặt lịch tại quầy (S11)')).toBe('Đặt lịch tại quầy');
    expect(stripInternalCodes('MSG32 · Có 2 lịch bị ảnh hưởng')).toBe('Có 2 lịch bị ảnh hưởng');
    expect(stripInternalCodes('Lưu (DCMS-129); xong')).toBe('Lưu; xong');
  });
  it('giữ nguyên mã nghiệp vụ người dùng cần thấy', () => {
    expect(stripInternalCodes('Lịch AP-001 đã đổi.')).toBe('Lịch AP-001 đã đổi.');
    expect(stripInternalCodes('Sâu răng (K02.1)')).toBe('Sâu răng (K02.1)');
  });
});

describe('errorMessage', () => {
  it('không bao giờ hiện undefined, [object Object], tiếng Anh hay lỗi runtime', () => {
    expect(errorMessage(undefined)).toBe('Không thể hoàn tất thao tác. Vui lòng thử lại.');
    expect(errorMessage({})).toBe('Không thể hoàn tất thao tác. Vui lòng thử lại.');
    expect(errorMessage(new Error('[object Object]'))).toBe('Không thể hoàn tất thao tác. Vui lòng thử lại.');
    expect(errorMessage(new Error('Request failed with status code 403'))).toBe('Không thể hoàn tất thao tác. Vui lòng thử lại.');
    expect(errorMessage(new TypeError("Cannot read properties of undefined (reading 'x')"))).toBe('Không thể hoàn tất thao tác. Vui lòng thử lại.');
    expect(errorMessage(new TypeError('Failed to fetch'))).toContain('kiểm tra kết nối');
  });
  it('giữ nội dung tiếng Việt, bỏ mã', () => {
    expect(errorMessage(new Error('MSG41: Dữ liệu đã thay đổi.'))).toBe('Dữ liệu đã thay đổi.');
  });
});

describe('ApiError và apiErrorFrom', () => {
  it('SystemMessage: chỉ giữ nội dung, vẫn giữ code để rẽ nhánh', async () => {
    const error = await apiErrorFrom(response(409, JSON.stringify({ code: 'MSG41', message: 'MSG41: Dữ liệu đã được cập nhật.', currentVersion: 3 })));
    expect(error.code).toBe('MSG41'); expect(error.message).toBe('Dữ liệu đã được cập nhật.'); expect(error.currentVersion).toBe(3);
  });
  it('body rỗng, HTML proxy, ProblemDetails tiếng Anh → câu tiếng Việt theo mã HTTP', async () => {
    expect((await apiErrorFrom(response(404, ''))).message).toBe(statusMessage(404));
    expect((await apiErrorFrom(response(403, ''))).message).toBe('Bạn không có quyền thực hiện thao tác này.');
    expect((await apiErrorFrom(response(502, '<html><body>Bad Gateway</body></html>', 'text/html'))).message).toBe(statusMessage(502));
    const problem = JSON.stringify({ title: 'One or more validation errors occurred.', status: 400, errors: { FullName: ['The FullName field is required.'] } });
    expect((await apiErrorFrom(response(400, problem))).message).toBe(statusMessage(400));
    expect((await apiErrorFrom(response(403, '"Forbidden"'))).message).toBe(statusMessage(403));
  });
  it('ApiError tự làm sạch nội dung khi được tạo trực tiếp', () => {
    expect(new ApiError(403, 'MSG05', 'Forbidden').message).toBe(statusMessage(403));
    expect(new ApiError(409, 'MSG41', '').message).toBe(statusMessage(409));
  });
});
