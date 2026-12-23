import { describe, it, expect, beforeEach, afterEach, vi, type Mock } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { NotificationBell } from './NotificationBell';
import { notificationService } from '../../../../core/services/notification.service';

const navigate = vi.fn();

vi.mock('react-router-dom', () => ({ useNavigate: () => navigate }));

vi.mock('react-i18next', async (importOriginal) => ({
  ...(await importOriginal<typeof import('react-i18next')>()),
  useTranslation: () => ({
    t: (key: string, def?: unknown) =>
      typeof def === 'string' ? def : ((def as { defaultValue?: string } | undefined)?.defaultValue ?? key),
  }),
}));

vi.mock('../../../../core/services/notification.service', () => ({
  notificationService: {
    getAll: vi.fn(),
    getUnreadCount: vi.fn(),
    markAsRead: vi.fn(),
    markAllAsRead: vi.fn(),
  },
}));

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const notif = (id: number) => ({
  id,
  title: `Thông báo ${id}`,
  content: 'Nội dung',
  notificationType: 'APPLICATION_STATUS',
  isRead: false,
  redirectUrl: `/applications/${id}`,
  createdAt: new Date().toISOString(),
});

describe('NotificationBell', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    let unread = 3;
    (notificationService.getUnreadCount as Mock).mockImplementation(async () => ({ data: { success: true, data: { count: unread } } }));
    (notificationService.getAll as Mock).mockResolvedValue({
      data: { success: true, data: { items: [notif(1), notif(2), notif(3)], meta: { total: 3 } } },
    });
    (notificationService.markAsRead as Mock).mockImplementation(async () => {
      unread--;
      return { data: { success: true, data: true } };
    });
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.clearAllMocks();
  });

  const badge = () => container.querySelector('button[title="Thông báo"] span');

  // NOTI-FE-012
  it('NotificationBell_Co3ChuaDoc_BamThongBao_GiamBadgeVaDieuHuong', async () => {
    await act(async () => {
      root.render(<NotificationBell />);
    });
    expect(badge()?.textContent).toBe('3');

    await act(async () => {
      container.querySelector<HTMLButtonElement>('button[title="Thông báo"]')!.click();
    });
    const title = Array.from(container.querySelectorAll('span')).find(s => s.textContent === 'Thông báo 2');
    expect(title).toBeDefined();

    await act(async () => {
      title!.click(); // sự kiện click nổi lên mục thông báo
    });

    expect(notificationService.markAsRead).toHaveBeenCalledWith(2);
    expect(badge()?.textContent).toBe('2');
    expect(navigate).toHaveBeenCalledWith('/applications/2');
  });
});
