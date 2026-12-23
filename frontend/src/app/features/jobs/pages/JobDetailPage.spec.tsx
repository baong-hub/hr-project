import { describe, it, expect, beforeEach, afterEach, vi, type Mock } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter, Routes, Route, useLocation } from 'react-router-dom';
import { JobDetailPage } from './JobDetailPage';
import api from '../../../core/services/api.service';
import { authService } from '../../../core/services/auth.service';
import { jobsService } from '../../../core/services/jobs.service';
import { toast } from '../../../core/services/toast.service';

vi.mock('../../../core/services/api.service', () => ({
  default: { get: vi.fn(), post: vi.fn(), put: vi.fn(), delete: vi.fn(), patch: vi.fn() },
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
vi.mock('../../../core/services/ai.service', () => ({
  aiService: { analyzeJobFit: vi.fn() },
}));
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

describe('JobDetailPage — báo cáo vi phạm (VIO)', () => {
  let container: HTMLDivElement;
  let root: Root;

  const renderPage = async (authenticated: boolean) => {
    (authService.isAuthenticated as Mock).mockReturnValue(authenticated);
    (authService.getUser as Mock).mockReturnValue(authenticated ? { id: 10, role: 'CANDIDATE', roles: ['Ứng viên'] } : null);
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
  };

  const clickReport = async () => {
    const btn = Array.from(container.querySelectorAll('button')).find((b) => b.textContent?.includes('Báo cáo tin tuyển dụng'))!;
    expect(btn).toBeTruthy();
    await act(async () => {
      btn.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    });
  };

  beforeEach(() => {
    (jobsService.getJobById as Mock).mockResolvedValue({ data: { success: true, data: job } });
    (jobsService.trackJobView as Mock).mockResolvedValue({});
    (jobsService.getJobs as Mock).mockResolvedValue({ data: { success: true, data: { items: [] } } });
    (api.post as Mock).mockResolvedValue({ data: { success: true, data: { id: 1 } } });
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

  // VIO-FE-003
  it('JobDetailPage_ChuaDangNhapBaoCao_ChuyenDenDangNhap', async () => {
    const promptSpy = vi.spyOn(window, 'prompt');
    await renderPage(false);

    await clickReport();

    expect(toast.info).toHaveBeenCalledWith(expect.stringContaining('Vui lòng đăng nhập'));
    const probe = container.querySelector('[data-testid="login-page"]');
    expect(probe?.textContent).toBe(`/auth/login?redirect=${encodeURIComponent('/jobs/42')}`);
    expect(promptSpy).not.toHaveBeenCalled();
    expect(api.post).not.toHaveBeenCalled();
  });

  // VIO-FE-004
  it('JobDetailPage_DaDangNhapNhapLyDo_GuiBaoCaoDaTrim', async () => {
    vi.spyOn(window, 'prompt').mockReturnValue('  Lừa đảo  ');
    await renderPage(true);

    await clickReport();

    expect(api.post).toHaveBeenCalledWith(
      '/violation-reports',
      { targetType: 'JOB', targetId: 42, reason: 'Lừa đảo' },
      expect.anything()
    );
    expect(toast.success).toHaveBeenCalledWith(expect.stringContaining('Đã gửi báo cáo'));
  });

  // VIO-FE-005
  it.each([null, '', '   '])('JobDetailPage_HuyHoacLyDoRong_KhongGoiApi (%j)', async (answer) => {
    vi.spyOn(window, 'prompt').mockReturnValue(answer as string | null);
    await renderPage(true);

    await clickReport();

    expect(window.prompt).toHaveBeenCalled();
    expect(api.post).not.toHaveBeenCalled();
  });
});
