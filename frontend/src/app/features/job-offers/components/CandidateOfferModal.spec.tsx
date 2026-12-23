import { describe, it, expect, beforeEach, afterEach, vi, type Mock } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { CandidateOfferModal } from './CandidateOfferModal';
import { jobOfferService } from '../../../core/services/job-offer.service';
import type { JobOffer } from '../../../core/models/job-offer.model';

vi.mock('../../../core/services/job-offer.service', () => ({
  jobOfferService: { respondOffer: vi.fn() },
}));

vi.mock('../../../core/services/toast.service', () => ({
  toast: { success: vi.fn(), error: vi.fn(), info: vi.fn(), warning: vi.fn() },
}));

// Bảng ký điện tử dùng canvas: thay bằng nút xác nhận đơn giản
vi.mock('./DigitalSignatureModal', () => ({
  DigitalSignatureModal: ({ onConfirm }: { onConfirm: (sig: string, name: string) => void }) => (
    <button type="button" data-testid="confirm-sign" onClick={() => onConfirm('data:image/png;base64,AAA=', 'Lê Văn C')}>
      confirm
    </button>
  ),
}));

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const baseOffer = {
  id: 7, applicationId: 50, jobId: 5, jobTitle: 'Dev', companyName: 'VNG', candidateId: 2, candidateName: 'Lê Văn C',
  candidateEmail: 'c@x.vn', positionTitle: 'Dev', basicSalary: 30000000, allowance: 2000000, totalSalary: 32000000,
  salaryType: 'GROSS', currency: 'VND', probationPeriodMonths: 2, probationSalaryPercentage: 85, probationSalary: 27500000,
  startDate: '2027-01-15T00:00:00', expiryDate: '2027-01-05T23:59:59', issuedAt: '2026-12-20T10:00:00', status: 'PENDING',
} as unknown as JobOffer;

const BUTTONS = ['Từ Chối (Decline)', 'Yêu Cầu Thương Lượng (Discuss)', 'Ký Duyệt & Chấp Nhận Offer (E-Sign)'];

describe('CandidateOfferModal', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    (jobOfferService.respondOffer as Mock).mockImplementation((_id: number, data: { action: string }) =>
      Promise.resolve({ data: { success: true, data: { ...baseOffer, status: data.action === 'ACCEPT' ? 'ACCEPTED' : data.action === 'DECLINE' ? 'DECLINED' : 'NEGOTIATING' } } }));
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.clearAllMocks();
    vi.restoreAllMocks();
  });

  // Modal giữ offer trong state khởi tạo từ props: dựng lại root cho mỗi trạng thái
  const render = (status: string) => act(() => {
    root.unmount();
    root = createRoot(container);
    root.render(<CandidateOfferModal offer={{ ...baseOffer, status } as JobOffer} onClose={vi.fn()} onOfferUpdated={vi.fn()} />);
  });

  const button = (text: string) =>
    Array.from(container.querySelectorAll('button')).find((b) => b.textContent?.trim().includes(text));

  const click = async (el: Element) => {
    await act(async () => {
      el.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    });
  };

  const setValue = (el: HTMLInputElement | HTMLTextAreaElement, value: string) => {
    Object.getOwnPropertyDescriptor(Object.getPrototypeOf(el), 'value')!.set!.call(el, value);
    act(() => {
      el.dispatchEvent(new Event('input', { bubbles: true }));
    });
  };

  const submit = async (form: HTMLFormElement) => {
    await act(async () => {
      form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    });
  };

  // OFFER-FE-010
  it('CandidateOfferModal_ButtonsByStatus_AndRespondWithCorrectAction', async () => {
    for (const status of ['ACCEPTED', 'EXPIRED', 'CANCELLED']) {
      render(status);
      BUTTONS.forEach((text) => expect(button(text), `${status}: ${text}`).toBeUndefined());
    }

    render('PENDING');
    BUTTONS.forEach((text) => expect(button(text)).toBeDefined());

    // Thương lượng: ô lương có thuộc tính required (xoá trống thì React đặt lại 0, gửi desiredSalary = undefined — BR-11 cho phép null)
    await click(button('Yêu Cầu Thương Lượng')!);
    const form = container.querySelector('form')!;
    const salary = form.querySelector<HTMLInputElement>('input[type="number"]')!;
    const note = form.querySelector<HTMLTextAreaElement>('textarea')!;
    expect(salary.required).toBe(true);
    setValue(note, 'Mong muốn 40 triệu');
    setValue(salary, '40000000');
    expect(form.checkValidity()).toBe(true);
    await submit(form);
    expect(jobOfferService.respondOffer).toHaveBeenLastCalledWith(7, { action: 'NEGOTIATE', desiredSalary: 40000000, note: 'Mong muốn 40 triệu' });

    // Từ chối
    render('PENDING');
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    await click(button('Từ Chối (Decline)')!);
    await submit(container.querySelector('form')!);
    expect(jobOfferService.respondOffer).toHaveBeenLastCalledWith(7, expect.objectContaining({ action: 'DECLINE' }));

    // Chấp nhận (ký điện tử)
    render('PENDING');
    await click(button('Ký Duyệt & Chấp Nhận Offer')!);
    await click(container.querySelector('[data-testid="confirm-sign"]')!);
    expect(jobOfferService.respondOffer).toHaveBeenLastCalledWith(7, expect.objectContaining({
      action: 'ACCEPT', signatureData: 'data:image/png;base64,AAA=', signerFullName: 'Lê Văn C',
    }));
  });
});
