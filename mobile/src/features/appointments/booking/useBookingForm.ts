import { useLocalSearchParams } from 'expo-router';
import { useEffect, useMemo, useRef, useState } from 'react';
import type { ScrollView } from 'react-native';
import { uuid } from 'expo-modules-core';
import { useSession } from '@/features/auth/session/useSession';
import { ApiError } from '@/services/api/api-error';
import { familyApi } from '@/features/family-members/family-members.api';
import type { FamilyMember } from '@/features/family-members/family-members.types';
import { addDays, formatClock } from '../appointments.rules';
import { bookingApi } from '../booking.api';
import type { AvailabilitySlot, BookingOptions, BookingResult } from '../booking.types';
import { CONNECTION_ERROR, EMAIL_PATTERN, PHONE_PATTERN, today } from './booking.format';

export type Relation = 'Self' | 'Relative';
export type FieldName = 'bookerName' | 'contact' | 'attendeeName';
export type PickerKind = 'branch' | 'service' | 'dentist';
export type PickerOption = { value: number; label: string; sublabel?: string };
export type PickerConfig = {
  title: string;
  searchable: boolean;
  selected: number | null;
  items: PickerOption[];
  onSelect: (value: number) => void;
};

/** Slot or version conflicts: go back to the schedule step and reload the slots. */
const SLOT_CONFLICT_CODES = ['MSG19', 'MSG20', 'MSG21', 'MSG22', 'MSG23', 'MSG41'];

/**
 * State and actions of the 5-step booking wizard (attendee → schedule → contact → review → done).
 * The screen and step components only render what this hook returns.
 */
export function useBookingForm() {
  const scrollRef = useRef<ScrollView>(null);
  const { state, signOut } = useSession();
  const token = state.status === 'authenticated' ? state.accessToken : undefined;
  const account = state.status === 'authenticated' ? state.user : null;

  // Loading and messages
  const [options, setOptions] = useState<BookingOptions | null>(null);
  const [loadingOptions, setLoadingOptions] = useState(true);
  const [optionsRevision, setOptionsRevision] = useState(0);
  const [loadingSlots, setLoadingSlots] = useState(false);
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [fieldErrors, setFieldErrors] = useState<Partial<Record<FieldName, string>>>({});

  // Wizard values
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

  // Branch / service / dentist picker sheet
  const [pickerKind, setPickerKind] = useState<PickerKind | null>(null);
  const [pickerQuery, setPickerQuery] = useState('');

  // Family member (only for a Public account booking for a relative)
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

  function chooseSelf() {
    if (relation === 'Self') return;
    setRelation('Self');
    setMember(null);
    setMemberNotice(null);
    if (account) setAttendeeName(account.fullName);
  }

  function chooseRelative() {
    if (relation === 'Relative') return;
    setRelation('Relative');
    setMember(null);
    setAttendeeName('');
  }

  // Opened from a family member's page: preselect that relative.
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

  // Prefill names and contact from the signed-in account; refill when the account changes.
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
  const serviceText = service ? `${service.name} · ${service.publicDurationMinutes} phút` : undefined;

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

  // Branches, services and dentists.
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

  // Free slots for the chosen branch, dentist, service and day; any change clears the chosen slot.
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
        if (active) setError(e instanceof ApiError ? e.message : CONNECTION_ERROR);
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
    // A new idempotency key per chosen slot; a retry of the same booking reuses it.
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

  /** Updates a contact field and clears its error. */
  function editField(name: FieldName, value: string) {
    if (name === 'bookerName') setBookerName(value);
    else if (name === 'contact') setContact(value);
    else setAttendeeName(value);
    setFieldErrors(prev => ({ ...prev, [name]: undefined }));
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
      // MSG118: the attendee already has an open appointment; shown as a dialog.
      if (code === 'MSG118' && e instanceof ApiError) {
        setNotice(e.message);
      } else {
        setError(e instanceof ApiError ? e.message : CONNECTION_ERROR);
      }
      if (code && SLOT_CONFLICT_CODES.includes(code)) {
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

  const pickerConfig = useMemo((): PickerConfig | null => {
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

  function openPicker(kind: PickerKind) {
    setPickerQuery('');
    setPickerKind(kind);
  }

  return {
    scrollRef,
    account,
    familyToken,
    // loading and messages
    options,
    loadingOptions,
    reloadOptions: () => setOptionsRevision(value => value + 1),
    loadingSlots,
    submitting,
    error,
    notice,
    closeNotice: () => setNotice(null),
    fieldErrors,
    // wizard
    step,
    goStep,
    relation,
    chooseSelf,
    chooseRelative,
    member,
    memberNotice,
    chooseMember,
    usesFamilyMember,
    branch,
    branchId,
    service,
    serviceId,
    serviceText,
    services,
    dentistId,
    setDentistId,
    dentistText,
    dateOffset,
    setDateOffset,
    visibleDays,
    date,
    setDate,
    reason,
    setReason,
    showReason,
    setShowReason,
    slot,
    slotGroups,
    chooseSlot,
    bookerName,
    contact,
    attendeeName,
    editField,
    validateContact,
    confirm,
    result,
    // picker sheet
    pickerConfig,
    pickerQuery,
    setPickerQuery,
    filteredPickerItems,
    openPicker,
    closePicker: () => setPickerKind(null),
  };
}

export type BookingForm = ReturnType<typeof useBookingForm>;
