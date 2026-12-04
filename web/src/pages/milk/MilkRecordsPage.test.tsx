import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import type { MilkRecordDto } from '../../api/generated/model';
import { Permissions } from '../../auth/permissions';
import { server } from '../../test/server';
import { problem } from '../../test/userFixtures';
import { API, findModal, renderApp, signInWith } from '../../test/utils';

const VIEW = [Permissions.MilkRecordsViewAll];

const record = (over: Partial<MilkRecordDto> = {}): MilkRecordDto => ({
  id: 'r1',
  memberId: 'm1',
  memberCode: 'KOY-001',
  memberName: 'Ali Veli',
  date: '2026-12-03',
  shift: 'Morning',
  quantityKg: 125.5,
  source: 'Employee',
  enteredByUserId: 'u1',
  enteredByName: 'Çalışan Bir',
  note: null,
  createdAtUtc: '2026-12-03T05:00:00Z',
  updatedAtUtc: null,
  canEdit: true,
  ...over,
});

const serveRecords = (items: MilkRecordDto[]) => {
  const calls: URLSearchParams[] = [];
  server.use(
    http.get(`${API}/api/milk/records`, ({ request }) => {
      calls.push(new URL(request.url).searchParams);
      return HttpResponse.json({
        items,
        page: 1,
        pageSize: 50,
        totalCount: items.length,
        totalKg: 1234.5,
      });
    }),
    http.get(`${API}/api/members`, () =>
      HttpResponse.json({ items: [], page: 1, pageSize: 20, totalCount: 0 }),
    ),
  );
  return calls;
};

describe('Süt kayıtları', () => {
  it('Admin (View.All yok) menüde görmez, sayfa 403 verir', async () => {
    signInWith([Permissions.UsersRolesManage]);
    renderApp('/sut-kayitlari');
    expect(
      await screen.findByText('Bu sayfayı görüntüleme yetkiniz yok'),
    ).toBeInTheDocument();
  });

  it('listeyi, filtre toplamını ve "brüt, kesintiler hariç" notunu gösterir; süzgeç sunucuya gider', async () => {
    signInWith(VIEW);
    const calls = serveRecords([
      record(),
      record({ id: 'r2', canEdit: false }),
    ]);
    renderApp('/sut-kayitlari');
    const user = userEvent.setup();

    expect(await screen.findAllByText('Ali Veli')).toHaveLength(2);
    expect(screen.getByText('1.234,5 kg')).toBeInTheDocument();
    expect(screen.getByText(/BRÜT tutardır/)).toBeInTheDocument();
    expect(screen.getAllByText('Çalışan')).not.toHaveLength(0);
    expect(calls[0].get('from')).toBeTruthy();
    expect(calls[0].get('to')).toBeTruthy();
    // yalnızca canEdit olan satırda düğme var
    expect(
      screen.getAllByRole('button', { name: /kaydını düzelt/ }),
    ).toHaveLength(1);

    await user.click(screen.getByRole('combobox', { name: 'Vardiya' }));
    await user.click(await screen.findByTitle('Akşam'));
    await waitFor(() =>
      expect(calls.some((c) => c.get('shift') === 'Evening')).toBe(true),
    );
  });

  it('silme gerekçesiz yapılamaz; gerekçeyle gövde {reason} gider', async () => {
    signInWith(VIEW);
    serveRecords([record()]);
    let body: Record<string, unknown> | undefined;
    server.use(
      http.post(`${API}/api/milk/records/r1/delete`, async ({ request }) => {
        body = (await request.json()) as Record<string, unknown>;
        return new HttpResponse(null, { status: 204 });
      }),
    );
    renderApp('/sut-kayitlari');
    const user = userEvent.setup();

    await user.click(
      await screen.findByRole('button', { name: /Ali Veli .* kaydını sil/ }),
    );
    const modal = await findModal('Süt kaydını sil');
    await user.click(within(modal).getByRole('button', { name: 'Kaydı sil' }));
    expect(
      await within(modal).findByText('Gerekçe yazın.'),
    ).toBeInTheDocument();
    expect(body).toBeUndefined();

    await user.type(within(modal).getByLabelText('Gerekçe'), 'Çift girilmiş');
    await user.click(within(modal).getByRole('button', { name: 'Kaydı sil' }));
    await waitFor(() => expect(body).toEqual({ reason: 'Çift girilmiş' }));
  });

  it('kendi girmediği kayıt (403 milk_edit_not_owner) ve kilitli ay (409) Türkçe mesajla gösterilir', async () => {
    signInWith(VIEW);
    serveRecords([record()]);
    let n = 0;
    server.use(
      http.post(`${API}/api/milk/records/r1/delete`, () =>
        ++n === 1
          ? problem(403, 'milk_edit_not_owner')
          : problem(409, 'period_locked'),
      ),
    );
    renderApp('/sut-kayitlari');
    const user = userEvent.setup();

    await user.click(
      await screen.findByRole('button', { name: /Ali Veli .* kaydını sil/ }),
    );
    const modal = await findModal('Süt kaydını sil');
    await user.type(within(modal).getByLabelText('Gerekçe'), 'Yanlış');
    await user.click(within(modal).getByRole('button', { name: 'Kaydı sil' }));
    expect(
      await within(modal).findByText(/siz girmediniz/),
    ).toBeInTheDocument();
    await user.click(within(modal).getByRole('button', { name: 'Kaydı sil' }));
    expect(
      await within(modal).findByText(/hakediş ayı kilitli/),
    ).toBeInTheDocument();
  });

  it('günlük toplamlarda fiyatı olmayan günler uyarılır', async () => {
    signInWith(VIEW);
    serveRecords([]);
    server.use(
      http.get(`${API}/api/milk/daily`, () =>
        HttpResponse.json({
          from: '2026-12-01',
          to: '2026-12-02',
          memberId: null,
          totalKg: 300,
          days: [
            {
              date: '2026-12-01',
              morningKg: 100,
              eveningKg: 80,
              totalKg: 180,
              memberCount: 12,
              unitPrice: 18.755,
              grossAmount: 3375.9,
              priceDefined: true,
            },
            {
              date: '2026-12-02',
              morningKg: 70,
              eveningKg: 50,
              totalKg: 120,
              memberCount: 10,
              unitPrice: null,
              grossAmount: null,
              priceDefined: false,
            },
          ],
        }),
      ),
    );
    renderApp('/sut-kayitlari');
    const user = userEvent.setup();
    await user.click(
      await screen.findByRole('tab', { name: 'Günlük toplamlar' }),
    );

    expect(await screen.findByText('₺3.375,90')).toBeInTheDocument();
    expect(screen.getByText('₺18,755')).toBeInTheDocument();
    expect(
      screen.getByText(/Bu günlerin kazancı hesaplanamadı: 02\.12\.2026/),
    ).toBeInTheDocument();
    expect(screen.getByText('Fiyat tanımlı değil')).toBeInTheDocument();
  });

  it('aylık toplamlar: fiyatsız süt uyarısı; üye ayrıntısında fiyat dönemleri', async () => {
    signInWith(VIEW);
    serveRecords([]);
    server.use(
      http.get(`${API}/api/milk/monthly-totals`, () =>
        HttpResponse.json({
          month: '2026-12',
          totalKg: 5000,
          grossEarnings: 90000.5,
          hasUnpricedMilk: true,
          members: [
            {
              memberId: 'm1',
              memberCode: 'KOY-001',
              fullName: 'Ali Veli',
              totalKg: 2500,
              grossEarnings: 45000.25,
              hasUnpricedMilk: true,
            },
          ],
        }),
      ),
      http.get(`${API}/api/milk/monthly`, () =>
        HttpResponse.json({
          month: '2026-12',
          memberId: 'm1',
          totalKg: 2500,
          grossEarnings: 45000.25,
          pricedKg: 2400,
          unpricedKg: 100,
          hasUnpricedMilk: true,
          warning: 'Bazı günler için süt fiyatı tanımlı değil.',
          pricePeriods: [
            {
              priceEffectiveFrom: '2026-11-01',
              unitPrice: 18.5,
              kg: 1000,
              grossAmount: 18500,
              firstDay: '2026-12-01',
              lastDay: '2026-12-10',
            },
            {
              priceEffectiveFrom: '2026-12-11',
              unitPrice: 19,
              kg: 1400,
              grossAmount: 26600,
              firstDay: '2026-12-11',
              lastDay: '2026-12-30',
            },
          ],
          unpricedDates: ['2026-12-31'],
          days: [],
        }),
      ),
    );
    renderApp('/sut-kayitlari');
    const user = userEvent.setup();
    await user.click(
      await screen.findByRole('tab', { name: 'Aylık toplamlar' }),
    );

    expect(
      await screen.findByText(/Bazı süt kayıtları için fiyat tanımlı değil/),
    ).toBeInTheDocument();
    expect(screen.getByText('₺90.000,50')).toBeInTheDocument();
    await user.click(
      screen.getByRole('button', { name: 'Ali Veli aylık ayrıntı' }),
    );
    expect(await screen.findByText('₺18.500,00')).toBeInTheDocument();
    expect(screen.getByText('₺26.600,00')).toBeInTheDocument();
    expect(
      screen.getByText(/Fiyatsız günler: 31\.12\.2026/),
    ).toBeInTheDocument();
  });
});
