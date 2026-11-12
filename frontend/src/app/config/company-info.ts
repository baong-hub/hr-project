export interface CompanyInfo {
  name: string;
  legalName: string;
  address: string;
  phone: string;
  email: string;
  taxCode: string;
  operatingHours: string;
}

/**
 * Thông tin pháp lý / liên hệ của đơn vị vận hành — NGUỒN DUY NHẤT cho Footer, Giới thiệu, Liên hệ, Điều khoản.
 * Có thể ghi đè theo môi trường bằng biến VITE_COMPANY_* (xem frontend/.env.example) mà không cần sửa code.
 * LƯU Ý: giá trị mặc định dưới đây là dữ liệu mẫu — cần thay bằng thông tin đăng ký kinh doanh thật trước khi go-live.
 */
const env = import.meta.env;
export const COMPANY_INFO: CompanyInfo = {
  name: env.VITE_COMPANY_NAME || 'HR Portal',
  legalName: env.VITE_COMPANY_LEGAL_NAME || 'Công ty TNHH Công nghệ & Nhân sự HR Portal',
  address: env.VITE_COMPANY_ADDRESS || 'Tầng 8, Tòa nhà Innovation Center, 123 Nguyễn Huệ, Phường Bến Nghé, Quận 1, TP. Hồ Chí Minh',
  phone: env.VITE_COMPANY_PHONE || '1900 6868 - (028) 7300 8888',
  email: env.VITE_COMPANY_EMAIL || 'support@hrportal.vn',
  taxCode: env.VITE_COMPANY_TAX_CODE || '0316889999',
  operatingHours: env.VITE_COMPANY_HOURS || 'Thứ Hai - Thứ Sáu (8:00 - 17:30)',
};

/** Số điện thoại đầu tiên dạng tel: (bỏ khoảng trắng / ký tự định dạng) */
export const COMPANY_TEL_HREF = 'tel:' + COMPANY_INFO.phone.split(/[-–]/)[0].replace(/[^\d+]/g, '');
