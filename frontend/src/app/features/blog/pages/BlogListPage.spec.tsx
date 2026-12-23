import { describe, it, expect, beforeEach, afterEach, vi, type Mock } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { BlogListPage } from './BlogListPage';
import { articlesService } from '../../../core/services/articles.service';

vi.mock('../../../core/services/articles.service', () => ({
  articlesService: { getArticles: vi.fn(), getCategories: vi.fn(), getArticleBySlug: vi.fn() },
}));
vi.mock('../../../shared/components/SeoHead', () => ({ SeoHead: () => null }));

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

describe('BlogListPage', () => {
  let container: HTMLDivElement;
  let root: Root;

  const click = async (el: Element) => {
    await act(async () => {
      el.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    });
  };
  const button = (text: string) =>
    Array.from(container.querySelectorAll('button')).find((b) => b.textContent?.trim().startsWith(text))!;
  const lastCall = () => (articlesService.getArticles as Mock).mock.calls.at(-1)![0];

  beforeEach(() => {
    window.scrollTo = vi.fn() as unknown as typeof window.scrollTo;
    (articlesService.getCategories as Mock).mockResolvedValue(['Kỹ năng mềm', 'Bí quyết viết CV']);
    (articlesService.getArticles as Mock).mockResolvedValue({
      items: [{ id: 1, title: 'Bài 1', slug: 'bai-1', summary: 's', category: 'Kỹ năng mềm', tags: [], authorName: 'A',
        publishedAt: '2026-12-01T00:00:00', viewCount: 0, readingTimeMinutes: 5 }],
      meta: { page: 1, pageSize: 15, total: 40, totalPages: 3 },
    });
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.clearAllMocks();
  });

  it('chonDanhMucTimKiemDoiTrang_GoiGetArticlesDungThamSo', async () => {
    await act(async () => {
      root.render(<MemoryRouter initialEntries={['/blog']}><BlogListPage /></MemoryRouter>);
    });
    expect(lastCall()).toEqual({ category: undefined, search: undefined, page: 1, pageSize: 15 });

    await click(button('Kỹ năng mềm'));
    expect(lastCall()).toMatchObject({ category: 'Kỹ năng mềm', page: 1 });

    const input = container.querySelector('input[placeholder^="Tìm bài viết"]') as HTMLInputElement;
    await act(async () => {
      const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!;
      setter.call(input, '  phỏng vấn ');
      input.dispatchEvent(new Event('input', { bubbles: true }));
    });
    await act(async () => {
      input.form!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    });
    expect(lastCall()).toMatchObject({ category: 'Kỹ năng mềm', search: 'phỏng vấn', page: 1 });

    await click(button('Sau'));
    expect(lastCall()).toEqual({ category: 'Kỹ năng mềm', search: 'phỏng vấn', page: 2, pageSize: 15 });
  });
});
