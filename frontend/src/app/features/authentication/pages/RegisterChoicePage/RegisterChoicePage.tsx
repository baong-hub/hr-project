import React from 'react';
import { Link } from 'react-router-dom';
import { User, Building2, ArrowRight, CheckCircle2 } from 'lucide-react';
import styles from './RegisterChoicePage.module.scss';

export const RegisterChoicePage: React.FC = () => {
  return (
    <div className={styles.choiceContainer}>
      <div className={styles.choiceCard}>
        {/* Brand Header */}
        <div className={styles.brandRow}>
          <Link to="/" className={styles.brandLink}>
            <img src="/logo.svg" alt="HR Portal Logo" className={styles.brandLogo} onError={(e) => { e.currentTarget.style.display = 'none'; }} />
            <span className={styles.brandName}>HR PORTAL</span>
          </Link>
        </div>

        <div className={styles.headerText}>
          <h1 className={styles.title}>Đăng ký tài khoản mới</h1>
          <p className={styles.subtitle}>
            Chào mừng bạn đến với Hệ thống Tuyển dụng HR. Vui lòng chọn loại tài khoản phù hợp với nhu cầu của bạn:
          </p>
        </div>

        {/* 2 Lựa chọn: Ứng viên & Nhà tuyển dụng */}
        <div className={styles.optionsList}>
          {/* Dòng 1: Ứng viên */}
          <Link to="/auth/register/candidate" className={styles.optionCard}>
            <div className={`${styles.iconWrapper} ${styles.candidateIcon}`}>
              <User size={30} />
            </div>
            <div className={styles.optionContent}>
              <div className={styles.optionHeader}>
                <h2 className={styles.optionTitle}>Tôi là Ứng viên tìm việc</h2>
                <span className={`${styles.badge} ${styles.badgeCandidate}`}>Ứng viên</span>
              </div>
              <p className={styles.optionDescription}>
                Tìm kiếm hàng ngàn cơ hội việc làm chất lượng, tạo CV trực tuyến chuyên nghiệp và nộp hồ sơ nhanh chóng chỉ với một chạm.
              </p>
              <ul className={styles.featureList}>
                <li><CheckCircle2 size={16} /> Tiếp cận việc làm phù hợp với kỹ năng & mức lương mong muốn</li>
                <li><CheckCircle2 size={16} /> Nhận thông báo phỏng vấn & kết quả tuyển dụng tức thì</li>
              </ul>
            </div>
            <div className={styles.arrowWrapper}>
              <ArrowRight size={22} className={styles.arrowIcon} />
            </div>
          </Link>

          {/* Dòng 2: Nhà tuyển dụng */}
          <Link to="/auth/register/employer" className={styles.optionCard}>
            <div className={`${styles.iconWrapper} ${styles.employerIcon}`}>
              <Building2 size={30} />
            </div>
            <div className={styles.optionContent}>
              <div className={styles.optionHeader}>
                <h2 className={styles.optionTitle}>Tôi là Nhà tuyển dụng</h2>
                <span className={`${styles.badge} ${styles.badgeEmployer}`}>Doanh nghiệp</span>
              </div>
              <p className={styles.optionDescription}>
                Đăng tin tuyển dụng không giới hạn, tìm kiếm ứng viên tiềm năng và quản lý toàn diện quy trình phỏng vấn nhân sự.
              </p>
              <ul className={styles.featureList}>
                <li><CheckCircle2 size={16} /> Đăng tin tuyển dụng và quảng bá thương hiệu nhà tuyển dụng</li>
                <li><CheckCircle2 size={16} /> Công cụ AI gợi ý, sàng lọc hồ sơ và xếp lịch phỏng vấn tự động</li>
              </ul>
            </div>
            <div className={styles.arrowWrapper}>
              <ArrowRight size={22} className={styles.arrowIcon} />
            </div>
          </Link>
        </div>

        {/* Footer */}
        <div className={styles.footerRow}>
          <span>Đã có tài khoản? </span>
          <Link to="/auth/login" className={styles.loginLink}>
            Đăng nhập ngay
          </Link>
        </div>
      </div>
    </div>
  );
};
