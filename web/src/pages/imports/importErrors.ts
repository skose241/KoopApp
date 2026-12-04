import { ApiError } from '../../api/http';
import { ErrorCodes } from '../login/authErrors';

// Dosya düzeyi hata (400: eksik başlık, okunamayan dosya, çok satır...) ya da bağlantı sorunu
export type ImportError = {
  title: string;
  detail?: string;
  retryable?: boolean;
};

export const MAX_FILE_BYTES = 5 * 1024 * 1024; // backend sınırıyla aynı (5 MB)

// Dosya düzeyi hata (400) ve çakışma/meşgul (429/409) durumları code'a göre ayrılır;
// meşgul/çakışmada kullanıcı "Tekrar dene" ile aynı işlemi yineleyebilir.
export const describeImportError = (
  error: unknown,
  forbiddenText: string,
): ImportError => {
  if (error instanceof ApiError) {
    if (error.status === 403) return { title: forbiddenText };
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
