import { describe, it, expect, afterEach, vi, type Mock } from 'vitest';
import { aiService } from './ai.service';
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

describe('aiService (INTG)', () => {
  afterEach(() => {
    vi.clearAllMocks();
  });

  // INTG-FE-001
  it('analyzeJobFit gọi đúng endpoint', async () => {
    (api.post as Mock).mockResolvedValue({ data: { success: true } });

    await aiService.analyzeJobFit(5);
    await aiService.analyzeJobFit(5, 9);

    expect(api.post).toHaveBeenNthCalledWith(1, '/ai/analyze-job-fit', { jobId: 5, candidateId: undefined });
    expect(api.post).toHaveBeenNthCalledWith(2, '/ai/analyze-job-fit', { jobId: 5, candidateId: 9 });
  });

  // INTG-FE-002
  it('generateJd gửi title và keywords', async () => {
    (api.post as Mock).mockResolvedValue({ data: { success: true } });
    const data = { title: 'Kỹ sư .NET', keywords: 'C#' };

    await aiService.generateJd(data);

    expect(api.post).toHaveBeenCalledWith('/ai/generate-jd', data);
  });

  // INTG-FE-003
  it('chat gửi message và jobId', async () => {
    (api.post as Mock).mockResolvedValue({ data: { success: true } });
    const data = { message: 'Làm sao viết CV?', jobId: 5 };

    await aiService.chat(data);

    expect(api.post).toHaveBeenCalledWith('/ai/chat', data);
  });

  // INTG-FE-004
  it('generateInterviewQuestions gửi jobId và candidateId', async () => {
    (api.post as Mock).mockResolvedValue({ data: { success: true } });

    await aiService.generateInterviewQuestions(5, 9);

    expect(api.post).toHaveBeenCalledWith('/ai/generate-interview-questions', { jobId: 5, candidateId: 9 });
  });

  // INTG-FE-005
  it('getRecommendedJobs mặc định limit 6', async () => {
    (api.get as Mock).mockResolvedValue({ data: { success: true, data: [] } });

    await aiService.getRecommendedJobs();
    await aiService.getRecommendedJobs(3);

    expect(api.get).toHaveBeenNthCalledWith(1, '/ai/recommended-jobs', { params: { limit: 6 } });
    expect(api.get).toHaveBeenNthCalledWith(2, '/ai/recommended-jobs', { params: { limit: 3 } });
  });

  // INTG-FE-006
  it('rankCandidates gửi jobId', async () => {
    (api.post as Mock).mockResolvedValue({ data: { success: true } });

    await aiService.rankCandidates(5);

    expect(api.post).toHaveBeenCalledWith('/ai/rank-candidates', { jobId: 5 });
  });
});
