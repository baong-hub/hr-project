import { describe, it, expect, beforeEach, afterEach, vi, type Mock } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MasterDataPage } from './MasterDataPage';
import { masterDataService } from '../../services/master-data.service';

vi.mock('react-i18next', async (importOriginal) => ({
  ...(await importOriginal<typeof import('react-i18next')>()),
  useTranslation: () => ({
    t: (key: string, def?: unknown) =>
      typeof def === 'string' ? def : ((def as { defaultValue?: string } | undefined)?.defaultValue ?? key),
  }),
}));
vi.mock('../../services/master-data.service', () => ({
  masterDataService: { getAll: vi.fn(), getTypes: vi.fn(), getById: vi.fn(), create: vi.fn(), update: vi.fn(), delete: vi.fn() },
}));

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const item = {
  id: 5, type: 'Industry', code: 'IT', name: 'CNTT', description: '', sortOrder: 1, isActive: true,
  createdAt: '2026-12-01', updatedAt: '2026-12-01',
};

describe('MasterDataPage', () => {
  let container: HTMLDivElement;
  let root: Root;

  const click = async (el: Element) => {
    await act(async () => {
      el.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    });
  };
  const button = (text: string) =>
    Array.from(container.querySelectorAll('button')).find((b) => b.textContent?.trim() === text)!;
  const type = async (el: HTMLInputElement, value: string) => {
    await act(async () => {
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(el, value);
      el.dispatchEvent(new Event('input', { bubbles: true }));
    });
  };

  beforeEach(async () => {
    (masterDataService.getAll as Mock).mockResolvedValue({ data: { success: true, data: [item] } });
    (masterDataService.create as Mock).mockResolvedValue({ data: { success: true } });
    (masterDataService.update as Mock).mockResolvedValue({ data: { success: true } });
    (masterDataService.delete as Mock).mockResolvedValue({ data: { success: true } });
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    await act(async () => {
      root.render(<MasterDataPage />);
    });
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.restoreAllMocks();
    vi.clearAllMocks();
  });

  it('taoSuaXoa_GoiDungServiceRoiTaiLaiDanhSach', async () => {
    expect(masterDataService.getAll).toHaveBeenCalledTimes(1);
    expect(container.textContent).toContain('CNTT');

    // Tạo mới
    await click(button('Thêm mới'));
    await type(container.querySelector('input[placeholder^="VD:"]') as HTMLInputElement, 'GO');
    await type(container.querySelector('input[placeholder="Tên danh mục"]') as HTMLInputElement, 'Go');
    await click(button('Lưu'));
    expect(masterDataService.create).toHaveBeenCalledWith(expect.objectContaining({ type: 'Industry', code: 'GO', name: 'Go' }));
    expect(masterDataService.getAll).toHaveBeenCalledTimes(2);

    // Sửa
    await click(container.querySelector('button[title="Sửa"]')!);
    await type(container.querySelector('input[placeholder="Tên danh mục"]') as HTMLInputElement, 'Công nghệ');
    await click(button('Lưu'));
    expect(masterDataService.update).toHaveBeenCalledWith(5, expect.objectContaining({ code: 'IT', name: 'Công nghệ' }));
    expect(masterDataService.getAll).toHaveBeenCalledTimes(3);

    // Xoá
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    await click(container.querySelector('button[title="Xóa"]')!);
    expect(masterDataService.delete).toHaveBeenCalledWith(5);
    expect(masterDataService.getAll).toHaveBeenCalledTimes(4);
  });
});
