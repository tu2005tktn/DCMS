import { Modal, Pressable, ScrollView, Text, TextInput, View } from 'react-native';
import { colors } from '@/theme/colors';
import { styles } from './booking.styles';
import type { BookingForm } from './useBookingForm';

/** Bottom sheet to choose the branch, service or dentist. */
export function OptionPickerSheet({ form }: { form: BookingForm }) {
  const { pickerConfig, filteredPickerItems, closePicker } = form;
  return (
    <Modal visible={!!pickerConfig} transparent animationType="slide" onRequestClose={closePicker}>
      <View style={styles.sheetBackdrop}>
        <Pressable style={{ flex: 1 }} onPress={closePicker} />
        <View style={styles.sheetCard}>
          <View style={styles.sheetHeader}>
            <Text style={styles.sheetTitle}>{pickerConfig?.title}</Text>
            <Pressable onPress={closePicker} hitSlop={10} accessibilityRole="button">
              <Text style={styles.sheetClose}>Đóng</Text>
            </Pressable>
          </View>
          {pickerConfig?.searchable && (
            <TextInput
              value={form.pickerQuery}
              onChangeText={form.setPickerQuery}
              placeholder="Tìm nhanh…"
              placeholderTextColor={colors.muted}
              style={styles.sheetSearch}
            />
          )}
          <ScrollView style={styles.sheetList} keyboardShouldPersistTaps="handled">
            {filteredPickerItems.length === 0 ? (
              <Text style={[styles.muted, { textAlign: 'center', paddingVertical: 20 }]}>
                Không có lựa chọn phù hợp.
              </Text>
            ) : (
              filteredPickerItems.map(item => {
                const active = pickerConfig?.selected === item.value;
                return (
                  <Pressable
                    key={item.value}
                    accessibilityRole="button"
                    onPress={() => {
                      pickerConfig?.onSelect(item.value);
                      closePicker();
                    }}
                    style={[styles.sheetOption, active && styles.sheetOptionActive]}
                  >
                    <View style={{ flex: 1, gap: 2 }}>
                      <Text style={[styles.sheetOptionLabel, active && styles.sheetOptionLabelActive]}>
                        {item.label}
                      </Text>
                      {!!item.sublabel && <Text style={styles.sheetOptionSub}>{item.sublabel}</Text>}
                    </View>
                    {active && <Text style={styles.sheetCheck}>✓</Text>}
                  </Pressable>
                );
              })
            )}
          </ScrollView>
        </View>
      </View>
    </Modal>
  );
}
