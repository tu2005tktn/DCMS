import { Text, View } from 'react-native';
import { PrimaryButton } from '@/components/ui/PrimaryButton';
import { displayDate } from '@/features/family-members/family-members.types';
import { Field, SecondaryButton, SummaryRow } from '../BookingParts';
import { formatTime } from '../booking.format';
import { styles } from '../booking.styles';
import type { BookingForm } from '../useBookingForm';

/** Step 3: booker contact and attendee name. */
export function ContactStep({ form }: { form: BookingForm }) {
  const { slot, fieldErrors, member } = form;
  return (
    <View style={styles.sectionBlock}>
      <Text style={styles.cardHeading}>Thông tin người đặt và người khám</Text>
      <Text style={styles.cardSub}>Phòng khám dùng thông tin liên hệ để xác nhận và trao đổi về lịch hẹn.</Text>

      {slot && (
        <View style={styles.selectionBanner}>
          <Text style={styles.selectionLabel}>Lịch đang đặt</Text>
          <Text style={styles.selectionTime}>{formatTime(slot.start)}</Text>
          <Text style={styles.selectionMeta}>
            {form.branch?.name} · {form.dentistText}
          </Text>
        </View>
      )}

      <View style={styles.subCard}>
        <Text style={styles.subCardTitle}>Người đặt lịch</Text>
        <Field
          label="Họ tên người đặt"
          value={form.bookerName}
          onChangeText={value => form.editField('bookerName', value)}
          error={fieldErrors.bookerName}
        />
        <Field
          label="Số điện thoại Việt Nam hoặc email"
          value={form.contact}
          onChangeText={value => form.editField('contact', value)}
          error={fieldErrors.contact}
        />
      </View>

      <View style={styles.subCard}>
        <Text style={styles.subCardTitle}>Người đến khám</Text>
        {form.usesFamilyMember && member ? (
          <>
            <SummaryRow label="Họ tên (người thân)" value={member.fullName} />
            <SummaryRow label="Ngày sinh" value={displayDate(member.birthDate)} />
            <Text style={styles.hint}>Muốn đổi họ tên hoặc ngày sinh, hãy sửa trong mục Người thân.</Text>
          </>
        ) : (
          <Field
            label="Họ tên người khám"
            value={form.attendeeName}
            onChangeText={value => form.editField('attendeeName', value)}
            error={fieldErrors.attendeeName}
          />
        )}
      </View>

      <View style={styles.actionsRow}>
        <SecondaryButton label="Quay lại" onPress={() => form.goStep(1)} />
        <View style={{ flex: 1 }}>
          <PrimaryButton
            label="Xem lại"
            onPress={() => {
              if (form.validateContact()) form.goStep(3);
            }}
          />
        </View>
      </View>
    </View>
  );
}
