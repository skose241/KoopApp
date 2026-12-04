import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { Permissions } from '../../auth/permissions';
import { server } from '../../test/server';
import { API, renderApp, signInWith } from '../../test/utils';

const ACCOUNTING = [
  Permissions.MembersRecordsImport,
  Permissions.ContractsPricesManage,
  Permissions.MilkRecordsEditAny,
];

type User = ReturnType<typeof userEvent.setup>;

const upload = async (user: User, name: string) => {
  const input = (await screen.findByText(/Dosyayı buraya sürükleyin/))
    .closest('.ant-upload')!
    .querySelector('input[type=file]') as HTMLInputElement;
  await user.upload(input, new File(['x'], name));
  await user.click(screen.getByRole('button', { name: /Önizle/ }));
};

const priceReport = (error = 0, applied = false) => ({
  applied,
  summary: {
    totalRows: 3,
    create: 2,
    unchanged: 1,
    error,
    newProducts: 1,
    newSuppliers: 1,
    warningCount: 0,
  },
  rows: [
    {
      rowNumber: 2,
      section: 'Current',
      productName: 'Süt',
      productCode: 'SUT',
      effectiveFrom: '2026-11-01',
      unitPrice: 18.5,
      status: 'Unchanged',
      newProduct: false,
      newSupplier: false,
      errors: [],
      warnings: [],
    },
    {
      rowNumber: 3,
      section: 'History',
      productName: 'Yeni Yem Türü',
      productCode: null,
      effectiveFrom: '2026-10-01',
      unitPrice: 1100,
      status: 'Create',
      newProduct: true,
      newSupplier: true,
      errors: [],
      warnings: [],
    },
    error
      ? {
          rowNumber: 4,
          section: 'History',
          productName: 'Besi Yemi',
          productCode: null,
          effectiveFrom: '2026-10-01',
          unitPrice: 1200,
          status: 'Error',
          newProduct: false,
          newSupplier: false,
          errors: ['Aynı tarihte farklı fiyat var'],
          warnings: [],
        }
      : {
          rowNumber: 4,
          section: 'History',
          productName: 'Besi Yemi',
          productCode: null,
          effectiveFrom: '2026-09-01',
          unitPrice: 1000,
          status: 'Create',
          newProduct: false,
          newSupplier: false,
          errors: [],
          warnings: [],
        },
  ],
});

const milkReport = (error = 0, applied = false) => ({
  applied,
  summary: {
    totalRows: 2,
    create: 1,
    unchanged: 1 - error,
    error,
    warningCount: 0,
    createKg: 120.5,
  },
  rows: [
    {
      rowNumber: 2,
      memberCode: 'KOY-001',
      date: '2026-11-03',
      shift: 'Morning',
      quantityKg: 120.5,
      status: 'Create',
      errors: [],
      warnings: [],
    },
    error
      ? {
          rowNumber: 3,
          memberCode: 'KOY-999',
          date: '2026-11-03',
          shift: 'Evening',
          quantityKg: 10,
          status: 'Error',
          errors: ['Üye kodu bulunamadı'],
          warnings: [],
        }
      : {
          rowNumber: 3,
          memberCode: 'KOY-002',
          date: '2026-11-03',
          shift: 'Evening',
          quantityKg: 10,
          status: 'Unchanged',
          errors: [],
          warnings: [],
        },
  ],
});

describe('Excel içe aktarma: sekmeler ve izinler', () => {
  it('Admin (içe aktarma izni yok) menüde görmez, sayfa 403 verir', async () => {
    signInWith([Permissions.UsersRolesManage]);
    renderApp('/ice-aktar');
    expect(
      await screen.findByText('Bu sayfayı görüntüleme yetkiniz yok'),
    ).toBeInTheDocument();
  });

  it('yalnızca üye içe aktarma izni olan fiyat ve süt sekmelerini görmez', async () => {
    signInWith([Permissions.MembersRecordsImport]);
    renderApp('/ice-aktar');
    expect(
      await screen.findByRole('tab', { name: 'Üyeler' }),
    ).toBeInTheDocument();
    expect(
      screen.queryByRole('tab', { name: 'Fiyat geçmişi' }),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByRole('tab', { name: 'Süt kayıtları' }),
    ).not.toBeInTheDocument();
  });

  it('Muhasebe üç sekmeyi de görür; eski üye içe aktarma adresi yeni sayfaya yönlenir', async () => {
    signInWith(ACCOUNTING);
    renderApp('/uyeler/ice-aktar');
    expect(
      await screen.findByRole('tab', { name: 'Üyeler' }),
    ).toBeInTheDocument();
    expect(
      screen.getByRole('tab', { name: 'Fiyat geçmişi' }),
    ).toBeInTheDocument();
    expect(
      screen.getByRole('tab', { name: 'Süt kayıtları' }),
    ).toBeInTheDocument();
  });
});

describe('Excel içe aktarma: fiyat geçmişi', () => {
  it('önizlemede yeni ürün/firma belirgin; onaydan sonra uygulanır', async () => {
    signInWith(ACCOUNTING);
    let applied = 0;
    server.use(
      http.post(`${API}/api/prices/import/preview`, () =>
        HttpResponse.json(priceReport()),
      ),
      http.post(`${API}/api/prices/import`, () => {
        applied++;
        return HttpResponse.json(priceReport(0, true));
      }),
    );
    renderApp('/ice-aktar?sekme=fiyat');
    const user = userEvent.setup();
    await upload(user, 'fiyatlar.xlsx');

    expect(
      await screen.findByText('Yeni ürün oluşturulacak'),
    ).toBeInTheDocument();
    expect(screen.getByText('Yeni firma oluşturulacak')).toBeInTheDocument();
    expect(screen.getByText('₺1.100,00')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Uygula' }));
    const dialog = (await screen.findAllByRole('dialog')).find((d) =>
      d.textContent?.includes('2 fiyat eklenecek'),
    )!;
    expect(dialog.textContent).toContain('1 yeni ürün, 1 yeni firma');
    await user.click(
      within(dialog).getByRole('button', { name: 'Onaylıyorum' }),
    );
    expect(
      await screen.findByText('İçe aktarma tamamlandı'),
    ).toBeInTheDocument();
    expect(applied).toBe(1);
  });

  it('hatalı satır varsa Uygula kapalıdır', async () => {
    signInWith(ACCOUNTING);
    server.use(
      http.post(`${API}/api/prices/import/preview`, () =>
        HttpResponse.json(priceReport(1)),
      ),
    );
    renderApp('/ice-aktar?sekme=fiyat');
    await upload(userEvent.setup(), 'fiyatlar.xlsx');
    expect(
      await screen.findByText('Aynı tarihte farklı fiyat var'),
    ).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Uygula' })).toBeDisabled();
  });

  it('uygulamada hata çıkarsa (200, applied=false) "hiçbir kayıt yazılmadı" denir', async () => {
    signInWith(ACCOUNTING);
    server.use(
      http.post(`${API}/api/prices/import/preview`, () =>
        HttpResponse.json(priceReport()),
      ),
      http.post(`${API}/api/prices/import`, () =>
        HttpResponse.json(priceReport(1, false)),
      ),
    );
    renderApp('/ice-aktar?sekme=fiyat');
    const user = userEvent.setup();
    await upload(user, 'fiyatlar.xlsx');
    await user.click(await screen.findByRole('button', { name: 'Uygula' }));
    const dialog = (await screen.findAllByRole('dialog')).find((d) =>
      d.textContent?.includes('Onaylıyor musunuz'),
    )!;
    await user.click(
      within(dialog).getByRole('button', { name: 'Onaylıyorum' }),
    );

    expect(
      await screen.findByText(
        'Hatalı satırlar bulundu; hiçbir kayıt yazılmadı.',
      ),
    ).toBeInTheDocument();
    expect(
      screen.queryByText('İçe aktarma tamamlandı'),
    ).not.toBeInTheDocument();
  });
});

describe('Excel içe aktarma: süt kayıtları', () => {
  it('önizleme, toplam kg ve uygulama', async () => {
    signInWith(ACCOUNTING);
    let applied = 0;
    server.use(
      http.post(`${API}/api/milk/import/preview`, () =>
        HttpResponse.json(milkReport()),
      ),
      http.post(`${API}/api/milk/import`, () => {
        applied++;
        return HttpResponse.json(milkReport(0, true));
      }),
    );
    renderApp('/ice-aktar?sekme=sut');
    const user = userEvent.setup();
    await upload(user, 'sut.xlsx');

    expect(await screen.findByText('KOY-001')).toBeInTheDocument();
    expect(
      screen.getByText('120,5 kg', { selector: 'td' }),
    ).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Uygula' }));
    const dialog = (await screen.findAllByRole('dialog')).find((d) =>
      d.textContent?.includes('1 süt kaydı eklenecek'),
    )!;
    await user.click(
      within(dialog).getByRole('button', { name: 'Onaylıyorum' }),
    );
    expect(
      await screen.findByText('İçe aktarma tamamlandı'),
    ).toBeInTheDocument();
    await waitFor(() => expect(applied).toBe(1));
  });

  it('bilinmeyen üye kodu hata satırıdır; Uygula kapalı', async () => {
    signInWith(ACCOUNTING);
    server.use(
      http.post(`${API}/api/milk/import/preview`, () =>
        HttpResponse.json(milkReport(1)),
      ),
    );
    renderApp('/ice-aktar?sekme=sut');
    await upload(userEvent.setup(), 'sut.xlsx');
    expect(await screen.findByText('Üye kodu bulunamadı')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Uygula' })).toBeDisabled();
  });
});
