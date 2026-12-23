import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { AiJobFitModal } from './AiJobFitModal';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

describe('AiJobFitModal (INTG)', () => {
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

  // INTG-FE-010: trang cha bắt lỗi analyzeJobFit (500/404), tắt loading và giữ analysis = null
  it('AiJobFitModal lỗi API hiển thị thông báo', async () => {
    const onClose = vi.fn();
    await act(async () => {
      root.render(<AiJobFitModal isOpen onClose={onClose} loading={false} analysis={null} jobTitle="Kỹ sư .NET" />);
    });

    expect(container.querySelector('[role="dialog"]')).toBeTruthy();
    expect(container.textContent).toContain('Không có dữ liệu phân tích. Vui lòng thử lại.');

    const closeBtn = Array.from(container.querySelectorAll('button')).find((b) => b.textContent?.includes('Đã hiểu'))!;
    await act(async () => {
      closeBtn.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    });
    expect(onClose).toHaveBeenCalledTimes(1);
  });
});
