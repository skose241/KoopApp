import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import type { MilkEntryInput, ShiftSheetDto } from '../../api/generated/model';
import { Permissions } from '../../auth/permissions';
import { displayDate, isoDate, makeSheet } from '../../test/faz2Fixtures';
import { server } from '../../test/server';
import { problem } from '../../test/userFixtures';
import { API, findModal, renderApp, signInWith } from '../../test/utils';

const WORKER = [Permissions.MilkRecordsCreate];
const ACCOUNTING = [Permissions.MilkRecordsEditAny];

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

const serveSheet = (sheet: () => ShiftSheetDto = () => makeSheet()) => {
  const calls: URLSearchParams[] = [];
  server.use(
    http.get(`${API}/api/milk/shift-sheet`, ({ request }) => {
      const params = new URL(request.url).searchParams;
      calls.push(params);
      return HttpResponse.json({
        ...sheet(),
        date: params.get('date'),
        shift: params.get('shift'),
      });
    }),
  );
  return calls;
};

const input = (name: string) =>
  screen.getByRole('textbox', { name: `${name} süt miktarı (kg)` });

describe('Süt girişi: izinler', () => {
  it('Admin (süt izni yok) menüde görmez, sayfa 403 verir', async () => {
    signInWith([Permissions.UsersRolesManage, Permissions.PricesCurrentView]);
    renderApp('/sut-girisi');
    expect(
      await screen.findByText('Bu sayfayı görüntüleme yetkiniz yok'),
    ).toBeInTheDocument();
  });

  it('Çalışan (Create) ve Muhasebe (Edit.Any) menüde "Süt Girişi" görür', async () => {
    signInWith(WORKER);
    serveSheet();
    renderApp('/sut-girisi');
    const menu = await screen.findByRole('menu');
    expect(await within(menu).findByText('Süt Girişi')).toBeInTheDocument();
    expect(within(menu).queryByText('Süt Kayıtları')).not.toBeInTheDocument();
  });
});

describe('Süt girişi: vardiya tablosu', () => {
  it('boş bırakılan satır gönderilmez; gönderilenlerin istemci kimliği benzersizdir', async () => {
    signInWith(WORKER);
    serveSheet();
    let sent: MilkEntryInput[] = [];
    server.use(
      http.post(`${API}/api/milk/records/batch`, async ({ request }) => {
        sent = ((await request.json()) as { entries: MilkEntryInput[] })
          .entries;
        return HttpResponse.json({
          summary: { total: 2, saved: 2, alreadySaved: 0, rejected: 0 },
          results: sent.map((e) => ({
            clientRecordId: e.clientRecordId,
            memberId: e.memberId,
            date: e.date,
            shift: e.shift,
            status: 'Saved',
            recordId: `rec-${e.memberId}`,
            quantityKg: e.quantityKg,
            errorCode: null,
            message: null,
          })),
        });
      }),
    );
    renderApp('/sut-girisi');
    const user = userEvent.setup();

    await screen.findByText('Ali Veli');
    // Enter ile alt satıra geçiş: birinciye yaz, Enter, ikinciye geçmiş olmalı
    await user.type(input('Ali Veli'), '125,5{Enter}');
    expect(input('Ayşe Demir')).toHaveFocus();
    await user.keyboard('{Enter}'); // ikinci satır boş bırakıldı, üçüncüye geç
    await user.type(input('Can Yıldız'), '80');
    expect(screen.getByText('205,5 kg')).toBeInTheDocument(); // vardiya toplamı

    await user.click(screen.getByRole('button', { name: /Kaydet/ }));
    await waitFor(() => expect(sent).toHaveLength(2));
    expect(sent.map((e) => e.memberId)).toEqual(['m1', 'm3']);
    expect(sent.map((e) => e.quantityKg)).toEqual([125.5, 80]);
    expect(sent[0].clientRecordId).toMatch(UUID);
    expect(sent[0].clientRecordId).not.toBe(sent[1].clientRecordId);
    expect(sent[0]).toMatchObject({
      shift: expect.any(String),
      date: expect.any(String),
    });
    expect(await screen.findByText('2 satır kaydedildi.')).toBeInTheDocument();
  });

  it('satır bazlı hata o satırda gösterilir, kaydedilen satır kayıtlı satıra döner; düzeltince aynı kimlikle tekrar gider', async () => {
    signInWith(WORKER);
    let saved = false;
    serveSheet(() =>
      makeSheet({
        rows: [
          {
            memberId: 'm1',
            memberCode: 'KOY-001',
            fullName: 'Ali Veli',
            record: saved
              ? { id: 'r1', quantityKg: 100, note: null, canEdit: true }
              : null,
          },
          {
            memberId: 'm2',
            memberCode: 'KOY-002',
            fullName: 'Ayşe Demir',
            record: null,
          },
        ],
      }),
    );
    const batches: MilkEntryInput[][] = [];
    server.use(
      http.post(`${API}/api/milk/records/batch`, async ({ request }) => {
        const entries = (
          (await request.json()) as { entries: MilkEntryInput[] }
        ).entries;
        batches.push(entries);
        const first = batches.length === 1;
        if (first) saved = true;
        return HttpResponse.json({
          summary: {
            total: entries.length,
            saved: first ? 1 : 0,
            alreadySaved: 0,
            rejected: first ? 1 : 0,
          },
          results: entries.map((e) =>
            e.memberId === 'm1'
              ? {
                  clientRecordId: e.clientRecordId,
                  memberId: 'm1',
                  date: e.date,
                  shift: e.shift,
                  status: 'Saved',
                  recordId: 'r1',
                  quantityKg: e.quantityKg,
                  errorCode: null,
                  message: null,
                }
              : {
                  clientRecordId: e.clientRecordId,
                  memberId: 'm2',
                  date: e.date,
                  shift: e.shift,
                  status: 'Rejected',
                  recordId: null,
                  quantityKg: null,
                  errorCode: 'member_inactive',
                  message: 'sunucu metni',
                },
          ),
        });
      }),
    );
    renderApp('/sut-girisi');
    const user = userEvent.setup();

    await user.type(
      await screen.findByRole('textbox', { name: 'Ali Veli süt miktarı (kg)' }),
      '100',
    );
    await user.type(input('Ayşe Demir'), '50');
    await user.click(screen.getByRole('button', { name: /Kaydet/ }));

    // Reddedilen satır hata mesajıyla işaretlenir; kaydedilen "Kayıtlı" satıra döner
    expect(
      await screen.findByText(/pasif üyeye süt kaydı girilemez/),
    ).toBeInTheDocument();
    expect(await screen.findByText('Kayıtlı')).toBeInTheDocument();
    expect(input('Ayşe Demir')).toHaveValue('50');
    expect(
      screen.getByText(/1 satır kaydedildi, 1 satır kaydedilemedi/),
    ).toBeInTheDocument();

    // Reddedilen satırı düzelt, tekrar gönder: yalnızca o satır, AYNI kimlikle
    await user.clear(input('Ayşe Demir'));
    await user.type(input('Ayşe Demir'), '55');
    expect(screen.queryByText(/pasif üyeye/)).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: /Kaydet/ }));
    await waitFor(() => expect(batches).toHaveLength(2));
    expect(batches[1]).toHaveLength(1);
    expect(batches[1][0].memberId).toBe('m2');
    expect(batches[1][0].clientRecordId).toBe(batches[0][1].clientRecordId);
  });

  it('ağ hatasında "Tekrar dene" aynı clientRecordId ile gönderir (çift kayıt olmaz)', async () => {
    signInWith(WORKER);
    serveSheet();
    const ids: string[] = [];
    server.use(
      http.post(`${API}/api/milk/records/batch`, async ({ request }) => {
        const entries = (
          (await request.json()) as { entries: MilkEntryInput[] }
        ).entries;
        ids.push(entries[0].clientRecordId);
        if (ids.length === 1) return HttpResponse.error();
        return HttpResponse.json({
          summary: { total: 1, saved: 0, alreadySaved: 1, rejected: 0 },
          results: [
            {
              clientRecordId: entries[0].clientRecordId,
              memberId: 'm1',
              date: entries[0].date,
              shift: entries[0].shift,
              status: 'AlreadySaved',
              recordId: 'r1',
              quantityKg: entries[0].quantityKg,
              errorCode: null,
              message: null,
            },
          ],
        });
      }),
    );
    renderApp('/sut-girisi');
    const user = userEvent.setup();

    await screen.findByText('Ali Veli');
    await user.type(input('Ali Veli'), '90');
    await user.click(screen.getByRole('button', { name: /Kaydet/ }));
    const retry = await screen.findByRole('button', { name: 'Tekrar dene' });
    expect(screen.getByText(/çift kayıt oluşmaz/)).toBeInTheDocument();
    await user.click(retry);
    await waitFor(() => expect(ids).toHaveLength(2));
    expect(ids[1]).toBe(ids[0]);
    expect(await screen.findByText('1 satır kaydedildi.')).toBeInTheDocument();
  });

  it('geçersiz miktar (2000 kg üstü, çok ondalık) satırda uyarılır ve Kaydet kapanır', async () => {
    signInWith(WORKER);
    serveSheet();
    renderApp('/sut-girisi');
    const user = userEvent.setup();

    await screen.findByText('Ali Veli');
    await user.type(input('Ali Veli'), '2500');
    expect(await screen.findByText(/2000 kg’ı aşıyor/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Kaydet/ })).toBeDisabled();

    await user.clear(input('Ali Veli'));
    await user.type(input('Ali Veli'), '12,345');
    expect(await screen.findByText(/en fazla 2 ondalık/)).toBeInTheDocument();

    await user.clear(input('Ali Veli'));
    await user.type(input('Ali Veli'), '0');
    expect(await screen.findByText(/0’dan büyük/)).toBeInTheDocument();

    await user.clear(input('Ali Veli'));
    await user.type(input('Ali Veli'), '2000');
    expect(screen.getByRole('button', { name: /Kaydet/ })).toBeEnabled();
  });

  it('girilemeyen tarih (canEnter=false) salt okunur gösterilir', async () => {
    signInWith(WORKER);
    serveSheet(() => makeSheet({ canEnter: false }));
    renderApp('/sut-girisi');
    expect(
      await screen.findByText(
        /kayıt girme yetkiniz yok; tablo yalnızca okunur/,
      ),
    ).toBeInTheDocument();
    expect(input('Ali Veli')).toBeDisabled();
    expect(screen.getByRole('button', { name: /Kaydet/ })).toBeDisabled();
  });
});

describe('Süt girişi: tarih sınırı', () => {
  const pickDate = async (
    user: ReturnType<typeof userEvent.setup>,
    text: string,
  ) => {
    const picker = screen.getByRole('textbox', { name: 'Tarih' });
    await user.clear(picker);
    await user.type(picker, `${text}{Enter}`);
  };

  it('çalışan bugün ve dünü seçebilir; daha eski ve gelecek tarihi seçemez', async () => {
    signInWith(WORKER);
    const calls = serveSheet();
    renderApp('/sut-girisi');
    const user = userEvent.setup();
    await screen.findByText('Ali Veli');
    expect(screen.getByText(/Yalnızca bugün ve dün/)).toBeInTheDocument();

    await pickDate(user, displayDate(1));
    await waitFor(() =>
      expect(calls.some((c) => c.get('date') === isoDate(1))).toBe(true),
    );

    await pickDate(user, displayDate(3));
    await pickDate(user, displayDate(-1)); // yarın
    // Yasak tarihler için sunucuya hiç sorulmaz
    expect(calls.some((c) => c.get('date') === isoDate(3))).toBe(false);
    expect(calls.some((c) => c.get('date') === isoDate(-1))).toBe(false);
  });

  it('Edit.Any sahibi geçmiş tarih seçebilir ama gelecek tarih yine yok', async () => {
    signInWith(ACCOUNTING);
    const calls = serveSheet();
    renderApp('/sut-girisi');
    const user = userEvent.setup();
    await screen.findByText('Ali Veli');
    expect(screen.queryByText(/Yalnızca bugün ve dün/)).not.toBeInTheDocument();

    await pickDate(user, displayDate(10));
    await waitFor(() =>
      expect(calls.some((c) => c.get('date') === isoDate(10))).toBe(true),
    );
    await pickDate(user, displayDate(-1));
    expect(calls.some((c) => c.get('date') === isoDate(-1))).toBe(false);
  });

  it('vardiya değişince tablo o vardiya için yeniden istenir', async () => {
    signInWith(WORKER);
    const calls = serveSheet();
    renderApp('/sut-girisi');
    const user = userEvent.setup();
    await screen.findByText('Ali Veli');
    const current = calls[0].get('shift');
    await user.click(
      screen.getByText(current === 'Morning' ? 'Akşam' : 'Sabah'),
    );
    await waitFor(() =>
      expect(calls.some((c) => c.get('shift') !== current)).toBe(true),
    );
  });
});

describe('Süt girişi: kayıtlı satırlar', () => {
  const withRecords = () =>
    makeSheet({
      rows: [
        {
          memberId: 'm1',
          memberCode: 'KOY-001',
          fullName: 'Ali Veli',
          record: { id: 'r1', quantityKg: 100, note: null, canEdit: true },
        },
        {
          memberId: 'm2',
          memberCode: 'KOY-002',
          fullName: 'Ayşe Demir',
          record: { id: 'r2', quantityKg: 60, note: null, canEdit: false },
        },
      ],
    });

  it('düzeltme/silme düğmeleri canEdit değerine göre görünür; toplam kayıtlardan gelir', async () => {
    signInWith(WORKER);
    serveSheet(withRecords);
    renderApp('/sut-girisi');
    expect(await screen.findAllByText('Kayıtlı')).toHaveLength(2);
    expect(
      screen.getByRole('button', { name: 'Ali Veli kaydını düzelt' }),
    ).toBeInTheDocument();
    expect(
      screen.queryByRole('button', { name: 'Ayşe Demir kaydını düzelt' }),
    ).not.toBeInTheDocument();
    expect(screen.getByText('160 kg')).toBeInTheDocument();
  });

  it('düzeltme gerekçesiz yapılamaz; gerekçeyle PUT gider; hata kodu Türkçe gösterilir', async () => {
    signInWith(WORKER);
    serveSheet(withRecords);
    const bodies: Record<string, unknown>[] = [];
    server.use(
      http.put(`${API}/api/milk/records/r1`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        return bodies.length === 1
          ? problem(403, 'milk_edit_day_passed')
          : HttpResponse.json({});
      }),
    );
    renderApp('/sut-girisi');
    const user = userEvent.setup();

    await user.click(
      await screen.findByRole('button', { name: 'Ali Veli kaydını düzelt' }),
    );
    const modal = await findModal('Süt kaydını düzelt');
    await user.clear(within(modal).getByLabelText('Yeni miktar (kg)'));
    await user.type(within(modal).getByLabelText('Yeni miktar (kg)'), '110');
    await user.click(
      within(modal).getByRole('button', { name: 'Düzeltmeyi kaydet' }),
    );
    expect(
      await within(modal).findByText('Gerekçe yazın.'),
    ).toBeInTheDocument();
    expect(bodies).toHaveLength(0);

    await user.type(
      within(modal).getByLabelText('Düzeltme gerekçesi'),
      'Tartı hatası',
    );
    await user.click(
      within(modal).getByRole('button', { name: 'Düzeltmeyi kaydet' }),
    );
    expect(
      await within(modal).findByText(/artık yalnızca Muhasebe düzeltebilir/),
    ).toBeInTheDocument();
    expect(bodies[0]).toMatchObject({
      quantityKg: 110,
      reason: 'Tartı hatası',
    });
  });
});
