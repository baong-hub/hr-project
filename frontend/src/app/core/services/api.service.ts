import axios from 'axios';
import { loadingService } from './loading.service';
import { authService, normalizeUser } from './auth.service';
import { toast } from './toast.service';
import i18n from '../i18n/i18n';
import { isPublicPath as checkPublicPath } from '../config/publicRoutes';

const api = axios.create({
  baseURL: '/api/v1',
  headers: {
    'Content-Type': 'application/json',
  },
  paramsSerializer: {
    indexes: null
  }
});

api.interceptors.request.use((config) => {
  loadingService.start();
  const token = authService.getToken();
  if (token) {
    config.headers.Authorization = `Bearer ${token}`;
  }
  
  const siteId = authService.getWorkingSiteId();
  if (siteId) {
    config.headers['X-Site-Id'] = siteId;
  }
  
  const dbChoice = localStorage.getItem('dbChoice');
  if (dbChoice) {
    config.headers['X-Database-Choice'] = dbChoice;
  }

  const lang = localStorage.getItem('language') || 'vi';
  config.headers['Accept-Language'] = lang;
  
  return config;
}, (error) => {
  loadingService.stop();
  return Promise.reject(error);
});

const getErrorMessage = (errorData: any) => {
  const errorObj = errorData?.error || errorData;
  if (errorObj?.code) {
    const key = `error.${errorObj.code}`;
    if (i18n.exists(key)) {
      return i18n.t(key);
    }
  }
  if (errorObj?.message) {
    const key = `error.${errorObj.message}`;
    if (i18n.exists(key)) {
      return i18n.t(key);
    }
    return errorObj.message;
  }
  return errorData?.message || i18n.t('error.SERVER_ERROR');
};

const getSuccessMessage = (response: any) => {
  if (response.data?.message) {
    const key = `common.api.${response.data.message}`;
    if (i18n.exists(key)) return i18n.t(key);
    return response.data.message;
  }
  const method = response.config.method?.toLowerCase();
  if (method === 'post') return i18n.t('common.create_success');
  if (method === 'put' || method === 'patch') return i18n.t('common.update_success');
  if (method === 'delete') return i18n.t('common.delete_success');
  return i18n.t('common.success');
};

// Single-flight: nhiều request cùng 401 chỉ gọi /auth/refresh một lần.
// Dùng axios gốc (không qua `api`) để không lặp lại interceptor / toast.
// Nhiều tab cùng dùng chung localStorage: khoá Web Locks "hr-auth-refresh" để chỉ một tab xoay refresh token;
// tab đến sau thấy token đã đổi thì dùng luôn token mới (tránh tab sau gửi refresh token cũ -> bị đăng xuất).
let refreshPromise: Promise<string | null> | null = null;

const doRefresh = async (tokenBefore: string | null): Promise<string | null> => {
  const current = localStorage.getItem('token');
  if (current && current !== tokenBefore) return current; // tab khác vừa làm mới xong
  try {
    const res = await axios.post('/api/v1/auth/refresh', { refreshToken: localStorage.getItem('refreshToken') });
    const data = res.data?.data;
    if (!res.data?.success || !data?.accessToken) return null;
    localStorage.setItem('token', data.accessToken);
    if (data.refreshToken) localStorage.setItem('refreshToken', data.refreshToken);
    if (data.user) {
      // Giữ các trường hồ sơ (tên, avatar, công ty...) mà /auth/refresh không trả về
      const stored = authService.getUser() || {};
      localStorage.setItem('user', JSON.stringify({ ...stored, ...normalizeUser(data.user) }));
    }
    window.dispatchEvent(new Event('app-auth-changed'));
    return data.accessToken as string;
  } catch {
    const latest = localStorage.getItem('token');
    return latest && latest !== tokenBefore ? latest : null;
  }
};

export const refreshAccessToken = (): Promise<string | null> => {
  if (!refreshPromise) {
    const tokenBefore = localStorage.getItem('token');
    const locks = (navigator as any).locks;
    const run = locks?.request
      ? (locks.request('hr-auth-refresh', () => doRefresh(tokenBefore)) as Promise<string | null>)
      : doRefresh(tokenBefore);
    refreshPromise = run.finally(() => {
      refreshPromise = null;
    });
  }
  return refreshPromise;
};

/** Báo cho UI biết quyền / vai trò vừa đổi (menu tải lại, banner "Quyền của bạn đã được cập nhật"). */
export const PERMISSIONS_CHANGED_EVENT = 'app-permissions-changed';
let lastPermissionsNotice = 0;
export const announcePermissionsChanged = () => {
  // Gộp các tín hiệu dồn dập (SignalR + nhiều request cùng 401) thành một lần
  if (Date.now() - lastPermissionsNotice < 3000) return;
  lastPermissionsNotice = Date.now();
  window.dispatchEvent(new Event(PERMISSIONS_CHANGED_EVENT));
};

api.interceptors.response.use(
  (response) => {
    loadingService.stop();
    const method = response.config.method?.toLowerCase();
    const isMutation = method === 'post' || method === 'put' || method === 'delete' || method === 'patch';

    if (isMutation) {
      const skipSuccessToast = response.config.headers?.['X-Skip-Success-Toast'] === 'true' || (response.config as any).skipSuccessToast;
      if (response.data?.success === false) {
        toast.error(getErrorMessage(response.data));
      } else if (!skipSuccessToast) {
        toast.genericSuccess(getSuccessMessage(response));
      }
    }

    return response;
  },
  async (error) => {
    loadingService.stop();
    const skipErrorToast = error.config?.headers?.['X-Skip-Error-Toast'] === 'true' || (error.config as any)?.skipErrorToast;
    if (error.response) {
      if (error.response.status === 401) {
        // Access token hết hạn: thử làm mới bằng refresh token rồi gửi lại request (mỗi request chỉ thử 1 lần)
        const original = error.config;
        const isAuthEndpoint = /\/auth\/(login|refresh|logout|google)/.test(original?.url || '');
        if (original && !original._retried && !isAuthEndpoint && localStorage.getItem('refreshToken')) {
          original._retried = true;
          const newToken = await refreshAccessToken();
          if (newToken) {
            // Quản trị viên vừa đổi quyền (máy này chưa nhận được tín hiệu realtime): token mới đã mang quyền mới
            if (error.response.headers?.['x-auth-reason'] === 'permissions-changed') {
              announcePermissionsChanged();
            }
            original.headers.Authorization = `Bearer ${newToken}`;
            return api(original);
          }
        }

        const token = authService.getToken();
        // Xóa sạch phiên cục bộ (trước đây còn sót refreshToken, workingSiteId, systemConfigs...)
        ['token', 'refreshToken', 'user', 'workingSiteId', 'systemConfigs', 'subordinate_user_ids']
          .forEach((key) => localStorage.removeItem(key));
        window.dispatchEvent(new Event('app-auth-changed'));

        const pathname = window.location.pathname;
        const isPublicPath = checkPublicPath(pathname) || pathname.startsWith('/auth/');

        if (token && !isPublicPath && pathname !== '/auth/login' && pathname !== '/login') {
          window.location.href = `/auth/login?redirect=${encodeURIComponent(pathname + window.location.search)}`;
        }
      } else if (!skipErrorToast) {
        const errorMsg = getErrorMessage(error.response.data);
        toast.error(errorMsg);
      }
    } else if (!skipErrorToast) {
      toast.error(i18n.t('error.SERVER_ERROR'));
    }
    return Promise.reject(error);
  }
);

export default api;
