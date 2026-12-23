import { describe, it, expect, beforeEach, afterEach, vi, type Mock } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { ContactPage } from './ContactPage';
import api from '../../core/services/api.service';
import { authService } from '../../core/services/auth.service';

vi.mock('../../core/services/api.service', () => ({
  default: { get: vi.fn(), post: vi.fn(), put: vi.fn(), delete: vi.fn(), patch: vi.fn() },
}));

vi.mock('../../core/services/auth.service', () => ({
  authService: { getUser: vi.fn() },
}));

vi.mock('../../shared/components/SeoHead', () => ({ SeoHead: () => null }));

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const SKIP_TOAST_HEADERS = { headers: { 'X-Skip-Success-Toast': 'true', 'X-Skip-Error-Toast': 'true' } };

describe('ContactPage', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    (authService.getUser as Mock).mockReturnValue(null);
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.clearAllMocks();
  });

  const render = (url = '/contact') =>
    act(() => {
      root.render(
        <MemoryRouter initialEntries={[url]}>
          <ContactPage />
        </MemoryRouter>,
      );
    });

  const input = (id: string) => container.querySelector<HTMLInputElement>(`#${id}`)!;
  const button = () => container.querySelector<HTMLButtonElement>('button[type="submit"]')!;

  /** Đặt giá trị cho input/select/textarea có kiểm soát (React lắng nghe sự kiện input/change). */
  const setValue = (id: string, value: string) => {
    const el = container.querySelector<HTMLInputElement | HTMLTextAreaElement | HTMLSelectElement>(`#${id}`)!;
    const proto = Object.getPrototypeOf(el);
    Object.getOwnPropertyDescriptor(proto, 'value')!.set!.call(el, value);
    act(() => {
      el.dispatchEvent(new Event(el.tagName === 'SELECT' ? 'change' : 'input', { bubbles: true }));
    });
  };

  const fillValid = () => {
    setValue('fullName', 'Nguyễn Văn A');
    setValue('email', 'a@example.com');
    setValue('message', 'Tôi cần hỗ trợ đăng nhập.');
  };

  const submit = async () => {
    await act(async () => {
      container.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    });
  };

  const axiosError = (status: number, data: unknown) => ({ isAxiosError: true, response: { status, data } });

  // CONT-FE-001
  it('ContactPage_NguoiDungDaDangNhap_DienSanHoTenVaEmail', () => {
    (authService.getUser as Mock).mockReturnValue({ fullName: 'Lê Văn C', email: 'c@example.com' });
    render();
    expect(input('fullName').value).toBe('Lê Văn C');
    expect(input('email').value).toBe('c@example.com');

    act(() => root.unmount());
    root = createRoot(container);
    (authService.getUser as Mock).mockReturnValue(null);
    render();
    expect(input('fullName').value).toBe('');
    expect(input('email').value).toBe('');
  });

  // CONT-FE-002
  it('ContactPage_QueryTopic_ChonSanChuDe', () => {
    render('/contact?topic=sales');
    expect(input('topic').value).toBe('SALES');

    act(() => root.unmount());
    root = createRoot(container);
    render('/contact?topic=abc');
    expect(input('topic').value).toBe('SUPPORT');
  });

  // CONT-FE-003
  it('ContactPage_GuiThanhCong_HienMaYeuCau', async () => {
    (api.post as Mock).mockResolvedValue({ data: { success: true, data: { id: 42, emailSent: true } } });
    render();
    fillValid();

    await submit();

    expect(api.post).toHaveBeenCalledWith('/contact', {
      fullName: 'Nguyễn Văn A',
      email: 'a@example.com',
      phone: '',
      topic: 'SUPPORT',
      message: 'Tôi cần hỗ trợ đăng nhập.',
    }, SKIP_TOAST_HEADERS);
    expect(container.textContent).toContain('#42');
    expect(container.textContent).toContain('Cảm ơn bạn đã gửi yêu cầu');

    // emailSent = false → thông điệp email chưa gửi được
    act(() => root.unmount());
    root = createRoot(container);
    (api.post as Mock).mockResolvedValue({ data: { success: true, data: { id: 43, emailSent: false } } });
    render();
    fillValid();
    await submit();
    expect(container.textContent).toContain('#43');
    expect(container.textContent).toContain('email thông báo chưa gửi được');
  });

  // CONT-FE-004
  it('ContactPage_LoiValidation_HienChiTietTheoNhanTruong', async () => {
    (api.post as Mock).mockRejectedValue(axiosError(400, {
      success: false,
      error: {
        code: 'VALIDATION_FAILED',
        message: 'Dữ liệu không hợp lệ.',
        details: [
          { field: 'Email', message: 'Email không hợp lệ.' },
          { field: 'Message', message: 'Nội dung tối thiểu 10 ký tự.' },
        ],
      },
    }));
    render();
    fillValid();

    await submit();

    const alert = container.querySelector('[role="alert"]')!;
    expect(alert.textContent).toBe('Email liên hệ: Email không hợp lệ. Nội dung chi tiết: Nội dung tối thiểu 10 ký tự.');
  });

  // CONT-FE-005
  it('ContactPage_LoiKhongCoChiTiet_HienThongBaoChung', async () => {
    (api.post as Mock).mockRejectedValue(axiosError(429, { success: false, error: { code: 'TOO_MANY', message: 'Bạn gửi quá nhanh.' } }));
    render();
    fillValid();
    await submit();
    expect(container.querySelector('[role="alert"]')!.textContent).toBe('Bạn gửi quá nhanh.');

    (api.post as Mock).mockRejectedValue(axiosError(500, ''));
    await submit();
    expect(container.querySelector('[role="alert"]')!.textContent).toBe('Không thể gửi yêu cầu. Vui lòng thử lại.');
  });

  // CONT-FE-006
  it('ContactPage_DangGui_VoHieuHoaNutGui', async () => {
    let reject!: (e: unknown) => void;
    (api.post as Mock).mockReturnValue(new Promise((_, r) => { reject = r; }));
    render();
    fillValid();

    await submit();

    expect(button().disabled).toBe(true);
    expect(button().textContent).toBe('Đang gửi...');
    expect(api.post).toHaveBeenCalledTimes(1);

    await act(async () => {
      reject(axiosError(500, ''));
    });

    expect(button().disabled).toBe(false);
    expect(button().textContent).toBe('Gửi yêu cầu');
  });
});
