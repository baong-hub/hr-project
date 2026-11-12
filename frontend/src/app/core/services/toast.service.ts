export type ToastType = 'success' | 'error' | 'info' | 'warning';

export interface ToastMessage {
  id: string;
  type: ToastType;
  message: string;
  duration?: number;
}

type Listener = (toast: ToastMessage) => void;

const listeners: Listener[] = [];

// Toast "thành công" chung của axios interceptor được hoãn một nhịp: nếu màn hình tự hiển thị toast riêng
// ngay sau khi request xong (thông báo cụ thể hơn) thì toast chung bị hủy -> không hiện 2 toast cho 1 thao tác.
const GENERIC_TOAST_DELAY_MS = 80;
let pendingGeneric: ReturnType<typeof setTimeout> | null = null;

export const toast = {
  subscribe: (listener: Listener) => {
    listeners.push(listener);
    return () => {
      const index = listeners.indexOf(listener);
      if (index > -1) listeners.splice(index, 1);
    };
  },
  
  show: (type: ToastType, message: string, duration = 3000) => {
    if (pendingGeneric) {
      clearTimeout(pendingGeneric);
      pendingGeneric = null;
    }
    const newToast: ToastMessage = {
      id: Math.random().toString(36).substring(2, 9),
      type,
      message,
      duration
    };
    listeners.forEach(l => l(newToast));
  },
  
  /** Chỉ dùng cho interceptor: toast thành công mặc định, bị thay thế nếu màn hình tự báo kết quả. */
  genericSuccess: (message: string) => {
    if (pendingGeneric) clearTimeout(pendingGeneric);
    pendingGeneric = setTimeout(() => {
      pendingGeneric = null;
      toast.show('success', message);
    }, GENERIC_TOAST_DELAY_MS);
  },

  success: (message: string, duration?: number) => toast.show('success', message, duration),
  error: (message: string, duration?: number) => toast.show('error', message, duration),
  info: (message: string, duration?: number) => toast.show('info', message, duration),
  warning: (message: string, duration?: number) => toast.show('warning', message, duration)
};
