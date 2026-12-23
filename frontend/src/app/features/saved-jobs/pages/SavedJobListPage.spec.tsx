import { describe, it, expect, beforeEach, afterEach, vi, type Mock } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { SavedJobListPage } from './SavedJobListPage';
import { savedJobService } from '../../../core/services/saved-job.service';
import { authService } from '../../../core/services/auth.service';

vi.mock('react-i18next', async (importOriginal) => ({
  ...(await importOriginal<typeof import('react-i18next')>()),
  useTranslation: () => ({
    t: (key: string, def?: unknown) =>
      typeof def === 'string' ? def : ((def as { defaultValue?: string } | undefined)?.defaultValue ?? key),
  }),
}));
vi.mock('../../../core/services/saved-job.service', () => ({
  savedJobService: { getSavedJobs: vi.fn(), toggleSave: vi.fn() },
}));
vi.mock('../../../core/services/auth.service', () => ({
  authService: { getUser: vi.fn() },
}));

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const item = (jobId: number, title: string, jobStatus: string) => ({
  jobId, title, companyName: 'Công ty A', companyLogoUrl: null, salaryFrom: 10000000, salaryTo: 20000000, city: 'Hà Nội',
  expiredAt: '2026-12-31', jobStatus, savedAt: '2026-12-01T10:00:00',
});

describe('SavedJobListPage', () => {
  let container: HTMLDivElement;
  let root: Root;

  const renderPage = async (items: ReturnType<typeof item>[]) => {
    (savedJobService.getSavedJobs as Mock).mockResolvedValue({
      data: { success: true, data: { items, meta: { page: 1, pageSize: 100, total: items.length } } },
    });
    await act(async () => {
      root.render(<MemoryRouter><SavedJobListPage /></MemoryRouter>);
    });
  };

  const card = (title: string) =>
    Array.from(container.querySelectorAll('h3')).find((h) => h.textContent?.includes(title))!
      .closest('[class*="jobCard"]') as HTMLElement;

  beforeEach(() => {
    (authService.getUser as Mock).mockReturnValue({ id: 1, role: 'CANDIDATE', roles: ['Ứng viên'] });
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.clearAllMocks();
  });

  it('jobStatusEXPIREDHoacCLOSED_HienBadgeVaVoHieuNutUngTuyen', async () => {
    await renderPage([item(1, 'Tin hết hạn', 'EXPIRED'), item(2, 'Tin đã đóng', 'CLOSED'), item(3, 'Tin đang tuyển', 'PUBLISHED')]);

    const applyBtn = (c: HTMLElement) =>
      Array.from(c.querySelectorAll('button')).find((b) => b.textContent?.includes('Ứng tuyển ngay')) as HTMLButtonElement;

    expect(card('Tin hết hạn').textContent).toContain('Hết hạn');
    expect(applyBtn(card('Tin hết hạn')).disabled).toBe(true);
    expect(card('Tin đã đóng').textContent).toContain('Đã đóng tin');
    expect(applyBtn(card('Tin đã đóng')).disabled).toBe(true);
    expect(applyBtn(card('Tin đang tuyển')).disabled).toBe(false);
  });

  it('bamBoLuu_GoiToggleSaveVaXoaKhoiDanhSach', async () => {
    (savedJobService.toggleSave as Mock).mockResolvedValue({ data: { success: true, data: { jobId: 1, isSaved: false } } });
    await renderPage([item(1, 'Tin A', 'PUBLISHED'), item(2, 'Tin B', 'PUBLISHED')]);

    const unsave = card('Tin A').querySelector('button[title="Hủy lưu việc làm"]') as HTMLButtonElement;
    await act(async () => {
      unsave.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    });

    expect(savedJobService.toggleSave).toHaveBeenCalledWith(1);
    const titles = Array.from(container.querySelectorAll('h3')).map((h) => h.textContent);
    expect(titles).not.toContain('Tin A');
    expect(titles).toContain('Tin B');
  });
});
