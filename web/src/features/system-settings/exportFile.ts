import { ApiError, apiBlob } from '../../services/api';

/** Saves a downloaded blob under `fileName` through a temporary blob: URL. */
export function saveBlob(blob: Blob, fileName: string) {
  const url = URL.createObjectURL(blob);
  const link = Object.assign(document.createElement('a'), { href: url, download: fileName });
  link.click(); URL.revokeObjectURL(url);
}

// The file is fetched with the bearer token, so a plain link would not be authorized (DCMS-132 exports).
export async function downloadExport(path: string, fileName: string) {
  let blob: Blob;
  try { blob = await apiBlob(path); }
  catch (failure) {
    if (failure instanceof ApiError && failure.status === 403) throw new ApiError(403, 'MSG05', 'Bạn không có quyền xuất Excel danh mục này.');
    if (failure instanceof ApiError && failure.status > 0) throw new ApiError(failure.status, 'MSG49', 'Không thể xuất Excel. Vui lòng thử lại.');
    throw failure;
  }
  saveBlob(blob, fileName);
}
