import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { Permissions } from '../../auth/permissions';
import { server } from '../../test/server';
import { API, renderApp, signInWith } from '../../test/utils';

const report = (error: number, applied = false) => ({
  applied,
  openingBalancePeriod: '2026-12',
  summary: {
    totalRows: 3,
    create: 1,
    update: 1,
    unchanged: 1 - error,
    error,
    warningCount: 1,
  },
  rows: [
    {
      rowNumber: 2,
      memberCode: 'KOY-001',
      status: 'Create',
      errors: [],
      warnings: [],
    },
    {
      rowNumber: 3,
      memberCode: 'KOY-002',
      status: 'Update',
      errors: [],
      warnings: ['Telefon değişti'],
    },
    error
      ? {
          rowNumber: 4,
          memberCode: 'KOY-003',
          status: 'Error',
          errors: ['TC kimlik no geçersiz'],
          warnings: [],
        }
      : {
          rowNumber: 4,
          memberCode: 'KOY-003',
          status: 'Unchanged',
          errors: [],
          warnings: [],
        },
  ],
});

type User = ReturnType<typeof userEvent.setup>;

const uploadAndPreview = async (user: User, name = 'uyeler.xlsx') => {
  const input = (await screen.findByText(/Dosyayı buraya sürükleyin/))
    .closest('.ant-upload')!
    .querySelector('input[type=file]') as HTMLInputElement;
  await user.upload(input, new File(['x'], name));
  await user.click(screen.getByPlaceholderText('Ay seçin'));
  await user.type(screen.getByPlaceholderText('Ay seçin'), '2026-12{Enter}');
  await user.click(screen.getByRole('button', { name: /Önizle/ }));
};

describe('Üye içe aktarma', () => {
  it('hata varken Uygula devre dışıdır ve açıklama gösterilir', async () => {
    signInWith([Permissions.MembersRecordsImport]);
    server.use(
      http.post(`${API}/api/members/import/preview`, () =>
        HttpResponse.json(report(1)),
      ),
    );
    renderApp('/uyeler/ice-aktar');
    await uploadAndPreview(userEvent.setup());

    expect(
      await screen.findByText('TC kimlik no geçersiz'),
    ).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Uygula' })).toBeDisabled();
    expect(
      screen.getByText(/Hatalı satır varken hiçbir kayıt yazılmaz/),
    ).toBeInTheDocument();
  });

  it('hata yoksa Uygula etkin; onay penceresi sayıları söyler ve uygulayınca sonuç gösterilir', async () => {
    signInWith([Permissions.MembersRecordsImport]);
    let applied = 0;
    server.use(
      http.post(`${API}/api/members/import/preview`, () =>
        HttpResponse.json(report(0)),
      ),
      http.post(`${API}/api/members/import`, () => {
        applied++;
        return HttpResponse.json(report(0, true));
      }),
    );
    renderApp('/uyeler/ice-aktar');
    const user = userEvent.setup();
    await uploadAndPreview(user);

    const apply = await screen.findByRole('button', { name: 'Uygula' });
    await waitFor(() => expect(apply).toBeEnabled());
    await user.click(apply);
    expect(
      await screen.findByText(
        '1 üye eklenecek, 1 üye güncellenecek. Onaylıyor musunuz?',
      ),
    ).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Onaylıyorum' }));

    expect(
      await screen.findByText('İçe aktarma tamamlandı'),
    ).toBeInTheDocument();
    expect(applied).toBe(1);
  });

  it('dosya düzeyi hata (400) anlaşılır gösterilir', async () => {
    signInWith([Permissions.MembersRecordsImport]);
    server.use(
      http.post(`${API}/api/members/import/preview`, () =>
        HttpResponse.json(
          {
            title: 'Dosyada zorunlu sütun eksik.',
            detail: 'Eksik başlıklar: TC Kimlik No',
          },
          { status: 400 },
        ),
      ),
    );
    renderApp('/uyeler/ice-aktar');
    await uploadAndPreview(userEvent.setup());
    expect(
      await screen.findByText('Dosyada zorunlu sütun eksik.'),
    ).toBeInTheDocument();
    expect(
      screen.getByText('Eksik başlıklar: TC Kimlik No'),
    ).toBeInTheDocument();
  });

  it('.xlsx olmayan dosya istemcide reddedilir', async () => {
    signInWith([Permissions.MembersRecordsImport]);
    renderApp('/uyeler/ice-aktar');
    const user = userEvent.setup({ applyAccept: false });
    const input = (await screen.findByText(/Dosyayı buraya sürükleyin/))
      .closest('.ant-upload')!
      .querySelector('input[type=file]') as HTMLInputElement;
    await user.upload(input, new File(['x'], 'liste.pdf'));
    expect(
      await screen.findByText('Yalnızca .xlsx (Excel) dosyası yüklenebilir.'),
    ).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Önizle/ })).toBeDisabled();
  });
});
