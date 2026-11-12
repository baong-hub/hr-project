import React from 'react';
import { Link } from 'react-router-dom';
import { Mail, Phone, MapPin } from 'lucide-react';
import styles from './PublicFooter.module.scss';
import logoImg from '@/assets/logo.png';
import { authService } from '../../core/services/auth.service';
import { COMPANY_INFO, COMPANY_TEL_HREF } from '../../config/company-info';

// Link mạng xã hội chính thức: chỉ hiển thị mục đã điền (không đưa link giả lên trang công khai)
const SOCIAL_LINKS: { key: string; href: string; label: string; icon: React.ReactNode }[] = [
  { key: 'facebook', href: '', label: 'Facebook HR Portal', icon: <span className={styles.socialTextIcon}>f</span> },
  { key: 'linkedin', href: '', label: 'LinkedIn HR Portal', icon: <span className={styles.socialTextIcon}>in</span> },
  { key: 'zalo', href: '', label: 'Zalo HR Portal', icon: <span className={styles.socialTextIcon}>z</span> },
].filter((s) => s.href);

export const PublicFooter: React.FC = () => {
  // Footer dùng chung trước/sau đăng nhập: ẩn lời mời đăng ký với người đã có tài khoản,
  // "Đăng tin tuyển dụng" đi thẳng tới form đăng tin (khách sẽ được đưa qua đăng nhập rồi quay lại)
  const user = authService.isAuthenticated() ? authService.getUser() : null;
  const roles: string[] = user?.roles ?? [];
  const isCandidate = !!user && roles.includes('Ứng viên');
  const isEmployer = !!user && (roles.includes('Nhà tuyển dụng') || roles.includes('Super Admin'));
  const postJobHref = isEmployer ? '/employer/jobs/new' : '/auth/login?redirect=' + encodeURIComponent('/employer/jobs/new');
  return (
    <footer className={styles.footer}>
      <div className={styles.mainContainer}>
        {/* === 5 COLUMNS LAYOUT === */}
        <div className={styles.columnsGrid}>
          {/* Column 1: Brand & Contact & Social */}
          <div className={styles.brandColumn}>
            <Link to="/" className={styles.logoHeader} aria-label="HR Portal Trang chủ">
              <img src={logoImg} alt="HR Portal Logo" className={styles.logoImg} />
              <span className={styles.logoText}>HR Portal</span>
            </Link>

            <p className={styles.brandDescription}>
              Nền tảng kết nối cơ hội việc làm và tuyển dụng minh bạch, bảo mật và hiệu quả cho doanh nghiệp và ứng viên tại Việt Nam.
            </p>

            <div className={styles.contactList}>
              <div className={styles.contactRow}>
                <MapPin size={16} className={styles.contactIcon} />
                <span>{COMPANY_INFO.address}</span>
              </div>
              <div className={styles.contactRow}>
                <Mail size={16} className={styles.contactIcon} />
                <a href={`mailto:${COMPANY_INFO.email}`} className={styles.contactLink}>{COMPANY_INFO.email}</a>
              </div>
              <div className={styles.contactRow}>
                <Phone size={16} className={styles.contactIcon} />
                <a href={COMPANY_TEL_HREF} className={styles.contactLink}>{COMPANY_INFO.phone}</a>
              </div>
            </div>

            {/* Circular Social Buttons */}
            {SOCIAL_LINKS.length > 0 && (
              <div className={styles.socialButtonsRow}>
                {SOCIAL_LINKS.map((s) => (
                  <a
                    key={s.key}
                    href={s.href}
                    target="_blank"
                    rel="noopener noreferrer"
                    className={styles.socialBtn}
                    aria-label={s.label}
                    title={s.label}
                  >
                    {s.icon}
                  </a>
                ))}
              </div>
            )}
          </div>

          {/* Column 2: Dành cho ứng viên */}
          <div className={styles.navColumn}>
            <h3 className={styles.columnTitle}>Dành cho ứng viên</h3>
            <ul className={styles.navList}>
              <li><Link to="/jobs">Tìm kiếm việc làm</Link></li>
              <li><Link to="/companies">Danh sách công ty</Link></li>
              <li><Link to="/blog">Cẩm nang nghề nghiệp</Link></li>
              <li><Link to="/salary-insights">Báo cáo mức lương</Link></li>
              {!user && <li><Link to="/auth/register/candidate">Tạo hồ sơ ứng viên</Link></li>}
              {isCandidate && <li><Link to="/cvs">Quản lý CV của tôi</Link></li>}
            </ul>
          </div>

          {/* Column 3: Dành cho nhà tuyển dụng */}
          <div className={styles.navColumn}>
            <h3 className={styles.columnTitle}>Dành cho nhà tuyển dụng</h3>
            <ul className={styles.navList}>
              <li><Link to="/pricing">Bảng giá dịch vụ</Link></li>
              {!isEmployer && <li><Link to="/auth/register/employer">Đăng ký nhà tuyển dụng</Link></li>}
              {(isEmployer || !user) && <li><Link to={postJobHref}>Đăng tin tuyển dụng</Link></li>}
              <li>
                <Link to="/pricing" className={styles.linkWithBadge}>
                  <span>Tìm kiếm hồ sơ</span>
                  <span className={styles.badgeNew}>Mới</span>
                </Link>
              </li>
              <li><Link to="/contact">Liên hệ tư vấn</Link></li>
            </ul>
          </div>

          {/* Column 4: Khám phá */}
          <div className={styles.navColumn}>
            <h3 className={styles.columnTitle}>Khám phá</h3>
            <ul className={styles.navList}>
              <li><Link to="/jobs">Việc làm theo ngành nghề</Link></li>
              <li><Link to="/jobs">Việc làm theo địa điểm</Link></li>
              <li><Link to="/jobs?sort=salary_desc">Việc làm lương cao</Link></li>
              <li><Link to="/jobs?level=intern">Thực tập & mới tốt nghiệp</Link></li>
              <li><Link to="/about">Về HR Portal</Link></li>
            </ul>
          </div>

          {/* Column 5: Hỗ trợ */}
          <div className={styles.navColumn}>
            <h3 className={styles.columnTitle}>Hỗ trợ</h3>
            <ul className={styles.navList}>
              <li><Link to="/contact">Trung tâm trợ giúp</Link></li>
              <li><Link to="/contact#faq">Câu hỏi thường gặp</Link></li>
              <li><Link to="/contact">Gửi yêu cầu hỗ trợ</Link></li>
              <li><Link to="/terms">Điều khoản dịch vụ</Link></li>
              <li><Link to="/privacy">Chính sách bảo mật</Link></li>
            </ul>
          </div>
        </div>

        {/* === SUB-FOOTER BAR 2: COPYRIGHT & LEGAL LINKS === */}
        <div className={styles.copyrightRow}>
          <p className={styles.copyrightText}>
            © {new Date().getFullYear()} {COMPANY_INFO.legalName}. Bảo lưu mọi quyền.
          </p>

          <div className={styles.legalLinks}>
            <Link to="/terms">Điều khoản</Link>
            <Link to="/privacy">Bảo mật</Link>
            <Link to="/terms#dieu-4">Quy chế hoạt động</Link>
          </div>
        </div>
      </div>
    </footer>
  );
};
