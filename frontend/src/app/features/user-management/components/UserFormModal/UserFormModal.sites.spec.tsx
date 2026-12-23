import { describe, it, expect, beforeEach, afterEach, vi, type Mock } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { UserFormModal } from './UserFormModal';
import { masterDataService } from '../../../../core/services/master-data.service';
import { authService } from '../../../../core/services/auth.service';
import { userRoleService } from '../../../../core/services/user-role.service';

// MD-FE-031 (module MasterData): form người dùng tải chi nhánh qua masterDataService.getSites()
vi.mock('../../../../core/services/master-data.service', () => ({ masterDataService: { getSites: vi.fn() } }));
vi.mock('../../../../core/services/auth.service', () => ({ authService: { getUser: vi.fn() } }));
vi.mock('../../../../core/services/user-role.service', () => ({ userRoleService: { getRoles: vi.fn() } }));
vi.mock('../../services/user.service', () => ({ userService: { createUser: vi.fn(), updateUser: vi.fn() } }));

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

describe('UserFormModal — danh sách chi nhánh', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    (authService.getUser as Mock).mockReturnValue({ id: 1, minRoleLevel: 0 });
    (userRoleService.getRoles as Mock).mockResolvedValue({ success: true, data: { items: [] } });
    (masterDataService.getSites as Mock).mockResolvedValue({
      data: { success: true, data: [{ id: 1, code: 'HQ', name: 'Trụ sở chính' }, { id: 2, code: 'HN', name: 'Chi nhánh Hà Nội' }] },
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

  it('moForm_GoiGetSitesVaHienChiNhanhTrongDropdown', async () => {
    await act(async () => {
      root.render(<UserFormModal isOpen onClose={() => {}} onSave={() => {}} />);
    });

    expect(masterDataService.getSites).toHaveBeenCalledTimes(1);
    const select = document.body.querySelector('select[name="siteId"]') as HTMLSelectElement;
    expect(select).toBeTruthy();
    expect(Array.from(select.options).map((o) => o.textContent)).toEqual(['-- Mặc định --', 'Trụ sở chính', 'Chi nhánh Hà Nội']);
  });
});
