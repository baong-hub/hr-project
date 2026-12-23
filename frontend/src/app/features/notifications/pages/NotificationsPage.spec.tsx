import { describe, it, expect, beforeEach, afterEach, vi, type Mock } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { NotificationsPage } from './NotificationsPage';
import { notificationService } from '../../../core/services/notification.service';

vi.mock('react-router-dom', () => ({ useNavigate: () => vi.fn() }));

vi.mock('react-i18next', async (importOriginal) => ({
  ...(await importOriginal<typeof import('react-i18next')>()),
  useTranslation: () => ({
    t: (key: string, def?: unknown) =>
      typeof def === 'string' ? def : ((def as { defaultValue?: string } | undefined)?.defaultValue ?? key),
  }),
}));

vi.mock('../../../core/services/notification.service', () => ({
  notificationService: {
    getAll: vi.fn(),
    getUnreadCount: vi.fn(),
    markAsRead: vi.fn(),
    markAllAsRead: vi.fn(),
  },
}));

vi.mock('../../../core/services/toast.service', () => ({
  toast: { success: vi.fn(), error: vi.fn(), info: vi.fn(), warning: vi.fn() },
}));

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const notif = (id: number, isRead: boolean) => ({
  id,
  title: `Thông báo ${id}`,
  content: 'Nội dung',
  notificationType: 'JOB_ALERT',
  isRead,
  createdAt: '2026-12-20T09:00:00',
});

describe('NotificationsPage', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    (notificationService.getAll as Mock).mockResolvedValue({
      data: { success: true, data: { items: [notif(1, false), notif(2, false), notif(3, true)], meta: { total: 3, totalPages: 1 } } },
    });
    (notificationService.markAllAsRead as Mock).mockResolvedValue({ data: { success: true, data: true } });
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.clearAllMocks();
  });

  const markAllButton = () =>
    Array.from(container.querySelectorAll('button')).find(b => b.textContent?.includes('Đánh dấu tất cả đã đọc'));
  const unreadDots = () => container.querySelectorAll('[class*="unreadDot"]');

  // NOTI-FE-013
  it('NotificationsPage_BamDanhDauTatCa_MoiMucDaDoc', async () => {
    await act(async () => {
      root.render(<NotificationsPage />);
    });
    expect(unreadDots()).toHaveLength(2);
    expect(markAllButton()).toBeDefined();

    await act(async () => {
      markAllButton()!.click();
    });

    expect(notificationService.markAllAsRead).toHaveBeenCalledTimes(1);
    expect(unreadDots()).toHaveLength(0);
    expect(markAllButton()).toBeUndefined();
  });
});
