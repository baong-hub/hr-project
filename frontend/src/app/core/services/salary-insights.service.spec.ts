import { describe, it, expect, afterEach, vi, type Mock } from 'vitest';
import { salaryInsightsService } from './salary-insights.service';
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

describe('salaryInsightsService Unit Tests', () => {
  afterEach(() => {
    vi.clearAllMocks();
  });

  it('getSalaryInsights_WhenCalled_ShouldReturnData', async () => {
    const payload = { queryCategory: 'cong-nghe-thong-tin', queryLocation: 'ha-noi', totalJobsAnalyzed: 3 };
    (api.get as Mock).mockResolvedValue({ data: { success: true, data: payload } });

    const result = await salaryInsightsService.getSalaryInsights('cong-nghe-thong-tin', 'ha-noi');

    expect(api.get).toHaveBeenCalledWith('/salary-insights', { params: { category: 'cong-nghe-thong-tin', location: 'ha-noi' } });
    expect(result).toEqual(payload);
  });

  it('getSalaryInsights_WhenNoData_ShouldReturnUndefined', async () => {
    (api.get as Mock).mockResolvedValue({});

    await expect(salaryInsightsService.getSalaryInsights()).resolves.toBeUndefined();
    expect(api.get).toHaveBeenCalledWith('/salary-insights', { params: { category: undefined, location: undefined } });
  });
});
