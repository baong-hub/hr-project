import { describe, it, expect, beforeEach, afterEach, vi, type Mock } from 'vitest';
import React, { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { ScheduleInterviewModal } from './ScheduleInterviewModal';
import { interviewsService } from '../../../core/services/interviews.service';
import { toast } from '../../../core/services/toast.service';
import type { ApplicationDto } from '../../../core/models/application.model';

vi.mock('../../../core/services/interviews.service', () => ({
  interviewsService: { createInterview: vi.fn() },
}));

vi.mock('../../../core/services/toast.service', () => ({
  toast: { success: vi.fn(), error: vi.fn(), info: vi.fn(), warning: vi.fn() },
}));

// Modal thật dùng portal + focus trap: thay bằng khung đơn giản để render children/footer tại chỗ
vi.mock('../../../shared/components/modal/Modal', () => ({
  Modal: ({ children, footer }: { children: React.ReactNode; footer?: React.ReactNode }) => (
    <div data-testid="modal">{children}<div>{footer}</div></div>
  ),
}));

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const app = { id: 60, candidateName: 'Lê Văn C', jobTitle: 'Senior Developer' } as unknown as ApplicationDto;

describe('ScheduleInterviewModal', () => {
  let container: HTMLDivElement;
  let root: Root;
  let onClose: Mock;
  let onSuccess: Mock;

  beforeEach(() => {
    onClose = vi.fn();
    onSuccess = vi.fn();
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    act(() => {
      root.render(<ScheduleInterviewModal app={app} onClose={onClose} onSuccess={onSuccess} />);
    });
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.clearAllMocks();
  });

  const setValue = (el: HTMLInputElement | HTMLSelectElement, value: string) => {
    Object.getOwnPropertyDescriptor(Object.getPrototypeOf(el), 'value')!.set!.call(el, value);
    act(() => {
      el.dispatchEvent(new Event(el.tagName === 'SELECT' ? 'change' : 'input', { bubbles: true }));
    });
  };

  const submit = async () => {
    await act(async () => {
      container.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    });
  };

  // INT-FE-014 — BUG-INT-01: modal không tự kiểm tra giờ quá khứ / link trống, vẫn gọi API và chỉ báo toast chung
  it('ScheduleInterviewModal_GioQuaKhuHoacThieuDiaDiem_KhongGoiApiVaHienLoiInline', async () => {
    const dateInput = container.querySelector<HTMLInputElement>('input[type="datetime-local"]')!;
    setValue(dateInput, '2020-01-01T09:00');

    await submit();

    expect(interviewsService.createInterview).not.toHaveBeenCalled();
    expect(container.querySelector('[role="alert"]')).not.toBeNull();

    const linkInput = container.querySelector<HTMLInputElement>('input[type="url"]')!;
    setValue(dateInput, '2099-01-01T09:00');
    setValue(linkInput, '');
    await submit();

    expect(interviewsService.createInterview).not.toHaveBeenCalled();
  });

  // INT-FE-015
  it('ScheduleInterviewModal_DuLieuHopLe_GoiCreateInterviewDongModalBaoThanhCong', async () => {
    (interviewsService.createInterview as Mock).mockResolvedValue({ data: { success: true } });
    const dateInput = container.querySelector<HTMLInputElement>('input[type="datetime-local"]')!;
    setValue(dateInput, '2099-01-02T09:30');

    await submit();

    expect(interviewsService.createInterview).toHaveBeenCalledWith({
      applicationId: 60,
      scheduledAt: new Date('2099-01-02T09:30').toISOString(),
      location: 'Online',
      meetingLink: 'https://meet.google.com/abc-defg-hij',
      notes: 'Phỏng vấn vòng 1 về kiến thức chuyên môn và kinh nghiệm thực chiến.',
    });
    expect(onSuccess).toHaveBeenCalledWith(60, 'INTERVIEW');
    expect(onClose).toHaveBeenCalledTimes(1);
    expect(toast.success).toHaveBeenCalledTimes(1);
  });
});
