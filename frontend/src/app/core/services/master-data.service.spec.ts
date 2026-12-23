import { describe, it, expect, afterEach, vi, type Mock } from 'vitest';
import { masterDataService } from './master-data.service';
import api from './api.service';

vi.mock('./api.service', () => ({
  default: { get: vi.fn(), post: vi.fn(), put: vi.fn(), delete: vi.fn(), patch: vi.fn() },
}));

describe('core masterDataService', () => {
  afterEach(() => vi.clearAllMocks());

  it('getSites_WhenCalled_ShouldCallApiGetSites', async () => {
    const response = { data: { success: true, data: [{ id: 1, name: 'HQ' }] } };
    (api.get as Mock).mockResolvedValue(response);

    const result = await masterDataService.getSites();

    expect(api.get).toHaveBeenCalledWith('/sites');
    expect(result).toBe(response);
  });
});
