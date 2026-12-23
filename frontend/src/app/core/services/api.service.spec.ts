import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest';
import axios, { AxiosError, type InternalAxiosRequestConfig } from 'axios';

vi.mock('./loading.service', () => ({ loadingService: { start: vi.fn(), stop: vi.fn() } }));
vi.mock('./toast.service', () => ({ toast: { error: vi.fn(), genericSuccess: vi.fn(), success: vi.fn() } }));
vi.mock('../i18n/i18n', () => ({ default: { exists: () => false, t: (k: string) => k } }));
// Trang hiện tại coi như công khai: interceptor không chuyển hướng window.location khi xoá phiên
vi.mock('../config/publicRoutes', () => ({ isPublicPath: () => true }));

import api, { PERMISSIONS_CHANGED_EVENT } from './api.service';

type Reply = { status: number; headers?: Record<string, string>; data?: any };

// Adapter giả: quyết định phản hồi theo cấu hình request, ném AxiosError cho mã >= 400 như adapter thật
const useAdapter = (decide: (config: InternalAxiosRequestConfig) => Reply) => {
  const calls: { url?: string; auth: string }[] = [];
  api.defaults.adapter = async (config: InternalAxiosRequestConfig) => {
    calls.push({ url: config.url, auth: String(config.headers?.Authorization) }); // chụp lại lúc gửi (config bị sửa khi gửi lại)
    const reply = decide(config);
    const response = { status: reply.status, statusText: '', headers: reply.headers ?? {}, config, data: reply.data ?? {} };
    if (reply.status >= 400) {
      throw new AxiosError('Request failed', 'ERR_BAD_REQUEST', config, null, response as any);
    }
    return response as any;
  };
  return calls;
};

const okWithNewToken = (config: InternalAxiosRequestConfig): Reply =>
  String(config.headers?.Authorization) === 'Bearer NEW' ? { status: 200, data: { success: true } } : { status: 401 };

const refreshSuccess = () => ({ data: { success: true, data: { accessToken: 'NEW', refreshToken: 'RT2' } } });

describe('api.service interceptor (refresh token)', () => {
  let postSpy: ReturnType<typeof vi.spyOn>;

  beforeEach(() => {
    localStorage.clear();
    localStorage.setItem('token', 'OLD');
    localStorage.setItem('refreshToken', 'RT1');
    postSpy = vi.spyOn(axios, 'post');
  });

  afterEach(() => {
    postSpy.mockRestore();
  });

  // AUTH-FE-018
  it('refreshAccessToken_ConcurrentCalls_ShouldRefreshOnce', async () => {
    let resolveRefresh!: (v: any) => void;
    postSpy.mockImplementation(() => new Promise((r) => { resolveRefresh = r; }));
    const calls = useAdapter(okWithNewToken);

    const pending = Promise.all([api.get('/a'), api.get('/b'), api.get('/c')]);
    await vi.waitFor(() => expect(postSpy).toHaveBeenCalled());
    resolveRefresh(refreshSuccess());
    const results = await pending;

    expect(postSpy).toHaveBeenCalledTimes(1);
    expect(postSpy).toHaveBeenCalledWith('/api/v1/auth/refresh', { refreshToken: 'RT1' });
    expect(results.every((r) => r.status === 200)).toBe(true);
    const retried = calls.filter((c) => c.auth === 'Bearer NEW').map((c) => c.url);
    expect(retried.sort()).toEqual(['/a', '/b', '/c']);
    expect(calls.filter((c) => c.auth === 'Bearer OLD')).toHaveLength(3);
    expect(localStorage.getItem('token')).toBe('NEW');
    expect(localStorage.getItem('refreshToken')).toBe('RT2');
  });

  // AUTH-FE-019
  it('interceptor_On401ForAuthEndpoints_ShouldNotRetry', async () => {
    useAdapter(() => ({ status: 401 }));

    await expect(api.post('/auth/login', {})).rejects.toBeInstanceOf(AxiosError);
    localStorage.setItem('refreshToken', 'RT1');
    await expect(api.post('/auth/refresh', {})).rejects.toBeInstanceOf(AxiosError);
    localStorage.setItem('refreshToken', 'RT1');
    await expect(api.get('/x', { _retried: true } as any)).rejects.toBeInstanceOf(AxiosError);
    expect(postSpy).not.toHaveBeenCalled();

    // Refresh thất bại: xoá sạch 6 khoá phiên cục bộ
    ['token', 'refreshToken', 'user', 'workingSiteId', 'systemConfigs', 'subordinate_user_ids']
      .forEach((k) => localStorage.setItem(k, 'v'));
    postSpy.mockRejectedValue(new Error('refresh failed'));
    await expect(api.get('/y')).rejects.toBeInstanceOf(AxiosError);
    expect(postSpy).toHaveBeenCalledTimes(1);
    ['token', 'refreshToken', 'user', 'workingSiteId', 'systemConfigs', 'subordinate_user_ids']
      .forEach((k) => expect(localStorage.getItem(k)).toBeNull());
  });

  // AUTH-FE-020
  it('interceptor_OnPermissionsChanged_ShouldRefreshAndAnnounce', async () => {
    postSpy.mockResolvedValue(refreshSuccess());
    useAdapter((config) => String(config.headers?.Authorization) === 'Bearer NEW'
      ? { status: 200, data: { success: true } }
      : { status: 401, headers: { 'x-auth-reason': 'permissions-changed' } });
    const listener = vi.fn();
    window.addEventListener(PERMISSIONS_CHANGED_EVENT, listener);

    const response = await api.get('/jobs');

    window.removeEventListener(PERMISSIONS_CHANGED_EVENT, listener);
    expect(response.status).toBe(200);
    expect(postSpy).toHaveBeenCalledTimes(1);
    expect(listener).toHaveBeenCalledTimes(1);
  });
});
