import { describe, it, expect, beforeEach, afterEach, vi, type Mock } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { AiChatWidget } from './AiChatWidget';
import { aiService } from '../../../core/services/ai.service';

vi.mock('../../../core/services/ai.service', () => ({
  aiService: { chat: vi.fn() },
}));

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const setInputValue = (input: HTMLInputElement, value: string) => {
  const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!;
  setter.call(input, value);
  input.dispatchEvent(new Event('input', { bubbles: true }));
};

describe('AiChatWidget (INTG)', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(async () => {
    Element.prototype.scrollIntoView = vi.fn();
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    await act(async () => {
      root.render(
        <MemoryRouter>
          <AiChatWidget isAuthenticated />
        </MemoryRouter>
      );
    });
    // Mở cửa sổ chat
    const trigger = container.querySelector('button[title="Trợ lý AI Tuyển dụng"]') as HTMLButtonElement;
    await act(async () => {
      trigger.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    });
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.clearAllMocks();
    vi.useRealTimers();
  });

  const input = () => container.querySelector('input[type="text"]') as HTMLInputElement;
  const sendBtn = () => container.querySelector('button[title="Gửi"]') as HTMLButtonElement;

  // INTG-FE-008
  it('AiChatWidget không gửi tin nhắn rỗng', async () => {
    expect(sendBtn().disabled).toBe(true);

    await act(async () => setInputValue(input(), '   '));
    expect(sendBtn().disabled).toBe(true);

    await act(async () => {
      input().dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));
      sendBtn().dispatchEvent(new MouseEvent('click', { bubbles: true }));
    });

    expect(aiService.chat).not.toHaveBeenCalled();
  });

  // INTG-FE-009
  it('AiChatWidget hiển thị câu trả lời và trạng thái đang tải', async () => {
    vi.useFakeTimers();
    (aiService.chat as Mock).mockImplementation(
      () => new Promise((resolve) =>
        setTimeout(() => resolve({ data: { success: true, data: { reply: 'Hãy nêu rõ kinh nghiệm.' } } }), 100))
    );

    await act(async () => setInputValue(input(), 'Làm sao viết CV?'));
    await act(async () => {
      sendBtn().dispatchEvent(new MouseEvent('click', { bubbles: true }));
    });

    // Đang tải: ô nhập bị khoá, chưa có câu trả lời
    expect(aiService.chat).toHaveBeenCalledWith({ message: 'Làm sao viết CV?' });
    expect(input().disabled).toBe(true);
    expect(container.textContent).toContain('Làm sao viết CV?');
    expect(container.textContent).not.toContain('Hãy nêu rõ kinh nghiệm.');

    await act(async () => {
      await vi.advanceTimersByTimeAsync(100);
    });

    expect(container.textContent).toContain('Hãy nêu rõ kinh nghiệm.');
    expect(input().disabled).toBe(false);
  });
});
