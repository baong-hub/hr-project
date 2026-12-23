import { describe, it, expect, beforeEach, afterEach, vi, type Mock } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { InterviewsPage } from './InterviewsPage';
import { interviewsService } from '../../../core/services/interviews.service';
import { authService } from '../../../core/services/auth.service';

vi.mock('react-i18next', async (importOriginal) => ({
  ...(await importOriginal<typeof import('react-i18next')>()),
  useTranslation: () => ({
    t: (key: string, def?: unknown) =>
      typeof def === 'string' ? def : ((def as { defaultValue?: string } | undefined)?.defaultValue ?? key),
  }),
}));

vi.mock('../../../core/services/interviews.service', () => ({
  interviewsService: {
    getInterviews: vi.fn(),
    updateStatus: vi.fn(),
    respondInterview: vi.fn(),
    getEvaluations: vi.fn(),
    submitEvaluation: vi.fn(),
    getCalendarSync: vi.fn(),
  },
}));

vi.mock('../../../core/services/auth.service', () => ({
  authService: { getUser: vi.fn() },
}));

vi.mock('../../../core/services/toast.service', () => ({
  toast: { success: vi.fn(), error: vi.fn(), info: vi.fn(), warning: vi.fn() },
}));

vi.mock('../../job-offers/components/JobOfferModal', () => ({ JobOfferModal: () => null }));

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const interview = (status: string) => ({
  id: 70,
  applicationId: 60,
  jobTitle: 'Senior Developer',
  candidateName: 'Lê Văn C',
  candidateEmail: 'c@example.com',
  companyName: 'Alpha Corp',
  employerName: 'HR Alpha',
  startTime: '2099-01-02T09:00:00',
  endTime: '2099-01-02T10:00:00',
  interviewType: 'ONLINE',
  locationOrLink: 'https://meet.google.com/abc',
  status,
});

describe('InterviewsPage', () => {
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
    vi.restoreAllMocks();
  });

  const renderAs = async (roles: string[], status: string) => {
    (authService.getUser as Mock).mockReturnValue({ roles });
    (interviewsService.getInterviews as Mock).mockResolvedValue({
      data: { success: true, data: { items: [interview(status)], meta: { total: 1 } } },
    });
    await act(async () => {
      root.render(<InterviewsPage />);
    });
  };

  const byTitle = (title: string) => container.querySelector<HTMLButtonElement>(`button[title="${title}"]`);

  // INT-FE-016 (phần hiển thị nút)
  it('InterviewsPage_UngVienLoiMoiDangCho_HienNutChapNhanVaTuChoi', async () => {
    await renderAs(['Ứng viên'], 'INTERVIEW_INVITATION');

    expect(byTitle('Xác nhận tham gia')).not.toBeNull();
    expect(byTitle('Từ chối lời mời')).not.toBeNull();
  });

  // INT-FE-016 (phần lý do) — BUG-INT-02: bấm Từ chối chỉ hỏi window.confirm, không yêu cầu nhập lý do
  it('InterviewsPage_UngVienTuChoi_YeuCauNhapLyDo', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    vi.spyOn(window, 'prompt').mockReturnValue('');
    await renderAs(['Ứng viên'], 'INTERVIEW_INVITATION');

    await act(async () => {
      byTitle('Từ chối lời mời')!.click();
    });

    // Không nhập lý do → không gửi yêu cầu từ chối
    expect(interviewsService.updateStatus).not.toHaveBeenCalled();
    expect(interviewsService.respondInterview).not.toHaveBeenCalled();
  });

  // INT-FE-017
  it('InterviewsPage_NtdLichDaHoanTat_KhongHienHuyCoHienDanhGia', async () => {
    await renderAs(['Nhà tuyển dụng'], 'INTERVIEW_COMPLETED');

    expect(container.textContent).toContain('Senior Developer');
    expect(byTitle('Hủy lịch hẹn')).toBeNull();
    expect(byTitle('Đánh giá kết quả phỏng vấn')).not.toBeNull();
  });
});
