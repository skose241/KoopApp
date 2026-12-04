import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it, vi } from 'vitest';
import { Permissions } from '../../auth/permissions';
import { server } from '../../test/server';
import {
  makePrice,
  makeProduct,
  makeSupplier,
  milkProduct,
} from '../../test/faz2Fixtures';
import { problem } from '../../test/userFixtures';
import { API, findModal, renderApp, signInWith } from '../../test/utils';

// Grafik çizimi canvas ister (jsdom'da yok); testte yalnızca aldığı noktalar doğrulanır.
vi.mock('./PriceChart', () => ({
  default: ({ points, to }: { points: unknown[]; to: string }) => (
    <div data-testid="price-chart">
      {points.length} nokta, bitiş {to}
    </div>
  ),
}));

const VIEW = [Permissions.PricesCurrentView];
const MANAGE = [
  Permissions.PricesCurrentView,
  Permissions.ContractsPricesManage,
];

const serveProducts = (products = [makeProduct(), milkProduct()]) => {
  const calls: URLSearchParams[] = [];
  server.use(
    http.get(`${API}/api/products`, ({ request }) => {
      calls.push(new URL(request.url).searchParams);
      return HttpResponse.json(products);
    }),
    http.get(`${API}/api/suppliers`, () => HttpResponse.json([makeSupplier()])),
  );
  return calls;
};

const serveDetail = (prices = [makePrice()]) => {
  const priceCalls: URLSearchParams[] = [];
  const historyCalls: URLSearchParams[] = [];
  server.use(
    http.get(`${API}/api/products/:id/prices`, ({ request }) => {
      const params = new URL(request.url).searchParams;
      priceCalls.push(params);
      return HttpResponse.json(
        params.get('includeCancelled') === 'true'
          ? prices
          : prices.filter((p) => !p.isCancelled),
      );
    }),
    http.get(`${API}/api/products/:id/price-history`, ({ request }) => {
      historyCalls.push(new URL(request.url).searchParams);
      return HttpResponse.json({
        productId: 'p-feed',
        productName: 'Besi Yemi',
        unit: 'Bag',
        from: '2026-01-01',
        to: '2026-12-04',
        points: [
          { effectiveFrom: '2026-10-01', unitPrice: 1200 },
          { effectiveFrom: '2026-11-01', unitPrice: 1250.5 },
        ],
      });
    }),
  );
  return { priceCalls, historyCalls };
};

describe('Fiyatlar: görüntüleme (herkese açık)', () => {
  it('izni olmayan düzenleme düğmelerini görmez; fiyat Türkçe biçimlenir', async () => {
    signInWith(VIEW);
    const calls = serveProducts();
    renderApp('/fiyatlar');

    expect(await screen.findByText('Besi Yemi')).toBeInTheDocument();
    expect(screen.getByText(/₺1\.250,50 \/ çuval/)).toBeInTheDocument();
    // Birim fiyat 4 ondalığa kadar gösterilir
    expect(screen.getByText(/₺18,755 \/ kg/)).toBeInTheDocument();
    expect(screen.getByText('Örnek Yem A.Ş.')).toBeInTheDocument();

    expect(
      screen.queryByRole('button', { name: 'Ürün ekle' }),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByRole('button', { name: 'Düzenle' }),
    ).not.toBeInTheDocument();
    // Pasif ürünler yalnızca yönetebilene istenir
    expect(calls[0].get('includeInactive')).toBeNull();
  });

  it('fiyat tanımlı olmayan ürün açıkça belirtilir', async () => {
    signInWith(VIEW);
    serveProducts([makeProduct({ currentUnitPrice: null })]);
    renderApp('/fiyatlar');
    expect(await screen.findByText('Fiyat tanımlı değil')).toBeInTheDocument();
  });

  it('ürün ayrıntısında geçmiş tablosu ve grafik gelir; iptaller isteğe bağlı gösterilir', async () => {
    signInWith(VIEW);
    serveProducts();
    const { priceCalls, historyCalls } = serveDetail([
      makePrice(),
      makePrice({
        id: 'pr0',
        effectiveFrom: '2026-10-01',
        unitPrice: 999,
        isCancelled: true,
        cancelReason: 'Yanlış yazıldı',
      }),
    ]);
    renderApp('/fiyatlar');
    const user = userEvent.setup();

    await user.click(await screen.findByText('Besi Yemi'));
    expect(await screen.findByTestId('price-chart')).toHaveTextContent(
      '2 nokta',
    );
    expect(historyCalls[0].get('from')).toBeTruthy();
    expect(historyCalls[0].get('to')).toBeTruthy();
    // Fiyat görenin yönetim düğmesi yok
    expect(
      screen.queryByRole('button', { name: 'Fiyat ekle' }),
    ).not.toBeInTheDocument();
    expect(screen.queryByText('İptal edildi')).not.toBeInTheDocument();
    expect(priceCalls[0].get('includeCancelled')).toBe('false');

    await user.click(
      screen.getByRole('switch', { name: 'İptal edilen fiyatları göster' }),
    );
    expect(await screen.findByText('İptal edildi')).toBeInTheDocument();
    await waitFor(() =>
      expect(priceCalls.some((c) => c.get('includeCancelled') === 'true')).toBe(
        true,
      ),
    );
  });
});

describe('Fiyatlar: Muhasebe (Contracts.Prices.Manage)', () => {
  it('pasif ürünler istenir; düzenleme düğmeleri görünür', async () => {
    signInWith(MANAGE);
    const calls = serveProducts();
    renderApp('/fiyatlar');
    expect(
      await screen.findByRole('button', { name: 'Ürün ekle' }),
    ).toBeInTheDocument();
    await screen.findByText('Besi Yemi');
    expect(calls.some((c) => c.get('includeInactive') === 'true')).toBe(true);
    expect(screen.getAllByRole('button', { name: 'Düzenle' })).toHaveLength(2);
  });

  it('yeni ürün eklenir; süt kategorisi seçenekte yoktur', async () => {
    signInWith(MANAGE);
    serveProducts();
    let body: Record<string, unknown> | undefined;
    server.use(
      http.post(`${API}/api/products`, async ({ request }) => {
        body = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json(makeProduct({ id: 'new' }), { status: 201 });
      }),
    );
    renderApp('/fiyatlar');
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Ürün ekle' }));
    const modal = await findModal('Ürün ekle');
    await user.type(within(modal).getByLabelText('Ürün kodu'), 'GUB-1');
    await user.type(within(modal).getByLabelText('Ürün adı'), 'Üre Gübresi');
    await user.click(within(modal).getByLabelText('Kategori'));
    expect(screen.queryByTitle('Süt')).not.toBeInTheDocument();
    await user.click(await screen.findByTitle('Gübre'));
    expect(within(modal).getByText(/Fiyat birimi: çuval/)).toBeInTheDocument();
    await user.click(within(modal).getByRole('button', { name: 'Kaydet' }));

    await waitFor(() => expect(body).toBeDefined());
    expect(body).toMatchObject({
      code: 'GUB-1',
      name: 'Üre Gübresi',
      category: 'Fertilizer',
    });
  });

  it('süt ürünü düzenlenirken pasifleştirme kapalıdır ve kod/kategori sabittir', async () => {
    signInWith(MANAGE);
    serveProducts([milkProduct()]);
    renderApp('/fiyatlar');
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Düzenle' }));
    const modal = await findModal('Ürünü düzenle');
    expect(within(modal).getByText(/Süt ürünü sabittir/)).toBeInTheDocument();
    expect(within(modal).getByLabelText('Ürün kodu')).toBeDisabled();
    expect(within(modal).getByRole('switch')).toBeDisabled();
  });

  it('ürün kodu çakışmasında (409) Türkçe mesaj gösterilir', async () => {
    signInWith(MANAGE);
    serveProducts([makeProduct()]);
    server.use(
      http.put(`${API}/api/products/p-feed`, () =>
        problem(409, 'product_code_in_use'),
      ),
    );
    renderApp('/fiyatlar');
    const user = userEvent.setup();
    await user.click(await screen.findByRole('button', { name: 'Düzenle' }));
    const modal = await findModal('Ürünü düzenle');
    await user.click(within(modal).getByRole('button', { name: 'Kaydet' }));
    expect(
      await within(modal).findByText(/ürün kodu başka bir üründe/),
    ).toBeInTheDocument();
  });

  it('fiyat eklenir (ileri tarih serbest); aynı tarih çakışması mesajla gösterilir', async () => {
    signInWith(MANAGE);
    serveProducts([makeProduct()]);
    serveDetail();
    const bodies: Record<string, unknown>[] = [];
    server.use(
      http.post(`${API}/api/products/p-feed/prices`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        return bodies.length === 1
          ? problem(409, 'price_exists')
          : HttpResponse.json(makePrice({ id: 'new' }), { status: 201 });
      }),
    );
    renderApp('/fiyatlar');
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Fiyat ekle' }));
    const modal = await findModal('Fiyat ekle — Besi Yemi');
    const date = within(modal).getByLabelText('Geçerlilik başlangıç tarihi');
    await user.clear(date);
    await user.type(date, '01.01.2027{Enter}');
    await user.type(within(modal).getByLabelText(/Birim fiyat/), '1300,5');
    await user.click(
      within(modal).getByRole('button', { name: 'Fiyatı ekle' }),
    );

    expect(
      await within(modal).findByText(/zaten bir fiyat var/),
    ).toBeInTheDocument();
    expect(bodies[0]).toEqual({
      effectiveFrom: '2027-01-01',
      unitPrice: 1300.5,
    });

    await user.click(
      within(modal).getByRole('button', { name: 'Fiyatı ekle' }),
    );
    await waitFor(() => expect(bodies).toHaveLength(2));
  });

  it('fiyat iptali gerekçesiz yapılamaz; gerekçeyle gönderilir', async () => {
    signInWith(MANAGE);
    serveProducts([makeProduct()]);
    serveDetail();
    let body: Record<string, unknown> | undefined;
    server.use(
      http.post(`${API}/api/prices/pr1/cancel`, async ({ request }) => {
        body = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json(makePrice({ isCancelled: true }));
      }),
    );
    renderApp('/fiyatlar');
    const user = userEvent.setup();

    await user.click(await screen.findByText('Besi Yemi'));
    await user.click(await screen.findByRole('button', { name: 'İptal et' }));
    const modal = await findModal('Fiyatı iptal et');
    await user.click(
      within(modal).getByRole('button', { name: 'Fiyatı iptal et' }),
    );
    expect(
      await within(modal).findByText('Gerekçe yazın.'),
    ).toBeInTheDocument();
    expect(body).toBeUndefined();

    await user.type(within(modal).getByLabelText('Gerekçe'), 'Yanlış girildi');
    await user.click(
      within(modal).getByRole('button', { name: 'Fiyatı iptal et' }),
    );
    await waitFor(() => expect(body).toEqual({ reason: 'Yanlış girildi' }));
  });
});
