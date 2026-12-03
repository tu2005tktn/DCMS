import { Alert, Button, Empty, Spin } from 'antd';
import { useMemo } from 'react';

export type SlotBase = { start: string; end: string; chairId: number; dentistId: number };

function formatSlotClock(value: string) {
  return new Date(value).toLocaleTimeString('vi-VN', {
    timeZone: 'Asia/Ho_Chi_Minh',
    hour: '2-digit',
    minute: '2-digit',
    hourCycle: 'h23',
  });
}

// Shared slot selector used by patient booking (CustomerBookingPage) and counter booking (BookingDrawer).
export default function BookingSlotPicker<T extends SlotBase>({
  slots,
  selectedSlot,
  onSelect,
  loading,
  error,
  onRetry,
  canQuery,
  promptText,
  emptyText,
  title = 'Chọn khung giờ khám',
  titleId = 'booking-schedule-times-title',
  slotSubLabel,
  className,
  slotsClassName,
}: {
  slots: T[] | null;
  selectedSlot: T | null;
  onSelect: (slot: T) => void;
  loading: boolean;
  error?: string | null;
  onRetry?: () => void;
  canQuery: boolean;
  promptText: string;
  emptyText: string;
  title?: string;
  titleId?: string;
  slotSubLabel?: (slot: T) => string | undefined;
  className?: string;
  slotsClassName?: string;
}) {
  const slotGroups = useMemo(() => {
    const list = slots ?? [];
    return [
      { label: 'Buổi sáng', items: list.filter(item => Number(formatSlotClock(item.start).slice(0, 2)) < 12) },
      { label: 'Buổi chiều', items: list.filter(item => Number(formatSlotClock(item.start).slice(0, 2)) >= 12) },
    ].filter(group => group.items.length > 0);
  }, [slots]);

  return (
    <section
      className={className ? `customer-schedule-times ${className}` : 'customer-schedule-times'}
      aria-labelledby={titleId}
    >
      <div className="customer-schedule-times-heading">
        <h3 id={titleId}>{title}</h3>
        <span>Giờ Việt Nam</span>
      </div>
      <div aria-live="polite" className="customer-schedule-times-body">
        {loading ? (
          <div>
            <Spin tip="Đang tìm khung giờ">
              <div className="customer-loading" />
            </Spin>
          </div>
        ) : error ? (
          <Alert
            type="error"
            showIcon
            message={error}
            action={onRetry ? <Button size="small" onClick={onRetry}>Thử lại</Button> : undefined}
          />
        ) : !canQuery ? (
          <p>{promptText}</p>
        ) : slotGroups.length === 0 ? (
          <Empty description={emptyText} />
        ) : (
          slotGroups.map(group => (
            <section className="customer-slot-group" key={group.label}>
              <h4>{group.label}</h4>
              <div
                className={slotsClassName ? `customer-slots ${slotsClassName}` : 'customer-slots'}
                role="group"
                aria-label={`Khung giờ ${group.label.toLowerCase()}`}
              >
                {group.items.map(item => {
                  const selected = selectedSlot != null
                    && selectedSlot.start === item.start
                    && selectedSlot.chairId === item.chairId
                    && selectedSlot.dentistId === item.dentistId;
                  const subLabel = slotSubLabel?.(item);
                  return (
                    <Button
                      key={`${item.start}-${item.chairId}-${item.dentistId}`}
                      className={subLabel ? 'booking-slot-has-sublabel' : undefined}
                      type={selected ? 'primary' : 'default'}
                      aria-pressed={selected}
                      onClick={() => onSelect(item)}
                    >
                      <span>{formatSlotClock(item.start)}–{formatSlotClock(item.end)}</span>
                      {subLabel && <span className="booking-slot-sublabel">{subLabel}</span>}
                    </Button>
                  );
                })}
              </div>
            </section>
          ))
        )}
      </div>
    </section>
  );
}
