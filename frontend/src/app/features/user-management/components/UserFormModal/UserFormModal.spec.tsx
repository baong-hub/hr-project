import { describe, it, expect, beforeEach, afterEach, vi, type Mock } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { UserFormModal } from './UserFormModal';
import { userService } from '../../services/user.service';
import { userRoleService } from '../../../../core/services/user-role.service';
import { masterDataService } from '../../../../core/services/master-data.service';
import { authService } from '../../../../core/services/auth.service';

vi.mock('../../services/user.service', () => ({
  userService: { create: vi.fn(), update: vi.fn(), getById: vi.fn() },
}));
vi.mock('../../../../core/services/user-role.service', () => ({
  userRoleService: { getRoles: vi.fn() },
}));
vi.mock('../../../../core/services/master-data.service', () => ({
  masterDataService: { getSites: vi.fn() },
}));
vi.mock('../../../../core/services/auth.service', () => ({
  authService: { getUser: vi.fn() },
}));
// Modal thật dùng portal/animation: thay bằng khung đơn giản để test logic form
vi.mock('../../../../shared/ui/Modal/Modal', () => ({
  Modal: ({ isOpen, children }: { isOpen: boolean; children: React.ReactNode }) => (isOpen ? <div>{children}</div> : null),
}));
// MultiSelect: một nút chọn mọi lựa chọn được phép
vi.mock('../../../../shared/ui/MultiSelect/MultiSelect', () => ({
  MultiSelect: ({ options, onChange, placeholder }: {
    options: { id: number; disabled?: boolean }[]; onChange: (ids: number[]) => void; placeholder?: string;
  }) => (
    <button type="button" data-select={placeholder} onClick={() => onChange(options.filter((o) => !o.disabled).map((o) => o.id))}>
      {placeholder}
    </button>
  ),
}));

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const flush = () => act(async () => { await Promise.resolve(); await Promise.resolve(); });

describe('UserFormModal', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    (authService.getUser as Mock).mockReturnValue({ minRoleLevel: 0, allowedSites: [] });
    (userRoleService.getRoles as Mock).mockResolvedValue({
      success: true,
      data: { items: [{ id: 4, name: 'Ứng viên', level: 5 }] },
    });
    (masterDataService.getSites as Mock).mockResolvedValue({ data: { data: [{ id: 1, name: 'HQ' }] } });
    (userService.create as Mock).mockResolvedValue({ success: true, data: 1 });
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.clearAllMocks();
  });

  const setInput = (name: string, value: string) => {
    const input = container.querySelector<HTMLInputElement>(`input[name="${name}"]`)!;
    const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!;
    act(() => {
      setter.call(input, value);
      input.dispatchEvent(new Event('input', { bubbles: true }));
    });
  };

  const submit = () => act(async () => {
    container.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    await Promise.resolve();
  });

  const renderOpen = async () => {
    act(() => {
      root.render(<UserFormModal isOpen onClose={vi.fn()} onSave={vi.fn()} />);
    });
    await flush();
  };

  // USER-FE-014 (phần vai trò — hành vi hiện tại)
  it('UserFormModal_BoTrongVaiTro_ChanLuuVaBaoLoi', async () => {
    await renderOpen();
    setInput('username', 'nv.fe014');
    setInput('password', 'Abcdefg1');
    setInput('email', 'nv.fe014@hr.local');

    await submit();

    expect(userService.create).not.toHaveBeenCalled();
    expect(container.textContent).toContain('Vui lòng chọn ít nhất một Vai trò');
  });

  // USER-FE-014 [BUG-USER-10]: form không kiểm tra độ mạnh mật khẩu phía client
  it('UserFormModal_ShouldValidateRolesAndPassword', async () => {
    await renderOpen();
    setInput('username', 'nv.fe014');
    setInput('password', 'abc');
    setInput('email', 'nv.fe014@hr.local');

    // 1) bỏ trống vai trò
    await submit();
    expect(userService.create).not.toHaveBeenCalled();
    expect(container.textContent).toContain('Vui lòng chọn ít nhất một Vai trò');

    // 2) đã chọn vai trò nhưng mật khẩu yếu
    act(() => {
      container.querySelector<HTMLButtonElement>('button[data-select="Chọn vai trò..."]')!.click();
    });
    await submit();
    expect(userService.create).not.toHaveBeenCalled();
    expect(container.textContent).toMatch(/Mật khẩu/);
  });
});
