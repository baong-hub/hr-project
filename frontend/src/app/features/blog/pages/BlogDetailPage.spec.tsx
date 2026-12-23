import { describe, it, expect, beforeEach, afterEach, vi, type Mock } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter, Routes, Route } from 'react-router-dom';
import { BlogDetailPage } from './BlogDetailPage';
import { articlesService } from '../../../core/services/articles.service';
import { jobsService } from '../../../core/services/jobs.service';

vi.mock('../../../core/services/articles.service', () => ({
  articlesService: { getArticleBySlug: vi.fn(), getArticles: vi.fn(), getCategories: vi.fn() },
}));
vi.mock('../../../core/services/jobs.service', () => ({ jobsService: { getJobs: vi.fn() } }));
vi.mock('../../../core/services/toast.service', () => ({
  toast: { success: vi.fn(), error: vi.fn(), info: vi.fn(), warning: vi.fn() },
}));
vi.mock('../../../shared/components/SeoHead', () => ({ SeoHead: () => null }));

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

describe('BlogDetailPage', () => {
  let container: HTMLDivElement;
  let root: Root;

  const render = async () => {
    await act(async () => {
      root.render(
        <MemoryRouter initialEntries={['/blog/viet-cv']}>
          <Routes>
            <Route path="/blog/:slug" element={<BlogDetailPage />} />
          </Routes>
        </MemoryRouter>
      );
    });
  };

  beforeEach(() => {
    (jobsService.getJobs as Mock).mockResolvedValue({ data: { data: { items: [] } } });
    vi.spyOn(console, 'error').mockImplementation(() => {});
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.restoreAllMocks();
    vi.clearAllMocks();
  });

  it('contentHtmlCoScriptVaOnerror_DuocLamSachTruocKhiRender', async () => {
    (articlesService.getArticleBySlug as Mock).mockResolvedValue({
      id: 1, title: 'Viết CV', slug: 'viet-cv', summary: 'Tóm tắt', category: 'Bí quyết viết CV', tags: ['cv'],
      authorName: 'BBT', publishedAt: '2026-12-01T00:00:00', viewCount: 1, readingTimeMinutes: 5,
      contentHtml: '<p id="safe">Nội dung an toàn</p><script>window.__xss = 1</script><img src="x" onerror="window.__xss = 2">',
      createdAt: '2026-12-01T00:00:00', updatedAt: '2026-12-01T00:00:00',
    });

    await render();

    expect(articlesService.getArticleBySlug).toHaveBeenCalledWith('viet-cv');
    expect(container.querySelector('#safe')?.textContent).toBe('Nội dung an toàn');
    expect(container.querySelector('script')).toBeNull();
    expect(container.innerHTML).not.toMatch(/onerror/i);
    expect((window as { __xss?: number }).__xss).toBeUndefined();
  });

  it('api404_HienKhongTimThayBaiViet', async () => {
    (articlesService.getArticleBySlug as Mock).mockRejectedValue({ response: { status: 404 } });

    await render();

    expect(container.textContent).toContain('Không tìm thấy bài viết');
  });
});
