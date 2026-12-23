import { describe, it, expect, afterEach, vi, type Mock } from 'vitest';
import { masterDataService } from './master-data.service';
import api from '../../../core/services/api.service';

vi.mock('../../../core/services/api.service', () => ({
  default: { get: vi.fn(), post: vi.fn(), put: vi.fn(), delete: vi.fn(), patch: vi.fn() },
}));

describe('features masterDataService', () => {
  afterEach(() => vi.clearAllMocks());

  it('getAll_CoVaKhongCoType_GuiDungParams', async () => {
    (api.get as Mock).mockResolvedValue({ data: {} });

    await masterDataService.getAll('SKILL');
    await masterDataService.getAll();

    expect(api.get).toHaveBeenNthCalledWith(1, '/master-data', { params: { type: 'SKILL' } });
    expect(api.get).toHaveBeenNthCalledWith(2, '/master-data', { params: {} });
  });

  it('getTypes_WhenCalled_ShouldCallApiGetTypes', async () => {
    (api.get as Mock).mockResolvedValue({ data: {} });
    await masterDataService.getTypes();
    expect(api.get).toHaveBeenCalledWith('/master-data/types');
  });

  it('getById_WhenCalled_ShouldCallApiGetWithId', async () => {
    (api.get as Mock).mockResolvedValue({ data: {} });
    await masterDataService.getById(5);
    expect(api.get).toHaveBeenCalledWith('/master-data/5');
  });

  it('create_WhenCalled_ShouldPostData', async () => {
    const data = { type: 'SKILL', code: 'GO', name: 'Go' };
    (api.post as Mock).mockResolvedValue({ data: {} });
    await masterDataService.create(data);
    expect(api.post).toHaveBeenCalledWith('/master-data', data);
  });

  it('update_WhenCalled_ShouldPutData', async () => {
    const data = { name: 'Golang', isActive: false };
    (api.put as Mock).mockResolvedValue({ data: {} });
    await masterDataService.update(5, data);
    expect(api.put).toHaveBeenCalledWith('/master-data/5', data);
  });

  it('delete_WhenCalled_ShouldCallApiDelete', async () => {
    (api.delete as Mock).mockResolvedValue({ data: {} });
    await masterDataService.delete(5);
    expect(api.delete).toHaveBeenCalledWith('/master-data/5');
  });
});
