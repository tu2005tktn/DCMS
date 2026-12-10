import { ActivityIndicator, Pressable, ScrollView, Text, View } from 'react-native';
import { PrimaryButton } from '@/components/ui/PrimaryButton';
import { colors } from '@/theme/colors';
import { formatClock } from '../../appointments.rules';
import { Field, SecondaryButton, SelectBox, SummaryRow } from '../BookingParts';
import { dayNumber, formatBookingDate, monthShort, shortWeekday } from '../booking.format';
import { styles } from '../booking.styles';
import type { BookingForm } from '../useBookingForm';

/** Step 2: branch, service, dentist, day and time slot. */
export function ScheduleStep({ form }: { form: BookingForm }) {
  const { branch, branchId, services, serviceText, dentistId, dentistText, date, slot, reason } = form;
  return (
    <View style={styles.sectionBlock}>
      <Text style={styles.cardHeading}>Chọn nơi khám và khung giờ</Text>
      <Text style={styles.cardSub}>
        Chọn chi nhánh, dịch vụ, bác sĩ và ngày phù hợp để xem các giờ còn trống.
      </Text>

      <SelectBox
        label="Chi nhánh"
        value={branch?.name}
        placeholder="Chọn chi nhánh"
        onPress={() => form.openPicker('branch')}
      />
      <SelectBox
        label="Dịch vụ"
        value={serviceText}
        placeholder={branchId ? 'Chưa có dịch vụ khả dụng' : 'Chọn chi nhánh trước'}
        disabled={!services.length}
        onPress={() => form.openPicker('service')}
      />
      <SelectBox
        label="Bác sĩ"
        value={dentistId != null ? dentistText : undefined}
        placeholder={branchId ? 'Chọn bác sĩ hoặc Bất kỳ bác sĩ' : 'Chọn chi nhánh trước'}
        disabled={!branchId}
        onPress={() => form.openPicker('dentist')}
      />

      <DayStrip form={form} />
      <SlotPicker form={form} />

      {/* Tóm tắt lịch đã chọn giống aside bên phải của Web */}
      <View style={styles.summaryBox}>
        <Text style={styles.summaryTitle}>Lịch đã chọn</Text>
        <SummaryRow label="Chi nhánh" value={branch?.name ?? 'Chưa chọn'} />
        <SummaryRow label="Dịch vụ" value={serviceText ?? 'Chưa chọn'} />
        <SummaryRow label="Bác sĩ" value={dentistText ?? 'Chưa chọn'} />
        <SummaryRow label="Ngày khám" value={formatBookingDate(date)} />
        <SummaryRow
          label="Giờ khám"
          value={slot ? `${formatClock(slot.start)}–${formatClock(slot.end)}` : 'Chưa chọn giờ'}
          highlight={!!slot}
        />
        <Text style={styles.summaryNote}>Thông tin này chưa phải lịch hẹn đã xác nhận.</Text>
      </View>

      {/* Lý do khám (thu gọn mặc định giống Web) */}
      <Pressable
        accessibilityRole="button"
        onPress={() => form.setShowReason(v => !v)}
        style={styles.reasonToggle}
      >
        <Text style={styles.reasonToggleText}>
          {form.showReason
            ? '▾ Ẩn lý do khám'
            : reason.trim()
              ? '▸ Lý do khám đã nhập (chạm để sửa)'
              : '▸ Thêm lý do khám (không bắt buộc)'}
        </Text>
      </Pressable>
      {form.showReason && (
        <Field
          label="Lý do khám"
          value={reason}
          onChangeText={form.setReason}
          placeholder="Ví dụ: Đau răng hàm dưới, lấy cao răng định kỳ…"
          multiline
        />
      )}

      <View style={styles.actionsRow}>
        <SecondaryButton label="Quay lại" onPress={() => form.goStep(0)} />
        <View style={{ flex: 1 }}>
          <PrimaryButton label="Tiếp tục" disabled={!slot} onPress={() => form.goStep(2)} />
        </View>
      </View>
    </View>
  );
}

/** Horizontal two-week calendar with previous / next week buttons. */
function DayStrip({ form }: { form: BookingForm }) {
  const { dateOffset, setDateOffset, date } = form;
  return (
    <View style={styles.field}>
      <View style={styles.dateHeaderRow}>
        <Text style={styles.label}>Ngày khám</Text>
        <View style={styles.weekNav}>
          <Pressable
            disabled={dateOffset === 0}
            onPress={() => setDateOffset(v => Math.max(0, v - 1))}
            style={[styles.weekNavBtn, dateOffset === 0 && styles.weekNavBtnDisabled]}
            accessibilityRole="button"
          >
            <Text style={styles.weekNavText}>‹ Tuần trước</Text>
          </Pressable>
          <Pressable onPress={() => setDateOffset(v => v + 1)} style={styles.weekNavBtn} accessibilityRole="button">
            <Text style={styles.weekNavText}>Tuần sau ›</Text>
          </Pressable>
        </View>
      </View>
      <ScrollView horizontal showsHorizontalScrollIndicator={false} contentContainerStyle={styles.dateStrip}>
        {form.visibleDays.map(day => {
          const active = date === day;
          return (
            <Pressable
              key={day}
              accessibilityRole="button"
              accessibilityState={{ selected: active }}
              onPress={() => form.setDate(day)}
              style={[styles.dayCard, active && styles.dayCardActive]}
            >
              <Text style={[styles.dayWeekday, active && styles.dayTextActive]}>{shortWeekday(day)}</Text>
              <Text style={[styles.dayNumber, active && styles.dayTextActive]}>{dayNumber(day)}</Text>
              <Text style={[styles.dayMonth, active && styles.dayTextActive]}>{monthShort(day)}</Text>
            </Pressable>
          );
        })}
      </ScrollView>
      <Text style={styles.hint}>Ngày đã chọn: {formatBookingDate(date)} · Giờ Việt Nam (UTC+7)</Text>
    </View>
  );
}

/** Free slots grouped into morning / afternoon. */
function SlotPicker({ form }: { form: BookingForm }) {
  const { slot } = form;
  return (
    <View style={styles.slotsBox}>
      <View style={styles.slotsHeader}>
        <Text style={styles.slotsTitle}>Chọn khung giờ khám</Text>
        <Text style={styles.slotsTimezone}>Giờ Việt Nam</Text>
      </View>

      {form.loadingSlots ? (
        <View style={styles.slotsLoading}>
          <ActivityIndicator color={colors.primary} />
          <Text style={styles.muted}>Đang tìm khung giờ trống…</Text>
        </View>
      ) : !form.branchId || !form.serviceId || form.dentistId == null ? (
        <Text style={styles.muted}>Chọn chi nhánh, dịch vụ và bác sĩ để xem khung giờ khám.</Text>
      ) : form.slotGroups.length === 0 ? (
        <Text style={styles.muted}>Không có khung giờ phù hợp trong ngày này. Hãy chọn ngày hoặc bác sĩ khác.</Text>
      ) : (
        form.slotGroups.map(group => (
          <View key={group.label} style={styles.slotGroup}>
            <Text style={styles.slotGroupLabel}>{group.label}</Text>
            <View style={styles.slotGrid}>
              {group.items.map(item => {
                const active = slot?.start === item.start && slot?.chairId === item.chairId;
                return (
                  <Pressable
                    key={`${item.start}-${item.chairId}`}
                    accessibilityRole="button"
                    accessibilityState={{ selected: active }}
                    onPress={() => form.chooseSlot(item)}
                    style={[styles.slotChip, active && styles.slotChipActive]}
                  >
                    <Text style={[styles.slotChipText, active && styles.slotChipTextActive]}>
                      {formatClock(item.start)}–{formatClock(item.end)}
                    </Text>
                  </Pressable>
                );
              })}
            </View>
          </View>
        ))
      )}
    </View>
  );
}
