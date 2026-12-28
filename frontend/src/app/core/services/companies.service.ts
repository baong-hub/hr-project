import type { AxiosResponse } from 'axios';
import api from './api.service';
import type { ApiResponse, PagedResult } from '../models/api.model';
import type { CompanyDto, UpdateCompanyDto, FollowResultDto } from '../models/company.model';

export const companiesService = {
  getCompanies: (params?: {
    page?: number;
    pageSize?: number;
    search?: string;
    industry?: string; // mã ngành (/meta/industries)
    province?: string; // mã tỉnh (/meta/provinces)
  }): Promise<AxiosResponse<ApiResponse<PagedResult<CompanyDto>>>> =>
    api.get('/companies', { params }),

  getCompanyById: (id: number): Promise<AxiosResponse<ApiResponse<CompanyDto>>> =>
    api.get(`/companies/${id}`),

  updateCompany: (id: number, data: UpdateCompanyDto): Promise<AxiosResponse<ApiResponse<CompanyDto>>> =>
    api.put(`/companies/${id}`, { id, ...data }),

  followCompany: (id: number): Promise<AxiosResponse<ApiResponse<FollowResultDto>>> =>
    api.post(`/companies/${id}/follow`),

  verifyCompany: (id: number, action: 'REQUEST' | 'APPROVE' | 'REJECT' | 'SUSPEND' | 'REACTIVATE', taxCode?: string): Promise<AxiosResponse<ApiResponse<CompanyDto>>> =>
    api.post(`/companies/${id}/verify`, { action, taxCode }),

  // Đội tuyển dụng của doanh nghiệp (số tài khoản giới hạn theo gói dịch vụ)
  getMyTeam: (): Promise<AxiosResponse<ApiResponse<RecruiterTeamDto>>> =>
    api.get(`/companies/my/team`, { headers: { "X-Skip-Error-Toast": "true" } }), // Admin không thuộc công ty: ẩn mục, không báo lỗi
  addRecruiter: (data: { fullName: string; email: string; position?: string }): Promise<AxiosResponse<ApiResponse<RecruiterMemberDto>>> =>
    api.post(`/companies/my/team`, data, { headers: { "X-Skip-Success-Toast": "true" } }),
  removeRecruiter: (employerId: number): Promise<AxiosResponse<ApiResponse<boolean>>> =>
    api.delete(`/companies/my/team/${employerId}`, { headers: { "X-Skip-Success-Toast": "true" } }),
};

export interface RecruiterMemberDto {
  employerId: number;
  userId: number;
  fullName: string;
  email: string;
  position?: string;
  roleInCompany: string;
  isActive: boolean;
  isMe: boolean;
}

export interface RecruiterTeamDto {
  maxRecruiters: number;
  canManage: boolean;
  members: RecruiterMemberDto[];
}
