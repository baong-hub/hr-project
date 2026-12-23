import { describe, it, expect, afterEach, vi, type Mock } from 'vitest';
import { interviewsService, type CreateInterviewEvaluationPayload } from './interviews.service';
import api from './api.service';

vi.mock('./api.service', () => ({
  default: {
    get: vi.fn(),
    post: vi.fn(),
    put: vi.fn(),
    delete: vi.fn(),
    patch: vi.fn(),
  },
}));

const ok = { data: { success: true, data: null } };

describe('interviewsService', () => {
  afterEach(() => {
    vi.clearAllMocks();
  });

  // INT-FE-001
  it('getInterviews_CoStatus_DoiSangFilterStatus', async () => {
    (api.get as Mock).mockResolvedValue(ok);

    await interviewsService.getInterviews({ status: 'INTERVIEW_SCHEDULED', page: 2, search: 'dev' });

    expect(api.get).toHaveBeenCalledWith('/interviews', {
      params: { page: 2, search: 'dev', 'filter[status]': 'INTERVIEW_SCHEDULED' },
    });
    const params = (api.get as Mock).mock.calls[0][1].params;
    expect(params).not.toHaveProperty('status');
  });

  // INT-FE-002
  it('getInterviews_KhongThamSo_KhongCoFilterStatus', async () => {
    (api.get as Mock).mockResolvedValue(ok);

    await interviewsService.getInterviews();

    const params = (api.get as Mock).mock.calls[0][1].params;
    expect(params).not.toHaveProperty('filter[status]');
    expect(params).toEqual({});
  });

  // INT-FE-003
  it('getInterviewById_GoiDungDuongDan', async () => {
    (api.get as Mock).mockResolvedValue(ok);

    await interviewsService.getInterviewById(5);

    expect(api.get).toHaveBeenCalledWith('/interviews/5');
  });

  // INT-FE-004
  it('createInterview_DuTruong_GuiKemAlias', async () => {
    (api.post as Mock).mockResolvedValue(ok);

    await interviewsService.createInterview({
      applicationId: 7,
      startTime: '2026-12-30T02:00:00.000Z',
      endTime: '2026-12-30T03:00:00.000Z',
      interviewType: 'OFFLINE',
      locationOrLink: 'Tầng 5',
      notes: 'Mang CV',
    });

    expect(api.post).toHaveBeenCalledWith('/interviews', {
      applicationId: 7,
      startTime: '2026-12-30T02:00:00.000Z',
      endTime: '2026-12-30T03:00:00.000Z',
      interviewType: 'OFFLINE',
      locationOrLink: 'Tầng 5',
      notes: 'Mang CV',
      scheduledAt: '2026-12-30T02:00:00.000Z',
      location: 'Tầng 5',
      meetingLink: undefined,
    });
  });

  // INT-FE-005
  it('createInterview_ChiScheduledAtVaMeetingLink_SuyRaMacDinh', async () => {
    (api.post as Mock).mockResolvedValue(ok);

    await interviewsService.createInterview({
      applicationId: 7,
      scheduledAt: '2026-12-30T02:00:00.000Z',
      meetingLink: 'https://meet.google.com/abc',
    });

    const body = (api.post as Mock).mock.calls[0][1];
    expect(body.startTime).toBe('2026-12-30T02:00:00.000Z');
    expect(body.endTime).toBe('2026-12-30T03:00:00.000Z');
    expect(body.interviewType).toBe('ONLINE');
    expect(body.locationOrLink).toBe('https://meet.google.com/abc');
  });

  // INT-FE-006
  it('createInterview_ChiLocation_LaOffline', async () => {
    (api.post as Mock).mockResolvedValue(ok);

    await interviewsService.createInterview({
      applicationId: 7,
      scheduledAt: '2026-12-30T02:00:00.000Z',
      location: 'Tầng 5',
    });

    const body = (api.post as Mock).mock.calls[0][1];
    expect(body.interviewType).toBe('OFFLINE');
    expect(body.locationOrLink).toBe('Tầng 5');
  });

  // INT-FE-007
  it('updateStatus_GuiStatusVaReason', async () => {
    (api.patch as Mock).mockResolvedValue(ok);

    await interviewsService.updateStatus(3, 'CANCELLED', 'x');

    expect(api.patch).toHaveBeenCalledWith('/interviews/3/status', { status: 'CANCELLED', reason: 'x' });
  });

  // INT-FE-008
  it('respondInterview_GuiAcceptVaReason', async () => {
    (api.patch as Mock).mockResolvedValue(ok);

    await interviewsService.respondInterview(3, false, 'Bận');

    expect(api.patch).toHaveBeenCalledWith('/interviews/3/respond', { accept: false, reason: 'Bận' });
  });

  // INT-FE-009
  it('cancelInterview_GoiPatchCancel', async () => {
    (api.patch as Mock).mockResolvedValue(ok);

    await interviewsService.cancelInterview(3);

    expect(api.patch).toHaveBeenCalledWith('/interviews/3/cancel');
  });

  // INT-FE-010
  it('getEvaluations_GoiDungDuongDan', async () => {
    (api.get as Mock).mockResolvedValue(ok);

    await interviewsService.getEvaluations(3);

    expect(api.get).toHaveBeenCalledWith('/interviews/3/evaluations');
  });

  // INT-FE-011
  it('submitEvaluation_GuiNguyenPayload', async () => {
    (api.post as Mock).mockResolvedValue(ok);
    const payload: CreateInterviewEvaluationPayload = {
      technicalScore: 8, communicationScore: 9, problemSolvingScore: 7,
      experienceScore: 8, cultureFitScore: 9, salaryExpectationScore: 7,
      result: 'PASS', comments: 'Tốt',
    };

    await interviewsService.submitEvaluation(3, payload);

    expect(api.post).toHaveBeenCalledWith('/interviews/3/evaluations', payload);
    expect((api.post as Mock).mock.calls[0][1]).toBe(payload);
  });

  // INT-FE-012
  it('getCalendarSync_GoiDungDuongDan', async () => {
    (api.get as Mock).mockResolvedValue(ok);

    await interviewsService.getCalendarSync(3);

    expect(api.get).toHaveBeenCalledWith('/interviews/3/calendar-sync');
  });

  // INT-FE-013
  it('moiMethod_ApiLoi403_DayLoiLenCaller', async () => {
    const error = { response: { status: 403 } };
    (api.get as Mock).mockRejectedValue(error);
    (api.post as Mock).mockRejectedValue(error);
    (api.patch as Mock).mockRejectedValue(error);

    const calls: Array<() => Promise<unknown>> = [
      () => interviewsService.getInterviews(),
      () => interviewsService.getInterviewById(1),
      () => interviewsService.createInterview({ applicationId: 1, scheduledAt: '2026-12-30T02:00:00.000Z' }),
      () => interviewsService.updateStatus(1, 'COMPLETED'),
      () => interviewsService.respondInterview(1, true),
      () => interviewsService.cancelInterview(1),
      () => interviewsService.getEvaluations(1),
      () => interviewsService.submitEvaluation(1, {
        technicalScore: 1, communicationScore: 1, problemSolvingScore: 1,
        experienceScore: 1, cultureFitScore: 1, salaryExpectationScore: 1, result: 'FAIL',
      }),
      () => interviewsService.getCalendarSync(1),
    ];

    for (const call of calls) {
      await expect(call()).rejects.toBe(error);
    }
  });
});
