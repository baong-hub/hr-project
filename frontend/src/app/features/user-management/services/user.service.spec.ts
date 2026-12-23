import { describe, it, expect, afterEach, vi, type Mock } from 'vitest';
import { userService } from './user.service';
import { userSessionService } from './userSession.service';
import api from '../../../core/services/api.service';

vi.mock('../../../core/services/api.service', () => ({
  default: {
    get: vi.fn(),
    post: vi.fn(),
    put: vi.fn(),
    delete: vi.fn(),
  },
}));

const ok = <T,>(data: T) => ({ data: { success: true, data } });

describe('user-management userService', () => {
  afterEach(() => {
    vi.clearAllMocks();
  });

  // USER-FE-003
  it('getAll_ShouldReturnResponseData', async () => {
    const params = { page: 1, pageSize: 20, keyword: 'nguyen' };
    (api.get as Mock).mockResolvedValue(ok({ items: [{ id: 1 }], meta: { total: 1 } }));

    const result = await userService.getAll(params);

    expect(api.get).toHaveBeenCalledWith('/users', { params });
    expect(result).toEqual({ success: true, data: { items: [{ id: 1 }], meta: { total: 1 } } });
  });

  // USER-FE-004
  it('getById_ShouldCallCorrectUrl', async () => {
    (api.get as Mock).mockResolvedValue(ok({ id: 7 }));

    const result = await userService.getById(7);

    expect(api.get).toHaveBeenCalledWith('/users/7');
    expect(result.data).toEqual({ id: 7 });
  });

  // USER-FE-005
  it('create_ShouldPostBody', async () => {
    const body = {
      username: 'nv01', password: 'Abcdefg1', fullName: 'NV', email: 'nv01@hr.local', phone: '', address: '',
      accountType: 'User', siteId: 1, accessibleSiteIds: [1], roleIds: [4],
    };
    (api.post as Mock).mockResolvedValue(ok(99));

    const result = await userService.create(body as any);

    expect(api.post).toHaveBeenCalledWith('/users', body);
    expect(result.data).toBe(99);
  });

  // USER-FE-006
  it('update_ShouldPutBody', async () => {
    const body = { id: 3, fullName: 'Mới', email: 'a@b.c', accountType: 'User', siteId: 1, accessibleSiteIds: [1], roleIds: [4], isActive: false };
    (api.put as Mock).mockResolvedValue(ok({ message: 'ok' }));

    await userService.update(3, body as any);

    expect(api.put).toHaveBeenCalledWith('/users/3', body);
  });

  // USER-FE-007
  it('delete_ShouldCallDelete', async () => {
    (api.delete as Mock).mockResolvedValue(ok({ message: 'ok' }));

    const result = await userService.delete(3);

    expect(api.delete).toHaveBeenCalledWith('/users/3');
    expect(result.success).toBe(true);
  });

  // USER-FE-008
  it('resetPassword_ShouldSendIdAndNewPassword', async () => {
    (api.put as Mock).mockResolvedValue(ok({ message: 'ok' }));

    await userService.resetPassword(3, 'NewPass123');

    expect(api.put).toHaveBeenCalledWith('/users/3/reset-password', { id: 3, newPassword: 'NewPass123' });
  });

  // USER-FE-009
  it('uploadAvatar_ShouldSendFormData', async () => {
    const file = new File(['png-bytes'], 'avatar.png', { type: 'image/png' });
    (api.post as Mock).mockResolvedValue(ok('/uploads/avatars/3/avatar_1.png'));

    const result = await userService.uploadAvatar(3, file);

    const [url, formData, config] = (api.post as Mock).mock.calls[0];
    expect(url).toBe('/users/3/avatar');
    expect(formData).toBeInstanceOf(FormData);
    expect((formData as FormData).get('file')).toBe(file);
    expect(config).toEqual({ headers: { 'Content-Type': 'multipart/form-data' } });
    expect(result.data).toBe('/uploads/avatars/3/avatar_1.png');
  });

  // USER-FE-010
  it('create_WhenApiFails_ShouldReject', async () => {
    const error = { response: { status: 409, data: { success: false, error: { code: 'USER_EXISTS' } } } };
    (api.post as Mock).mockRejectedValue(error);

    await expect(userService.create({} as any)).rejects.toBe(error);
  });
});

describe('userSessionService', () => {
  afterEach(() => {
    vi.clearAllMocks();
  });

  // USER-FE-011
  it('getActiveSessions_ShouldPassSearchAndUserId', async () => {
    (api.get as Mock).mockResolvedValue(ok([]));

    await userSessionService.getActiveSessions('chrome', 5);

    expect(api.get).toHaveBeenCalledWith('/auth/sessions', { params: { search: 'chrome', userId: 5 } });
  });

  // USER-FE-012
  it('revokeSession_ShouldCallDelete', async () => {
    (api.delete as Mock).mockResolvedValue(ok(true));

    const result = await userSessionService.revokeSession('abc-123');

    expect(api.delete).toHaveBeenCalledWith('/auth/sessions/abc-123');
    expect(result.data).toBe(true);
  });

  // USER-FE-013
  it('revokeAllUserSessions_DefaultExceptCurrentTrue', async () => {
    (api.delete as Mock).mockResolvedValue(ok(2));

    await userSessionService.revokeAllUserSessions(5);

    expect(api.delete).toHaveBeenCalledWith('/auth/sessions/user/5', { params: { exceptCurrent: true } });
  });
});
