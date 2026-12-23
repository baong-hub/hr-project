import { describe, it, expect, beforeEach, afterEach, vi, type Mock } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { SalaryInsightsPage } from './SalaryInsightsPage';
import { salaryInsightsService } from '../../../core/services/salary-insights.service';

vi.mock('../../../core/services/salary-insights.service', () => ({
  salaryInsightsService: { getSalaryInsights: vi.fn() },
}));

vi.mock('../../../core/services/meta.service', () => ({
  metaService: { getIndustries: vi.fn().mockResolvedValue([]), getProvinces: vi.fn().mockResolvedValue([]) },
}));

// SeoHead dùng react-helmet-async (cần HelmetProvider): không liên quan tới ca này
vi.mock('../../../shared/components/SeoHead', () => ({ SeoHead: () => null }));

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

describe('SalaryInsightsPage', () => {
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
    vi.clearAllMocks();
  });

  // RPT-FE-011
  it('SalaryInsightsPage_WhenNoJobsAnalyzed_ShouldShowNotEnoughData', async () => {
    (salaryInsightsService.getSalaryInsights as Mock).mockResolvedValue({
      queryCategory: 'Tất cả ngành nghề',
      queryLocation: 'Toàn quốc',
      overallAverageMillionVnd: 0,
      overallMedianMillionVnd: 0,
      overallP25MillionVnd: 0,
      overallP75MillionVnd: 0,
      totalJobsAnalyzed: 0,
      byExperienceLevel: [],
      byCategory: [],
      topPayingSkills: [],
    });

    await act(async () => {
      root.render(<SalaryInsightsPage />);
    });

    expect(salaryInsightsService.getSalaryInsights).toHaveBeenCalledWith(undefined, undefined);
    expect(container.textContent).toContain('Chưa đủ dữ liệu');
    expect(container.textContent).not.toContain('Lương trung vị');
    expect(container.querySelector('[aria-label="Chỉ số lương tổng quan"]')).toBeNull();
  });
});
