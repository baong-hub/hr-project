import { describe, it, expect, beforeEach, afterEach, vi, type Mock } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { AdminDashboardPage } from './AdminDashboardPage';
import { reportService } from '../../../core/services/report.service';

vi.mock('../../../core/services/report.service', () => ({
  reportService: { getEmployerSummary: vi.fn(), getEmployerFunnel: vi.fn(), getAdminSummary: vi.fn() },
}));

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const summary = {
  totalCompanies: 2, totalCandidates: 5, totalJobs: 4, totalApplications: 10, activeJobs: 3, activeJobsRate: 75,
  candidatesTrendPercentage: 25, companiesTrendPercentage: 100, jobsTrendPercentage: 30, applicationsTrendPercentage: 5,
  jobsTrendLabel: 'Tăng trưởng nhanh', applicationsTrendLabel: 'Tăng trưởng ổn định', totalJobsAllTime: 4,
};

describe('AdminDashboardPage', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    (reportService.getAdminSummary as Mock).mockResolvedValue({ data: { success: true, data: summary } });
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.clearAllMocks();
  });

  // RPT-FE-010
  it('AdminDashboardPage_WhenSelecting7Days_ShouldRequestRange7AndShowTrendLabel', async () => {
    await act(async () => {
      root.render(<AdminDashboardPage />);
    });
    expect(reportService.getAdminSummary).toHaveBeenCalledWith({ range: '30' });

    const button = Array.from(container.querySelectorAll('button')).find((b) => b.textContent?.includes('7 ngày qua'))!;
    await act(async () => {
      button.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    });

    expect(reportService.getAdminSummary).toHaveBeenLastCalledWith({ range: '7' });
    expect(container.textContent).toContain('Tăng trưởng nhanh');
    expect(container.textContent).toContain('Tăng trưởng ổn định');
  });
});
