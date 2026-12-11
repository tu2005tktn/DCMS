import { Pressable, Text, View } from 'react-native';
import { PrimaryButton } from '@/components/ui/PrimaryButton';
import FamilyMemberPicker from '@/features/family-members/FamilyMemberPicker';
import { styles } from '../booking.styles';
import type { BookingForm, Relation } from '../useBookingForm';

/** Step 1: who is the appointment for. */
export function AttendeeStep({ form }: { form: BookingForm }) {
  return (
    <View style={styles.sectionBlock}>
      <Text style={styles.cardHeading}>Bạn đặt lịch cho ai?</Text>

      <View style={styles.relationGrid}>
        <RelationCard
          value="Self"
          current={form.relation}
          title="Bản thân"
          description="Tôi là người đến khám"
          onPress={form.chooseSelf}
        />
        <RelationCard
          value="Relative"
          current={form.relation}
          title="Người thân"
          description="Tôi đặt lịch cho một người khác"
          onPress={form.chooseRelative}
        />
      </View>

      {form.memberNotice && (
        <View style={styles.alertError}>
          <Text style={styles.alertErrorText}>{form.memberNotice}</Text>
        </View>
      )}

      {form.usesFamilyMember && form.familyToken && (
        <FamilyMemberPicker token={form.familyToken} selected={form.member} onSelect={form.chooseMember} />
      )}

      <View style={styles.actionsRow}>
        <View style={{ flex: 1 }}>
          <PrimaryButton
            label="Tiếp tục"
            disabled={form.usesFamilyMember && !form.member}
            onPress={() => {
              if (form.branchId && form.dentistId == null) form.setDentistId(0);
              form.goStep(1);
            }}
          />
        </View>
      </View>
    </View>
  );
}

function RelationCard({
  value,
  current,
  title,
  description,
  onPress,
}: {
  value: Relation;
  current: Relation;
  title: string;
  description: string;
  onPress: () => void;
}) {
  const selected = current === value;
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityState={{ selected }}
      onPress={onPress}
      style={[styles.relationCard, selected && styles.relationCardActive]}
    >
      <View style={[styles.radioOuter, selected && styles.radioOuterActive]}>
        {selected && <View style={styles.radioInner} />}
      </View>
      <View style={{ flex: 1, gap: 2 }}>
        <Text style={[styles.relationTitle, selected && styles.relationTitleActive]}>{title}</Text>
        <Text style={styles.relationDesc}>{description}</Text>
      </View>
    </Pressable>
  );
}
