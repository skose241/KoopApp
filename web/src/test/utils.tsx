import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { MemoryRouter } from 'react-router-dom';
import App from '../App';
import type { AuthSessionResponse } from '../api/generated/model';
import { setSession } from '../auth/session';
import { server } from './server';

export const API = 'http://localhost:5080';

export const fakeSession = (
  accessToken = 'access-1',
  refreshToken = 'refresh-1',
  fullName = 'Test Kullanıcı',
): AuthSessionResponse => ({
  tokenType: 'Bearer',
  accessToken,
  accessTokenExpiresAtUtc: '2099-01-01T00:00:00Z',
  refreshToken,
  refreshTokenExpiresAtUtc: '2099-01-01T00:00:00Z',
  user: { id: 'u1', fullName },
});

// Giriş yapılmış durum + /api/me/permissions yanıtı
export const signInWith = (permissions: string[]) => {
  setSession(fakeSession());
  server.use(
    http.get(`${API}/api/me/permissions`, () =>
      HttpResponse.json({ userId: 'u1', permissions }),
    ),
  );
};

// Tüm uygulamayı (rotalar + oturum koruması) verilen adreste çizer
export const renderApp = (route: string) =>
  render(
    <QueryClientProvider
      client={
        new QueryClient({ defaultOptions: { queries: { retry: false } } })
      }
    >
      <MemoryRouter initialEntries={[route]}>
        <App />
      </MemoryRouter>
    </QueryClientProvider>,
  );

// Input.OTP kutularına rakamları tek tek yazar
export const typeOtp = async (
  user: { type: (el: Element, text: string) => Promise<void> },
  digits: string,
  nth = 0,
) => {
  const boxes = document.querySelectorAll('input.ant-otp-input');
  const start = nth * 6;
  for (let i = 0; i < digits.length; i++) {
    await user.type(boxes[start + i], digits[i]);
  }
};

// Başlığı verilen onay penceresini (Modal) bulur. (Çekmece de role=dialog olduğundan başlığa bakılır.)
export const findModal = (title: string) =>
  waitFor(() => {
    const modal = screen
      .getAllByRole('dialog')
      .find(
        (el) => el.querySelector('.ant-modal-title')?.textContent === title,
      );
    if (!modal) throw new Error(`"${title}" penceresi yok`);
    return modal;
  });
