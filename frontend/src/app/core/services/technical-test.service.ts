import type { AxiosResponse } from 'axios';
import api from './api.service';
import type { ApiResponse } from '../models/api.model';
import type {
  AssessmentTemplate,
  AssessmentQuestion,
  CandidateTestView,
  SubmitAnswerItem,
  SubmitTestResult,
  TestDetailResult,
  TechnicalTestSummary
} from '../models/technical-test.model';

// API /technical-tests trả về lớp bọc { success, data, error }; các trang đọc res.data là dữ liệu thật nên bóc lớp bọc tại đây
const unwrap = <T>(p: Promise<AxiosResponse<any>>): Promise<AxiosResponse<T>> =>
  p.then((res) => {
    const body = res.data;
    if (body && typeof body === 'object' && 'success' in body && 'data' in body) {
      if (body.success === false) throw new Error(body.error?.message || 'Yêu cầu không thành công.');
      return { ...res, data: body.data } as AxiosResponse<T>;
    }
    return res as AxiosResponse<T>;
  });

export const technicalTestService = {
  /** Lưu / Cập nhật đề thi cho Job */
  saveTemplate: (data: {
    jobId: number;
    title: string;
    description?: string;
    testType: string;
    durationMinutes: number;
    passingScore: number;
    totalQuestions: number;
    autoInviteOnApply: boolean;
    autoInviteOnScreening: boolean;
    questions: AssessmentQuestion[];
  }) => unwrap<AssessmentTemplate>(api.post('/technical-tests/template', data)),

  /** Lấy đề thi mẫu theo Job */
  getTemplateByJob: (jobId: number) =>
    unwrap<AssessmentTemplate | null>(api.get(`/technical-tests/template/${jobId}`)),

  /** AI sinh bộ câu hỏi trắc nghiệm đề thi theo JD */
  generateAiQuestions: (data: {
    jobId: number;
    testType: string;
    totalQuestions: number;
  }) => unwrap<AssessmentQuestion[]>(api.post('/technical-tests/generate-questions', data)),

  /** Mời ứng viên làm bài kiểm tra */
  inviteCandidate: (data: {
    applicationId: number;
    durationMinutes?: number;
    passingScore?: number;
  }) => unwrap<TechnicalTestSummary>(api.post('/technical-tests/invite', data)),

  /** Lấy đề thi bảo mật cho ứng viên làm bài */
  getTestForCandidate: (testId: number) =>
    unwrap<CandidateTestView>(api.get(`/technical-tests/${testId}/take`)),

  /** Bắt đầu làm bài thi (ghi nhận StartTime và lấy thời gian đếm ngược) */
  startTest: (testId: number) =>
    unwrap<{
      testId: number;
      startTime: string;
      expiresAt: string;
      durationMinutes: number;
      serverCurrentTime: string;
    }>(api.post(`/technical-tests/${testId}/start`)),

  /** Nộp bài thi trực tuyến và nhận kết quả chấm điểm tự động */
  submitTest: (testId: number, answers: SubmitAnswerItem[]) =>
    unwrap<SubmitTestResult>(api.post(`/technical-tests/${testId}/submit`, { answers })),

  /** Xem kết quả chi tiết bài thi */
  getTestResult: (testId: number) =>
    unwrap<TestDetailResult>(api.get(`/technical-tests/${testId}/result`)),

  /** Danh sách bài test của các ứng viên ứng tuyển vào 1 Job */
  getTestsByJob: (jobId: number) =>
    unwrap<TechnicalTestSummary[]>(api.get(`/technical-tests/by-job/${jobId}`)),

  inviteCandidateTest: (applicationId: number, testId?: number) =>
    api.post<ApiResponse<TechnicalTestSummary>>('/technical-tests/invite', { applicationId, testId }),

  getTestDetail: (testId: number) =>
    api.get<ApiResponse<TestDetailResult>>(`/technical-tests/${testId}/result`)
};
