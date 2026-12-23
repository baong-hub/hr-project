import { describe, it, expect, afterEach, vi, type Mock } from 'vitest';
import { cvsService } from './cvs.service';
import api from './api.service';
import type { UpdateProfileDto } from '../models/cv.model';

// Mock api service of Axios
vi.mock('./api.service', () => ({
  default: {
    get: vi.fn(),
    post: vi.fn(),
    put: vi.fn(),
    delete: vi.fn(),
    patch: vi.fn()
  }
}));

describe('cvsService Unit Tests', () => {
  afterEach(() => {
    vi.clearAllMocks();
  });

  describe('updateProfile', () => {
    it('updateProfile_WhenCalled_ShouldCallApiPutWithPayload', async () => {
      // Arrange
      const mockUpdateDto: UpdateProfileDto = {
        skills: 'C#, SQL, React',
        experienceSummary: '5 years of developer experience',
        visibilityStatus: 'PUBLIC'
      };
      const mockResponse = { data: { succeeded: true, data: true } };
      (api.put as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await cvsService.updateProfile(mockUpdateDto);

      // Assert
      expect(api.put).toHaveBeenCalledWith('/candidates/profile', mockUpdateDto);
      expect(result).toEqual(mockResponse.data);
    });
  });

  describe('uploadCv', () => {
    it('uploadCv_WhenCalled_ShouldSendFormDataToApiPost', async () => {
      // Arrange
      const cvTitle = 'My Tech CV';
      const mockFile = new File(['dummy content'], 'cv.pdf', { type: 'application/pdf' });
      const mockResponse = { data: { succeeded: true, data: { id: 1, cvTitle } } };
      (api.post as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await cvsService.uploadCv(cvTitle, mockFile);

      // Assert
      expect(api.post).toHaveBeenCalledWith(
        '/candidates/cvs', 
        expect.any(FormData), 
        expect.objectContaining({
          headers: {
            'Content-Type': 'multipart/form-data'
          }
        })
      );
      expect(result).toEqual(mockResponse.data);
    });
  });

  describe('getCvs', () => {
    it('getCvs_WhenCalled_ShouldCallApiGet', async () => {
      // Arrange
      const mockResponse = { data: { succeeded: true, data: [] } };
      (api.get as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await cvsService.getCvs();

      // Assert
      expect(api.get).toHaveBeenCalledWith('/candidates/cvs');
      expect(result).toEqual(mockResponse.data);
    });
  });

  describe('setDefaultCv', () => {
    it('setDefaultCv_WhenCalled_ShouldCallApiPatchWithId', async () => {
      // Arrange
      const cvId = 12;
      const mockResponse = { data: { succeeded: true, data: true } };
      (api.patch as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await cvsService.setDefaultCv(cvId);

      // Assert
      expect(api.patch).toHaveBeenCalledWith(`/candidates/cvs/${cvId}/main`);
      expect(result).toEqual(mockResponse.data);
    });
  });

  describe('deleteCv', () => {
    it('deleteCv_WhenCalled_ShouldCallApiDeleteWithId', async () => {
      // Arrange
      const cvId = 15;
      const mockResponse = { data: { succeeded: true, data: true } };
      (api.delete as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await cvsService.deleteCv(cvId);

      // Assert
      expect(api.delete).toHaveBeenCalledWith(`/candidates/cvs/${cvId}`);
      expect(result).toEqual(mockResponse.data);
    });
  });

  describe('searchCandidates', () => {
    it('searchCandidates_WhenCalledWithParams_ShouldCallApiGetWithParams', async () => {
      // Arrange
      const params = { page: 1, pageSize: 10, skill: 'C#', search: 'Nam' };
      const mockResponse = { data: { succeeded: true, data: [] } };
      (api.get as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await cvsService.searchCandidates(params);

      // Assert
      expect(api.get).toHaveBeenCalledWith('/candidates', { params });
      expect(result).toEqual(mockResponse.data);
    });
  });

  describe('getProfile', () => {
    it('getProfile_WhenCalled_ShouldCallApiGetAndReturnData', async () => {
      const mockResponse = { data: { success: true, data: { id: 1, skills: ['C#'] } } };
      (api.get as Mock).mockResolvedValue(mockResponse);

      const result = await cvsService.getProfile();

      expect(api.get).toHaveBeenCalledWith('/candidates/profile');
      expect(result).toEqual(mockResponse.data);
    });
  });

  describe('uploadCv (mặc định loại)', () => {
    it('uploadCv_KhongTruyenLoai_MacDinhUpload', async () => {
      (api.post as Mock).mockResolvedValue({ data: { success: true, data: { id: 1 } } });
      const file = new File(['%PDF-1.7'], 'cv.pdf', { type: 'application/pdf' });

      await cvsService.uploadCv('CV', file);

      const formData = (api.post as Mock).mock.calls[0][1] as FormData;
      expect(formData.get('cvType')).toBe('UPLOAD');
      expect(formData.get('cvTitle')).toBe('CV');
      expect(formData.get('file')).toBeInstanceOf(File);
    });
  });

  describe('inviteToJob', () => {
    it('inviteToJob_WhenCalled_ShouldPostToInviteJob', async () => {
      const mockResponse = { data: { success: true, data: true } };
      (api.post as Mock).mockResolvedValue(mockResponse);
      const payload = { jobId: 5, message: 'Mời bạn' };

      const result = await cvsService.inviteToJob(7, payload);

      expect(api.post).toHaveBeenCalledWith('/candidates/7/invite-job', payload);
      expect(result).toEqual(mockResponse.data);
    });
  });

  describe('unlockContact', () => {
    it('unlockContact_WhenCalled_ShouldPostWithSkipSuccessToast', async () => {
      const mockResponse = { data: { success: true, data: { candidateId: 7, chargedThisTime: true } } };
      (api.post as Mock).mockResolvedValue(mockResponse);

      const result = await cvsService.unlockContact(7);

      expect(api.post).toHaveBeenCalledWith('/candidates/7/unlock-contact', null, { headers: { 'X-Skip-Success-Toast': 'true' } });
      expect(result).toEqual(mockResponse.data);
    });
  });

  describe('getOrCreateDirectChat', () => {
    it('getOrCreateDirectChat_WhenCalled_ShouldPostCandidateAndJob', async () => {
      const mockResponse = { data: { success: true, data: { conversationId: 3 } } };
      (api.post as Mock).mockResolvedValue(mockResponse);

      const result = await cvsService.getOrCreateDirectChat(7, 5);

      expect(api.post).toHaveBeenCalledWith('/messages/get-or-create-direct', { candidateUserId: 7, jobId: 5 });
      expect(result).toEqual(mockResponse.data);
    });
  });

  describe('xử lý lỗi', () => {
    it('cvsService_WhenApiRejects_ShouldPropagateError', async () => {
      const error = new Error('Network down');
      (api.get as Mock).mockRejectedValue(error);
      (api.post as Mock).mockRejectedValue(error);
      (api.put as Mock).mockRejectedValue(error);
      (api.patch as Mock).mockRejectedValue(error);
      (api.delete as Mock).mockRejectedValue(error);
      const file = new File(['x'], 'cv.pdf');

      await expect(cvsService.getProfile()).rejects.toBe(error);
      await expect(cvsService.updateProfile({ skills: '', experienceSummary: '', visibilityStatus: 'PUBLIC' })).rejects.toBe(error);
      await expect(cvsService.uploadCv('CV', file)).rejects.toBe(error);
      await expect(cvsService.getCvs()).rejects.toBe(error);
      await expect(cvsService.setDefaultCv(1)).rejects.toBe(error);
      await expect(cvsService.deleteCv(1)).rejects.toBe(error);
      await expect(cvsService.searchCandidates({ page: 1, pageSize: 10 })).rejects.toBe(error);
      await expect(cvsService.inviteToJob(1, { jobId: 1 })).rejects.toBe(error);
      await expect(cvsService.unlockContact(1)).rejects.toBe(error);
      await expect(cvsService.getOrCreateDirectChat(1)).rejects.toBe(error);
    });
  });
});
