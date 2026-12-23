import { describe, it, expect, afterEach, vi, type Mock } from 'vitest';
import { articlesService } from './articles.service';
import api from './api.service';

vi.mock('./api.service', () => ({
  default: { get: vi.fn(), post: vi.fn(), put: vi.fn(), delete: vi.fn(), patch: vi.fn() },
}));

describe('articlesService', () => {
  afterEach(() => vi.clearAllMocks());

  it('getArticles_WhenCalled_ShouldCallApiGetWithParams', async () => {
    const params = { category: 'Kỹ năng mềm', search: 'cv', page: 2, pageSize: 9, sortBy: 'popular' as const };
    const paged = { items: [{ id: 1 }], meta: { page: 2, pageSize: 9, total: 10, totalPages: 2 } };
    (api.get as Mock).mockResolvedValue({ data: { success: true, data: paged } });

    const result = await articlesService.getArticles(params);

    expect(api.get).toHaveBeenCalledWith('/articles', { params });
    expect(result).toEqual(paged);
  });

  it('getArticles_KhongCoData_TraKetQuaRongMacDinh', async () => {
    (api.get as Mock).mockResolvedValue({ data: { success: true } });

    const result = await articlesService.getArticles();

    expect(result).toEqual({ items: [], meta: { page: 1, pageSize: 9, total: 0, totalPages: 0 } });
  });

  it('getArticleBySlug_WhenCalled_ShouldCallApiGetWithSlug', async () => {
    const detail = { id: 1, slug: 'viet-cv', contentHtml: '<p>x</p>' };
    (api.get as Mock).mockResolvedValue({ data: { success: true, data: detail } });

    const result = await articlesService.getArticleBySlug('viet-cv');

    expect(api.get).toHaveBeenCalledWith('/articles/viet-cv');
    expect(result).toEqual(detail);
  });

  it('getCategories_WhenCalled_ShouldReturnList', async () => {
    (api.get as Mock).mockResolvedValueOnce({ data: { success: true, data: ['Kỹ năng mềm', 'Bí quyết viết CV'] } });
    (api.get as Mock).mockResolvedValueOnce({ data: { success: true } });

    const list = await articlesService.getCategories();
    const empty = await articlesService.getCategories();

    expect(api.get).toHaveBeenCalledWith('/articles/categories');
    expect(list).toEqual(['Kỹ năng mềm', 'Bí quyết viết CV']);
    expect(empty).toEqual([]);
  });
});
