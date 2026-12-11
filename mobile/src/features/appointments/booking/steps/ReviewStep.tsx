import { Text, View } from 'react-native';
import { PrimaryButton } from '@/components/ui/PrimaryButton';
import { displayDate } from '@/features/family-members/family-members.types';
import { SecondaryButton, SummaryRow } from '../BookingParts';
import { formatTime } from '../booking.format';
import { styles } from '../booking.styles';
import type { BookingForm } from '../useBookingForm';

/** Step 4: review everything, then send the booking. */
export function ReviewStep({ form }: { form: BookingForm }) {
  const { slot, reason, member, submitting } = form;
  return (
    <View style={styles.sectionBlock}>
      <Text style={styles.cardHeading}>Xem lại và xác nhận</Text>
      <Text style={styles.cardSub}>Kiểm tra thông tin trước khi gửi yêu cầu đặt lịch.</Text>

      <View style={styles.summaryBox}>
        <Text style={styles.summaryTitle}>Lịch khám</Text>
        <SummaryRow label="Chi nhánh" value={form.branch?.name} />
        <SummaryRow label="Dịch vụ" value={form.serviceText} />
        <SummaryRow label="Bác sĩ" value={form.dentistText} />
        <SummaryRow label="Thời gian" value={slot ? formatTime(slot.start) : undefined} highlight />
        {!!reason.trim() && <SummaryRow label="Lý do khám" value={reason.trim()} />}
      </View>

      <View style={styles.summaryBox}>
        <Text style={styles.summaryTitle}>Người đặt và người khám</Text>
        <SummaryRow label="Người đặt" value={`${form.bookerName} · ${form.contact}`} />
        <SummaryRow
          label="Người khám"
          value={`${form.attendeeName} (${form.relation === 'Self' ? 'Bản thân' : 'Người thân'})`}
        />
        {form.usesFamilyMember && member?.birthDate && (
          <SummaryRow label="Ngày sinh người khám" value={displayDate(member.birthDate)} />
        )}
      </View>

      <View style={styles.actionsRow}>
        <SecondaryButton label="Sửa thông tin" disabled={submitting} onPress={() => form.goStep(2)} />
        <View style={{ flex: 1 }}>
          <PrimaryButton
            label={submitting ? 'Đang xác nhận…' : 'Xác nhận đặt lịch'}
            loading={submitting}
            onPress={() => void form.confirm()}
          />
        </View>
      </View>
    </View>
  );
}
