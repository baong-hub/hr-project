import { describe, it, expect, beforeEach, afterEach, vi, type Mock } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { JobOfferModal } from './JobOfferModal';
import { jobOfferService } from '../../../core/services/job-offer.service';
import { toast } from '../../../core/services/toast.service';

vi.mock('../../../core/services/job-offer.service', () => ({
  jobOfferService: { createOffer: vi.fn(), uploadOfferLetter: vi.fn() },
}));

vi.mock('../../../core/services/toast.service', () => ({
  toast: { success: vi.fn(), error: vi.fn(), info: vi.fn(), warning: vi.fn() },
}));

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

describe('JobOfferModal', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    act(() => {
      root.render(
        <JobOfferModal applicationId={50} candidateName="Lê Văn C" candidateEmail="c@example.com" jobTitle="Dev"
          onClose={vi.fn()} onSuccess={vi.fn()} />);
    });
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.clearAllMocks();
  });

  const setValue = (el: HTMLInputElement, value: string) => {
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(el, value);
    act(() => {
      el.dispatchEvent(new Event('input', { bubbles: true }));
    });
  };

  const submit = async () => {
    await act(async () => {
      container.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    });
  };

  const salaryInput = () => container.querySelectorAll<HTMLInputElement>('input[type="number"]')[0];
  const expiryInput = () => container.querySelectorAll<HTMLInputElement>('input[type="date"]')[1];

  // OFFER-FE-009
  it('JobOfferModal_InvalidSalaryOrMissingExpiry_ShouldNotCallCreateOffer', async () => {
    setValue(salaryInput(), '0');
    await submit();
    expect(jobOfferService.createOffer).not.toHaveBeenCalled();
    expect(toast.error).toHaveBeenLastCalledWith('Mức lương cơ bản phải lớn hơn 0.');

    setValue(salaryInput(), '30000000');
    setValue(expiryInput(), '');
    await submit();
    expect(jobOfferService.createOffer).not.toHaveBeenCalled();
    expect(toast.error).toHaveBeenLastCalledWith('Vui lòng chọn hạn chót phản hồi đề xuất.');
  });

  // OFFER-FE-009 (lỗi API INVALID_SALARY hiển thị thành thông báo)
  it('JobOfferModal_WhenApiReturnsInvalidSalary_ShouldShowToast', async () => {
    (jobOfferService.createOffer as Mock).mockResolvedValue({
      data: { success: false, error: { code: 'INVALID_SALARY', message: 'Mức lương cơ bản phải lớn hơn 0.' } },
    });

    await submit();

    expect(jobOfferService.createOffer).toHaveBeenCalledTimes(1);
    expect(toast.error).toHaveBeenCalledWith('Mức lương cơ bản phải lớn hơn 0.');
  });
});
