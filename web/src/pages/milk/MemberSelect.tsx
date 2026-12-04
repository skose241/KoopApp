import { Select } from 'antd';
import { useState } from 'react';
import { useListMembers } from '../../api/generated/koopapp';
import { useDebouncedValue } from '../../hooks/useDebouncedValue';

// Üye süzgeci: ad ya da üye koduyla arar (sunucu tarafında, ilk 20 sonuç).
export default function MemberSelect({
  value,
  onChange,
}: {
  value?: string;
  onChange: (memberId: string | undefined) => void;
}) {
  const [text, setText] = useState('');
  const search = useDebouncedValue(text.trim());
  const { data, isFetching } = useListMembers({
    search: search || undefined,
    page: 1,
    pageSize: 20,
  });
  const options =
    data?.status === 200
      ? data.data.items.map((m) => ({
          value: m.id,
          label: `${m.memberCode} — ${m.fullName}`,
        }))
      : [];

  return (
    <Select
      allowClear
      showSearch={{ filterOption: false, onSearch: setText }}
      placeholder="Tüm üyeler (ad ya da kod ile ara)"
      style={{ minWidth: 280 }}
      loading={isFetching}
      value={value}
      options={options}
      onChange={(v) => onChange(v)}
      onClear={() => onChange(undefined)}
      aria-label="Üye"
    />
  );
}
