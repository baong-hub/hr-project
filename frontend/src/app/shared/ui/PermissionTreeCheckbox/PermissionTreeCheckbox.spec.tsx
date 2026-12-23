import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import PermissionTreeCheckbox from './PermissionTreeCheckbox';
import { DataScope, PermissionLevel, type PermissionTreeNode } from '../../../core/models/user-role.model';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const action = (id: number, code: string): PermissionTreeNode =>
  ({ id, code, name: code, level: PermissionLevel.ACTION, icon: null, children: [] }) as unknown as PermissionTreeNode;

// MENU "Tuyển dụng" -> MODULE "Tin tuyển dụng" -> 2 ACTION (101, 102); dùng level dạng chuỗi như API trả về
const tree = [
  {
    id: 1, code: 'HR', name: 'Tuyển dụng', level: 'MENU', icon: null,
    children: [
      { id: 2, code: 'JOBS', name: 'Tin tuyển dụng', level: 'MODULE', icon: null, children: [action(101, 'jobs:view'), action(102, 'jobs:create')] },
    ],
  },
] as unknown as PermissionTreeNode[];

describe('PermissionTreeCheckbox (RBAC-FE-015)', () => {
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
  });

  const render = (selected: Map<number, DataScope>, onChange: (m: Map<number, DataScope>) => void) =>
    act(() => root.render(<PermissionTreeCheckbox tree={tree} selectedPermissions={selected} onChange={onChange} />));

  const checkbox = (label: string) => {
    const lbl = Array.from(container.querySelectorAll('label')).find(l => l.textContent?.includes(label))!;
    return container.querySelector<HTMLInputElement>(`#${CSS.escape(lbl.htmlFor)}`)!;
  };

  it('PermissionTreeCheckbox_ShouldCascadeSelection', () => {
    let selection = new Map<number, DataScope>();
    const onChange = vi.fn((m: Map<number, DataScope>) => { selection = m; });
    render(selection, onChange);

    // Chọn nút MENU -> chọn toàn bộ ACTION con (phạm vi mặc định SITE)
    act(() => checkbox('Tuyển dụng').click());
    expect(onChange).toHaveBeenCalledTimes(1);
    expect([...selection.entries()]).toEqual([[101, DataScope.SITE], [102, DataScope.SITE]]);

    render(selection, onChange);
    expect(checkbox('Tuyển dụng').checked).toBe(true);
    expect(checkbox('Tin tuyển dụng').checked).toBe(true);

    // Bỏ 1 con -> cha ở trạng thái "một phần"
    act(() => checkbox('jobs:create').click());
    expect([...selection.keys()]).toEqual([101]);

    render(selection, onChange);
    const menu = checkbox('Tuyển dụng');
    expect(menu.checked).toBe(false);
    expect(menu.indeterminate).toBe(true);
    expect(checkbox('Tin tuyển dụng').indeterminate).toBe(true);
    expect(checkbox('jobs:view').checked).toBe(true);
  });
});
