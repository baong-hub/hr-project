import { describe, it, expect, afterEach, vi, type Mock } from 'vitest';
import { userService } from './user.service';
import api from './api.service';

vi.mock('./api.service', () => ({
  default: {
    get: vi.fn(),
    post: vi.fn(),
    put: vi.fn(),
    delete: vi.fn(),
  },
}));

describe('core userService', () => {
  afterEach(() => {
    vi.clearAllMocks();
  });

  // USER-FE-001
  it('getUsers_ShouldCallApiWithParams', async () => {
    const response = { data: { success: true, data: { items: [] } } };
    (api.get as Mock).mockResolvedValue(response);

    const result = await userService.getUsers({ keyword: 'a', page: 2 });

    expect(api.get).toHaveBeenCalledWith('/users', { params: { keyword: 'a', page: 2 } });
    expect(result).toBe(response);
  });

  // USER-FE-002
  it('getUserById_ShouldCallCorrectUrl', async () => {
    (api.get as Mock).mockResolvedValue({ data: {} });

    await userService.getUserById(5);

    expect(api.get).toHaveBeenCalledWith('/users/5');
  });
});
