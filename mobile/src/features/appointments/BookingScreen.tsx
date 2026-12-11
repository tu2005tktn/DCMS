import { useRouter } from 'expo-router';
import { ActivityIndicator, Modal, Pressable, ScrollView, Text, View } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import { PrimaryButton } from '@/components/ui/PrimaryButton';
import { colors } from '@/theme/colors';
import { StepProgress } from './booking/BookingParts';
import { styles } from './booking/booking.styles';
import { OptionPickerSheet } from './booking/OptionPickerSheet';
import { AttendeeStep } from './booking/steps/AttendeeStep';
import { ContactStep } from './booking/steps/ContactStep';
import { DoneStep } from './booking/steps/DoneStep';
import { ReviewStep } from './booking/steps/ReviewStep';
import { ScheduleStep } from './booking/steps/ScheduleStep';
import { useBookingForm } from './booking/useBookingForm';

/**
 * Customer booking wizard. State and API calls live in booking/useBookingForm.ts;
 * each step is a component in booking/steps/.
 */
export default function BookingScreen() {
  const router = useRouter();
  const form = useBookingForm();
  const { step, options, error, notice } = form;

  if (form.loadingOptions) {
    return (
      <View style={styles.center}>
        <ActivityIndicator size="large" color={colors.primary} />
        <Text style={styles.muted}>Đang tải dữ liệu đặt lịch…</Text>
      </View>
    );
  }

  return (
    <SafeAreaView style={styles.safe} edges={['top', 'bottom']}>
      <ScrollView ref={form.scrollRef} contentContainerStyle={styles.content} keyboardShouldPersistTaps="handled">
        <View style={styles.headerRow}>
          <Pressable accessibilityRole="button" onPress={() => router.replace('/(home)/')} style={styles.backButton}>
            <Text style={styles.backButtonText}>← Quay lại</Text>
          </Pressable>
          <Text style={styles.headerStepCount}>Bước {step + 1}/5</Text>
        </View>

        <Text style={styles.title}>Đặt lịch khám</Text>
        <StepProgress step={step} />

        {error && (
          <View style={styles.alertError} accessibilityRole="alert">
            <Text style={styles.alertErrorText}>{error}</Text>
          </View>
        )}

        {!options && <PrimaryButton label="Tải lại chi nhánh và dịch vụ" onPress={form.reloadOptions} />}

        {options && (
          <View style={styles.mainCard}>
            {step === 0 && <AttendeeStep form={form} />}
            {step === 1 && <ScheduleStep form={form} />}
            {step === 2 && <ContactStep form={form} />}
            {step === 3 && <ReviewStep form={form} />}
            {step === 4 && form.result && <DoneStep form={form} result={form.result} />}
          </View>
        )}
      </ScrollView>

      <OptionPickerSheet form={form} />

      {/* MSG118: người khám đã có một lịch đang mở */}
      <Modal visible={!!notice} transparent animationType="fade" onRequestClose={form.closeNotice}>
        <View style={styles.modalBackdrop}>
          <View style={styles.modalCard}>
            <Text style={styles.modalTitle}>Không thể đặt thêm lịch</Text>
            <Text style={styles.modalBody}>{notice}</Text>
            <PrimaryButton label="Đã hiểu" onPress={form.closeNotice} />
          </View>
        </View>
      </Modal>
    </SafeAreaView>
  );
}
