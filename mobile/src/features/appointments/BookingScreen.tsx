import { useLocalSearchParams, useRouter } from 'expo-router';
import { useEffect, useMemo, useRef, useState } from 'react';
import {
  ActivityIndicator,
  Modal,
  Pressable,
  ScrollView,
  StyleSheet,
  Text,
  TextInput,
  View,
} from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import { uuid } from 'expo-modules-core';
import { PrimaryButton } from '@/components/ui/PrimaryButton';
import { useSession } from '@/features/auth/session/useSession';
import { ApiError } from '@/services/api/api-error';
import { colors } from '@/theme/colors';
import { addDays, clinicDate, formatClock, formatWeekday } from './appointments.rules';
import { bookingApi } from './booking.api';
import type { AvailabilitySlot, BookingOptions, BookingResult } from './booking.types';
import FamilyMemberPicker from '@/features/family-members/FamilyMemberPicker';
import { familyApi } from '@/features/family-members/family-members.api';
import { displayDate, type FamilyMember } from '@/features/family-members/family-members.types';

type Relation = 'Self' | 'Relative';
type FieldName = 'bookerName' | 'contact' | 'attendeeName';
type PickerOption = { value: number; label: string; sublabel?: string };

const STEP_NAMES = ['Người khám', 'Chọn lịch', 'Liên hệ', 'Xem lại', 'Hoàn tất'];
const PHONE_PATTERN = /^0\d{9}$/;
const EMAIL_PATTERN = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

const today = () => clinicDate(new Date());
const formatBookingDate = (value: string) =>
  /^\d{4}-\d{2}-\d{2}$/.test(value) ? `${value.slice(8, 10)}/${value.slice(5, 7)}/${value.slice(0, 4)}` : value;
const shortWeekday = (isoDate: string) => {
  if (isoDate === today()) return 'Hôm nay';
  const w = formatWeekday(`${isoDate}T05:00:00Z`);
  return w === 'Chủ nhật' ? 'CN' : w.replace('Thứ ', 'T');
};
const dayNumber = (isoDate: string) => isoDate.slice(8, 10);
const monthShort = (isoDate: string) => `Th${Number(isoDate.slice(5, 7))}`;
const formatTime = (value: string) =>
  new Date(value).toLocaleString('vi-VN', {
    timeZone: 'Asia/Ho_Chi_Minh',
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
  });

export default function BookingScreen() {
  const router = useRouter();
  const scrollRef = useRef<ScrollView>(null);
  const { state, signOut } = useSession();
  const token = state.status === 'authenticated' ? state.accessToken : undefined;
  const account = state.status === 'authenticated' ? state.user : null;

  const [options, setOptions] = useState<BookingOptions | null>(null);
  const [loadingOptions, setLoadingOptions] = useState(true);
  const [optionsRevision, setOptionsRevision] = useState(0);
  const [loadingSlots, setLoadingSlots] = useState(false);
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [fieldErrors, setFieldErrors] = useState<Partial<Record<FieldName, string>>>({});

  const [step, setStep] = useState(0);
  const [relation, setRelation] = useState<Relation>('Self');
  const [branchId, setBranchId] = useState<number | null>(null);
  const [selectedServiceId, setSelectedServiceId] = useState<number | null>(null);
  const [dentistId, setDentistId] = useState<number | null>(null);
  const [dateOffset, setDateOffset] = useState(0);
  const [date, setDate] = useState(today);
  const [reason, setReason] = useState('');
  const [showReason, setShowReason] = useState(false);
  const [slots, setSlots] = useState<AvailabilitySlot[]>([]);
  const [slot, setSlot] = useState<AvailabilitySlot | null>(null);
  const [requestKey, setRequestKey] = useState<string | null>(null);
  const [bookerName, setBookerName] = useState(account ? account.fullName : '');
  const [contact, setContact] = useState('');
  const [attendeeName, setAttendeeName] = useState(account ? account.fullName : '');
  const [result, setResult] = useState<BookingResult | null>(null);

  const [pickerKind, setPickerKind] = useState<'branch' | 'service' | 'dentist' | null>(null);
  const [pickerQuery, setPickerQuery] = useState('');

  const prefilledAccount = useRef<number | null>(null);
  const familyToken = account?.accountType === 'Public' ? token ?? null : null;
  const [member, setMember] = useState<FamilyMember | null>(null);
  const [memberNotice, setMemberNotice] = useState<string | null>(null);
  const { familyMemberId } = useLocalSearchParams<{ familyMemberId?: string }>();
  const usesFamilyMember = relation === 'Relative' && !!familyToken;

  function goStep(next: number) {
    setError(null);
    setStep(next);
    scrollRef.current?.scrollTo({ y: 0, animated: true });
  }

  function chooseMember(value: FamilyMember) {
    setMember(value);
    setAttendeeName(value.fullName);
    setMemberNotice(null);
  }

  useEffect(() => {
    if (!familyMemberId || !familyToken) return;
    let live = true;
    familyApi
      .get(familyToken, familyMemberId)
      .then(value => {
        if (live) {
          setRelation('Relative');
          chooseMember(value);
        }
      })
      .catch(() => {
        if (live) {
          setRelation('Relative');
          setMember(null);
          setAttendeeName('');
          setMemberNotice('Không tìm thấy người thân này trong danh sách của bạn. Vui lòng chọn lại.');
        }
      });
    return () => {
      live = false;
    };
  }, [familyMemberId, familyToken]);

  useEffect(() => {
    if (!account || prefilledAccount.current === account.id) return;
    const changedAccount = prefilledAccount.current !== null;
    prefilledAccount.current = account.id;
    const accountContact = account.phoneNumber || account.email || '';
    setBookerName(value => (changedAccount ? account.fullName : value || account.fullName));
    setContact(value => (changedAccount ? accountContact : value || accountContact));
    setAttendeeName(value =>
      relation === 'Self'
        ? changedAccount
          ? account.fullName
          : value || account.fullName
        : changedAccount
          ? ''
          : value,
    );
  }, [account?.id, account?.fullName, account?.phoneNumber, account?.email, relation]);

  const services = useMemo(() => options?.services.filter(x => x.branchId === branchId) ?? [], [options, branchId]);
  const dentists = useMemo(
    () => options?.employees.filter(x => x.branchId === branchId && x.canDentist) ?? [],
    [options, branchId],
  );
  const service = services.find(x => x.id === selectedServiceId) ?? services[0];
  const serviceId = service?.id ?? null;
  // 0 = "Bất kỳ bác sĩ (ghế trống)": bác sĩ được gán từ khung giờ đã chọn (đồng bộ Web).
  const dentist = dentists.find(x => x.id === (dentistId === 0 ? slot?.dentistId : dentistId));
  const dentistText = dentist?.name ?? (dentistId === 0 ? 'Bất kỳ bác sĩ (ghế trống)' : undefined);
  const branch = options?.branches.find(x => x.id === branchId);

  const slotGroups = useMemo(
    () =>
      [
        { label: 'Buổi sáng', items: slots.filter(item => Number(formatClock(item.start).slice(0, 2)) < 12) },
        { label: 'Buổi chiều', items: slots.filter(item => Number(formatClock(item.start).slice(0, 2)) >= 12) },
      ].filter(group => group.items.length > 0),
    [slots],
  );

  const visibleDays = useMemo(() => {
    const base = addDays(today(), dateOffset * 7);
    return Array.from({ length: 14 }, (_, index) => addDays(base, index));
  }, [dateOffset]);

  useEffect(() => {
    let active = true;
    setLoadingOptions(true);
    bookingApi
      .options(token)
      .then(value => {
        if (!active) return;
        setOptions(value);
        // Tự chọn chi nhánh đầu tiên nếu chỉ có 1 chi nhánh để giảm thao tác cho người dùng.
        if (value.branches.length === 1) {
          setBranchId(current => current ?? value.branches[0].id);
        }
      })
      .catch(() => {
        if (active) setError('Không tải được chi nhánh và dịch vụ. Vui lòng thử lại.');
      })
      .finally(() => {
        if (active) setLoadingOptions(false);
      });
    return () => {
      active = false;
    };
  }, [token, optionsRevision]);

  useEffect(() => {
    setSlots([]);
    setSlot(null);
    setRequestKey(null);
    if (!branchId || dentistId == null || !service || !/^\d{4}-\d{2}-\d{2}$/.test(date)) return;
    let active = true;
    setLoadingSlots(true);
    setError(null);
    bookingApi
      .slots(branchId, dentistId, service.id, date, service.publicDurationMinutes, token)
      .then(value => {
        if (active) setSlots(value.slots);
      })
      .catch(e => {
        if (active) setError(e instanceof ApiError ? e.message : 'Không thể kết nối máy chủ. Vui lòng thử lại.');
      })
      .finally(() => {
        if (active) setLoadingSlots(false);
      });
    return () => {
      active = false;
    };
  }, [branchId, dentistId, serviceId, date, token, service?.publicDurationMinutes]);

  function chooseSlot(value: AvailabilitySlot) {
    setSlot(value);
    setRequestKey(uuid.v4());
    setError(null);
  }

  function validateContact(): boolean {
    const errors: Partial<Record<FieldName, string>> = {};
    if (!bookerName.trim() || bookerName.trim().length > 100)
      errors.bookerName = 'Nhập họ tên người đặt (1–100 ký tự).';
    const value = contact.trim();
    if (!PHONE_PATTERN.test(value) && !EMAIL_PATTERN.test(value))
      errors.contact = 'Nhập số điện thoại Việt Nam hoặc email hợp lệ.';
    if (!attendeeName.trim() || attendeeName.trim().length > 100)
      errors.attendeeName = 'Nhập họ tên người khám (1–100 ký tự).';
    setFieldErrors(errors);
    return Object.keys(errors).length === 0;
  }

  async function confirm() {
    if (!slot || !service || !branchId || dentistId == null || submitting || !validateContact()) return;
    setSubmitting(true);
    setError(null);
    try {
      const key = requestKey ?? uuid.v4();
      if (!requestKey) setRequestKey(key);
      const cleanContact = contact.trim();
      const value = await bookingApi.create(
        {
          branchId,
          booker: {
            name: bookerName.trim(),
            phone: PHONE_PATTERN.test(cleanContact) ? cleanContact : null,
            email: PHONE_PATTERN.test(cleanContact) ? null : cleanContact,
          },
          attendee: {
            patientId: null,
            name: usesFamilyMember && member ? member.fullName : attendeeName.trim(),
            birthDate: usesFamilyMember && member ? member.birthDate : null,
          },
          attendeeRelation: relation,
          ...(usesFamilyMember && member ? { familyMemberId: member.id } : {}),
          kind: 'Standard',
          source: 'App',
          serviceId: service.id,
          reason: reason.trim() || null,
          dentistId: slot.dentistId,
          chairId: null,
          startAt: slot.start,
          durationMinutes: service.publicDurationMinutes,
          dossierId: null,
          exceptionReason: null,
          requestKey: key,
          scheduleVersion: slot.scheduleVersion,
          assistantScheduleVersion: null,
          bookingSettingsVersion: slot.bookingSettingsVersion,
        },
        token,
      );
      setResult(value);
      goStep(4);
    } catch (e) {
      if (e instanceof ApiError && e.status === 401 && token) {
        void signOut('expired');
        return;
      }
      const code = e instanceof ApiError ? e.code : undefined;
      if (code === 'MSG118' && e instanceof ApiError) {
        setNotice(e.message);
      } else {
        setError(
          e instanceof ApiError
            ? e.message
            : 'Không thể kết nối máy chủ. Vui lòng thử lại.',
        );
      }
      if (code && ['MSG19', 'MSG20', 'MSG21', 'MSG22', 'MSG23', 'MSG41'].includes(code)) {
        setSlot(null);
        goStep(1);
        if (branchId && dentistId != null && service) {
          bookingApi
            .slots(branchId, dentistId, service.id, date, service.publicDurationMinutes, token)
            .then(value => setSlots(value.slots))
            .catch(() => setSlots([]));
        }
      }
    } finally {
      setSubmitting(false);
    }
  }

  const pickerConfig = useMemo((): {
    title: string;
    searchable: boolean;
    selected: number | null;
    items: PickerOption[];
    onSelect: (value: number) => void;
  } | null => {
    if (pickerKind === 'branch') {
      return {
        title: 'Chọn chi nhánh',
        searchable: false,
        selected: branchId,
        items: (options?.branches ?? []).map(x => ({ value: x.id, label: x.name })),
        onSelect: value => {
          setBranchId(value);
          setSelectedServiceId(null);
          setDentistId(0);
        },
      };
    }
    if (pickerKind === 'service') {
      return {
        title: 'Chọn dịch vụ khám',
        searchable: true,
        selected: serviceId,
        items: services.map(x => ({
          value: x.id,
          label: x.name,
          sublabel: `${x.publicDurationMinutes} phút`,
        })),
        onSelect: value => setSelectedServiceId(value),
      };
    }
    if (pickerKind === 'dentist') {
      return {
        title: 'Chọn bác sĩ',
        searchable: dentists.length > 6,
        selected: dentistId,
        items: [
          { value: 0, label: 'Bất kỳ bác sĩ (ghế trống)', sublabel: 'Tự động xếp bác sĩ còn trống phù hợp' },
          ...dentists.map(x => ({ value: x.id, label: x.name })),
        ],
        onSelect: value => setDentistId(value),
      };
    }
    return null;
  }, [pickerKind, branchId, options?.branches, serviceId, services, dentistId, dentists]);

  const filteredPickerItems = useMemo(() => {
    if (!pickerConfig) return [];
    const q = pickerQuery.trim().toLowerCase();
    if (!q) return pickerConfig.items;
    return pickerConfig.items.filter(item => item.label.toLowerCase().includes(q));
  }, [pickerConfig, pickerQuery]);

  if (loadingOptions) {
    return (
      <View style={styles.center}>
        <ActivityIndicator size="large" color={colors.primary} />
        <Text style={styles.muted}>Đang tải dữ liệu đặt lịch…</Text>
      </View>
    );
  }

  return (
    <SafeAreaView style={styles.safe} edges={['top', 'bottom']}>
      <ScrollView
        ref={scrollRef}
        contentContainerStyle={styles.content}
        keyboardShouldPersistTaps="handled"
      >
        <View style={styles.headerRow}>
          <Pressable
            accessibilityRole="button"
            onPress={() => router.replace('/(home)/')}
            style={styles.backButton}
          >
            <Text style={styles.backButtonText}>← Quay lại</Text>
          </Pressable>
          <Text style={styles.headerStepCount}>Bước {step + 1}/5</Text>
        </View>

        <Text style={styles.title}>Đặt lịch khám</Text>

        {/* Thanh tiến độ 5 bước giống Web */}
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
                  <Text
                    style={[styles.stepLabel, active && styles.stepLabelActive]}
                    numberOfLines={1}
                  >
                    {label}
                  </Text>
                </View>
              );
            })}
          </View>
        </View>

        {error && (
          <View style={styles.alertError} accessibilityRole="alert">
            <Text style={styles.alertErrorText}>{error}</Text>
          </View>
        )}

        {!options && !loadingOptions && (
          <PrimaryButton
            label="Tải lại chi nhánh và dịch vụ"
            onPress={() => setOptionsRevision(value => value + 1)}
          />
        )}

        {options && (
          <View style={styles.mainCard}>
            {/* BƯỚC 1: NGƯỜI KHÁM */}
            {step === 0 && (
              <View style={styles.sectionBlock}>
                <Text style={styles.cardHeading}>Bạn đặt lịch cho ai?</Text>
                <Text style={styles.cardSub}>
                  Chúng tôi sẽ dùng lựa chọn này để hiển thị đúng thông tin người khám.
                </Text>

                <View style={styles.relationGrid}>
                  <Pressable
                    accessibilityRole="button"
                    accessibilityState={{ selected: relation === 'Self' }}
                    onPress={() => {
                      if (relation !== 'Self') {
                        setRelation('Self');
                        setMember(null);
                        setMemberNotice(null);
                        if (account) setAttendeeName(account.fullName);
                      }
                    }}
                    style={[styles.relationCard, relation === 'Self' && styles.relationCardActive]}
                  >
                    <View style={[styles.radioOuter, relation === 'Self' && styles.radioOuterActive]}>
                      {relation === 'Self' && <View style={styles.radioInner} />}
                    </View>
                    <View style={{ flex: 1, gap: 2 }}>
                      <Text style={[styles.relationTitle, relation === 'Self' && styles.relationTitleActive]}>
                        Bản thân
                      </Text>
                      <Text style={styles.relationDesc}>Tôi là người đến khám</Text>
                    </View>
                  </Pressable>

                  <Pressable
                    accessibilityRole="button"
                    accessibilityState={{ selected: relation === 'Relative' }}
                    onPress={() => {
                      if (relation !== 'Relative') {
                        setRelation('Relative');
                        setMember(null);
                        setAttendeeName('');
                      }
                    }}
                    style={[styles.relationCard, relation === 'Relative' && styles.relationCardActive]}
                  >
                    <View style={[styles.radioOuter, relation === 'Relative' && styles.radioOuterActive]}>
                      {relation === 'Relative' && <View style={styles.radioInner} />}
                    </View>
                    <View style={{ flex: 1, gap: 2 }}>
                      <Text style={[styles.relationTitle, relation === 'Relative' && styles.relationTitleActive]}>
                        Người thân
                      </Text>
                      <Text style={styles.relationDesc}>Tôi đặt lịch cho một người khác</Text>
                    </View>
                  </Pressable>
                </View>

                {memberNotice && (
                  <View style={styles.alertError}>
                    <Text style={styles.alertErrorText}>{memberNotice}</Text>
                  </View>
                )}

                {usesFamilyMember && familyToken && (
                  <FamilyMemberPicker token={familyToken} selected={member} onSelect={chooseMember} />
                )}

                <View style={styles.actionsRow}>
                  <View style={{ flex: 1 }}>
                    <PrimaryButton
                      label="Tiếp tục"
                      disabled={usesFamilyMember && !member}
                      onPress={() => {
                        if (branchId && dentistId == null) setDentistId(0);
                        goStep(1);
                      }}
                    />
                  </View>
                </View>
              </View>
            )}

            {/* BƯỚC 2: CHỌN LỊCH */}
            {step === 1 && (
              <View style={styles.sectionBlock}>
                <Text style={styles.cardHeading}>Chọn nơi khám và khung giờ</Text>
                <Text style={styles.cardSub}>
                  Chọn chi nhánh, dịch vụ, bác sĩ và ngày phù hợp để xem các giờ còn trống.
                </Text>

                <SelectBox
                  label="Chi nhánh"
                  value={branch?.name}
                  placeholder="Chọn chi nhánh"
                  onPress={() => {
                    setPickerQuery('');
                    setPickerKind('branch');
                  }}
                />

                <SelectBox
                  label="Dịch vụ"
                  value={service ? `${service.name} · ${service.publicDurationMinutes} phút` : undefined}
                  placeholder={branchId ? 'Chưa có dịch vụ khả dụng' : 'Chọn chi nhánh trước'}
                  disabled={!services.length}
                  onPress={() => {
                    setPickerQuery('');
                    setPickerKind('service');
                  }}
                />

                <SelectBox
                  label="Bác sĩ"
                  value={dentistId != null ? dentistText : undefined}
                  placeholder={branchId ? 'Chọn bác sĩ hoặc Bất kỳ bác sĩ' : 'Chọn chi nhánh trước'}
                  disabled={!branchId}
                  onPress={() => {
                    setPickerQuery('');
                    setPickerKind('dentist');
                  }}
                />

                {/* Chọn ngày khám dạng lịch ngang */}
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
                      <Pressable
                        onPress={() => setDateOffset(v => v + 1)}
                        style={styles.weekNavBtn}
                        accessibilityRole="button"
                      >
                        <Text style={styles.weekNavText}>Tuần sau ›</Text>
                      </Pressable>
                    </View>
                  </View>
                  <ScrollView
                    horizontal
                    showsHorizontalScrollIndicator={false}
                    contentContainerStyle={styles.dateStrip}
                  >
                    {visibleDays.map(day => {
                      const active = date === day;
                      return (
                        <Pressable
                          key={day}
                          accessibilityRole="button"
                          accessibilityState={{ selected: active }}
                          onPress={() => setDate(day)}
                          style={[styles.dayCard, active && styles.dayCardActive]}
                        >
                          <Text style={[styles.dayWeekday, active && styles.dayTextActive]}>
                            {shortWeekday(day)}
                          </Text>
                          <Text style={[styles.dayNumber, active && styles.dayTextActive]}>
                            {dayNumber(day)}
                          </Text>
                          <Text style={[styles.dayMonth, active && styles.dayTextActive]}>
                            {monthShort(day)}
                          </Text>
                        </Pressable>
                      );
                    })}
                  </ScrollView>
                  <Text style={styles.hint}>
                    Ngày đã chọn: {formatBookingDate(date)} · Giờ Việt Nam (UTC+7)
                  </Text>
                </View>

                {/* Khung giờ khám phân nhóm Sáng / Chiều */}
                <View style={styles.slotsBox}>
                  <View style={styles.slotsHeader}>
                    <Text style={styles.slotsTitle}>Chọn khung giờ khám</Text>
                    <Text style={styles.slotsTimezone}>Giờ Việt Nam</Text>
                  </View>

                  {loadingSlots ? (
                    <View style={styles.slotsLoading}>
                      <ActivityIndicator color={colors.primary} />
                      <Text style={styles.muted}>Đang tìm khung giờ trống…</Text>
                    </View>
                  ) : !branchId || !serviceId || dentistId == null ? (
                    <Text style={styles.muted}>Chọn chi nhánh, dịch vụ và bác sĩ để xem khung giờ khám.</Text>
                  ) : slotGroups.length === 0 ? (
                    <Text style={styles.muted}>
                      Không có khung giờ phù hợp trong ngày này. Hãy chọn ngày hoặc bác sĩ khác.
                    </Text>
                  ) : (
                    slotGroups.map(group => (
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
                                onPress={() => chooseSlot(item)}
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

                {/* Tóm tắt lịch đã chọn giống aside bên phải của Web */}
                <View style={styles.summaryBox}>
                  <Text style={styles.summaryTitle}>Lịch đã chọn</Text>
                  <SummaryRow label="Chi nhánh" value={branch?.name ?? 'Chưa chọn'} />
                  <SummaryRow
                    label="Dịch vụ"
                    value={service ? `${service.name} · ${service.publicDurationMinutes} phút` : 'Chưa chọn'}
                  />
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
                  onPress={() => setShowReason(v => !v)}
                  style={styles.reasonToggle}
                >
                  <Text style={styles.reasonToggleText}>
                    {showReason
                      ? '▾ Ẩn lý do khám'
                      : reason.trim()
                        ? '▸ Lý do khám đã nhập (chạm để sửa)'
                        : '▸ Thêm lý do khám (không bắt buộc)'}
                  </Text>
                </Pressable>
                {showReason && (
                  <Field
                    label="Lý do khám"
                    value={reason}
                    onChangeText={setReason}
                    placeholder="Ví dụ: Đau răng hàm dưới, lấy cao răng định kỳ…"
                    multiline
                  />
                )}

                <View style={styles.actionsRow}>
                  <Pressable onPress={() => goStep(0)} style={styles.secondaryBtn} accessibilityRole="button">
                    <Text style={styles.secondaryBtnText}>Quay lại</Text>
                  </Pressable>
                  <View style={{ flex: 1 }}>
                    <PrimaryButton label="Tiếp tục" disabled={!slot} onPress={() => goStep(2)} />
                  </View>
                </View>
              </View>
            )}

            {/* BƯỚC 3: LIÊN HỆ */}
            {step === 2 && (
              <View style={styles.sectionBlock}>
                <Text style={styles.cardHeading}>Thông tin người đặt và người khám</Text>
                <Text style={styles.cardSub}>
                  Phòng khám dùng thông tin liên hệ để xác nhận và trao đổi về lịch hẹn.
                </Text>

                {slot && (
                  <View style={styles.selectionBanner}>
                    <Text style={styles.selectionLabel}>Lịch đang đặt</Text>
                    <Text style={styles.selectionTime}>{formatTime(slot.start)}</Text>
                    <Text style={styles.selectionMeta}>
                      {branch?.name} · {dentistText}
                    </Text>
                  </View>
                )}

                <View style={styles.subCard}>
                  <Text style={styles.subCardTitle}>Người đặt lịch</Text>
                  <Field
                    label="Họ tên người đặt"
                    value={bookerName}
                    onChangeText={value => {
                      setBookerName(value);
                      setFieldErrors(prev => ({ ...prev, bookerName: undefined }));
                    }}
                    error={fieldErrors.bookerName}
                  />
                  <Field
                    label="Số điện thoại Việt Nam hoặc email"
                    value={contact}
                    onChangeText={value => {
                      setContact(value);
                      setFieldErrors(prev => ({ ...prev, contact: undefined }));
                    }}
                    error={fieldErrors.contact}
                  />
                </View>

                <View style={styles.subCard}>
                  <Text style={styles.subCardTitle}>Người đến khám</Text>
                  {usesFamilyMember && member ? (
                    <>
                      <SummaryRow label="Họ tên (người thân)" value={member.fullName} />
                      <SummaryRow label="Ngày sinh" value={displayDate(member.birthDate)} />
                      <Text style={styles.hint}>
                        Muốn đổi họ tên hoặc ngày sinh, hãy sửa trong mục Người thân.
                      </Text>
                    </>
                  ) : (
                    <Field
                      label="Họ tên người khám"
                      value={attendeeName}
                      onChangeText={value => {
                        setAttendeeName(value);
                        setFieldErrors(prev => ({ ...prev, attendeeName: undefined }));
                      }}
                      error={fieldErrors.attendeeName}
                    />
                  )}
                </View>

                <View style={styles.actionsRow}>
                  <Pressable onPress={() => goStep(1)} style={styles.secondaryBtn} accessibilityRole="button">
                    <Text style={styles.secondaryBtnText}>Quay lại</Text>
                  </Pressable>
                  <View style={{ flex: 1 }}>
                    <PrimaryButton
                      label="Xem lại"
                      onPress={() => {
                        if (validateContact()) goStep(3);
                      }}
                    />
                  </View>
                </View>
              </View>
            )}

            {/* BƯỚC 4: XEM LẠI & XÁC NHẬN */}
            {step === 3 && (
              <View style={styles.sectionBlock}>
                <Text style={styles.cardHeading}>Xem lại và xác nhận</Text>
                <Text style={styles.cardSub}>Kiểm tra thông tin trước khi gửi yêu cầu đặt lịch.</Text>

                <View style={styles.summaryBox}>
                  <Text style={styles.summaryTitle}>Lịch khám</Text>
                  <SummaryRow label="Chi nhánh" value={branch?.name} />
                  <SummaryRow
                    label="Dịch vụ"
                    value={service ? `${service.name} · ${service.publicDurationMinutes} phút` : undefined}
                  />
                  <SummaryRow label="Bác sĩ" value={dentistText} />
                  <SummaryRow label="Thời gian" value={slot ? formatTime(slot.start) : undefined} highlight />
                  {!!reason.trim() && <SummaryRow label="Lý do khám" value={reason.trim()} />}
                </View>

                <View style={styles.summaryBox}>
                  <Text style={styles.summaryTitle}>Người đặt và người khám</Text>
                  <SummaryRow label="Người đặt" value={`${bookerName} · ${contact}`} />
                  <SummaryRow
                    label="Người khám"
                    value={`${attendeeName} (${relation === 'Self' ? 'Bản thân' : 'Người thân'})`}
                  />
                  {usesFamilyMember && member?.birthDate && (
                    <SummaryRow label="Ngày sinh người khám" value={displayDate(member.birthDate)} />
                  )}
                </View>

                <View style={styles.actionsRow}>
                  <Pressable
                    disabled={submitting}
                    onPress={() => goStep(2)}
                    style={styles.secondaryBtn}
                    accessibilityRole="button"
                  >
                    <Text style={styles.secondaryBtnText}>Sửa thông tin</Text>
                  </Pressable>
                  <View style={{ flex: 1 }}>
                    <PrimaryButton
                      label={submitting ? 'Đang xác nhận…' : 'Xác nhận đặt lịch'}
                      loading={submitting}
                      onPress={() => void confirm()}
                    />
                  </View>
                </View>
              </View>
            )}

            {/* BƯỚC 5: HOÀN TẤT */}
            {step === 4 && result && (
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
                  <SummaryRow
                    label="Thời gian"
                    value={`${formatTime(result.startAt)} – ${formatClock(result.endAt)}`}
                  />
                  <SummaryRow label="Chi nhánh" value={branch?.name} />
                  <SummaryRow label="Bác sĩ" value={dentistText} />
                </View>
                <View style={{ width: '100%', gap: 10 }}>
                  <PrimaryButton
                    label="Xem và quản lý lịch hẹn"
                    onPress={() =>
                      router.replace(`/(account)/appointments/${encodeURIComponent(result.code)}` as never)
                    }
                  />
                  <Pressable
                    accessibilityRole="button"
                    onPress={() => router.replace('/(home)/')}
                    style={[styles.secondaryBtn, { width: '100%' }]}
                  >
                    <Text style={styles.secondaryBtnText}>Về trang chủ</Text>
                  </Pressable>
                </View>
              </View>
            )}
          </View>
        )}
      </ScrollView>

      {/* Modal chọn Chi nhánh / Dịch vụ / Bác sĩ */}
      <Modal
        visible={!!pickerConfig}
        transparent
        animationType="slide"
        onRequestClose={() => setPickerKind(null)}
      >
        <View style={styles.sheetBackdrop}>
          <Pressable style={{ flex: 1 }} onPress={() => setPickerKind(null)} />
          <View style={styles.sheetCard}>
            <View style={styles.sheetHeader}>
              <Text style={styles.sheetTitle}>{pickerConfig?.title}</Text>
              <Pressable onPress={() => setPickerKind(null)} hitSlop={10} accessibilityRole="button">
                <Text style={styles.sheetClose}>Đóng</Text>
              </Pressable>
            </View>
            {pickerConfig?.searchable && (
              <TextInput
                value={pickerQuery}
                onChangeText={setPickerQuery}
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
                        setPickerKind(null);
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

      {/* Modal lỗi MSG118 (1 lịch đang mở / người) */}
      <Modal visible={!!notice} transparent animationType="fade" onRequestClose={() => setNotice(null)}>
        <View style={styles.modalBackdrop}>
          <View style={styles.modalCard}>
            <Text style={styles.modalTitle}>Không thể đặt thêm lịch</Text>
            <Text style={styles.modalBody}>{notice}</Text>
            <PrimaryButton label="Đã hiểu" onPress={() => setNotice(null)} />
          </View>
        </View>
      </Modal>
    </SafeAreaView>
  );
}

function SelectBox({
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

function SummaryRow({ label, value, highlight = false }: { label: string; value?: string; highlight?: boolean }) {
  return (
    <View style={styles.summaryRow}>
      <Text style={styles.summaryLabel}>{label}</Text>
      <Text style={[styles.summaryValue, highlight && styles.summaryValueHighlight]}>{value || '—'}</Text>
    </View>
  );
}

function Field({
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

const styles = StyleSheet.create({
  safe: { flex: 1, backgroundColor: '#F4F7FB' },
  content: { padding: 16, gap: 14, paddingBottom: 40 },
  center: { flex: 1, alignItems: 'center', justifyContent: 'center', gap: 12, backgroundColor: '#F4F7FB' },
  headerRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between' },
  backButton: { minHeight: 40, justifyContent: 'center', paddingRight: 12 },
  backButtonText: { color: colors.primary, fontWeight: '700', fontSize: 15 },
  headerStepCount: { color: colors.primary, fontWeight: '700', fontSize: 13, backgroundColor: '#E8F0FF', paddingHorizontal: 10, paddingVertical: 4, borderRadius: 999 },
  title: { fontSize: 26, fontWeight: '800', color: '#17233D' },

  progressWrap: { gap: 10 },
  progressTrack: { height: 6, borderRadius: 999, backgroundColor: '#DDE6F2', overflow: 'hidden' },
  progressFill: { height: '100%', backgroundColor: colors.primary, borderRadius: 999 },
  stepRow: { flexDirection: 'row', justifyContent: 'space-between', gap: 4 },
  stepItem: { flex: 1, alignItems: 'center', gap: 4 },
  stepDot: { width: 24, height: 24, borderRadius: 12, backgroundColor: '#E2E9F3', alignItems: 'center', justifyContent: 'center' },
  stepDotActive: { backgroundColor: colors.primary },
  stepDotDone: { backgroundColor: '#067647' },
  stepDotText: { fontSize: 12, fontWeight: '700', color: '#617187' },
  stepDotTextActive: { color: '#FFFFFF' },
  stepLabel: { fontSize: 11, color: '#617187', textAlign: 'center' },
  stepLabelActive: { color: '#17233D', fontWeight: '700' },

  alertError: { backgroundColor: '#FEF3F2', borderColor: '#FECDCA', borderWidth: 1, borderRadius: 12, padding: 12 },
  alertErrorText: { color: '#B42318', fontSize: 14, lineHeight: 20 },

  mainCard: { backgroundColor: '#FFFFFF', borderRadius: 20, borderWidth: 1, borderColor: '#E0E7F0', padding: 18 },
  sectionBlock: { gap: 16 },
  cardHeading: { fontSize: 20, fontWeight: '800', color: '#17233D' },
  cardSub: { color: '#617187', fontSize: 14, lineHeight: 20, marginTop: -8 },
  muted: { color: '#617187', fontSize: 14, lineHeight: 20 },
  hint: { color: '#617187', fontSize: 12, lineHeight: 18 },

  relationGrid: { gap: 12 },
  relationCard: { flexDirection: 'row', alignItems: 'center', gap: 14, padding: 16, borderRadius: 16, borderWidth: 1.5, borderColor: '#D8E2EE', backgroundColor: '#FAFBFD' },
  relationCardActive: { borderColor: colors.primary, backgroundColor: '#EFF6FF' },
  radioOuter: { width: 22, height: 22, borderRadius: 11, borderWidth: 2, borderColor: '#98A2B3', alignItems: 'center', justifyContent: 'center' },
  radioOuterActive: { borderColor: colors.primary },
  radioInner: { width: 10, height: 10, borderRadius: 5, backgroundColor: colors.primary },
  relationTitle: { fontSize: 16, fontWeight: '700', color: '#17233D' },
  relationTitleActive: { color: colors.primary },
  relationDesc: { fontSize: 13, color: '#617187' },

  field: { gap: 6 },
  label: { color: '#17233D', fontWeight: '700', fontSize: 14 },
  selectBox: { minHeight: 50, borderWidth: 1, borderColor: '#D0D8E4', borderRadius: 12, paddingHorizontal: 14, backgroundColor: '#FFFFFF', flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 8 },
  selectBoxDisabled: { backgroundColor: '#F2F4F7', opacity: 0.7 },
  selectValue: { flex: 1, fontSize: 15, color: '#17233D', fontWeight: '600' },
  selectPlaceholder: { color: '#8A96A8', fontWeight: '400' },
  selectChevron: { fontSize: 16, color: '#617187' },

  dateHeaderRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between' },
  weekNav: { flexDirection: 'row', gap: 8 },
  weekNavBtn: { paddingHorizontal: 10, paddingVertical: 4, borderRadius: 8, backgroundColor: '#EEF4FF' },
  weekNavBtnDisabled: { opacity: 0.4 },
  weekNavText: { color: colors.primary, fontSize: 12, fontWeight: '700' },
  dateStrip: { gap: 8, paddingVertical: 4 },
  dayCard: { width: 64, paddingVertical: 10, borderRadius: 14, borderWidth: 1, borderColor: '#D8E2EE', backgroundColor: '#FFFFFF', alignItems: 'center', gap: 2 },
  dayCardActive: { borderColor: colors.primary, backgroundColor: colors.primary },
  dayWeekday: { fontSize: 12, fontWeight: '600', color: '#617187' },
  dayNumber: { fontSize: 20, fontWeight: '800', color: '#17233D' },
  dayMonth: { fontSize: 11, color: '#617187' },
  dayTextActive: { color: '#FFFFFF' },

  slotsBox: { borderWidth: 1, borderColor: '#E0E7F0', borderRadius: 16, padding: 14, backgroundColor: '#FAFBFD', gap: 12 },
  slotsHeader: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center' },
  slotsTitle: { fontSize: 15, fontWeight: '800', color: '#17233D' },
  slotsTimezone: { fontSize: 12, color: '#617187', fontWeight: '600' },
  slotsLoading: { flexDirection: 'row', alignItems: 'center', gap: 10, paddingVertical: 12 },
  slotGroup: { gap: 8 },
  slotGroupLabel: { fontSize: 13, fontWeight: '700', color: '#475467' },
  slotGrid: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
  slotChip: { width: '31%', minHeight: 42, borderRadius: 10, borderWidth: 1, borderColor: '#D0D8E4', backgroundColor: '#FFFFFF', alignItems: 'center', justifyContent: 'center', paddingHorizontal: 4 },
  slotChipActive: { borderColor: colors.primary, backgroundColor: colors.primary },
  slotChipText: { fontSize: 13, fontWeight: '600', color: '#17233D' },
  slotChipTextActive: { color: '#FFFFFF', fontWeight: '700' },

  summaryBox: { backgroundColor: '#F7FAFF', borderWidth: 1, borderColor: '#D6E4FF', borderRadius: 16, padding: 14, gap: 8 },
  summaryTitle: { fontSize: 15, fontWeight: '800', color: '#17233D', marginBottom: 2 },
  summaryRow: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'flex-start', gap: 12, borderBottomWidth: 1, borderBottomColor: '#E6EEF8', paddingBottom: 6 },
  summaryLabel: { color: '#617187', fontSize: 13 },
  summaryValue: { color: '#17233D', fontSize: 14, fontWeight: '700', flex: 1, textAlign: 'right' },
  summaryValueHighlight: { color: colors.primary },
  summaryNote: { fontSize: 12, color: '#617187', marginTop: 2 },

  reasonToggle: { paddingVertical: 8 },
  reasonToggleText: { color: colors.primary, fontWeight: '700', fontSize: 14 },

  selectionBanner: { backgroundColor: '#EFF6FF', borderWidth: 1, borderColor: '#BFDBFE', borderRadius: 14, padding: 14, gap: 3 },
  selectionLabel: { fontSize: 12, fontWeight: '700', color: colors.primary },
  selectionTime: { fontSize: 18, fontWeight: '800', color: '#17233D' },
  selectionMeta: { fontSize: 13, color: '#475467' },

  subCard: { borderWidth: 1, borderColor: '#E0E7F0', borderRadius: 14, padding: 14, gap: 12, backgroundColor: '#FAFBFD' },
  subCardTitle: { fontSize: 15, fontWeight: '800', color: '#17233D' },

  input: { minHeight: 48, borderWidth: 1, borderColor: '#D0D8E4', borderRadius: 12, paddingHorizontal: 12, paddingVertical: 10, color: '#17233D', backgroundColor: '#FFFFFF', fontSize: 15 },
  inputError: { borderColor: '#D92D20' },
  multiline: { minHeight: 88, textAlignVertical: 'top' },
  errorText: { color: '#D92D20', fontSize: 12 },

  actionsRow: { flexDirection: 'row', alignItems: 'center', gap: 10, marginTop: 4 },
  secondaryBtn: { minHeight: 48, paddingHorizontal: 16, borderRadius: 12, borderWidth: 1, borderColor: '#D0D8E4', backgroundColor: '#FFFFFF', alignItems: 'center', justifyContent: 'center' },
  secondaryBtnText: { color: '#344054', fontWeight: '700', fontSize: 15 },

  confirmBox: { alignItems: 'center', gap: 14, paddingVertical: 8 },
  confirmBadge: { width: 58, height: 58, borderRadius: 29, backgroundColor: '#ECFDF3', borderWidth: 2, borderColor: '#067647', alignItems: 'center', justifyContent: 'center' },
  confirmMark: { color: '#067647', fontSize: 28, fontWeight: '800' },
  confirmTitle: { fontSize: 22, fontWeight: '800', color: '#17233D' },
  confirmSub: { color: '#617187', textAlign: 'center', lineHeight: 21 },
  codeBox: { backgroundColor: '#EFF6FF', borderRadius: 14, paddingHorizontal: 22, paddingVertical: 12, borderWidth: 1, borderColor: '#BFDBFE' },
  codeText: { fontSize: 24, fontWeight: '800', color: colors.primary, letterSpacing: 1 },

  sheetBackdrop: { flex: 1, backgroundColor: 'rgba(16,24,40,0.45)', justifyContent: 'flex-end' },
  sheetCard: { backgroundColor: '#FFFFFF', borderTopLeftRadius: 22, borderTopRightRadius: 22, maxHeight: '75%', padding: 18, gap: 12 },
  sheetHeader: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center' },
  sheetTitle: { fontSize: 18, fontWeight: '800', color: '#17233D' },
  sheetClose: { color: colors.primary, fontWeight: '700', fontSize: 15 },
  sheetSearch: { minHeight: 44, borderWidth: 1, borderColor: '#D0D8E4', borderRadius: 10, paddingHorizontal: 12, color: '#17233D', backgroundColor: '#F9FAFB' },
  sheetList: { maxHeight: 380 },
  sheetOption: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', paddingVertical: 14, paddingHorizontal: 12, borderBottomWidth: 1, borderBottomColor: '#EEF2F6', borderRadius: 10 },
  sheetOptionActive: { backgroundColor: '#EFF6FF' },
  sheetOptionLabel: { fontSize: 15, fontWeight: '600', color: '#17233D' },
  sheetOptionLabelActive: { color: colors.primary, fontWeight: '700' },
  sheetOptionSub: { fontSize: 12, color: '#617187' },
  sheetCheck: { color: colors.primary, fontSize: 18, fontWeight: '800', marginLeft: 10 },

  modalBackdrop: { flex: 1, backgroundColor: 'rgba(16,24,40,0.5)', justifyContent: 'center', padding: 24 },
  modalCard: { backgroundColor: '#FFFFFF', borderRadius: 18, padding: 20, gap: 12 },
  modalTitle: { fontSize: 18, fontWeight: '800', color: '#17233D' },
  modalBody: { fontSize: 15, lineHeight: 22, color: '#17233D' },
});
