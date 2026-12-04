import { useQueryClient } from '@tanstack/react-query';
import { Button, Statistic, Tag } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { Link } from 'react-router-dom';
import { importMilk, previewMilkImport } from '../../api/generated/koopapp';
import type {
  MilkImportReport,
  MilkImportRowResult,
} from '../../api/generated/model';
import { formatDate, formatKg } from '../../format';
import { invalidateMilk } from '../milk/invalidate';
import { shiftLabel } from '../milk/milkLabels';
import ExcelImportWizard from './ExcelImportWizard';

const statusLabel: Record<
  MilkImportRowResult['status'],
  { text: string; color: string }
> = {
  Create: { text: 'Eklenecek', color: 'green' },
  Unchanged: { text: 'Değişmeyecek', color: 'default' },
  Error: { text: 'Hatalı', color: 'red' },
};

const columns: ColumnsType<MilkImportRowResult> = [
  { title: 'Satır no', dataIndex: 'rowNumber', width: 90 },
  {
    title: 'Üye kodu',
    dataIndex: 'memberCode',
    render: (c: string | null) => c ?? '—',
  },
  {
    title: 'Tarih',
    dataIndex: 'date',
    render: (d: string | null) => (d ? formatDate(d) : '—'),
  },
  {
    title: 'Vardiya',
    dataIndex: 'shift',
    render: (s: MilkImportRowResult['shift']) => (s ? shiftLabel[s] : '—'),
  },
  {
    title: 'Miktar',
    dataIndex: 'quantityKg',
    align: 'right',
    render: (v: number | null) => (v === null ? '—' : formatKg(v)),
  },
  {
    title: 'Durum',
    dataIndex: 'status',
    width: 130,
    render: (s: MilkImportRowResult['status']) => (
      <Tag color={statusLabel[s].color}>{statusLabel[s].text}</Tag>
    ),
  },
];

export default function MilkImportTab() {
  const queryClient = useQueryClient();
  return (
    <ExcelImportWizard<MilkImportRowResult, MilkImportReport>
      forbiddenText="Süt kayıtlarını içe aktarma yetkiniz yok."
      expectedHeaders={
        <>
          <div>
            <b>Gunluk_Sut_Kayitlari</b> sayfası: üye kodu, tarih, vardiya ve
            miktar (kg). Üye koduyla eşleştirilir; bilinmeyen üye kodu hatadır.
          </div>
          <div>
            Tekrar yüklenebilir: aynı üye, tarih ve vardiya için aynı miktar
            atlanır; <b>farklı</b> miktar hata sayılır (üzerine yazılmaz, elle
            düzeltilir).
          </div>
          <div>Yüklenen kayıtların kaynağı “Excel” olarak işaretlenir.</div>
        </>
      }
      preview={async (file) => {
        const res = await previewMilkImport({ file });
        return res.status === 200 ? res.data : undefined;
      }}
      apply={async (file) => {
        const res = await importMilk({ file });
        return res.status === 200 ? res.data : undefined;
      }}
      columns={columns}
      stats={(r) => (
        <>
          <Statistic title="Eklenecek kayıt" value={r.summary.create} />
          <Statistic
            title="Eklenecek toplam süt"
            value={formatKg(r.summary.createKg)}
          />
          <Statistic title="Değişmeyecek" value={r.summary.unchanged} />
          <Statistic
            title="Hatalı"
            value={r.summary.error}
            styles={{
              content: { color: r.summary.error > 0 ? '#cf1322' : undefined },
            }}
          />
          <Statistic title="Uyarı" value={r.summary.warningCount} />
        </>
      )}
      errorCount={(r) => r.summary.error}
      changeCount={(r) => r.summary.create}
      nothingToDoText="Uygulanacak değişiklik yok; tüm kayıtlar zaten sistemde."
      confirmText={(r) =>
        `${r.summary.create} süt kaydı eklenecek (toplam ${formatKg(r.summary.createKg)}).`
      }
      resultText={(r) =>
        `${r.summary.create} süt kaydı eklendi, ${r.summary.unchanged} kayıt zaten vardı.`
      }
      onApplied={() => invalidateMilk(queryClient)}
      resultExtra={
        <Link key="list" to="/sut-kayitlari">
          <Button type="primary">Süt kayıtlarına git</Button>
        </Link>
      }
    />
  );
}
