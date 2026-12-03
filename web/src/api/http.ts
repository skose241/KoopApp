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

  // Orval fetch istemcisi { data, status, headers } şeklinde bir nesne bekler.
  const body = [204, 205, 304].includes(response.status)
    ? null
    : await response.text();
  const data = body ? JSON.parse(body) : {};

  // Başarısız yanıtları hataya çeviriyoruz ki TanStack Query `isError` olarak görsün.
  if (!response.ok) {
    throw new ApiError(response.status, data);
  }

  return { data, status: response.status, headers: response.headers } as T;
};

export class ApiError extends Error {
  readonly status: number;
  readonly body: unknown;

  constructor(status: number, body: unknown) {
    super(`API hatası (HTTP ${status})`);
    this.status = status;
    this.body = body;
  }
}
