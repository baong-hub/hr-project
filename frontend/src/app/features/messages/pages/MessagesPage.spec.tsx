import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { MessagesPage } from './MessagesPage';
import { messagesService } from '../services/messages.service';
import { chatSignalRService } from '../../../core/services/signalr.service';

vi.mock('../services/messages.service', () => ({
  messagesService: { getConversations: vi.fn(), getConversationById: vi.fn(), sendMessage: vi.fn(), markAsRead: vi.fn() },
}));
vi.mock('../../../core/services/signalr.service', () => ({
  chatSignalRService: {
    startConnection: vi.fn(), stopConnection: vi.fn(), joinConversation: vi.fn(), leaveConversation: vi.fn(),
    registerMessageCallback: vi.fn(),
  },
}));
vi.mock('../../../core/services/auth.service', () => ({
  authService: { getUser: () => ({ id: 42, role: 'CANDIDATE', roles: ['Ứng viên'] }) },
}));
vi.mock('../../../core/services/toast.service', () => ({
  toast: { success: vi.fn(), error: vi.fn(), info: vi.fn(), warning: vi.fn() },
}));

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
Element.prototype.scrollIntoView = Element.prototype.scrollIntoView || (() => {});

const convo = {
  id: 3, jobTitle: 'Backend .NET', companyName: 'Demo', candidateUserId: 42, candidateName: 'Minh Anh',
  employerUserId: 43, employerName: 'Thu Hà', lastMessageAt: '2026-12-30T12:00:00', lastMessageContent: 'Chào bạn', unreadCount: 0,
};
const sentMsg = {
  id: 99, conversationId: 3, senderId: 42, senderName: 'Minh Anh', content: 'Em xác nhận tham gia phỏng vấn',
  isRead: true, sentAt: '2026-12-30T12:07:00', isMine: true,
};
const flush = () => act(async () => { await new Promise((r) => setTimeout(r, 0)); });

/** Tin nhắn vừa gửi chỉ hiện một lần dù SignalR đẩy về trước khi API /messages/send trả lời. */
describe('MessagesPage – gửi tin nhắn', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(async () => {
    vi.mocked(messagesService.getConversations).mockResolvedValue({ data: { success: true, data: [convo] } } as never);
    vi.mocked(messagesService.getConversationById).mockResolvedValue({ data: { success: true, data: { ...convo, messages: [] } } } as never);
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    act(() => {
      root.render(<MemoryRouter initialEntries={['/messages?conversationId=3']}><MessagesPage /></MemoryRouter>);
    });
    await flush(); await flush();
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.clearAllMocks();
  });

  const typeAndSend = async (text: string) => {
    const input = container.querySelector<HTMLInputElement>('input[placeholder^="Nhập nội dung tin nhắn"]')
      ?? container.querySelector<HTMLTextAreaElement>('textarea');
    expect(input).not.toBeNull();
    const setter = Object.getOwnPropertyDescriptor(Object.getPrototypeOf(input!), 'value')!.set!;
    act(() => {
      setter.call(input, text);
      input!.dispatchEvent(new Event('input', { bubbles: true }));
    });
    await act(async () => {
      input!.closest('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    });
    await flush();
  };

  // Chỉ đếm bong bóng tin nhắn trong khung chat (ô xem trước ở danh sách hội thoại cũng chứa nội dung)
  const count = (text: string) => [...container.querySelectorAll('[class*="bubble"]')].filter((e) => e.textContent!.includes(text)).length;

  it('SignalR đến trước phản hồi API: tin nhắn không bị hiện 2 lần', async () => {
    const onIncoming = vi.mocked(chatSignalRService.registerMessageCallback).mock.calls.at(-1)![0];
    vi.mocked(messagesService.sendMessage).mockImplementation(async () => {
      act(() => onIncoming(sentMsg)); // hub đẩy tin về trước
      return { data: { success: true, data: sentMsg } } as never;
    });

    await typeAndSend(sentMsg.content);

    expect(messagesService.sendMessage).toHaveBeenCalledTimes(1);
    expect(count(sentMsg.content)).toBe(1);
  });

  it('không có SignalR: tin nhắn vẫn hiện sau khi API trả lời', async () => {
    vi.mocked(messagesService.sendMessage).mockResolvedValue({ data: { success: true, data: sentMsg } } as never);

    await typeAndSend(sentMsg.content);

    expect(count(sentMsg.content)).toBe(1);
  });
});
