import { describe, it, expect, beforeEach, vi, type Mock } from 'vitest';
import { profileService } from './profile.service';
import api from './api.service';

vi.mock('./api.service', () => ({
  default: {
    get: vi.fn(),
    put: vi.fn()
  }
}));

describe('profileService Unit Tests', () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  // AUTH-FE-016
  it('getProfile_ShouldCallApiGet', async () => {
    const response = { data: { success: true, data: { id: 1, username: 'a' } } };
    (api.get as Mock).mockResolvedValue(response);

    const result = await profileService.getProfile();

    expect(api.get).toHaveBeenCalledWith('/profile');
    expect(result).toEqual(response.data);
  });

  // AUTH-FE-017
  it('changePassword_ShouldCallApiPut', async () => {
    const payload = { oldPassword: 'Old123!a', newPassword: 'New123!a', confirmPassword: 'New123!a' };
    (api.put as Mock).mockResolvedValue({ data: { success: true } });

    const result = await profileService.changePassword(payload);

    expect(api.put).toHaveBeenCalledWith('/profile/change-password', payload);
    expect(result).toEqual({ success: true });
  });
});
