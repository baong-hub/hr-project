import { describe, it, expect, beforeEach, afterEach, vi, type Mock } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { useHasPermission } from './useHasPermission';
import { authService } from '../services/auth.service';

vi.mock('../services/auth.service', () => ({
  authService: { getUser: vi.fn() },
}));

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

describe('useHasPermission (RBAC-FE-011 … RBAC-FE-014)', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.clearAllMocks();
  });

  const check = (user: unknown, code?: string): boolean => {
    (authService.getUser as Mock).mockReturnValue(user);
    let result: boolean | undefined;
    const Probe = () => {
      result = useHasPermission(code);
      return null;
    };
    act(() => root.render(<Probe key={`${code}-${Math.random()}`} />));
    return result!;
  };

  // RBAC-FE-011
  it('useHasPermission_NoCodeOrAnonymous', () => {
    expect(check(null, undefined)).toBe(true);
    expect(check(null, '')).toBe(true);
    expect(check(null, 'job:view')).toBe(false);
  });

  // RBAC-FE-012
  it('useHasPermission_SuperAdmin_AlwaysTrue', () => {
    const superAdmin = { username: 'sa@hr.local', roles: ['Super Admin'], permissions: [] };

    expect(check(superAdmin, 'user-role:manage')).toBe(true);
    expect(check(superAdmin, 'system:config')).toBe(true);
    expect(check(superAdmin, 'anything:at-all')).toBe(true);
  });

  // RBAC-FE-013
  it('useHasPermission_PrefixAndModuleCodes', () => {
    const employer = { username: 'ntd', roles: ['Nhà tuyển dụng'], permissions: ['job:manage'] };

    expect(check(employer, 'job:manage')).toBe(true);
    expect(check(employer, 'job')).toBe(true);
    expect(check(employer, 'module:x')).toBe(true);
    expect(check(employer, 'menu:y')).toBe(true);
    expect(check(employer, 'report:view')).toBe(false);
    expect(check({ username: 'u', roles: [] }, 'job:manage')).toBe(false);
  });

  // RBAC-FE-014 [BUG-RBAC-08] Bỏ qua tới khi sửa: hook coi `username === 'admin'` là Super Admin (BE không làm vậy)
  it('useHasPermission_UsernameAdmin_NotSuperAdmin', () => {
    const fakeAdmin = { username: 'admin', roles: ['Ứng viên'], permissions: ['jobs:view'] };

    expect(check(fakeAdmin, 'user-role:manage')).toBe(false);
    expect(check(fakeAdmin, 'jobs:view')).toBe(true);
  });
});
