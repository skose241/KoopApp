import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { server } from '../test/server';
import SystemStatusPage from './SystemStatusPage';

const API = 'http://localhost:5080/api/system/status';

// Her testte temiz bir cache; retry kapalı ki hata testi 1 sn+ beklemesin.
const renderPage = () =>
  render(
    <QueryClientProvider
      client={
        new QueryClient({ defaultOptions: { queries: { retry: false } } })
      }
    >
      <SystemStatusPage />
    </QueryClientProvider>,
  );

describe('SystemStatusPage', () => {
  it('başarılı yanıtta veritabanını "Bağlı" gösterir ve saati Türkiye saatine çevirir', async () => {
    server.use(
      http.get(API, () =>
        HttpResponse.json({
          apiVersion: '1.0.0',
          environment: 'Development',
          serverTimeUtc: '2026-12-03T09:30:15Z',
          database: { connected: true, provider: 'Npgsql', error: null },
        }),
      ),
    );

    renderPage();

    expect(await screen.findByText('Bağlı')).toBeInTheDocument();
    expect(screen.getByText('1.0.0')).toBeInTheDocument();
    // UTC 09:30:15 => Türkiye (UTC+3) 12:30:15
    expect(screen.getByText('03.12.2026 12:30:15')).toBeInTheDocument();
  });

  it('veritabanı bağlı değilse "Bağlantı yok" ve hata metnini gösterir', async () => {
    server.use(
      http.get(API, () =>
        HttpResponse.json({
          apiVersion: '1.0.0',
          environment: 'Development',
          serverTimeUtc: '2026-12-03T09:30:15Z',
          database: { connected: false, provider: null, error: 'timeout' },
        }),
      ),
    );

    renderPage();

    expect(await screen.findByText('Bağlantı yok')).toBeInTheDocument();
    expect(screen.getByText('timeout')).toBeInTheDocument();
  });

  it('API hata döndürdüğünde Türkçe hata mesajı ve "Tekrar dene" butonunu gösterir', async () => {
    server.use(http.get(API, () => HttpResponse.error()));

    renderPage();

    expect(await screen.findByText('Sunucuya ulaşılamadı')).toBeInTheDocument();
    expect(
      screen.getByRole('button', { name: /Tekrar dene/ }),
    ).toBeInTheDocument();
  });

  it('Development dışında yalnızca durum ve bağlantı gelirse alanlar "—" gösterilir', async () => {
    server.use(
      http.get(API, () =>
        HttpResponse.json({
          status: 'ok',
          database: { connected: true, error: null },
        }),
      ),
    );
    renderPage();
    expect(await screen.findByText('Bağlı')).toBeInTheDocument();
    expect(screen.getAllByText('—')).toHaveLength(3);
  });
});
