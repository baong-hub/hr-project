import { describe, it, expect, beforeEach, vi, type Mock } from 'vitest';
import { authService, normalizeUser } from './auth.service';
import api from './api.service';

// Mock api service
vi.mock('./api.service', () => ({
  default: {
    get: vi.fn(),
    post: vi.fn()
  }
}));

describe('authService Unit Tests', () => {
  beforeEach(() => {
    localStorage.clear();
    vi.clearAllMocks();
  });

  describe('registerCandidate', () => {
    it('registerCandidate_WhenValidDto_ShouldCallApiPostAndReturnResponse', async () => {
      // Arrange
      const mockDto = { fullName: 'Nguyen Van A', email: 'test@example.com', password: 'Password123', phoneNumber: '0901234567' };
      const mockResponse = { data: { success: true, data: { id: 1, email: 'test@example.com' } } };
      (api.post as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await authService.registerCandidate(mockDto);

      // Assert
      expect(api.post).toHaveBeenCalledWith('/auth/register/candidate', mockDto);
      expect(result).toEqual(mockResponse.data);
    });
  });

  describe('registerEmployer', () => {
    it('registerEmployer_WhenValidDto_ShouldCallApiPostAndReturnResponse', async () => {
      // Arrange
      const mockDto = { email: 'hr@company.com', password: 'Password123', fullName: 'Nguyen Van B', phoneNumber: '0912345678', position: 'HR Manager', companyName: 'Company A' };
      const mockResponse = { data: { success: true, data: { id: 2, email: 'hr@company.com' } } };
      (api.post as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await authService.registerEmployer(mockDto);

      // Assert
      expect(api.post).toHaveBeenCalledWith('/auth/register/employer', mockDto);
      expect(result).toEqual(mockResponse.data);
    });
  });

  describe('login', () => {
    it('login_WhenSuccessful_ShouldStoreTokensInLocalStorage', async () => {
      // Arrange
      const credentials = { email: 'user@example.com', password: 'Password123' };
      const mockResponse = {
        data: {
          success: true,
          data: {
            accessToken: 'mock_access_token',
            refreshToken: 'mock_refresh_token',
            user: { id: 1, email: 'user@example.com', role: 'CANDIDATE' }
          }
        }
      };
      (api.post as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await authService.login(credentials);

      // Assert
      expect(api.post).toHaveBeenCalledWith('/auth/login', credentials);
      expect(result).toEqual(mockResponse.data);
      expect(localStorage.getItem('token')).toBe('mock_access_token');
      expect(localStorage.getItem('refreshToken')).toBe('mock_refresh_token');
      expect(localStorage.getItem('user')).toContain('user@example.com');
    });
  });

  describe('refreshToken', () => {
    it('refreshToken_WhenStoredTokenExists_ShouldCallApiAndStoreNewTokens', async () => {
      // Arrange
      localStorage.setItem('refreshToken', 'old_refresh_token');
      const mockResponse = {
        data: {
          success: true,
          data: {
            accessToken: 'new_access_token',
            refreshToken: 'new_refresh_token',
            user: { id: 1, email: 'user@example.com', role: 'CANDIDATE' }
          }
        }
      };
      (api.post as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await authService.refreshToken();

      // Assert
      expect(api.post).toHaveBeenCalledWith('/auth/refresh', { refreshToken: 'old_refresh_token' });
      expect(result).toEqual(mockResponse.data);
      expect(localStorage.getItem('token')).toBe('new_access_token');
      expect(localStorage.getItem('refreshToken')).toBe('new_refresh_token');
    });
  });

  describe('logout', () => {
    it('logout_WhenCalled_ShouldCallApiPostAndClearLocalStorage', async () => {
      // Arrange
      localStorage.setItem('token', 'access_token');
      localStorage.setItem('refreshToken', 'refresh_token');
      localStorage.setItem('user', JSON.stringify({ id: 1 }));
      (api.post as Mock).mockResolvedValue({ data: { success: true } });

      // Act
      await authService.logout();

      // Assert
      expect(api.post).toHaveBeenCalledWith('/auth/logout', { refreshToken: 'refresh_token' }, expect.any(Object));
      expect(localStorage.getItem('token')).toBeNull();
      expect(localStorage.getItem('refreshToken')).toBeNull();
      expect(localStorage.getItem('user')).toBeNull();
    });
  });

  // AUTH-FE-004
  describe('login (thất bại)', () => {
    it('login_WhenFailed_ShouldNotStoreAnything', async () => {
      const failed = { data: { success: false, error: { code: 'AUTH_INVALID_CREDENTIALS' } } };
      (api.post as Mock).mockResolvedValue(failed);
      const listener = vi.fn();
      window.addEventListener('app-auth-changed', listener);

      const result = await authService.login({ email: 'a@x.com', password: 'sai' });

      window.removeEventListener('app-auth-changed', listener);
      expect(result).toEqual(failed.data);
      expect(localStorage.length).toBe(0);
      expect(listener).not.toHaveBeenCalled();
    });
  });

  // AUTH-FE-006
  describe('refreshToken (không có token)', () => {
    it('refreshToken_WhenNoStoredToken_ShouldNotCallApi', async () => {
      const result = await authService.refreshToken();

      expect(result.success).toBe(false);
      expect(api.post).not.toHaveBeenCalled();
    });
  });

  // AUTH-FE-008
  describe('logout (lỗi / không token)', () => {
    it('logout_WhenApiFailsOrNoToken_ShouldNotThrow', async () => {
      // Không có refresh token: không gọi API
      localStorage.setItem('token', 'access');
      await expect(authService.logout()).resolves.toBeUndefined();
      expect(api.post).not.toHaveBeenCalled();
      expect(localStorage.getItem('token')).toBeNull();

      // API lỗi mạng: không ném lỗi, phiên cục bộ vẫn bị xoá
      localStorage.setItem('token', 'access');
      localStorage.setItem('refreshToken', 'rt');
      (api.post as Mock).mockRejectedValue(new Error('Network Error'));
      await expect(authService.logout()).resolves.toBeUndefined();
      expect(api.post).toHaveBeenCalledTimes(1);
      expect(localStorage.getItem('refreshToken')).toBeNull();
    });
  });

  // AUTH-FE-009
  describe('email flows', () => {
    it('emailFlows_ShouldPostToCorrectEndpoints', async () => {
      (api.post as Mock).mockResolvedValue({ data: { success: true } });
      const reset = { email: 'a@x.com', token: 'tk', newPassword: 'Abcdefg1' };

      await authService.forgotPassword('a@x.com');
      await authService.resetPassword(reset);
      await authService.verifyEmail('verify-token');
      await authService.resendVerificationEmail('a@x.com');

      expect(api.post).toHaveBeenNthCalledWith(1, '/auth/forgot-password', { email: 'a@x.com' });
      expect(api.post).toHaveBeenNthCalledWith(2, '/auth/reset-password', reset);
      expect(api.post).toHaveBeenNthCalledWith(3, '/auth/verify-email', { token: 'verify-token' });
      expect(api.post).toHaveBeenNthCalledWith(4, '/auth/resend-verification', { email: 'a@x.com' });
    });
  });

  // AUTH-FE-010
  describe('googleLogin', () => {
    it('googleLogin_WhenSuccessful_ShouldStoreSessionData', async () => {
      const configs = { theme: 'dark' };
      (api.post as Mock).mockResolvedValue({
        data: {
          success: true,
          data: {
            accessToken: 'g_access', refreshToken: 'g_refresh', systemConfigs: configs,
            user: { id: 3, email: 'g@x.com', role: 'Ứng viên', subordinateUserIds: [7, 8] }
          }
        }
      });
      const payload = { googleToken: 'id_token' };

      await authService.googleLogin(payload);

      expect(api.post).toHaveBeenCalledWith('/auth/google', payload);
      expect(localStorage.getItem('token')).toBe('g_access');
      expect(localStorage.getItem('refreshToken')).toBe('g_refresh');
      expect(JSON.parse(localStorage.getItem('user')!).role).toBe('CANDIDATE');
      expect(JSON.parse(localStorage.getItem('systemConfigs')!)).toEqual(configs);
      expect(JSON.parse(localStorage.getItem('subordinate_user_ids')!)).toEqual([7, 8]);
    });
  });

  // AUTH-FE-011
  describe('getUser', () => {
    it('getUser_WhenNonAdminHasReportViewAll_ShouldStripIt', () => {
      localStorage.setItem('user', JSON.stringify({ id: 1, roles: ['Nhà tuyển dụng'], permissions: ['report:view', 'report:view_all'] }));
      expect(authService.getUser().permissions).toEqual(['report:view']);

      localStorage.setItem('user', JSON.stringify({ id: 2, roles: ['Super Admin'], permissions: ['report:view_all'] }));
      expect(authService.getUser().permissions).toEqual(['report:view_all']);
    });
  });

  // AUTH-FE-012
  describe('getCurrentUser', () => {
    it('getCurrentUser_ShouldStoreUserOrReturnNull', async () => {
      (api.get as Mock).mockResolvedValueOnce({ data: { success: true, data: { id: 1, role: 'Nhà tuyển dụng', permissions: [] } } });
      const user = await authService.getCurrentUser();
      expect(api.get).toHaveBeenCalledWith('/auth/me');
      expect(user.role).toBe('EMPLOYER');
      expect(JSON.parse(localStorage.getItem('user')!).role).toBe('EMPLOYER');

      (api.get as Mock).mockRejectedValueOnce(new Error('401'));
      expect(await authService.getCurrentUser()).toBeNull();
    });
  });

  // AUTH-FE-013
  describe('getAuthorizedMenus', () => {
    it('getAuthorizedMenus_ShouldFilterMenusRecursively', async () => {
      (api.get as Mock).mockResolvedValue({
        data: {
          success: true,
          data: [
            { id: 1, code: null, route: '/x' },
            { id: 2, code: 'module:jobs', route: null },
            { id: 3, code: 'module:cvs', route: '/cvs' },
            {
              id: 4, code: 'menu:admin', route: null, children: [
                { id: 41, code: 'menu:users', route: '/users', children: [{ id: 411, code: 'other', route: '/z' }] },
                { id: 42, code: 'module:roles', route: undefined },
                { id: 43, code: 'module:sessions', route: '/sessions' }
              ]
            }
          ]
        }
      });

      const result = await authService.getAuthorizedMenus();

      expect(api.get).toHaveBeenCalledWith('/auth/menus');
      expect(result.data.map((m: any) => m.id)).toEqual([3, 4]);
      const admin = result.data[1];
      expect(admin.children.map((m: any) => m.id)).toEqual([41, 43]);
      expect(admin.children[0].children).toEqual([]);
    });
  });

  // AUTH-FE-014
  describe('normalizeUser', () => {
    it('normalizeUser_ShouldMapRolesAndPermissions', () => {
      const candidate = normalizeUser({ role: 'Ứng viên', permissions: ['jobs:view', 'reports:view'] });
      expect(candidate.role).toBe('CANDIDATE');
      expect(candidate.roles).toContain('Ứng viên');
      expect(candidate.permissions).toEqual(expect.arrayContaining(['jobs:view', 'job:search', 'job:view', 'report:view']));
      expect(candidate.permissions).not.toContain('report:view_all');

      const employer = normalizeUser({ role: 'Nhà tuyển dụng', roles: [] });
      expect(employer.role).toBe('EMPLOYER');
      expect(employer.roles).toEqual(['Nhà tuyển dụng']);

      const admin = normalizeUser({ role: 'Super Admin', permissions: ['jobs:create'] });
      expect(admin.role).toBe('ADMIN');
      expect(admin.roles).toContain('Super Admin');
      expect(admin.permissions).toContain('job:post');
    });
  });

  // AUTH-FE-015
  describe('getPublicConfig', () => {
    it('getPublicConfig_WhenApiFails_ShouldReturnDefault', async () => {
      (api.get as Mock).mockRejectedValue(new Error('404'));

      const result = await authService.getPublicConfig();

      expect(api.get).toHaveBeenCalledWith('/auth/public-config');
      expect(result).toEqual({ success: false, data: { companyEmailDomain: '', isCompanyEmailDomainLoginEnabled: false } });
    });
  });
});
