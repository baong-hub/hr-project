import { describe, it, expect, afterEach, vi, type Mock } from 'vitest';
import { notificationService } from './notification.service';
import api from './api.service';

vi.mock('./api.service', () => ({
  default: {
    get: vi.fn(),
    post: vi.fn(),
    put: vi.fn(),
    delete: vi.fn(),
    patch: vi.fn(),
  }
}));

describe('notificationService Unit Tests', () => {
  afterEach(() => {
    vi.clearAllMocks();
  });

  describe('getAll', () => {
    it('getAll_WhenCalled_ShouldCallApiGetWithParams', async () => {
      // Arrange
      const mockParams = { page: 1, pageSize: 10 };
      const mockResponse = { data: { success: true, data: { items: [], meta: { total: 0 } } } };
      (api.get as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await notificationService.getAll(mockParams);

      // Assert
      expect(api.get).toHaveBeenCalledWith('/notifications', { params: mockParams });
      expect(result).toEqual(mockResponse);
    });
  });

  describe('getUnreadCount', () => {
    it('getUnreadCount_WhenCalled_ShouldCallApiGet', async () => {
      // Arrange
      const mockResponse = { data: { success: true, data: { count: 5 } } };
      (api.get as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await notificationService.getUnreadCount();

      // Assert
      expect(api.get).toHaveBeenCalledWith('/notifications/unread-count');
      expect(result).toEqual(mockResponse);
    });
  });

  describe('markAsRead', () => {
    it('markAsRead_WhenCalled_ShouldCallApiPatchWithId', async () => {
      // Arrange
      const notificationId = 123;
      const mockResponse = { data: { success: true, data: true } };
      (api.patch as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await notificationService.markAsRead(notificationId);

      // Assert
      expect(api.patch).toHaveBeenCalledWith(`/notifications/${notificationId}/read`);
      expect(result).toEqual(mockResponse);
    });
  });

  describe('markAllAsRead', () => {
    it('markAllAsRead_WhenCalled_ShouldCallApiPost', async () => {
      // Arrange
      const mockResponse = { data: { success: true, data: true } };
      (api.post as Mock).mockResolvedValue(mockResponse);

      // Act
      const result = await notificationService.markAllAsRead();

      // Assert
      expect(api.post).toHaveBeenCalledWith('/notifications/read-all');
      expect(result).toEqual(mockResponse);
    });
  });

  describe('markAsRead errors', () => {
    // NOTI-FE-005
    it('markAsRead_WhenForbidden_ShouldReject', async () => {
      const error = { response: { status: 403, data: { success: false, error: { code: 'FORBIDDEN' } } } };
      (api.patch as Mock).mockRejectedValue(error);

      await expect(notificationService.markAsRead(5)).rejects.toBe(error);
      expect(api.patch).toHaveBeenCalledWith('/notifications/5/read');
    });
  });
});
