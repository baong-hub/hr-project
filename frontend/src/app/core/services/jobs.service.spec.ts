import { describe, it, expect, afterEach, vi, type Mock } from 'vitest';
import { jobsService } from './jobs.service';
import api from './api.service';
import type { CreateJobDto } from '../models/job.model';

// Mock api service of Axios
vi.mock('./api.service', () => ({
  default: {
    get: vi.fn(),
    post: vi.fn(),
    put: vi.fn(),
    delete: vi.fn(),
    patch: vi.fn(),
  }
}));

describe('jobsService Unit Tests', () => {
  afterEach(() => {
    vi.clearAllMocks();
  });

  describe('getJobs', () => {
    it('getJobs_WhenCalled_ShouldCallApiGetWithParams', async () => {
      // Arrange
      const mockParams = { city: 'Hà Nội', search: '.NET' };
      const mockResponse = { data: { success: true, data: { items: [], meta: { total: 0 } } } };
      (api.get as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await jobsService.getJobs(mockParams);

      // Assert
      expect(api.get).toHaveBeenCalledWith('/jobs', { params: mockParams });
      expect(result).toEqual(mockResponse);
    });
  });

  describe('createJob', () => {
    it('createJob_WhenValidDto_ShouldCallApiPostWithPayload', async () => {
      // Arrange
      const mockCreateDto: CreateJobDto = {
        title: 'React Senior Developer',
        description: 'React description text with at least 50 characters to pass validation.',
        requirements: 'React requirements text with at least 50 characters to pass validation.',
        city: 'Hà Nội',
        expiredAt: '2026-09-30'
      };
      const mockResponse = { data: { success: true, data: { id: 10 } } };
      (api.post as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await jobsService.createJob(mockCreateDto);

      // Assert
      expect(api.post).toHaveBeenCalledWith('/jobs', mockCreateDto);
      expect(result).toEqual(mockResponse);
    });
  });

  describe('updateJobStatus', () => {
    it('updateJobStatus_WhenCalled_ShouldCallApiPatchWithPayload', async () => {
      // Arrange
      const jobId = 100;
      const statusPayload = { status: 'PUBLISHED' as const };
      const mockResponse = { data: { success: true } };
      (api.patch as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await jobsService.updateJobStatus(jobId, statusPayload);

      // Assert
      expect(api.patch).toHaveBeenCalledWith(`/jobs/${jobId}/status`, { id: jobId, ...statusPayload });
      expect(result).toEqual(mockResponse);
    });
  });
// JOB-FE-002
  it('getJobById_WhenCalled_ShouldCallApiGetWithId', async () => {
    const mockResponse = { data: { success: true, data: { id: 5 } } };
    (api.get as Mock).mockResolvedValue(mockResponse);

    const result = await jobsService.getJobById(5);

    expect(api.get).toHaveBeenCalledWith('/jobs/5');
    expect(result).toEqual(mockResponse);
  });

  // JOB-FE-004
  it('updateJob_WhenCalled_ShouldCallApiPutWithIdInBody', async () => {
    const data: CreateJobDto = { title: 'Dev', description: 'Mô tả', requirements: 'Yêu cầu', city: 'Hà Nội', expiredAt: '2026-09-30' };
    const mockResponse = { data: { success: true, data: true } };
    (api.put as Mock).mockResolvedValue(mockResponse);

    const result = await jobsService.updateJob(5, data);

    expect(api.put).toHaveBeenCalledWith('/jobs/5', { id: 5, ...data });
    expect(result).toEqual(mockResponse);
  });

  // JOB-FE-005
  it('deleteJob_WhenCalled_ShouldCallApiDelete', async () => {
    const mockResponse = { data: { success: true, data: true } };
    (api.delete as Mock).mockResolvedValue(mockResponse);

    const result = await jobsService.deleteJob(5);

    expect(api.delete).toHaveBeenCalledWith('/jobs/5');
    expect(result).toEqual(mockResponse);
  });

  // JOB-FE-007
  it('trackJobView_WhenCalled_ShouldSkipToastHeaders', async () => {
    (api.post as Mock).mockResolvedValue({ data: { success: true, data: true } });

    await jobsService.trackJobView(5);

    expect(api.post).toHaveBeenCalledWith('/jobs/5/view', null, {
      headers: { 'X-Skip-Success-Toast': 'true', 'X-Skip-Error-Toast': 'true' },
    });
  });

  // JOB-FE-008
  it('promoteJob_WhenCalled_ShouldPostPackageAndNotes', async () => {
    const mockResponse = { data: { success: true, data: { jobId: 5 } } };
    (api.post as Mock).mockResolvedValue(mockResponse);

    const result = await jobsService.promoteJob(5, 'FEATURED_14_DAYS', 'Ghi chú');

    expect(api.post).toHaveBeenCalledWith('/jobs/5/promote', { packageType: 'FEATURED_14_DAYS', notes: 'Ghi chú' });
    expect(result).toEqual(mockResponse);
  });
});
