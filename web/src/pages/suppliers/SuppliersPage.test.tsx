import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { Permissions } from '../../auth/permissions';
import { makeSupplier } from '../../test/faz2Fixtures';
import { server } from '../../test/server';
import { problem } from '../../test/userFixtures';
import { API, findModal, renderApp, signInWith } from '../../test/utils';

const MANAGE = [Permissions.ContractsPricesManage];

describe('Firmalar ve sözleşmeler', () => {
  it('Manage izni olmayana menüde görünmez, sayfa 403 verir', async () => {
    signInWith([Permissions.PricesCurrentView]);
    server.use(http.get(`${API}/api/products`, () => HttpResponse.json([])));
    renderApp('/firmalar');
    expect(
      await screen.findByText('Bu sayfayı görüntüleme yetkiniz yok'),
    ).toBeInTheDocument();
  });

  it('firmaları listeler; ekleme gövdesi doğru gider', async () => {
    signInWith(MANAGE);
    let body: Record<string, unknown> | undefined;
    server.use(
      http.get(`${API}/api/suppliers`, () =>
        HttpResponse.json([makeSupplier()]),
      ),
      http.post(`${API}/api/suppliers`, async ({ request }) => {
        body = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json(makeSupplier({ id: 's2' }), { status: 201 });
      }),
    );
    renderApp('/firmalar');
    const user = userEvent.setup();

    expect(await screen.findByText('Örnek Yem A.Ş.')).toBeInTheDocument();
    expect(screen.getByText('01.01.2026')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Firma ekle' }));
    const modal = await findModal('Firma ekle');
    await user.type(
      within(modal).getByLabelText('Firma adı'),
      'Yeni Gübre Ltd.',
    );
    await user.click(within(modal).getByRole('button', { name: 'Kaydet' }));
    await waitFor(() =>
      expect(body).toMatchObject({ name: 'Yeni Gübre Ltd.', note: null }),
    );
  });

  it('ürüne bağlı firma silinemez: 409 supplier_in_use açık mesajla gösterilir', async () => {
    signInWith(MANAGE);
    server.use(
      http.get(`${API}/api/suppliers`, () =>
        HttpResponse.json([makeSupplier()]),
      ),
      http.delete(`${API}/api/suppliers/s1`, () =>
        problem(409, 'supplier_in_use'),
      ),
    );
    renderApp('/firmalar');
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Sil' }));
    const modal = await findModal('Firmayı sil');
    await user.click(within(modal).getByRole('button', { name: 'Sil' }));
    expect(
      await within(modal).findByText(/bir ya da daha fazla ürüne bağlı/),
    ).toBeInTheDocument();
  });

  it('silme başarılıysa liste yenilenir', async () => {
    signInWith(MANAGE);
    let deleted = false;
    server.use(
      http.get(`${API}/api/suppliers`, () =>
        HttpResponse.json(deleted ? [] : [makeSupplier()]),
      ),
      http.delete(`${API}/api/suppliers/s1`, () => {
        deleted = true;
        return new HttpResponse(null, { status: 204 });
      }),
    );
    renderApp('/firmalar');
    const user = userEvent.setup();
    await user.click(await screen.findByRole('button', { name: 'Sil' }));
    const modal = await findModal('Firmayı sil');
    await user.click(within(modal).getByRole('button', { name: 'Sil' }));
    expect(
      await screen.findByText('Henüz firma eklenmemiş'),
    ).toBeInTheDocument();
  });
});
