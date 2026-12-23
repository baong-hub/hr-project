import { describe, it, expect, afterEach, vi, type Mock } from 'vitest';
import { logActivityService } from './logActivity.service';
import api from './api.service';

vi.mock('./api.service', () => ({
  default: {
    get: vi.fn(),
    post: vi.fn(),
    put: vi.fn(),
    delete: vi.fn(),
    patch: vi.fn(),
  }
}));

describe('logActivityService Unit Tests', () => {
  afterEach(() => {
    vi.clearAllMocks();
  });

  // LOG-FE-001
  it('getLogReport_WhenCalled_ShouldReturnPagedData', async () => {
    const params = { action: 'UPDATE', moduleName: 'jobs', page: 2, pageSize: 10 };
    const paged = { items: [{ id: 1, action: 'UPDATE' }], meta: { page: 2, pageSize: 10, total: 11, totalPages: 2 } };
    (api.get as Mock).mockResolvedValue({ data: { success: true, data: paged } });

    const result = await logActivityService.getLogReport(params);

    expect(api.get).toHaveBeenCalledWith('/log-activities/report', { params });
    expect(result).toEqual(paged);
  });

  // LOG-FE-002
  it('getLogStats_WhenNoDays_ShouldDefaultTo10', async () => {
    const stats = { totalCount: 0, userStats: [], subsystemTrends: [] };
    (api.get as Mock).mockResolvedValue({ data: { success: true, data: stats } });

    const result = await logActivityService.getLogStats();

    expect(api.get).toHaveBeenCalledWith('/log-activities/stats', { params: { days: 10, userId: undefined } });
    expect(result).toEqual(stats);
  });

  // LOG-FE-003
  it('getUserPresenceTimeline_WhenCalled_ShouldPassParams', async () => {
    const timeline = { userStatuses: [], selectedUserTimeline: [], totalOnlineHoursToday: 0, hourlyMaxTabs: [] };
    (api.get as Mock).mockResolvedValue({ data: { success: true, data: timeline } });

    const result = await logActivityService.getUserPresenceTimeline(5, '2026-12-01', '2026-12-02');

    expect(api.get).toHaveBeenCalledWith('/log-activities/presence', {
      params: { selectedUserId: 5, startDate: '2026-12-01', endDate: '2026-12-02' }
    });
    expect(result).toEqual(timeline);
  });

  // LOG-FE-004
  it('logout_WhenCalled_ShouldPostAuthLogout', async () => {
    (api.post as Mock).mockResolvedValue({ data: { success: true, data: true } });

    const result = await logActivityService.logout();

    expect(api.post).toHaveBeenCalledWith('/auth/logout');
    expect(result).toBe(true);
  });

  // LOG-FE-005
  it('getLogReport_WhenForbidden_ShouldReject', async () => {
    const error = { response: { status: 403, data: { success: false, error: { code: 'FORBIDDEN' } } } };
    (api.get as Mock).mockRejectedValue(error);

    await expect(logActivityService.getLogReport({})).rejects.toBe(error);
  });
});
