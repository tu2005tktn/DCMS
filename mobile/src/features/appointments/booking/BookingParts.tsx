import { Pressable, Text, TextInput, View } from 'react-native';
import { colors } from '@/theme/colors';
import { STEP_NAMES } from './booking.format';
import { styles } from './booking.styles';

export function StepProgress({ step }: { step: number }) {
  return (
    <View style={styles.progressWrap}>
      <View style={styles.progressTrack}>
        <View style={[styles.progressFill, { width: `${((step + 1) / STEP_NAMES.length) * 100}%` }]} />
      </View>
      <View style={styles.stepRow}>
        {STEP_NAMES.map((label, index) => {
          const active = step === index;
          const done = step > index;
          return (
            <View key={label} style={styles.stepItem}>
              <View style={[styles.stepDot, active && styles.stepDotActive, done && styles.stepDotDone]}>
                <Text style={[styles.stepDotText, (active || done) && styles.stepDotTextActive]}>
                  {done ? '✓' : index + 1}
                </Text>
              </View>
              <Text style={[styles.stepLabel, active && styles.stepLabelActive]} numberOfLines={1}>
                {label}
              </Text>
            </View>
          );
        })}
      </View>
    </View>
  );
}

export function SelectBox({
  label,
  value,
  placeholder,
  disabled = false,
  onPress,
}: {
  label: string;
  value?: string;
  placeholder: string;
  disabled?: boolean;
  onPress: () => void;
}) {
  return (
    <View style={styles.field}>
      <Text style={styles.label}>{label}</Text>
      <Pressable
        accessibilityRole="button"
        disabled={disabled}
        onPress={onPress}
        style={[styles.selectBox, disabled && styles.selectBoxDisabled]}
      >
        <Text style={[styles.selectValue, !value && styles.selectPlaceholder]} numberOfLines={1}>
          {value || placeholder}
        </Text>
        <Text style={styles.selectChevron}>▾</Text>
      </Pressable>
    </View>
  );
}

export function SummaryRow({ label, value, highlight = false }: { label: string; value?: string; highlight?: boolean }) {
  return (
    <View style={styles.summaryRow}>
      <Text style={styles.summaryLabel}>{label}</Text>
      <Text style={[styles.summaryValue, highlight && styles.summaryValueHighlight]}>{value || '—'}</Text>
    </View>
  );
}

export function Field({
  label,
  value,
  onChangeText,
  placeholder,
  error,
  multiline = false,
}: {
  label: string;
  value: string;
  onChangeText: (value: string) => void;
  placeholder?: string;
  error?: string;
  multiline?: boolean;
}) {
  return (
    <View style={styles.field}>
      <Text style={styles.label}>{label}</Text>
      <TextInput
        value={value}
        onChangeText={onChangeText}
        multiline={multiline}
        style={[styles.input, multiline && styles.multiline, !!error && styles.inputError]}
        placeholder={placeholder ?? label}
        placeholderTextColor={colors.muted}
        accessibilityLabel={label}
      />
      {error && <Text style={styles.errorText}>{error}</Text>}
    </View>
  );
}

/** "Quay lại"-style outlined button used at the bottom of each step. */
export function SecondaryButton({
  label,
  onPress,
  disabled,
  fullWidth = false,
}: {
  label: string;
  onPress: () => void;
  disabled?: boolean;
  fullWidth?: boolean;
}) {
  return (
    <Pressable
      disabled={disabled}
      onPress={onPress}
      style={[styles.secondaryBtn, fullWidth && { width: '100%' }]}
      accessibilityRole="button"
    >
      <Text style={styles.secondaryBtnText}>{label}</Text>
    </Pressable>
  );
}
