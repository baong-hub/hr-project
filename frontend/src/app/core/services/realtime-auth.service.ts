import * as signalR from '@microsoft/signalr';
import { authService } from './auth.service';
import { refreshAccessToken, announcePermissionsChanged } from './api.service';

/**
 * Kết nối /hubs/notifications để nhận thay đổi quyền theo thời gian thực.
 *
 * Khi quản trị viên đổi vai trò / quyền của tài khoản (từ bất kỳ máy nào), mọi máy, mọi tab đang mở tài khoản
 * đó nhận "PermissionsChanged" -> tự refresh token (không phải đăng nhập lại), tải lại hồ sơ + menu
 * và hiện banner "Quyền của bạn đã được cập nhật".
 * Máy đang offline / mất kết nối realtime vẫn an toàn: request kế tiếp nhận 401 permissions-changed,
 * interceptor trong api.service refresh rồi gửi lại request.
 */
class RealtimeAuthService {
  private connection: signalR.HubConnection | null = null;
  private starting: Promise<void> | null = null;
  private retryTimer: ReturnType<typeof setTimeout> | null = null;
  private initialized = false;

  init() {
    if (this.initialized) return;
    this.initialized = true;

    window.addEventListener('app-auth-changed', () => this.sync());
    // Tab khác vừa làm mới token / hồ sơ (cùng localStorage): đồng bộ giao diện tab này
    window.addEventListener('storage', (e) => {
      if (e.key === 'user' || e.key === 'token') {
        window.dispatchEvent(new Event('app-auth-changed'));
      }
    });
    this.sync();
  }

  private sync() {
    if (authService.isAuthenticated()) {
      void this.start();
    } else {
      void this.stop();
    }
  }

  private async start() {
    if (this.connection || this.starting) return;

    const connection = new signalR.HubConnectionBuilder()
      .withUrl('/hubs/notifications', {
        // Luôn đọc token mới nhất (token có thể vừa được refresh sau khi quyền đổi)
        accessTokenFactory: () => authService.getToken() || '',
      })
      .withAutomaticReconnect()
      .configureLogging(signalR.LogLevel.Warning)
      .build();

    connection.on('PermissionsChanged', () => {
      void this.handlePermissionsChanged();
    });

    connection.onclose(() => {
      if (this.connection === connection) this.connection = null;
      this.scheduleRetry();
    });

    this.connection = connection;
    this.starting = connection
      .start()
      .catch(() => {
        if (this.connection === connection) this.connection = null;
        this.scheduleRetry();
      })
      .finally(() => {
        this.starting = null;
      });
    await this.starting;
  }

  private scheduleRetry() {
    if (this.retryTimer || !authService.isAuthenticated()) return;
    this.retryTimer = setTimeout(async () => {
      this.retryTimer = null;
      if (!authService.isAuthenticated()) return;
      // Lỗi kết nối có thể do token cũ (quyền đã đổi khi đang offline): làm mới rồi kết nối lại
      await refreshAccessToken();
      void this.start();
    }, 15000);
  }

  private async stop() {
    if (this.retryTimer) {
      clearTimeout(this.retryTimer);
      this.retryTimer = null;
    }
    const connection = this.connection;
    this.connection = null;
    if (connection) {
      await connection.stop().catch(() => {});
    }
  }

  private async handlePermissionsChanged() {
    const token = await refreshAccessToken();
    if (!token) return; // refresh token hết hạn / bị thu hồi: lần gọi API kế tiếp sẽ đưa về trang đăng nhập
    await authService.getCurrentUser(); // hồ sơ đầy đủ (vai trò, quyền, công ty) theo quyền mới
    window.dispatchEvent(new Event('app-auth-changed'));
    announcePermissionsChanged();
  }
}

export const realtimeAuthService = new RealtimeAuthService();
