import { describe, it, expect, afterEach, vi, type Mock } from 'vitest';
import { reportService } from './report.service';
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

describe('reportService Unit Tests', () => {
  afterEach(() => {
    vi.clearAllMocks();
  });

  describe('getEmployerSummary', () => {
    it('getEmployerSummary_WhenCalled_ShouldCallApiGetWithParams', async () => {
      // Arrange
      const mockParams = { from: '2026-08-01', to: '2026-08-31' };
      const mockResponse = { data: { success: true, data: { totalActiveJobs: 5, totalApplications: 20, totalViews: 100, averageApplyRate: 20.0 } } };
      (api.get as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await reportService.getEmployerSummary(mockParams);

      // Assert
      expect(api.get).toHaveBeenCalledWith('/reports/employer/summary', { params: mockParams });
      expect(result).toEqual(mockResponse);
    });
  });

  describe('getEmployerFunnel', () => {
    it('getEmployerFunnel_WhenCalled_ShouldCallApiGetWithParams', async () => {
      // Arrange
      const mockParams = { from: '2026-08-01', to: '2026-08-31' };
      const mockResponse = { data: { success: true, data: { stages: [] } } };
      (api.get as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await reportService.getEmployerFunnel(mockParams);

      // Assert
      expect(api.get).toHaveBeenCalledWith('/reports/employer/funnel', { params: mockParams });
      expect(result).toEqual(mockResponse);
    });
  });

  describe('getAdminSummary', () => {
    it('getAdminSummary_WhenCalled_ShouldCallApiGet', async () => {
      // Arrange
      const mockResponse = { data: { success: true, data: { totalCompanies: 10, totalCandidates: 100, totalJobs: 50, totalApplications: 200 } } };
      (api.get as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await reportService.getAdminSummary();

      // Assert
      expect(api.get).toHaveBeenCalledWith('/reports/admin/summary', { params: undefined });
      expect(result).toEqual(mockResponse);
    });

    it('getAdminSummary_WhenDateRangeGiven_ShouldPassQueryParams', async () => {
      // Arrange
      (api.get as Mock).mockResolvedValue({ data: { success: true } });
      const params = { from: '2026-01-01', to: '2026-01-31' };

      // Act
      await reportService.getAdminSummary(params);

      // Assert
      expect(api.get).toHaveBeenCalledWith('/reports/admin/summary', { params });
    });

    it('getAdminSummary_WhenRangeGiven_ShouldPassRange', async () => {
      (api.get as Mock).mockResolvedValue({ data: { success: true } });

      await reportService.getAdminSummary({ range: '7' });

      expect(api.get).toHaveBeenCalledWith('/reports/admin/summary', { params: { range: '7' } });
    });
  });

  describe('getEmployerSummary errors', () => {
    it('getEmployerSummary_WhenApiFails_ShouldReject', async () => {
      const error = Object.assign(new Error('Forbidden'), { response: { status: 403 } });
      (api.get as Mock).mockRejectedValue(error);

      await expect(reportService.getEmployerSummary()).rejects.toBe(error);
    });
  });
});
