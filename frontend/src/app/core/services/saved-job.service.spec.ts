import { describe, it, expect, afterEach, vi, type Mock } from 'vitest';
import { savedJobService } from './saved-job.service';
import api from './api.service';

vi.mock('./api.service', () => ({
  default: {
    get: vi.fn(),
    post: vi.fn(),
    put: vi.fn(),
    delete: vi.fn(),
    patch: vi.fn(),
  }
}));

describe('savedJobService Unit Tests', () => {
  afterEach(() => {
    vi.clearAllMocks();
  });

  describe('toggleSave', () => {
    it('toggleSave_WhenCalled_ShouldCallApiPost', async () => {
      // Arrange
      const mockJobId = 12;
      const mockResponse = { data: { success: true, data: { jobId: mockJobId, isSaved: true } } };
      (api.post as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await savedJobService.toggleSave(mockJobId);

      // Assert
      expect(api.post).toHaveBeenCalledWith(`/jobs/${mockJobId}/save`);
      expect(result).toEqual(mockResponse);
    });
  });

  describe('getSavedJobs', () => {
    it('getSavedJobs_WhenCalled_ShouldCallApiGetWithParams', async () => {
      // Arrange
      const mockParams = { page: 2, pageSize: 20 };
      const mockResponse = { data: { success: true, data: { items: [], meta: { page: 2, pageSize: 20, total: 0, totalPages: 0 } } } };
      (api.get as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await savedJobService.getSavedJobs(mockParams);

      // Assert
      expect(api.get).toHaveBeenCalledWith('/jobs/saved', { params: mockParams });
      expect(result).toEqual(mockResponse);
    });
  });

  describe('bổ sung', () => {
    it('getSavedJobs_KhongTruyenThamSo_GoiApiParamsUndefined', async () => {
      (api.get as Mock).mockResolvedValue({ data: { success: true } });

      await savedJobService.getSavedJobs();

      expect(api.get).toHaveBeenCalledWith('/jobs/saved', { params: undefined });
    });

    it('toggleSave_ApiLoi_NemLoiChoNoiGoi', async () => {
      const error = new Error('403');
      (api.post as Mock).mockRejectedValue(error);

      await expect(savedJobService.toggleSave(5)).rejects.toBe(error);
    });
  });
});
