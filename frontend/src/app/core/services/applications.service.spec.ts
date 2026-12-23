import { describe, it, expect, afterEach, vi, type Mock } from 'vitest';
import { applicationsService } from './applications.service';
import api from './api.service';
import { SubmitApplicationDto } from '../models/application.model';

// Mock api service of Axios
vi.mock('./api.service', () => ({
  default: {
    get: vi.fn(),
    post: vi.fn(),
    patch: vi.fn(),
  }
}));

describe('applicationsService Unit Tests', () => {
  afterEach(() => {
    vi.clearAllMocks();
  });

  describe('getApplications', () => {
    it('getApplications_WhenCalledWithParams_ShouldCallApiGetWithParams', async () => {
      // Arrange
      const mockParams = { page: 1, pageSize: 10, jobId: 5 };
      const mockResponse = { data: { success: true, data: { items: [], meta: {} } } };
      (api.get as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await applicationsService.getApplications(mockParams);

      // Assert
      expect(api.get).toHaveBeenCalledWith('/applications', { params: mockParams });
      expect(result).toEqual(mockResponse);
    });
  });

  describe('getApplicationById', () => {
    it('getApplicationById_WhenValidId_ShouldCallApiGetWithId', async () => {
      // Arrange
      const appId = 42;
      const mockResponse = { data: { success: true, data: { id: appId } } };
      (api.get as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await applicationsService.getApplicationById(appId);

      // Assert
      expect(api.get).toHaveBeenCalledWith(`/applications/${appId}`);
      expect(result).toEqual(mockResponse);
    });
  });

  describe('submitApplication', () => {
    it('submitApplication_WhenValidPayload_ShouldCallApiPostWithPayload', async () => {
      // Arrange
      const payload: SubmitApplicationDto = {
        jobId: 10,
        candidateCvId: 100,
        coverLetter: 'I am highly interested in this role.'
      };
      const mockResponse = { data: { success: true, data: { id: 1 } } };
      (api.post as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await applicationsService.submitApplication(payload);

      // Assert
      expect(api.post).toHaveBeenCalledWith('/applications', payload);
      expect(result).toEqual(mockResponse);
    });
  });

  describe('changeStatus', () => {
    it('changeStatus_WhenCalled_ShouldCallApiPatchWithStatus', async () => {
      // Arrange
      const appId = 12;
      const newStatus = 'SCREENING';
      const mockResponse = { data: { success: true, data: true } };
      (api.patch as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await applicationsService.changeStatus(appId, newStatus);

      // Assert
      expect(api.patch).toHaveBeenCalledWith(`/applications/${appId}/status`, { status: newStatus });
      expect(result).toEqual(mockResponse);
    });
  });

  describe('submitApplication (lỗi)', () => {
    it('submitApplication_WhenApiReturns409_ShouldRejectWithError', async () => {
      const error = {
        response: { status: 409, data: { success: false, error: { code: 'APPLICATION_ALREADY_SUBMITTED' } } },
      };
      (api.post as Mock).mockRejectedValue(error);

      await expect(applicationsService.submitApplication({ jobId: 1, candidateCvId: 2 } as SubmitApplicationDto))
        .rejects.toMatchObject({ response: { data: { error: { code: 'APPLICATION_ALREADY_SUBMITTED' } } } });
    });
  });

  describe('updateStatus', () => {
    it('updateStatus_WhenCalled_ShouldCallApiPatchWithStatus', async () => {
      const mockResponse = { data: { success: true, data: true } };
      (api.patch as Mock).mockResolvedValue(mockResponse);

      const result = await applicationsService.updateStatus(5, 'INTERVIEW');

      expect(api.patch).toHaveBeenCalledWith('/applications/5/status', { status: 'INTERVIEW' });
      expect(result).toEqual(mockResponse);
    });
  });

  describe('updateApplicationStatus', () => {
    it('updateApplicationStatus_WhenStringOrObject_ShouldSendStatusBody', async () => {
      (api.patch as Mock).mockResolvedValue({ data: { success: true, data: true } });

      await applicationsService.updateApplicationStatus(5, 'HIRED');
      const body = { status: 'OFFER' };
      await applicationsService.updateApplicationStatus(5, body);

      expect(api.patch).toHaveBeenNthCalledWith(1, '/applications/5/status', { status: 'HIRED' });
      expect(api.patch).toHaveBeenNthCalledWith(2, '/applications/5/status', body);
      expect((api.patch as Mock).mock.calls[1][1]).toBe(body);
    });
  });

  describe('evaluateAi', () => {
    it('evaluateAi_WhenCalled_ShouldPostToEvaluateAi', async () => {
      const mockResponse = { data: { success: true, data: { id: 5 } } };
      (api.post as Mock).mockResolvedValue(mockResponse);

      const result = await applicationsService.evaluateAi(5);

      expect(api.post).toHaveBeenCalledWith('/applications/5/evaluate-ai');
      expect(result).toEqual(mockResponse);
    });
  });

  describe('withdraw', () => {
    it('withdraw_WhenCalledWithOrWithoutReason_ShouldPostReason', async () => {
      (api.post as Mock).mockResolvedValue({ data: { success: true, data: true } });

      await applicationsService.withdraw(5, 'Đã nhận việc khác');
      await applicationsService.withdraw(5);

      expect(api.post).toHaveBeenNthCalledWith(1, '/applications/5/withdraw', { reason: 'Đã nhận việc khác' });
      expect(api.post).toHaveBeenNthCalledWith(2, '/applications/5/withdraw', { reason: undefined });
    });
  });
});
