import { http, HttpResponse } from 'msw';
import { API } from './utils';

// Kullanıcı yönetimi ekranları testlerinde ortak sahte veri.
export const roles = [
  {
    id: 'r-admin',
    name: 'Admin',
    displayName: 'Yönetici',
    isFinancial: false,
    isAdmin: true,
    permissions: ['Users.Roles.Manage'],
  },
  {
    id: 'r-farmer',
    name: 'Farmer',
    displayName: 'Çiftçi',
    isFinancial: false,
    isAdmin: false,
    permissions: [],
  },
  {
    id: 'r-staff',
    name: 'Staff',
    displayName: 'Çalışan',
    isFinancial: true,
    isAdmin: false,
    permissions: ['Milk.Records.Create'],
  },
  {
    id: 'r-board',
    name: 'Board',
    displayName: 'Yönetim Kurulu',
    isFinancial: true,
    isAdmin: false,
    permissions: ['Users.Roles.ApproveFinancial'],
  },
];

export const rolesHandler = () =>
  http.get(`${API}/api/roles`, () => HttpResponse.json(roles));

const roleItem = (id: string) => {
  const r = roles.find((x) => x.id === id)!;
  return {
    roleId: r.id,
    name: r.name,
    displayName: r.displayName,
    isFinancial: r.isFinancial,
  };
};

export const makeUser = (
  overrides: Partial<{
    id: string;
    fullName: string;
    isActive: boolean;
    accountStatus: string;
    roleIds: string[];
    pendingProposals: object[];
  }> = {},
) => {
  const { roleIds = [], ...rest } = overrides;
  return {
    id: 'user-1',
    fullName: 'Ayşe Yılmaz',
    nationalIdMasked: '123******64',
    isActive: true,
    accountStatus: 'Active',
    isMember: false,
    memberCode: null,
    roles: roleIds.map(roleItem),
    pendingProposals: [],
    ...rest,
  };
};

export const pagedUsers = (items: object[]) => ({
  items,
  page: 1,
  pageSize: 20,
  totalCount: items.length,
});

export const problem = (
  status: number,
  code: string,
  detail = 'Sunucu metni',
) => HttpResponse.json({ title: 'Hata', detail, code }, { status });
