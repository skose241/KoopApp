// Orval'ın ürettiği tüm istemci fonksiyonları isteği bu fonksiyon üzerinden yapar.
// Taban adres ve (ileride) kimlik doğrulama başlığı tek yerde yönetilsin diye böyle.

const API_BASE_URL: string =
  import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5080';

export const customFetch = async <T>(
  url: string,
  options: RequestInit,
): Promise<T> => {
  const headers = new Headers(options.headers);

  // TODO(Faz 1): Giriş (JWT) eklendiğinde erişim belirtecini buraya ekle:
  //   headers.set('Authorization', `Bearer ${accessToken}`);
  // 401 gelirse refresh token ile yenileme de burada yapılacak.

  const response = await fetch(`${API_BASE_URL}${url}`, {
    ...options,
    headers,
  });

  // Gövde yoksa (204/205/304 ya da boş yanıt) `undefined` döneriz: "veri yok" ile
  // "boş nesne geldi" ayrılabilsin; `{}` dönmek tip güvenliğini sessizce bozardı.
  const text = [204, 205, 304].includes(response.status)
    ? ''
    : await response.text();

  let data: unknown = undefined;
  if (text) {
    try {
      data = JSON.parse(text);
    } catch {
      // Ör. bir proxy'nin ya da yük dengeleyicinin HTML hata sayfası.
      // Ham SyntaxError yerine, durum kodunu taşıyan anlaşılır bir hata veriyoruz.
      throw new ApiError(response.status, undefined, {
        title: 'Sunucudan beklenmeyen yanıt alındı',
      });
    }
  }

  // Başarısız yanıtları hataya çeviriyoruz ki TanStack Query `isError` olarak görsün.
  if (!response.ok) {
    throw new ApiError(response.status, data);
  }

  // Orval fetch istemcisi { data, status, headers } şeklinde bir nesne bekler.
  return { data, status: response.status, headers: response.headers } as T;
};

// Backend hataları RFC 9457 "problem details" biçiminde döner
// (application/problem+json): title, detail ve doğrulama için errors alanı.
// Faz 1'de form hatalarını `errors` üzerinden alan alan göstereceğiz.
export type ProblemDetails = {
  title?: string;
  detail?: string;
  errors?: Record<string, string[]>;
};

export class ApiError extends Error {
  readonly status: number;
  readonly body: unknown;
  readonly title?: string;
  readonly detail?: string;
  readonly errors?: Record<string, string[]>;

  constructor(status: number, body: unknown, problem?: ProblemDetails) {
    const p = problem ?? extractProblem(body);
    super(p.title ?? `API hatası (HTTP ${status})`);
    this.status = status;
    this.body = body;
    this.title = p.title;
    this.detail = p.detail;
    this.errors = p.errors;
  }
}

const extractProblem = (body: unknown): ProblemDetails => {
  if (typeof body !== 'object' || body === null) return {};
  const b = body as Record<string, unknown>;
  return {
    title: typeof b.title === 'string' ? b.title : undefined,
    detail: typeof b.detail === 'string' ? b.detail : undefined,
    errors:
      typeof b.errors === 'object' && b.errors !== null
        ? (b.errors as Record<string, string[]>)
        : undefined,
  };
};
