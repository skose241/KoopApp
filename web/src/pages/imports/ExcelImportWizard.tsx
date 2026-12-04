import { InboxOutlined } from '@ant-design/icons';
import {
  Alert,
  Button,
  Form,
  Modal,
  Result,
  Segmented,
  Space,
  Steps,
  Table,
  Typography,
  Upload,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { useRef, useState, type ReactNode } from 'react';
import {
  describeImportError,
  MAX_FILE_BYTES,
  type ImportError,
} from './importErrors';

type BaseRow = {
  rowNumber: number;
  status: string;
  errors: string[];
  warnings: string[];
};
type BaseReport<R> = { applied: boolean; rows: R[] };

type Props<R extends BaseRow, T extends BaseReport<R>> = {
  forbiddenText: string;
  /** Beklenen Excel başlıklarının açıklaması */
  expectedHeaders: ReactNode;
  preview: (file: File) => Promise<T | undefined>;
  apply: (file: File) => Promise<T | undefined>;
  columns: ColumnsType<R>;
  /** Önizleme sayaçları (Statistic'ler) */
  stats: (report: T) => ReactNode;
  errorCount: (report: T) => number;
  /** Uygulanınca gerçekten yazılacak satır sayısı; 0 ise "uygulanacak değişiklik yok" */
  changeCount: (report: T) => number;
  confirmText: (report: T) => string;
  resultText: (report: T) => string;
  nothingToDoText: string;
  onApplied: () => Promise<unknown> | void;
  /** Sonuç ekranındaki ek bağlantılar */
  resultExtra?: ReactNode;
};

// Üye içe aktarma ekranıyla aynı düzen: dosya -> önizleme -> onay -> sonuç.
// Hepsi-ya-da-hiçbiri: tek satırda hata varsa hiçbir kayıt yazılmaz ve "Uygula" kapalıdır.
export default function ExcelImportWizard<
  R extends BaseRow,
  T extends BaseReport<R>,
>({
  forbiddenText,
  expectedHeaders,
  preview,
  apply,
  columns: dataColumns,
  stats,
  errorCount,
  changeCount,
  confirmText,
  resultText,
  nothingToDoText,
  onApplied,
  resultExtra,
}: Props<R, T>) {
  const [file, setFile] = useState<File | null>(null);
  const [fileError, setFileError] = useState<string | null>(null);
  const [report, setReport] = useState<T | null>(null);
  const [result, setResult] = useState<T | null>(null);
  const [error, setError] = useState<ImportError | null>(null);
  const lastAction = useRef<'preview' | 'apply'>('preview');
  const [busy, setBusy] = useState(false);
  const [confirmOpen, setConfirmOpen] = useState(false);
  const [rowFilter, setRowFilter] = useState<'all' | 'error' | 'warning'>(
    'all',
  );

  const step = result ? 2 : report ? 1 : 0;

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
    if (!file) return;
    lastAction.current = 'preview';
    setError(null);
    setBusy(true);
    try {
      const data = await preview(file);
      if (data) {
        setRowFilter('all');
        setReport(data);
      }
    } catch (e) {
      setError(describeImportError(e, forbiddenText));
    } finally {
      setBusy(false);
    }
  };

  const onApply = async () => {
    if (!file) return;
    setConfirmOpen(false);
    lastAction.current = 'apply';
    setError(null);
    setBusy(true);
    try {
      const data = await apply(file);
      if (data) {
        if (data.applied) {
          setResult(data);
          await onApplied();
        } else {
          // Önizlemeden sonra veri değişmişse sunucu hata bulur ve HİÇBİR ŞEY yazmaz (yine de 200 döner)
          setReport(data);
          setError({
            title: 'Hatalı satırlar bulundu; hiçbir kayıt yazılmadı.',
            detail:
              'Dosyada hata olduğu için hiçbir değişiklik uygulanmadı. Hatalı satırlara bakıp Excel’i düzeltin ve tekrar yükleyin.',
          });
        }
      }
    } catch (e) {
      setError(describeImportError(e, forbiddenText));
    } finally {
      setBusy(false);
    }
  };

  const reset = () => {
    setFile(null);
    setReport(null);
    setResult(null);
    setError(null);
    setFileError(null);
  };

  const columns: ColumnsType<BaseRow> = [
    ...(dataColumns as ColumnsType<BaseRow>),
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

  const errors = report ? errorCount(report) : 0;
  const nothingToDo = report ? changeCount(report) === 0 : false;
  const rows = (report?.rows ?? []).filter((r) =>
    rowFilter === 'error'
      ? r.status === 'Error'
      : rowFilter === 'warning'
        ? r.warnings.length > 0
        : true,
  );

  return (
    <>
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
          <Alert
            type="info"
            showIcon
            title="Excel'de beklenen biçim"
            description={expectedHeaders}
          />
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
            <Button
              type="primary"
              disabled={!file}
              loading={busy}
              onClick={onPreview}
            >
              Önizle
            </Button>
          </Form>
        </Space>
      )}

      {step === 1 && report && (
        <Space orientation="vertical" size="large" style={{ width: '100%' }}>
          <Space size="large" wrap>
            {stats(report)}
          </Space>
          {errors > 0 ? (
            <Alert
              type="error"
              showIcon
              title="Hatalı satırlar var"
              description="Hatalı satır varken hiçbir kayıt yazılmaz. Excel'i düzeltip tekrar yükleyin."
            />
          ) : nothingToDo ? (
            <Alert type="info" showIcon title={nothingToDoText} />
          ) : null}
          <Segmented
            value={rowFilter}
            onChange={setRowFilter}
            options={[
              { label: 'Tüm satırlar', value: 'all' },
              { label: 'Yalnızca hatalı', value: 'error' },
              { label: 'Yalnızca uyarılı', value: 'warning' },
            ]}
          />
          <Table<BaseRow>
            rowKey="rowNumber"
            size="small"
            columns={columns}
            dataSource={rows}
            pagination={{ pageSize: 20, hideOnSinglePage: true }}
            locale={{ emptyText: 'Gösterilecek satır yok' }}
          />
          <Space>
            <Button onClick={reset}>Başka dosya seç</Button>
            <Button
              type="primary"
              disabled={errors > 0 || nothingToDo}
              loading={busy}
              onClick={() => setConfirmOpen(true)}
            >
              Uygula
            </Button>
          </Space>
        </Space>
      )}

      {step === 2 && result && (
        <Result
          status="success"
          title="İçe aktarma tamamlandı"
          subTitle={resultText(result)}
          extra={[
            resultExtra,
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
        {report && <p>{confirmText(report)} Onaylıyor musunuz?</p>}
      </Modal>
    </>
  );
}
