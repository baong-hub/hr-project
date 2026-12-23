import { describe, it, expect, beforeEach, afterEach, vi, type Mock } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { CandidateAssessmentPage } from './CandidateAssessmentPage';
import { technicalTestService } from '../../../core/services/technical-test.service';
import { toast } from '../../../core/services/toast.service';

vi.mock('../../../core/services/technical-test.service', () => ({
  technicalTestService: {
    getTestForCandidate: vi.fn(),
    getTestResult: vi.fn(),
    startTest: vi.fn(),
    submitTest: vi.fn(),
  },
}));

vi.mock('../../../core/services/toast.service', () => ({
  toast: { success: vi.fn(), error: vi.fn(), info: vi.fn(), warning: vi.fn() },
}));

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const SERVER_NOW = new Date('2026-06-01T10:00:00Z');

const question = (id: number) => ({
  id,
  question: `Câu hỏi ${id}?`,
  options: ['Opt0', 'Opt1', 'Opt2', 'Opt3'],
  category: 'TECHNICAL',
  difficulty: 'Medium',
});

const testView = (overrides: Record<string, unknown> = {}) => ({
  testId: 900,
  applicationId: 1,
  jobTitle: 'Backend Dev',
  companyName: 'Alpha Corp',
  title: 'Bài test Backend',
  testType: 'TECHNICAL',
  durationMinutes: 30,
  passingScore: 70,
  totalQuestions: 3,
  status: 'PENDING',
  startTime: null,
  serverCurrentTime: SERVER_NOW.toISOString(),
  questions: [question(1), question(2), question(3)],
  ...overrides,
});

const submitResult = {
  testId: 900, applicationId: 1, title: 'Bài test Backend', score: 67, totalQuestions: 3, correctCount: 2,
  passingScore: 70, isPassed: false, status: 'FAILED', applicationStatus: 'SCREENING', message: '', submittedAt: '',
};

describe('CandidateAssessmentPage', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    (technicalTestService.getTestResult as Mock).mockResolvedValue({ data: null });
    (technicalTestService.submitTest as Mock).mockResolvedValue({ data: submitResult });
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.clearAllMocks();
    vi.useRealTimers();
  });

  const renderPage = async () => {
    await act(async () => {
      root.render(
        <MemoryRouter initialEntries={['/candidate/assessment/900']}>
          <Routes>
            <Route path="/candidate/assessment/:testId" element={<CandidateAssessmentPage />} />
          </Routes>
        </MemoryRouter>,
      );
    });
  };

  const buttonByText = (text: string) =>
    Array.from(container.querySelectorAll('button')).find((b) => b.textContent?.includes(text));

  const click = async (el: Element | undefined | null) => {
    expect(el).toBeTruthy();
    await act(async () => {
      (el as HTMLElement).click();
    });
  };

  // TEST-FE-014
  it('loadTest_BaiDaCoKetQua_GoiGetTestResultVaHienKetQua', async () => {
    (technicalTestService.getTestForCandidate as Mock).mockResolvedValue({ data: testView({ status: 'PASSED' }) });
    (technicalTestService.getTestResult as Mock).mockResolvedValue({
      data: { testId: 900, score: 90, passingScore: 70, totalQuestions: 3, correctAnswersCount: 3, questionReviews: [] },
    });

    await renderPage();

    expect(technicalTestService.getTestResult).toHaveBeenCalledWith(900);
    expect(container.textContent).toContain('90%');
    expect(container.textContent).toContain('ĐẠT CHUẨN (PASSED)');
    expect(buttonByText('Bắt Đầu Làm Bài Kiểm Tra')).toBeUndefined();
  });

  // TEST-FE-015
  it('initTimer_DongHoTinhTheoGioServerKhongTheoGioClient', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    // Đồng hồ client chạy nhanh hơn server 2 phút
    vi.setSystemTime(new Date(SERVER_NOW.getTime() + 2 * 60_000));
    (technicalTestService.getTestForCandidate as Mock).mockResolvedValue({
      data: testView({
        status: 'IN_PROGRESS',
        startTime: new Date(SERVER_NOW.getTime() - 10 * 60_000).toISOString(),
        serverCurrentTime: SERVER_NOW.toISOString(),
      }),
    });

    await renderPage();

    expect(container.textContent).toContain('20:00');
  });

  // TEST-FE-016
  it('performSubmit_CauChuaTraLoiGuiMotAm1', async () => {
    (technicalTestService.getTestForCandidate as Mock).mockResolvedValue({
      data: testView({ status: 'IN_PROGRESS', startTime: SERVER_NOW.toISOString() }),
    });
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(SERVER_NOW);
    await renderPage();

    // Câu 1 chọn phương án 1, câu 2 chọn phương án 3, câu 3 bỏ trống
    const option = (text: string) =>
      Array.from(container.querySelectorAll('div')).find((d) => d.children.length === 0 && d.textContent === text);
    await click(option('Opt1'));
    await click(buttonByText('Câu tiếp theo'));
    await click(option('Opt3'));
    await click(buttonByText('Nộp bài kiểm tra'));
    await click(buttonByText('Đồng ý nộp bài'));

    expect(technicalTestService.submitTest).toHaveBeenCalledTimes(1);
    expect(technicalTestService.submitTest).toHaveBeenCalledWith(900, [
      { questionId: 1, selectedOptionIndex: 1 },
      { questionId: 2, selectedOptionIndex: 3 },
      { questionId: 3, selectedOptionIndex: -1 },
    ]);
  });

  // TEST-FE-017
  it('demNguoc_HetGio_TuNopBaiMotLanVaCanhBao', async () => {
    vi.useFakeTimers({ toFake: ['Date', 'setInterval', 'clearInterval'] });
    vi.setSystemTime(SERVER_NOW);
    // Còn đúng 1 giây
    (technicalTestService.getTestForCandidate as Mock).mockResolvedValue({
      data: testView({
        status: 'IN_PROGRESS',
        durationMinutes: 1,
        startTime: new Date(SERVER_NOW.getTime() - 59_000).toISOString(),
      }),
    });
    await renderPage();
    expect(container.textContent).toContain('00:01');

    await act(async () => {
      vi.advanceTimersByTime(1000);
    });
    await act(async () => {
      vi.advanceTimersByTime(5000);
    });

    expect(technicalTestService.submitTest).toHaveBeenCalledTimes(1);
    expect(toast.warning).toHaveBeenCalledWith(expect.stringContaining('Hết thời gian'));
  });

  // TEST-FE-018
  it('loadTest_Loi404_HienKhongTimThayVaNutVeDanhSach', async () => {
    (technicalTestService.getTestForCandidate as Mock).mockRejectedValue(new Error('Không tìm thấy bài kiểm tra.'));

    await renderPage();

    expect(toast.error).toHaveBeenCalledWith('Không tìm thấy bài kiểm tra.');
    expect(container.textContent).toContain('Không tìm thấy bài kiểm tra');
    expect(buttonByText('Về danh sách ứng tuyển')).toBeTruthy();
  });
});
