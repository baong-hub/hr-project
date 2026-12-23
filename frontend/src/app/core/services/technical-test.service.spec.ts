import { describe, it, expect, afterEach, vi, type Mock } from 'vitest';
import { technicalTestService } from './technical-test.service';
import api from './api.service';

vi.mock('./api.service', () => ({
  default: {
    get: vi.fn(),
    post: vi.fn(),
    put: vi.fn(),
    delete: vi.fn(),
    patch: vi.fn()
  }
}));

/** Phản hồi axios giả với body bọc { success, data } như API /technical-tests. */
const wrapped = (data: unknown) => ({ status: 200, data: { success: true, data } });

describe('technicalTestService', () => {
  afterEach(() => {
    vi.clearAllMocks();
  });

  // TEST-FE-001
  it('saveTemplate_GoiPostVaBocLopBoc', async () => {
    const payload = {
      jobId: 5,
      title: 'Đề Backend',
      description: 'Mô tả',
      testType: 'TECHNICAL',
      durationMinutes: 30,
      passingScore: 70,
      totalQuestions: 1,
      autoInviteOnApply: false,
      autoInviteOnScreening: true,
      questions: []
    };
    const template = { id: 1, jobId: 5, title: 'Đề Backend' };
    (api.post as Mock).mockResolvedValue(wrapped(template));

    const res = await technicalTestService.saveTemplate(payload);

    expect(api.post).toHaveBeenCalledWith('/technical-tests/template', payload);
    expect(res.data).toEqual(template);
    expect(res.status).toBe(200);
  });

  // TEST-FE-002
  it('getTemplateByJob_DataNull_TraNull', async () => {
    (api.get as Mock).mockResolvedValue(wrapped(null));

    const res = await technicalTestService.getTemplateByJob(5);

    expect(api.get).toHaveBeenCalledWith('/technical-tests/template/5');
    expect(res.data).toBeNull();
  });

  // TEST-FE-003
  it('generateAiQuestions_GoiPostTraMangCauHoi', async () => {
    const questions = [{ id: 1, question: 'Q1' }, { id: 2, question: 'Q2' }];
    (api.post as Mock).mockResolvedValue(wrapped(questions));
    const payload = { jobId: 5, testType: 'TECHNICAL', totalQuestions: 10 };

    const res = await technicalTestService.generateAiQuestions(payload);

    expect(api.post).toHaveBeenCalledWith('/technical-tests/generate-questions', payload);
    expect(res.data).toEqual(questions);
  });

  // TEST-FE-004
  it('inviteCandidate_GoiPostInvite', async () => {
    (api.post as Mock).mockResolvedValue(wrapped({ id: 900, status: 'PENDING' }));
    const payload = { applicationId: 1, durationMinutes: 45 };

    const res = await technicalTestService.inviteCandidate(payload);

    expect(api.post).toHaveBeenCalledWith('/technical-tests/invite', payload);
    expect(res.data).toEqual({ id: 900, status: 'PENDING' });
  });

  // TEST-FE-005
  it('getTestForCandidate_GoiGetTake', async () => {
    (api.get as Mock).mockResolvedValue(wrapped({ testId: 900, questions: [] }));

    const res = await technicalTestService.getTestForCandidate(900);

    expect(api.get).toHaveBeenCalledWith('/technical-tests/900/take');
    expect(res.data).toEqual({ testId: 900, questions: [] });
  });

  // TEST-FE-006
  it('startTest_GoiPostStartTraThoiGian', async () => {
    const started = {
      testId: 900,
      startTime: '2026-01-01T10:00:00',
      expiresAt: '2026-01-01T10:30:00',
      durationMinutes: 30,
      serverCurrentTime: '2026-01-01T10:00:01'
    };
    (api.post as Mock).mockResolvedValue(wrapped(started));

    const res = await technicalTestService.startTest(900);

    expect(api.post).toHaveBeenCalledWith('/technical-tests/900/start');
    expect(res.data.startTime).toBe(started.startTime);
    expect(res.data.expiresAt).toBe(started.expiresAt);
    expect(res.data.serverCurrentTime).toBe(started.serverCurrentTime);
  });

  // TEST-FE-007
  it('submitTest_GoiPostSubmitVoiAnswers', async () => {
    const answers = [{ questionId: 1, selectedOptionIndex: 2 }];
    (api.post as Mock).mockResolvedValue(wrapped({ testId: 900, isPassed: true }));

    const res = await technicalTestService.submitTest(900, answers);

    expect(api.post).toHaveBeenCalledWith('/technical-tests/900/submit', { answers });
    expect(res.data).toEqual({ testId: 900, isPassed: true });
  });

  // TEST-FE-008
  it('getTestResult_GoiGetResult', async () => {
    (api.get as Mock).mockResolvedValue(wrapped({ testId: 900, score: 80 }));

    const res = await technicalTestService.getTestResult(900);

    expect(api.get).toHaveBeenCalledWith('/technical-tests/900/result');
    expect(res.data).toEqual({ testId: 900, score: 80 });
  });

  // TEST-FE-009
  it('getTestsByJob_GoiGetByJobTraMang', async () => {
    (api.get as Mock).mockResolvedValue(wrapped([{ id: 1 }, { id: 2 }]));

    const res = await technicalTestService.getTestsByJob(5);

    expect(api.get).toHaveBeenCalledWith('/technical-tests/by-job/5');
    expect(res.data).toEqual([{ id: 1 }, { id: 2 }]);
  });

  // TEST-FE-010
  it('inviteCandidateTest_KhongBocLopBoc', async () => {
    const raw = wrapped({ id: 900 });
    (api.post as Mock).mockResolvedValue(raw);

    const res = await technicalTestService.inviteCandidateTest(1, 900);

    expect(api.post).toHaveBeenCalledWith('/technical-tests/invite', { applicationId: 1, testId: 900 });
    expect(res).toBe(raw);
    expect(res.data).toEqual({ success: true, data: { id: 900 } });
  });

  // TEST-FE-011
  it('getTestDetail_TraNguyenApiResponse', async () => {
    const raw = wrapped({ testId: 900 });
    (api.get as Mock).mockResolvedValue(raw);

    const res = await technicalTestService.getTestDetail(900);

    expect(api.get).toHaveBeenCalledWith('/technical-tests/900/result');
    expect(res).toBe(raw);
  });

  // TEST-FE-012
  it('unwrap_SuccessFalse_RejectVoiMessage', async () => {
    (api.get as Mock).mockResolvedValueOnce({ data: { success: false, data: null, error: { message: 'Lỗi X' } } });
    await expect(technicalTestService.getTestResult(900)).rejects.toThrow('Lỗi X');

    (api.get as Mock).mockResolvedValueOnce({ data: { success: false, data: null } });
    await expect(technicalTestService.getTestResult(900)).rejects.toThrow('Yêu cầu không thành công.');
  });

  // TEST-FE-013
  it('unwrap_BodyKhongCoSuccessData_TraNguyenResponse', async () => {
    const raw = { status: 200, data: { foo: 'bar' } };
    (api.get as Mock).mockResolvedValue(raw);

    const res = await technicalTestService.getTestsByJob(5);

    expect(res).toBe(raw);
    expect(res.data).toEqual({ foo: 'bar' });
  });
});
