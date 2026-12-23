import { describe, it, expect, beforeEach, afterEach, vi, type Mock } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { EmployerDashboardPage } from './EmployerDashboardPage';
import { reportService } from '../../../core/services/report.service';

vi.mock('../../../core/services/report.service', () => ({
  reportService: { getEmployerSummary: vi.fn(), getEmployerFunnel: vi.fn(), getAdminSummary: vi.fn() },
}));

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const summary = {
  totalActiveJobs: 1, totalApplications: 2, totalViews: 4, averageApplyRate: 50, totalInterviews: 0, completedInterviews: 0,
  totalOffers: 0, totalHired: 0, averageTimeToHireDays: 0, offerAcceptanceRate: 0, topJobs: [],
};
const funnel = { stages: [{ stage: 'APPLIED', count: 2 }] };

describe('EmployerDashboardPage', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    (reportService.getEmployerSummary as Mock).mockResolvedValue({ data: { success: true, data: summary } });
    (reportService.getEmployerFunnel as Mock).mockResolvedValue({ data: { success: true, data: funnel } });
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.clearAllMocks();
  });

  const setValue = async (el: HTMLInputElement, value: string) => {
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(el, value);
    await act(async () => {
      el.dispatchEvent(new Event('input', { bubbles: true }));
    });
  };

  // RPT-FE-009
  it('EmployerDashboardPage_WhenDateRangeChanges_ShouldFetchSummaryAndFunnelWithSameRange', async () => {
    await act(async () => {
      root.render(<EmployerDashboardPage />);
    });
    vi.clearAllMocks();
    (reportService.getEmployerSummary as Mock).mockResolvedValue({ data: { success: true, data: summary } });
    (reportService.getEmployerFunnel as Mock).mockResolvedValue({ data: { success: true, data: funnel } });

    const [fromInput, toInput] = Array.from(container.querySelectorAll<HTMLInputElement>('input[type="date"]'));
    await setValue(fromInput, '2026-11-01');
    await setValue(toInput, '2026-11-30');

    expect(reportService.getEmployerSummary).toHaveBeenLastCalledWith({ from: '2026-11-01', to: '2026-11-30' });
    expect(reportService.getEmployerFunnel).toHaveBeenLastCalledWith({ from: '2026-11-01', to: '2026-11-30' });
    expect((reportService.getEmployerSummary as Mock).mock.calls.length)
      .toBe((reportService.getEmployerFunnel as Mock).mock.calls.length);
  });
});
