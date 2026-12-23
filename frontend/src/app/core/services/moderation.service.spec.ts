import { describe, it, expect, afterEach, vi, type Mock } from 'vitest';
import { moderationService } from './moderation.service';
import api from './api.service';

vi.mock('./api.service', () => ({
  default: {
    get: vi.fn(),
    post: vi.fn(),
    put: vi.fn(),
    delete: vi.fn(),
    patch: vi.fn(),
  },
}));

describe('moderationService (JOB)', () => {
  afterEach(() => {
    vi.clearAllMocks();
  });

  // JOB-FE-009
  it('getDashboard_WhenCalled_ShouldReturnDataField', async () => {
    const dashboard = { totalJobsCount: 3, flaggedJobs: [], recentViolationReports: [] };
    (api.get as Mock).mockResolvedValue({ data: { success: true, data: dashboard } });

    const result = await moderationService.getDashboard();

    expect(api.get).toHaveBeenCalledWith('/jobs/moderation-dashboard');
    expect(result).toEqual(dashboard);
  });

  // JOB-FE-010
  it('moderateJob_WhenCalled_ShouldPostActionAndNote', async () => {
    (api.post as Mock).mockResolvedValue({ data: { success: true, data: true } });

    const result = await moderationService.moderateJob(5, 'REJECT_LOCK', 'Lừa đảo');

    expect(api.post).toHaveBeenCalledWith('/jobs/5/moderate', { action: 'REJECT_LOCK', note: 'Lừa đảo' });
    expect(result).toBe(true);
  });
});

describe('moderationService (INTG - Zalo)', () => {
  afterEach(() => {
    vi.clearAllMocks();
  });

  // INTG-FE-007
  it('getZaloStatus và testSendZns gọi đúng endpoint', async () => {
    const status = { isEnabled: true, isSimulationMode: true, availableTemplates: [] };
    const sendResult = { success: true, mode: 'SIMULATION', recipientPhone: '84912345678' };
    (api.get as Mock).mockResolvedValue({ data: { success: true, data: status } });
    (api.post as Mock).mockResolvedValue({ data: { success: true, data: sendResult } });

    const s = await moderationService.getZaloStatus();
    const r = await moderationService.testSendZns('0912345678', 'ZNS_INTERVIEW_INVITE_V1', { candidate_name: 'A' });

    expect(api.get).toHaveBeenCalledWith('/zalo/status');
    expect(api.post).toHaveBeenCalledWith('/zalo/test-send', {
      phoneNumber: '0912345678',
      templateId: 'ZNS_INTERVIEW_INVITE_V1',
      templateData: { candidate_name: 'A' },
    });
    expect(s).toEqual(status);
    expect(r).toEqual(sendResult);
  });
});

describe('moderationService (VIO)', () => {
  afterEach(() => {
    vi.clearAllMocks();
  });

  // VIO-FE-001
  it('resolveReport_WhenCalled_ShouldPostResolvedStatus', async () => {
    (api.post as Mock).mockResolvedValue({ data: { success: true, data: true } });

    const result = await moderationService.resolveReport(5, 'Đã gỡ', true);

    expect(api.post).toHaveBeenCalledWith('/violation-reports/5/resolve', {
      resolution: 'Đã gỡ',
      status: 'RESOLVED',
      hideTarget: true,
    });
    expect(result).toBe(true);
  });

  // VIO-FE-002
  it('resolveReport_WhenHideTargetOmitted_ShouldDefaultFalse', async () => {
    (api.post as Mock).mockResolvedValue({ data: { success: true, data: true } });

    await moderationService.resolveReport(5, 'Không vi phạm');

    expect(api.post).toHaveBeenCalledWith('/violation-reports/5/resolve', {
      resolution: 'Không vi phạm',
      status: 'RESOLVED',
      hideTarget: false,
    });
  });
});
