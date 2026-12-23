import { describe, it, expect, beforeEach, afterEach, vi, type Mock } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { FraudModerationPage } from './FraudModerationPage';
import { moderationService } from '../../../core/services/moderation.service';

vi.mock('../../../core/services/moderation.service', () => ({
  moderationService: {
    getDashboard: vi.fn(),
    getZaloStatus: vi.fn(),
    moderateJob: vi.fn(),
    resolveReport: vi.fn(),
    testSendZns: vi.fn(),
  },
}));
vi.mock('../../../core/services/toast.service', () => ({
  toast: { success: vi.fn(), error: vi.fn(), info: vi.fn(), warning: vi.fn() },
}));
vi.mock('../../../shared/components/SeoHead', () => ({ SeoHead: () => null }));

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const dashboard = {
  totalJobsCount: 1,
  flaggedRiskJobsCount: 1,
  pendingReviewJobsCount: 0,
  cleanJobsCount: 0,
  pendingViolationReportsCount: 0,
  resolvedViolationReportsCount: 0,
  flaggedJobs: [
    {
      id: 7, title: 'Tuyển CTV việc nhẹ lương cao', companyName: 'Công ty X', city: 'Hà Nội', status: 'REJECTED',
      riskScore: 85, fraudWarningFlags: 'đóng phí', description: 'Mô tả', createdAt: '2026-12-01T00:00:00',
    },
  ],
  recentViolationReports: [],
};

describe('FraudModerationPage', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    (moderationService.getDashboard as Mock).mockResolvedValue(dashboard);
    (moderationService.getZaloStatus as Mock).mockResolvedValue(null);
    (moderationService.moderateJob as Mock).mockResolvedValue(true);
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.restoreAllMocks();
    vi.clearAllMocks();
  });

  // JOB-FE-013
  it('FraudModerationPage_KhoaTin_GoiModerateJobVaTaiLaiDashboard', async () => {
    await act(async () => {
      root.render(<FraudModerationPage />);
    });
    expect(moderationService.getDashboard).toHaveBeenCalledTimes(1);

    const lockButton = Array.from(container.querySelectorAll('button')).find((b) => b.textContent?.includes('Khoá tin vi phạm'))!;
    expect(lockButton).toBeTruthy();
    await act(async () => {
      lockButton.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    });

    expect(moderationService.moderateJob).toHaveBeenCalledWith(7, 'REJECT_LOCK', expect.any(String));
    expect(moderationService.getDashboard).toHaveBeenCalledTimes(2);
  });
});
