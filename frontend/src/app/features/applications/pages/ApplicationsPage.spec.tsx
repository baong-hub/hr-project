import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { ApplicationsPage } from './ApplicationsPage';
import { applicationsService } from '../../../core/services/applications.service';
import { interviewsService } from '../../../core/services/interviews.service';
import { toast } from '../../../core/services/toast.service';

vi.mock('../../../core/services/applications.service', () => ({
  applicationsService: { getApplications: vi.fn(), updateApplicationStatus: vi.fn() },
}));
vi.mock('../../../core/services/jobs.service', () => ({
  jobsService: { getJobs: vi.fn().mockResolvedValue({ data: { success: true, data: { items: [] } } }) },
}));
vi.mock('../../../core/services/interviews.service', () => ({
  interviewsService: { createInterview: vi.fn() },
}));
vi.mock('../../../core/services/auth.service', () => ({
  authService: { getUser: () => ({ id: 20, role: 'EMPLOYER', roles: ['Nhà tuyển dụng'] }) },
}));
vi.mock('../../messages/services/messages.service', () => ({
  messagesService: { shortlistAndChat: vi.fn(), getOrCreateDirectConversation: vi.fn() },
}));
vi.mock('../../../core/services/toast.service', () => ({
  toast: { success: vi.fn(), error: vi.fn(), info: vi.fn(), warning: vi.fn() },
}));

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const shortlistedApp = {
  id: 60, candidateName: 'Lê Văn C', jobTitle: 'Senior Developer', status: 'SHORTLISTED',
  matchScore: 80, appliedAt: '2026-12-01T09:00:00', cvFileUrl: 'cv.pdf', cvTitle: 'CV',
};

const flush = () => act(async () => { await new Promise((r) => setTimeout(r, 0)); });

/** BUG-FLOW-04: lên lịch phỏng vấn chỉ gọi POST /interviews; backend tự chuyển đơn sang INTERVIEW. */
describe('ApplicationsPage – lên lịch phỏng vấn', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(async () => {
    vi.mocked(applicationsService.getApplications).mockResolvedValue({ data: { success: true, data: [shortlistedApp] } } as never);
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    act(() => {
      root.render(<MemoryRouter><ApplicationsPage /></MemoryRouter>);
    });
    await flush();
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.clearAllMocks();
  });

  const openAndSubmit = async () => {
    const btn = container.querySelector<HTMLButtonElement>('button[title="Lên lịch phỏng vấn"]');
    expect(btn).not.toBeNull();
    act(() => btn!.click());
    const form = container.querySelector('form');
    expect(form).not.toBeNull();
    await act(async () => {
      form!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    });
    await flush();
  };

  it('tạo lịch thành công: không PATCH trạng thái đơn lần hai', async () => {
    vi.mocked(interviewsService.createInterview).mockResolvedValue({ data: { success: true } } as never);

    await openAndSubmit();

    expect(interviewsService.createInterview).toHaveBeenCalledTimes(1);
    expect(vi.mocked(interviewsService.createInterview).mock.calls[0][0]).toMatchObject({ applicationId: 60 });
    expect(applicationsService.updateApplicationStatus).not.toHaveBeenCalled();
    expect(toast.success).toHaveBeenCalled();
    expect(toast.error).not.toHaveBeenCalled();
    // tải lại bảng để nhận trạng thái INTERVIEW do backend đặt
    expect(vi.mocked(applicationsService.getApplications).mock.calls.length).toBeGreaterThanOrEqual(2);
  });

  it('tạo lịch thất bại: báo lỗi và cũng không PATCH trạng thái đơn', async () => {
    vi.mocked(interviewsService.createInterview).mockRejectedValue(new Error('400'));
    const consoleError = vi.spyOn(console, 'error').mockImplementation(() => {});

    await openAndSubmit();

    expect(applicationsService.updateApplicationStatus).not.toHaveBeenCalled();
    expect(toast.error).toHaveBeenCalledWith('Lỗi khi lưu lịch phỏng vấn.');
    consoleError.mockRestore();
  });
});

/** Tệp CV không còn trên máy chủ (API trả cvFileMissing=true): không hiện link tải dẫn tới trang 404. */
describe('ApplicationsPage – tệp CV đã mất', () => {
  let container: HTMLDivElement;
  let root: Root;

  const render = async (apps: unknown[]) => {
    vi.mocked(applicationsService.getApplications).mockResolvedValue({ data: { success: true, data: apps } } as never);
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    act(() => {
      root.render(<MemoryRouter><ApplicationsPage /></MemoryRouter>);
    });
    await flush();
  };

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.clearAllMocks();
  });

  it('cvFileMissing=true: thay link tải bằng nút vô hiệu và báo tệp không còn', async () => {
    await render([{ ...shortlistedApp, cvFileUrl: '/uploads/cvs/mat.pdf', cvFileMissing: true }]);

    expect(container.querySelector('a[href="/uploads/cvs/mat.pdf"]')).toBeNull();
    const disabled = container.querySelector('[aria-disabled="true"][title="Tệp CV không còn trên máy chủ"]');
    expect(disabled).not.toBeNull();
  });

  it('tệp còn: vẫn có link tải CV', async () => {
    await render([{ ...shortlistedApp, cvFileUrl: '/uploads/cvs/con.pdf', cvFileMissing: false }]);

    expect(container.querySelector('a[href="/uploads/cvs/con.pdf"]')).not.toBeNull();
    expect(container.querySelector('[title="Tệp CV không còn trên máy chủ"]')).toBeNull();
  });
});
