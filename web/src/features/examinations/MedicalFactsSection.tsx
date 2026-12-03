import { Button, Card, Input, Select } from 'antd';
import { useEffect, useMemo, useState } from 'react';
import { api } from '../../services/api';
import {
  ALLERGY_PRESETS, MEDICAL_HISTORY_PRESETS, MEDICATION_PRESETS, OTHER_OPTION, type MedicalFactKey,
} from './medicalFacts';
import type { ExaminationContent, MedicalFact } from './types';

type ReferenceOption = { id: string; code: string | null; name: string };

type FactCardConfig = {
  key: MedicalFactKey;
  title: string;
  selectLabel: string;
  selectPlaceholder: string;
  otherLabel: string;
  placeholder: string;
  hint: string;
};

const FACT_CARDS: FactCardConfig[] = [
  {
    key: 'medicalHistory',
    title: 'Tiền sử',
    selectLabel: 'Chọn tiền sử',
    selectPlaceholder: 'Chọn tiền sử (nếu có)',
    otherLabel: 'Chi tiết tiền sử khác',
    placeholder: 'Nhập thông tin bổ sung...',
    hint: 'VD: HA 140/90 ổn định, thai 20 tuần',
  },
  {
    key: 'allergies',
    title: 'Dị ứng',
    selectLabel: 'Chọn dị ứng',
    selectPlaceholder: 'Chọn dị ứng (nếu có)',
    otherLabel: 'Chi tiết dị ứng khác',
    placeholder: 'Nhập thông tin bổ sung...',
    hint: 'VD: Dị ứng hải sản, nổi mề đay khi dùng thuốc',
  },
  {
    key: 'medications',
    title: 'Thuốc đang dùng',
    selectLabel: 'Chọn thuốc đang dùng',
    selectPlaceholder: 'Chọn thuốc đang dùng (nếu có)',
    otherLabel: 'Chi tiết thuốc đang dùng khác',
    placeholder: 'Nhập thông tin bổ sung...',
    hint: 'VD: Aspirin 81mg · 1 viên/ngày',
  },
];

function mergeUniqueLabels(...groups: (readonly string[] | null | undefined)[]): string[] {
  const seen = new Set<string>();
  const result: string[] = [];
  for (const group of groups) {
    if (!group) continue;
    for (const raw of group) {
      const value = raw.trim();
      if (!value) continue;
      const key = value.toLocaleLowerCase('vi');
      if (seen.has(key)) continue;
      seen.add(key);
      result.push(value);
    }
  }
  return result;
}

export default function MedicalFactsSection({ content, disabled, onChange }: {
  content: ExaminationContent;
  disabled: boolean;
  onChange: (patch: Partial<ExaminationContent>) => void;
}) {
  const [intakeCatalog, setIntakeCatalog] = useState<string[]>([]);

  useEffect(() => {
    let active = true;
    api<ReferenceOption[]>('/api/system-settings/reference-options?kind=intake-history')
      .then(items => {
        if (active && Array.isArray(items)) {
          setIntakeCatalog(items.map(x => x.name).filter(Boolean));
        }
      })
      .catch(() => {
        if (active) setIntakeCatalog([]);
      });
    return () => { active = false; };
  }, []);

  const optionsByCard = useMemo<Record<MedicalFactKey, string[]>>(() => ({
    medicalHistory: mergeUniqueLabels(intakeCatalog, MEDICAL_HISTORY_PRESETS, content.medicalHistory.items, [OTHER_OPTION]),
    allergies: mergeUniqueLabels(ALLERGY_PRESETS, content.allergies.items, [OTHER_OPTION]),
    medications: mergeUniqueLabels(MEDICATION_PRESETS, content.medications.items, [OTHER_OPTION]),
  }), [intakeCatalog, content.medicalHistory.items, content.allergies.items, content.medications.items]);

  function updateFact(key: MedicalFactKey, next: MedicalFact) {
    onChange({ [key]: next });
  }

  return (
    <div className="clinical-facts">
      {FACT_CARDS.map(card => {
        const fact = content[card.key];
        const selectedItems = fact.items ?? [];
        const options = optionsByCard[card.key];
        const otherChecked = selectedItems.includes(OTHER_OPTION) || Boolean(fact.detail?.trim());
        const selectValue = otherChecked && !selectedItems.includes(OTHER_OPTION)
          ? [...selectedItems, OTHER_OPTION]
          : selectedItems;

        return (
          <Card size="small" key={card.key} title={card.title} className="clinical-fact">
            <Select
              mode="multiple"
              allowClear
              showSearch
              optionFilterProp="label"
              style={{ width: '100%' }}
              aria-label={card.selectLabel}
              placeholder={card.selectPlaceholder}
              disabled={disabled}
              value={selectValue}
              options={options.map(label => ({ value: label, label }))}
              onChange={values => {
                const nextItems = values as string[];
                const keepsOther = nextItems.includes(OTHER_OPTION);
                const nextDetail = keepsOther ? (fact.detail ?? null) : null;
                const hasContent = nextItems.length > 0 || Boolean(nextDetail?.trim());
                updateFact(card.key, {
                  state: hasContent ? 'Present' : 'Unknown',
                  items: nextItems,
                  detail: nextDetail,
                  severity: null,
                  verified: false,
                });
              }}
            />

            {otherChecked && (
              <div className={`clinical-fact-other-box clinical-fact-other-box--${card.key}`}>
                <div className="clinical-fact-other-head">
                  <span className="clinical-fact-other-label">{card.otherLabel}</span>
                  {!disabled && (
                    <Button
                      type="link"
                      size="small"
                      className="clinical-fact-other-clear"
                      onClick={() => {
                        const nextItems = selectedItems.filter(item => item !== OTHER_OPTION);
                        updateFact(card.key, {
                          state: nextItems.length > 0 ? 'Present' : 'Unknown',
                          items: nextItems,
                          detail: null,
                          severity: null,
                          verified: false,
                        });
                      }}
                    >
                      Bỏ
                    </Button>
                  )}
                </div>
                <Input.TextArea
                  aria-label={card.title}
                  placeholder={card.placeholder}
                  autoSize={{ minRows: 2, maxRows: 5 }}
                  value={fact.detail ?? ''}
                  maxLength={4000}
                  disabled={disabled}
                  onChange={event => {
                    const detail = event.target.value;
                    const nextItems = selectedItems.includes(OTHER_OPTION) ? selectedItems : [...selectedItems, OTHER_OPTION];
                    updateFact(card.key, {
                      state: detail.trim() || nextItems.length > 0 ? 'Present' : 'Unknown',
                      items: nextItems,
                      detail,
                      severity: null,
                      verified: false,
                    });
                  }}
                />
                <div className="clinical-fact-other-hint">{card.hint}</div>
              </div>
            )}
          </Card>
        );
      })}
    </div>
  );
}
