import { describe, it, expect, beforeEach, afterEach, vi, type Mock } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter, Routes, Route, useLocation } from 'react-router-dom';
import { JobDetailPage } from './JobDetailPage';
import { authService } from '../../../core/services/auth.service';
import { jobsService } from '../../../core/services/jobs.service';
import { savedJobService } from '../../../core/services/saved-job.service';

// SAVE-FE-007 (module SavedJobs): khách bấm "Lưu tin" → sang trang đăng nhập, không gọi API.
vi.mock('../../../core/services/api.service', () => ({
  default: { get: vi.fn(() => Promise.resolve({ data: {} })), post: vi.fn(), put: vi.fn(), delete: vi.fn(), patch: vi.fn() },
}));
vi.mock('../../../core/services/auth.service', () => ({
  authService: { getUser: vi.fn(), isAuthenticated: vi.fn() },
}));
vi.mock('../../../core/services/jobs.service', () => ({
  jobsService: { getJobById: vi.fn(), trackJobView: vi.fn(), getJobs: vi.fn() },
}));
vi.mock('../../../core/services/cvs.service', () => ({
  cvsService: { getMyCvs: vi.fn(() => Promise.resolve({ data: { success: true, data: [] } })) },
}));
vi.mock('../../../core/services/applications.service', () => ({
  applicationsService: { getApplications: vi.fn(() => Promise.resolve({ data: { success: true, data: [] } })), submitApplication: vi.fn() },
}));
vi.mock('../../../core/services/saved-job.service', () => ({
  savedJobService: { getSavedJobs: vi.fn(() => Promise.resolve({ data: { success: true, data: [] } })), toggleSave: vi.fn() },
}));
vi.mock('../../../core/services/ai.service', () => ({ aiService: { analyzeJobFit: vi.fn() } }));
vi.mock('../../../core/services/toast.service', () => ({
  toast: { success: vi.fn(), error: vi.fn(), info: vi.fn(), warning: vi.fn() },
}));
vi.mock('../../../shared/components/SeoHead', () => ({ SeoHead: () => null }));
vi.mock('../components/ApplyJobModal', () => ({ ApplyJobModal: () => null }));
vi.mock('../components/AiJobFitModal', () => ({ AiJobFitModal: () => null }));

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const job = {
  id: 42, title: 'Kỹ sư .NET', companyName: 'Công ty A', companyId: 1, city: 'Hà Nội',
  status: 'PUBLISHED', description: 'Mô tả', requirements: 'Yêu cầu', createdAt: '2026-12-01T00:00:00',
};

const LoginProbe = () => {
  const loc = useLocation();
  return <div data-testid="login-page">{loc.pathname + loc.search}</div>;
};

describe('JobDetailPage — lưu tin khi chưa đăng nhập', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    (jobsService.getJobById as Mock).mockResolvedValue({ data: { success: true, data: job } });
    (jobsService.trackJobView as Mock).mockResolvedValue({});
    (jobsService.getJobs as Mock).mockResolvedValue({ data: { success: true, data: { items: [] } } });
    (authService.isAuthenticated as Mock).mockReturnValue(false);
    (authService.getUser as Mock).mockReturnValue(null);
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.clearAllMocks();
  });

  it('khachBamLuuTin_DieuHuongDangNhapKhongGoiApi', async () => {
    await act(async () => {
      root.render(
        <MemoryRouter initialEntries={['/jobs/42']}>
          <Routes>
            <Route path="/jobs/:id" element={<JobDetailPage />} />
            <Route path="/auth/login" element={<LoginProbe />} />
          </Routes>
        </MemoryRouter>
      );
    });

    const btn = Array.from(container.querySelectorAll('button')).find((b) => b.textContent?.includes('Lưu tin'))!;
    expect(btn).toBeTruthy();
    await act(async () => {
      btn.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    });

    expect(savedJobService.toggleSave).not.toHaveBeenCalled();
    expect(container.querySelector('[data-testid="login-page"]')?.textContent).toBe('/auth/login?redirect=%2Fjobs%2F42');
  });
});
