import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest';

type Handler = (payload: unknown) => void;

const hub = vi.hoisted(() => {
  const state = {
    connection: null as null | {
      state: string;
      start: ReturnType<typeof vi.fn>;
      stop: ReturnType<typeof vi.fn>;
      invoke: ReturnType<typeof vi.fn>;
      on: ReturnType<typeof vi.fn>;
      handlers: Record<string, (payload: unknown) => void>;
    },
    builds: 0,
    failStart: 0,
    withUrl: vi.fn(),
    withAutomaticReconnect: vi.fn(),
  };
  return state;
});

vi.mock('@microsoft/signalr', () => {
  class HubConnectionBuilder {
    withUrl(url: string, options: unknown) {
      hub.withUrl(url, options);
      return this;
    }
    withAutomaticReconnect() {
      hub.withAutomaticReconnect();
      return this;
    }
    build() {
      hub.builds++;
      const handlers: Record<string, Handler> = {};
      hub.connection = {
        state: 'Disconnected',
        handlers,
        start: vi.fn(async () => {
          if (hub.failStart > 0) {
            hub.failStart--;
            throw new Error('network');
          }
          hub.connection!.state = 'Connected';
        }),
        stop: vi.fn(async () => {
          hub.connection!.state = 'Disconnected';
        }),
        invoke: vi.fn(async () => undefined),
        on: vi.fn((name: string, cb: Handler) => {
          handlers[name] = cb;
        }),
      };
      return hub.connection;
    }
  }
  return {
    HubConnectionBuilder,
    HubConnectionState: { Connected: 'Connected', Disconnected: 'Disconnected' },
  };
});

vi.mock('./auth.service', () => ({
  authService: { getToken: vi.fn(() => 'token-123') },
}));

/** Mỗi test lấy một instance mới (service là singleton giữ trạng thái kết nối). */
const loadService = async () => {
  vi.resetModules();
  return (await import('./signalr.service')).chatSignalRService;
};

describe('chatSignalRService', () => {
  beforeEach(() => {
    hub.connection = null;
    hub.builds = 0;
    hub.failStart = 0;
    hub.withUrl.mockClear();
    hub.withAutomaticReconnect.mockClear();
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  // NOTI-FE-006
  it('startConnection_WhenNotConnected_ShouldBuildChatHub', async () => {
    const service = await loadService();

    await service.startConnection();

    expect(hub.builds).toBe(1);
    const [url, options] = hub.withUrl.mock.calls[0] as [string, { accessTokenFactory: () => string }];
    expect(url).toBe('/hubs/chat');
    expect(options.accessTokenFactory()).toBe('token-123');
    expect(hub.withAutomaticReconnect).toHaveBeenCalledTimes(1);
    expect(hub.connection!.on).toHaveBeenCalledWith('ReceiveMessage', expect.any(Function));
    expect(hub.connection!.start).toHaveBeenCalledTimes(1);
  });

  // NOTI-FE-007
  it('startConnection_WhenConnected_ShouldNoop', async () => {
    const service = await loadService();
    await service.startConnection();

    await service.startConnection();

    expect(hub.builds).toBe(1);
  });

  // NOTI-FE-008
  it('startConnection_WhenStartFails_ShouldRetryAfter5s', async () => {
    vi.useFakeTimers();
    const errorSpy = vi.spyOn(console, 'error').mockImplementation(() => {});
    const service = await loadService();
    hub.failStart = 1;

    await service.startConnection();

    expect(errorSpy).toHaveBeenCalledWith('Error starting Chat SignalR connection:', expect.any(Error));
    expect(hub.builds).toBe(1);
    await vi.advanceTimersByTimeAsync(4999);
    expect(hub.builds).toBe(1);
    await vi.advanceTimersByTimeAsync(1);
    expect(hub.builds).toBe(2);
    expect(hub.connection!.state).toBe('Connected');
  });

  // NOTI-FE-009
  it('onReceiveMessage_ShouldInvokeCallbackAndDispatchEvent', async () => {
    const service = await loadService();
    const callback = vi.fn();
    service.registerMessageCallback(callback);
    const listener = vi.fn();
    window.addEventListener('app-chat-message-received', listener);
    await service.startConnection();

    const payload = { id: 1, content: 'Xin chào' };
    hub.connection!.handlers['ReceiveMessage'](payload);

    expect(callback).toHaveBeenCalledWith(payload);
    expect(listener).toHaveBeenCalledTimes(1);
    expect((listener.mock.calls[0][0] as CustomEvent).detail).toEqual(payload);
    window.removeEventListener('app-chat-message-received', listener);
  });

  // NOTI-FE-010
  it('joinLeaveConversation_WhenConnected_ShouldInvokeHub', async () => {
    const service = await loadService();
    await service.startConnection();

    await service.joinConversation(42);
    await service.leaveConversation(42);

    expect(hub.connection!.invoke).toHaveBeenCalledWith('JoinConversation', 42);
    expect(hub.connection!.invoke).toHaveBeenCalledWith('LeaveConversation', 42);

    // currentConversationId đã bị xoá: kết nối lại không tự join lại cuộc hội thoại 42
    await service.stopConnection();
    await service.startConnection();
    expect(hub.connection!.invoke).not.toHaveBeenCalled();
  });

  // NOTI-FE-011
  it('stopConnection_ShouldResetState', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => {});
    const service = await loadService();
    await service.startConnection();
    const first = hub.connection!;
    first.stop.mockRejectedValueOnce(new Error('stop failed'));

    await service.stopConnection();

    expect(first.stop).toHaveBeenCalledTimes(1);
    // connection = null: startConnection tạo kết nối mới
    await service.startConnection();
    expect(hub.builds).toBe(2);
  });
});
