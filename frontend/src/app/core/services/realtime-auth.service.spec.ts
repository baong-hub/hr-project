import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest';

const h = vi.hoisted(() => {
  const handlers: Record<string, () => void> = {};
  const connection = {
    on: vi.fn((name: string, cb: () => void) => { handlers[name] = cb; }),
    onclose: vi.fn(),
    start: vi.fn(() => Promise.resolve()),
    stop: vi.fn(() => Promise.resolve()),
  };
  const builder = {
    withUrl: vi.fn(() => builder),
    withAutomaticReconnect: vi.fn(() => builder),
    configureLogging: vi.fn(() => builder),
    build: vi.fn(() => connection),
  };
  return {
    handlers, connection, builder,
    HubConnectionBuilder: vi.fn(function () { return builder; }),
    isAuthenticated: vi.fn(() => false),
    getCurrentUser: vi.fn(() => Promise.resolve({ id: 1 })),
    refreshAccessToken: vi.fn<() => Promise<string | null>>(),
    announcePermissionsChanged: vi.fn(),
  };
});

vi.mock('@microsoft/signalr', () => ({ HubConnectionBuilder: h.HubConnectionBuilder, LogLevel: { Warning: 3 } }));
vi.mock('./auth.service', () => ({
  authService: { isAuthenticated: h.isAuthenticated, getToken: () => 'T', getCurrentUser: h.getCurrentUser },
}));
vi.mock('./api.service', () => ({
  refreshAccessToken: h.refreshAccessToken,
  announcePermissionsChanged: h.announcePermissionsChanged,
}));

// Mỗi ca dùng một singleton mới (init() chỉ chạy một lần cho mỗi instance)
const loadService = async () => {
  vi.resetModules();
  return (await import('./realtime-auth.service')).realtimeAuthService;
};

describe('realtimeAuthService', () => {
  let addSpy: ReturnType<typeof vi.spyOn>;

  beforeEach(() => {
    vi.clearAllMocks();
    Object.keys(h.handlers).forEach((k) => delete h.handlers[k]);
    addSpy = vi.spyOn(window, 'addEventListener');
  });

  afterEach(() => {
    addSpy.mockRestore();
  });

  // AUTH-FE-021
  it('init_ShouldBeIdempotentAndSkipWhenAnonymous', async () => {
    h.isAuthenticated.mockReturnValue(false);
    const service = await loadService();

    service.init();
    service.init();

    const authListeners = addSpy.mock.calls.filter(([name]) => name === 'app-auth-changed');
    const storageListeners = addSpy.mock.calls.filter(([name]) => name === 'storage');
    expect(authListeners).toHaveLength(1);
    expect(storageListeners).toHaveLength(1);
    expect(h.HubConnectionBuilder).not.toHaveBeenCalled();
    expect(h.connection.start).not.toHaveBeenCalled();
  });

  // AUTH-FE-022
  it('onPermissionsChanged_ShouldRefreshThenReloadUser', async () => {
    h.isAuthenticated.mockReturnValue(true);
    const service = await loadService();
    service.init();
    await vi.waitFor(() => expect(h.connection.start).toHaveBeenCalledTimes(1));
    const onChanged = h.handlers['PermissionsChanged'];
    expect(onChanged).toBeTypeOf('function');
    const authChanged = vi.fn();
    window.addEventListener('app-auth-changed', authChanged);

    // Refresh thành công: tải lại hồ sơ rồi phát app-auth-changed
    h.refreshAccessToken.mockResolvedValueOnce('NEW');
    onChanged();
    await vi.waitFor(() => expect(h.announcePermissionsChanged).toHaveBeenCalledTimes(1));
    expect(h.getCurrentUser).toHaveBeenCalledTimes(1);
    expect(authChanged).toHaveBeenCalled();

    // Refresh thất bại: không tải lại hồ sơ
    h.getCurrentUser.mockClear();
    h.refreshAccessToken.mockResolvedValueOnce(null);
    onChanged();
    await vi.waitFor(() => expect(h.refreshAccessToken).toHaveBeenCalledTimes(2));
    await Promise.resolve();
    expect(h.getCurrentUser).not.toHaveBeenCalled();
    expect(h.announcePermissionsChanged).toHaveBeenCalledTimes(1);

    window.removeEventListener('app-auth-changed', authChanged);
  });
});
