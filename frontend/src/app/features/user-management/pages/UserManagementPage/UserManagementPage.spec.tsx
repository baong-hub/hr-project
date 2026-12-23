import { describe, it, expect, beforeEach, afterEach, vi, type Mock } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { UserManagementPage } from './UserManagementPage';
import { userService } from '../../services/user.service';
import { authService } from '../../../../core/services/auth.service';

vi.mock('react-i18next', async (importOriginal) => ({
  ...(await importOriginal<typeof import('react-i18next')>()),
  useTranslation: () => ({ t: () => '' }),
}));
vi.mock('../../services/user.service', () => ({
  userService: { getAll: vi.fn(), getById: vi.fn(), delete: vi.fn() },
}));
vi.mock('../../../../core/services/auth.service', () => ({
  authService: { getUser: vi.fn() },
}));
vi.mock('../../components/UserFormModal/UserFormModal', () => ({ UserFormModal: () => null }));
vi.mock('../../components/UserResetPasswordModal/UserResetPasswordModal', () => ({ UserResetPasswordModal: () => null }));
vi.mock('../../components/ActiveSessionsModal/ActiveSessionsModal', () => ({ ActiveSessionsModal: () => null }));

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

describe('UserManagementPage', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    (userService.getAll as Mock).mockResolvedValue({
      success: true,
      data: {
        items: [{ id: 5, username: 'nv05', fullName: 'NV 05', accountType: 'User', roles: ['Ứng viên'], siteName: 'HQ', isActive: true }],
        meta: { total: 1 },
      },
    });
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.clearAllMocks();
  });

  // USER-FE-015 [BUG-USER-11]: trang luôn hiện nút Thêm / Vô hiệu hoá, không kiểm tra quyền user:create / user:delete
  it('UserManagementPage_ShouldHideActionsWithoutPermission', async () => {
    (authService.getUser as Mock).mockReturnValue({ roles: ['Nhân viên'], permissions: ['user:view', 'user:update'] });

    act(() => {
      root.render(<UserManagementPage />);
    });
    await act(async () => { await Promise.resolve(); await Promise.resolve(); });

    expect(container.textContent).toContain('nv05');
    expect(container.textContent).not.toContain('Thêm tài khoản');
    expect(container.querySelector('button[title="Vô hiệu hóa"]')).toBeNull();
  });
});
