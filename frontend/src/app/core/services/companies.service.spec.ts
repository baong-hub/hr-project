import { describe, it, expect, afterEach, vi, type Mock } from 'vitest';
import { companiesService } from './companies.service';
import api from './api.service';
import type { UpdateCompanyDto } from '../models/company.model';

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

describe('companiesService Unit Tests', () => {
  afterEach(() => {
    vi.clearAllMocks();
  });

  describe('getCompanies', () => {
    it('getCompanies_WhenCalled_ShouldCallApiGetWithParams', async () => {
      // Arrange
      const mockParams = { page: 1, pageSize: 10, search: 'FPT', industry: 'Công nghệ thông tin' };
      const mockResponse = { data: { success: true, data: { items: [], meta: { total: 0 } } } };
      (api.get as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await companiesService.getCompanies(mockParams);

      // Assert
      expect(api.get).toHaveBeenCalledWith('/companies', { params: mockParams });
      expect(result).toEqual(mockResponse);
    });
  });

  describe('getCompanyById', () => {
    it('getCompanyById_WhenCalled_ShouldCallApiGetWithId', async () => {
      // Arrange
      const companyId = 15;
      const mockResponse = { data: { success: true, data: { id: 15, name: 'FPT Software' } } };
      (api.get as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await companiesService.getCompanyById(companyId);

      // Assert
      expect(api.get).toHaveBeenCalledWith(`/companies/${companyId}`);
      expect(result).toEqual(mockResponse);
    });
  });

  describe('updateCompany', () => {
    it('updateCompany_WhenValidDto_ShouldCallApiPutWithPayload', async () => {
      // Arrange
      const companyId = 15;
      const mockUpdateDto: UpdateCompanyDto = {
        name: 'FPT Software Global',
        logoUrl: 'https://example.com/logo.png',
        bannerUrl: 'https://example.com/banner.png',
        description: 'New detailed descriptions...',
        website: 'https://fpt-software.com',
        sizeRange: '1000+',
        industry: 'Công nghệ thông tin',
        addressList: 'Hà Nội Office\nHCM Office'
      };
      const mockResponse = { data: { success: true, data: { id: 15, name: 'FPT Software Global' } } };
      (api.put as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await companiesService.updateCompany(companyId, mockUpdateDto);

      // Assert
      expect(api.put).toHaveBeenCalledWith(`/companies/${companyId}`, { id: companyId, ...mockUpdateDto });
      expect(result).toEqual(mockResponse);
    });
  });

  describe('followCompany', () => {
    it('followCompany_WhenCalled_ShouldCallApiPostWithId', async () => {
      // Arrange
      const companyId = 20;
      const mockResponse = { data: { success: true, data: { companyId: 20, isFollowing: true, followersCount: 10 } } };
      (api.post as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await companiesService.followCompany(companyId);

      // Assert
      expect(api.post).toHaveBeenCalledWith(`/companies/${companyId}/follow`);
      expect(result).toEqual(mockResponse);
    });
  });

  describe('verifyCompany', () => {
    it('verifyCompany_WhenCalled_ShouldPostActionAndTaxCode', async () => {
      const mockResponse = { data: { success: true, data: { id: 30, verificationStatus: 'PENDING_VERIFICATION' } } };
      (api.post as Mock).mockResolvedValue(mockResponse);

      const result = await companiesService.verifyCompany(30, 'REQUEST', '0101234567');

      expect(api.post).toHaveBeenCalledWith('/companies/30/verify', { action: 'REQUEST', taxCode: '0101234567' });
      expect(result).toEqual(mockResponse);
    });
  });

  describe('team', () => {
    it('getMyTeam_WhenCalled_ShouldSkipErrorToast', async () => {
      const mockResponse = { data: { success: true, data: { maxRecruiters: 5, canManage: true, members: [] } } };
      (api.get as Mock).mockResolvedValue(mockResponse);

      const result = await companiesService.getMyTeam();

      expect(api.get).toHaveBeenCalledWith('/companies/my/team', { headers: { 'X-Skip-Error-Toast': 'true' } });
      expect(result).toEqual(mockResponse);
    });

    it('addRecruiter_WhenCalled_ShouldPostWithSkipSuccessToast', async () => {
      const data = { fullName: 'Lê Văn A', email: 'a@acme.vn', position: 'HR' };
      const mockResponse = { data: { success: true, data: { employerId: 12 } } };
      (api.post as Mock).mockResolvedValue(mockResponse);

      const result = await companiesService.addRecruiter(data);

      expect(api.post).toHaveBeenCalledWith('/companies/my/team', data, { headers: { 'X-Skip-Success-Toast': 'true' } });
      expect(result).toEqual(mockResponse);
    });

    it('removeRecruiter_WhenCalled_ShouldDeleteWithSkipSuccessToast', async () => {
      const mockResponse = { data: { success: true, data: true } };
      (api.delete as Mock).mockResolvedValue(mockResponse);

      const result = await companiesService.removeRecruiter(12);

      expect(api.delete).toHaveBeenCalledWith('/companies/my/team/12', { headers: { 'X-Skip-Success-Toast': 'true' } });
      expect(result).toEqual(mockResponse);
    });
  });

  describe('errors', () => {
    it('companiesService_WhenApiRejects_ShouldPropagateError', async () => {
      const error = new Error('Network Error');
      (api.get as Mock).mockRejectedValue(error);
      (api.post as Mock).mockRejectedValue(error);
      (api.put as Mock).mockRejectedValue(error);
      (api.delete as Mock).mockRejectedValue(error);

      await expect(companiesService.getCompanies()).rejects.toBe(error);
      await expect(companiesService.getCompanyById(1)).rejects.toBe(error);
      await expect(companiesService.updateCompany(1, {} as UpdateCompanyDto)).rejects.toBe(error);
      await expect(companiesService.followCompany(1)).rejects.toBe(error);
      await expect(companiesService.verifyCompany(1, 'APPROVE')).rejects.toBe(error);
      await expect(companiesService.getMyTeam()).rejects.toBe(error);
      await expect(companiesService.addRecruiter({ fullName: 'A', email: 'a@a.vn' })).rejects.toBe(error);
      await expect(companiesService.removeRecruiter(1)).rejects.toBe(error);
    });
  });
});
