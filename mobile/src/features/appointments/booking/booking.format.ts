import { clinicDate, formatWeekday } from '../appointments.rules';

export const STEP_NAMES = ['Người khám', 'Chọn lịch', 'Liên hệ', 'Xem lại', 'Hoàn tất'];
export const PHONE_PATTERN = /^0\d{9}$/;
export const EMAIL_PATTERN = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;
export const CONNECTION_ERROR = 'Không thể kết nối máy chủ. Vui lòng thử lại.';

export const today = () => clinicDate(new Date());

/** yyyy-mm-dd → dd/mm/yyyy; other text is returned as is. */
export const formatBookingDate = (value: string) =>
  /^\d{4}-\d{2}-\d{2}$/.test(value) ? `${value.slice(8, 10)}/${value.slice(5, 7)}/${value.slice(0, 4)}` : value;

/** Label of a day card: "Hôm nay", "CN" or "T2".."T7". */
export const shortWeekday = (isoDate: string) => {
  if (isoDate === today()) return 'Hôm nay';
  const w = formatWeekday(`${isoDate}T05:00:00Z`);
  return w === 'Chủ nhật' ? 'CN' : w.replace('Thứ ', 'T');
};
export const dayNumber = (isoDate: string) => isoDate.slice(8, 10);
export const monthShort = (isoDate: string) => `Th${Number(isoDate.slice(5, 7))}`;

/** Date and time in Vietnam time, e.g. "05/11/2026, 09:30". */
export const formatTime = (value: string) =>
  new Date(value).toLocaleString('vi-VN', {
    timeZone: 'Asia/Ho_Chi_Minh',
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
  });
