import { useRouter } from 'expo-router';
import { Text, View } from 'react-native';
import { PrimaryButton } from '@/components/ui/PrimaryButton';
import { formatClock } from '../../appointments.rules';
import type { BookingResult } from '../../booking.types';
import { SecondaryButton, SummaryRow } from '../BookingParts';
import { formatTime } from '../booking.format';
import { styles } from '../booking.styles';
import type { BookingForm } from '../useBookingForm';

/** Step 5: the booking was created; show its code. */
export function DoneStep({ form, result }: { form: BookingForm; result: BookingResult }) {
  const router = useRouter();
  return (
    <View style={styles.confirmBox}>
      <View style={styles.confirmBadge}>
        <Text style={styles.confirmMark}>✓</Text>
      </View>
      <Text style={styles.confirmTitle}>Đặt lịch thành công</Text>
      <Text style={styles.confirmSub}>
        Lịch khám của bạn đã được xác nhận. Hãy lưu mã này để tiện liên hệ phòng khám.
      </Text>
      <View style={styles.codeBox}>
        <Text style={styles.codeText}>{result.code}</Text>
      </View>
      <View style={[styles.summaryBox, { width: '100%' }]}>
        <SummaryRow
          label="Trạng thái"
          value={result.status === 'Confirmed' ? 'Đã xác nhận' : result.status}
          highlight
        />
        <SummaryRow label="Thời gian" value={`${formatTime(result.startAt)} – ${formatClock(result.endAt)}`} />
        <SummaryRow label="Chi nhánh" value={form.branch?.name} />
        <SummaryRow label="Bác sĩ" value={form.dentistText} />
      </View>
      <View style={{ width: '100%', gap: 10 }}>
        <PrimaryButton
          label="Xem và quản lý lịch hẹn"
          onPress={() => router.replace(`/(account)/appointments/${encodeURIComponent(result.code)}` as never)}
        />
        <SecondaryButton label="Về trang chủ" fullWidth onPress={() => router.replace('/(home)/')} />
      </View>
    </View>
  );
}
