import { InboxOutlined } from '@ant-design/icons';
import { useQueryClient } from '@tanstack/react-query';
import {
  Alert,
  Button,
  Card,
  DatePicker,
  Form,
  Modal,
  Result,
  Segmented,
  Space,
  Statistic,
  Steps,
  Table,
  Tag,
  Typography,
  Upload,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import type { Dayjs } from 'dayjs';
import { useRef, useState } from 'react';
import { Link } from 'react-router-dom';
import {
  importMembers,
  previewMemberImport,
} from '../../api/generated/koopapp';
import type {
  MemberImportReport,
  MemberImportRowResult,
} from '../../api/generated/model';
import { ApiError } from '../../api/http';
import { ErrorCodes } from '../login/authErrors';

const MAX_FILE_BYTES = 5 * 1024 * 1024; // backend sınırıyla aynı (5 MB)
const PERIOD_FORMAT = 'YYYY-MM'; // backend `openingBalancePeriod` biçimi

const statusLabel: Record<
  MemberImportRowResult['status'],
  { text: string; color: string }
> = {
  Create: { text: 'Eklenecek', color: 'green' },
  Update: { text: 'Güncellenecek', color: 'blue' },
  Unchanged: { text: 'Değişmeyecek', color: 'default' },
  Error: { text: 'Hatalı', color: 'red' },
};

// Dosya düzeyi hata (400: eksik başlık, okunamayan dosya, çok satır...) ya da bağlantı sorunu
type ImportError = { title: string; detail?: string; retryable?: boolean };

// Dosya düzeyi hata (400) ve çakışma/meşgul (429/409) durumları code'a göre ayrılır;
// meşgul/çakışmada kullanıcı "Tekrar dene" ile aynı işlemi yineleyebilir.
const describeError = (error: unknown): ImportError => {
  if (error instanceof ApiError) {
    if (error.status === 403) return { title: 'Üye içe aktarma yetkiniz yok.' };
    if (error.status === 413)
      return { title: 'Dosya çok büyük (en fazla 5 MB).' };
    const retryable =
      error.code === ErrorCodes.ImportBusy ||
      error.code === ErrorCodes.ImportConflict;
    const fieldErrors = Object.values(error.errors ?? {}).flat();
    return {
      title: error.title ?? 'Dosya işlenemedi.',
      detail:
        error.detail ??
        (fieldErrors.length ? fieldErrors.join(' ') : undefined),
      retryable,
    };
  }
  return {
    title: 'Sunucuya ulaşılamadı. Lütfen tekrar deneyin.',
    retryable: true,
  };
};

export default function MemberImportPage() {
  const queryClient = useQueryClient();
  const [file, setFile] = useState<File | null>(null);
  const [period, setPeriod] = useState<Dayjs | null>(null);
  const [fileError, setFileError] = useState<string | null>(null);
  const [report, setReport] = useState<MemberImportReport | null>(null);
  const [result, setResult] = useState<MemberImportReport | null>(null);
  const [error, setError] = useState<ImportError | null>(null);
  // "Tekrar dene" hangi işlemi yinelesin
  const lastAction = useRef<'preview' | 'apply'>('preview');
  const [busy, setBusy] = useState(false);
  const [confirmOpen, setConfirmOpen] = useState(false);
  const [rowFilter, setRowFilter] = useState<'all' | 'error' | 'warning'>(
    'all',
  );

  const step = result ? 2 : report ? 1 : 0;
  const periodValue = period?.format(PERIOD_FORMAT);

  const beforeUpload = (candidate: File) => {
    setFileError(null);
    // Neden istemcide de: büyük/yanlış dosyayı yüklemeden uyarmak. Sunucu yine son sözü söyler.
    if (!candidate.name.toLowerCase().endsWith('.xlsx')) {
      setFileError('Yalnızca .xlsx (Excel) dosyası yüklenebilir.');
      return Upload.LIST_IGNORE;
    }
    if (candidate.size > MAX_FILE_BYTES) {
      setFileError('Dosya en fazla 5 MB olabilir.');
      return Upload.LIST_IGNORE;
    }
    setFile(candidate);
    return false; // otomatik yükleme yok; "Önizle"ye basınca gönderilir
  };

  const onPreview = async () => {
    if (!file || !periodValue) return;
    lastAction.current = 'preview';
    setError(null);
    setBusy(true);
    try {
      const res = await previewMemberImport({
        file,
        openingBalancePeriod: periodValue,
      });
      if (res.status === 200) {
        setRowFilter('all');
        setReport(res.data);
      }
    } catch (e) {
      setError(describeError(e));
    } finally {
      setBusy(false);
    }
  };

  const onApply = async () => {
    if (!file || !periodValue) return;
    setConfirmOpen(false);
    lastAction.current = 'apply';
    setError(null);
    setBusy(true);
    try {
      const res = await importMembers({
        file,
        openingBalancePeriod: periodValue,
      });
      if (res.status === 200) {
        if (res.data.applied) {
          setResult(res.data);
          // Üye listesi değişti: açık önbelleği bayatlat
          await queryClient.invalidateQueries({ queryKey: ['/api/members'] });
        } else {
          // Önizlemeden sonra dosya/veri değişmişse sunucu hata bulup hiçbir şey yazmaz
          setReport(res.data);
          setError({
            title: 'Hatalı satırlar bulundu; hiçbir kayıt yazılmadı.',
          });
        }
      }
    } catch (e) {
      setError(describeError(e));
    } finally {
      setBusy(false);
    }
  };

  const reset = () => {
    setFile(null);
    setPeriod(null);
    setReport(null);
    setResult(null);
    setError(null);
    setFileError(null);
  };

  return (
    <Card title="Üye İçe Aktarma (Excel)">
      <Steps
        size="small"
        current={step}
        style={{ marginBottom: 24 }}
        items={[{ title: 'Dosya' }, { title: 'Önizleme' }, { title: 'Sonuç' }]}
      />

      {error && (
        <Alert
          type="error"
          showIcon
          style={{ marginBottom: 16 }}
          title={error.title}
          description={error.detail}
          action={
            error.retryable ? (
              <Button
                onClick={() =>
                  lastAction.current === 'apply' ? onApply() : onPreview()
                }
              >
                Tekrar dene
              </Button>
            ) : undefined
          }
        />
      )}

      {step === 0 && (
        <Space orientation="vertical" size="large" style={{ width: '100%' }}>
          <ExpectedHeaders />
          <Form layout="vertical" requiredMark={false}>
            <Form.Item
              label="Excel dosyası (.xlsx, en fazla 5 MB)"
              validateStatus={fileError ? 'error' : undefined}
              help={fileError}
            >
              <Upload.Dragger
                accept=".xlsx"
                maxCount={1}
                beforeUpload={beforeUpload}
                fileList={
                  file ? [{ uid: '-1', name: file.name, status: 'done' }] : []
                }
                onRemove={() => setFile(null)}
              >
                <p className="ant-upload-drag-icon">
                  <InboxOutlined />
                </p>
                <p className="ant-upload-text">
                  Dosyayı buraya sürükleyin ya da tıklayıp seçin
                </p>
              </Upload.Dragger>
            </Form.Item>
            <Form.Item
              label="Açılış bakiyesi dönemi"
              extra="Devir borcunun düşüleceği ilk hakediş ayı."
              required
            >
              <DatePicker
                picker="month"
                format={PERIOD_FORMAT}
                value={period}
                onChange={setPeriod}
                placeholder="Ay seçin"
                allowClear={false}
              />
            </Form.Item>
            <Button
              type="primary"
              disabled={!file || !period}
              loading={busy}
              onClick={onPreview}
            >
              Önizle
            </Button>
          </Form>
        </Space>
      )}

      {step === 1 && report && (
        <PreviewStep
          report={report}
          rowFilter={rowFilter}
          onRowFilter={setRowFilter}
          busy={busy}
          onBack={reset}
          onApply={() => setConfirmOpen(true)}
        />
      )}

      {step === 2 && result && (
        <Result
          status="success"
          title="İçe aktarma tamamlandı"
          subTitle={`${result.summary.create} üye eklendi, ${result.summary.update} üye güncellendi, ${result.summary.unchanged} üye değişmedi.`}
          extra={[
            <Link key="list" to="/uyeler">
              <Button type="primary">Üyeler listesine git</Button>
            </Link>,
            <Button key="again" onClick={reset}>
              Yeni dosya yükle
            </Button>,
          ]}
        />
      )}

      <Modal
        title="İçe aktarmayı onayla"
        open={confirmOpen}
        okText="Onaylıyorum"
        cancelText="Vazgeç"
        onOk={onApply}
        onCancel={() => setConfirmOpen(false)}
      >
        {report && (
          <p>
            {report.summary.create} üye eklenecek, {report.summary.update} üye
            güncellenecek. Onaylıyor musunuz?
          </p>
        )}
      </Modal>
    </Card>
  );
}

function ExpectedHeaders() {
  return (
    <Alert
      type="info"
      showIcon
      title="Excel'de beklenen sütun başlıkları"
      description={
        <>
          <div>
            Zorunlu: <b>Üye Kodu</b>, <b>TC Kimlik No</b>, <b>Adı Soyadı</b>,{' '}
            <b>Cep Telefonu</b>, <b>Önceki Dönem Devir Borcu (₺)</b>
          </div>
          <div>
            İsteğe bağlı: <b>Mahalle / Mevki</b>. (Hesap Durumu sütunu varsa yok
            sayılır.)
          </div>
          <div>
            Başlık satırı otomatik bulunur; sütun sırası önemli değildir. Üye
            kodu AAA-123 biçimindedir. En fazla 5.000 satır.
          </div>
        </>
      }
    />
  );
}

function PreviewStep({
  report,
  rowFilter,
  onRowFilter,
  busy,
  onBack,
  onApply,
}: {
  report: MemberImportReport;
  rowFilter: 'all' | 'error' | 'warning';
  onRowFilter: (v: 'all' | 'error' | 'warning') => void;
  busy: boolean;
  onBack: () => void;
  onApply: () => void;
}) {
  const { summary } = report;
  const hasErrors = summary.error > 0;
  const nothingToDo = summary.create + summary.update === 0;

  const rows = report.rows.filter((r) =>
    rowFilter === 'error'
      ? r.status === 'Error'
      : rowFilter === 'warning'
        ? r.warnings.length > 0
        : true,
  );

  const columns: ColumnsType<MemberImportRowResult> = [
    { title: 'Satır no', dataIndex: 'rowNumber', width: 90 },
    { title: 'Üye kodu', dataIndex: 'memberCode', width: 130 },
    { title: 'Ad Soyad', dataIndex: 'fullName' },
    {
      title: 'Durum',
      dataIndex: 'status',
      width: 150,
      render: (s: MemberImportRowResult['status']) => (
        <Tag color={statusLabel[s].color}>{statusLabel[s].text}</Tag>
      ),
    },
    {
      title: 'Mesajlar',
      key: 'messages',
      render: (_, row) => (
        <>
          {row.errors.map((m) => (
            <div key={`e-${m}`}>
              <Typography.Text type="danger">{m}</Typography.Text>
            </div>
          ))}
          {row.warnings.map((m) => (
            <div key={`w-${m}`}>
              <Typography.Text type="warning">{m}</Typography.Text>
            </div>
          ))}
        </>
      ),
    },
  ];

  return (
    <Space orientation="vertical" size="large" style={{ width: '100%' }}>
      <Space size="large" wrap>
        <Statistic title="Eklenecek" value={summary.create} />
        <Statistic title="Güncellenecek" value={summary.update} />
        <Statistic title="Değişmeyecek" value={summary.unchanged} />
        <Statistic
          title="Hatalı"
          value={summary.error}
          styles={{ content: { color: hasErrors ? '#cf1322' : undefined } }}
        />
        <Statistic title="Uyarı" value={summary.warningCount} />
      </Space>

      {hasErrors ? (
        <Alert
          type="error"
          showIcon
          title="Hatalı satırlar var"
          description="Hatalı satır varken hiçbir kayıt yazılmaz. Excel'i düzeltip tekrar yükleyin."
        />
      ) : nothingToDo ? (
        <Alert
          type="info"
          showIcon
          title="Uygulanacak değişiklik yok; tüm üyeler zaten güncel."
        />
      ) : null}

      <Segmented
        value={rowFilter}
        onChange={onRowFilter}
        options={[
          { label: 'Tüm satırlar', value: 'all' },
          { label: 'Yalnızca hatalı', value: 'error' },
          { label: 'Yalnızca uyarılı', value: 'warning' },
        ]}
      />
      <Table<MemberImportRowResult>
        rowKey="rowNumber"
        size="small"
        columns={columns}
        dataSource={rows}
        pagination={{ pageSize: 20, hideOnSinglePage: true }}
        locale={{ emptyText: 'Gösterilecek satır yok' }}
      />

      <Space>
        <Button onClick={onBack}>Başka dosya seç</Button>
        <Button
          type="primary"
          disabled={hasErrors || nothingToDo}
          loading={busy}
          onClick={onApply}
        >
          Uygula
        </Button>
      </Space>
    </Space>
  );
}
