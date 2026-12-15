import React, { useState, useEffect, useRef } from 'react';
import { Outlet, useNavigate, useLocation, useSearchParams, Link } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import {
  Menu,
  ChevronRight,
  MessageSquare,
  Bookmark,
  Users,
  User,
  Building2,
  ChevronDown
} from 'lucide-react';
import { Sidebar } from '../Sidebar/Sidebar';
import { authService } from '../../services/auth.service';
import { isPublicPath as checkPublicPath } from '../../config/publicRoutes';
import { profileService } from '../../services/profile.service';
import { toast } from '../../services/toast.service';
import { ThemeToggle } from '../../../features/user-settings/components/ThemeToggle/ThemeToggle';
import { LanguageSelector } from '../../../features/user-settings/components/LanguageSelector/LanguageSelector';
import { NotificationBell } from '../../../features/notifications/components/NotificationBell/NotificationBell';
import { AiChatWidget } from '../../../shared/ui/AiChatWidget/AiChatWidget';
import { PublicFooter } from '../../../features/public/PublicFooter';
import styles from './AppShell.module.scss';

export const AppShell: React.FC = () => {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const location = useLocation();
  const [searchParams] = useSearchParams();
  const workspaceRef = useRef<HTMLElement>(null);

  const [collapsed, setCollapsed] = useState(false);
  const [showProfileDropdown, setShowProfileDropdown] = useState(false);
  const profileRef = useRef<HTMLDivElement>(null);
  const [showRegisterDropdown, setShowRegisterDropdown] = useState(false);
  const registerDropdownRef = useRef<HTMLDivElement>(null);

  // Mobile / tablet (< 1024px, khớp breakpoint trong SCSS): sidebar thành drawer ẩn, mở bằng hamburger
  const [isMobile, setIsMobile] = useState(() => window.matchMedia('(max-width: 1023px)').matches);
  const [mobileNavOpen, setMobileNavOpen] = useState(false);
  useEffect(() => {
    const mq = window.matchMedia('(max-width: 1023px)');
    const onChange = (e: MediaQueryListEvent) => {
      setIsMobile(e.matches);
      if (!e.matches) setMobileNavOpen(false);
    };
    mq.addEventListener('change', onChange);
    return () => mq.removeEventListener('change', onChange);
  }, []);
  const toggleNav = () => (isMobile ? setMobileNavOpen((o) => !o) : setCollapsed((c) => !c));

  // Đóng drawer + menu tài khoản + menu đăng ký khi chuyển trang
  useEffect(() => {
    setMobileNavOpen(false);
    setShowProfileDropdown(false);
    setShowRegisterDropdown(false);
  }, [location.pathname]);

  // Đóng menu tài khoản khi bấm ra ngoài
  useEffect(() => {
    if (!showProfileDropdown) return;
    const onDown = (e: MouseEvent) => {
      if (profileRef.current && !profileRef.current.contains(e.target as Node)) setShowProfileDropdown(false);
    };
    document.addEventListener('mousedown', onDown);
    return () => document.removeEventListener('mousedown', onDown);
  }, [showProfileDropdown]);

  // Đóng menu đăng ký khi bấm ra ngoài
  useEffect(() => {
    if (!showRegisterDropdown) return;
    const onDown = (e: MouseEvent) => {
      if (registerDropdownRef.current && !registerDropdownRef.current.contains(e.target as Node)) {
        setShowRegisterDropdown(false);
      }
    };
    document.addEventListener('mousedown', onDown);
    return () => document.removeEventListener('mousedown', onDown);
  }, [showRegisterDropdown]);
  const [currentUser, setCurrentUser] = useState<any>(() => authService.getUser());
  const [isAuth, setIsAuth] = useState<boolean>(() => authService.isAuthenticated());

  // Scroll to top on route change
  useEffect(() => {
    // Link có #anchor (vd /contact#faq): cuộn tới phần tử sau khi trang lazy render xong; không có thì về đầu trang
    if (location.hash) {
      const id = decodeURIComponent(location.hash.slice(1));
      const timer = window.setTimeout(() => document.getElementById(id)?.scrollIntoView({ behavior: 'smooth', block: 'start' }), 300);
      return () => window.clearTimeout(timer);
    }
    workspaceRef.current?.scrollTo({ top: 0, behavior: 'smooth' });
  }, [location.pathname, location.hash]);

  useEffect(() => {
    const syncUser = () => {
      const u = authService.getUser();
      setCurrentUser(u);
      setIsAuth(authService.isAuthenticated());
    };
    window.addEventListener('app-auth-changed', syncUser);

    // Fetch latest profile from API to guarantee full name and avatar are synced if authenticated
    if (authService.isAuthenticated()) {
      // Đồng bộ lại vai trò / quyền / companyId từ /auth/me: phiên đăng nhập cũ có thể thiếu trường mới
      // (vd companyId cho trang Cập nhật doanh nghiệp) hoặc giữ quyền đã đổi. Gộp đè lên bản đang lưu.
      const before = authService.getUser() || {};
      authService.getCurrentUser().then((fresh) => {
        if (!fresh) return;
        const merged = { ...before, ...fresh };
        localStorage.setItem('user', JSON.stringify(merged));
        setCurrentUser(merged);
      }).catch(() => {}).finally(() => profileService.getProfile().then(res => {
        if (res.success && res.data) {
          const stored = authService.getUser() || {};
          const updated = {
            ...stored,
            fullName: res.data.fullName,
            avatarUrl: res.data.avatarUrl,
            email: res.data.email || stored.email
          };
          localStorage.setItem('user', JSON.stringify(updated));
          setCurrentUser(updated);
        }
      }).catch(() => {}));
    }

    return () => {
      window.removeEventListener('app-auth-changed', syncUser);
    };
  }, [isAuth]);

  const displayName = currentUser?.fullName || currentUser?.companyName || currentUser?.name || (currentUser?.email ? currentUser.email.split('@')[0] : 'Người dùng');
  const avatarUrl = currentUser?.avatarUrl || currentUser?.companyLogoUrl || currentUser?.logo;
  const roles = (currentUser?.roles as string[]) || [];
  const userRole = (currentUser?.role || currentUser?.accountType || '').toString().toUpperCase();
  const isCandidate = roles.includes('Ứng viên') || userRole === 'CANDIDATE' || userRole === 'USER';
  const roleName = currentUser?.companyName || (isCandidate ? (t('user.role', 'Ứng viên') === 'Role' ? 'Candidate' : 'Ứng viên') : (roles.includes('Nhà tuyển dụng') ? 'Nhà tuyển dụng' : currentUser?.role));

  const initials = displayName
    .trim()
    .split(/\s+/)
    .slice(0, 2)
    .map((part: string) => part[0]?.toUpperCase())
    .join('') || 'U';

  const handleLogout = async () => {
    await authService.logout();
    // Đang ở trang công khai thì ở lại xem tiếp với tư cách khách (tải lại để xoá state riêng của người dùng
    // như việc đã lưu, nút ứng tuyển...); trang nội bộ thì về đăng nhập
    if (checkPublicPath(location.pathname)) window.location.replace(location.pathname + location.search);
    else navigate('/auth/login', { replace: true });
  };

  const isEmployer = (roles.includes('Nhà tuyển dụng') || userRole === 'EMPLOYER' || userRole === 'HR_MANAGER' || userRole === 'ADMIN');
  const forcePublic = searchParams.get('view') === 'public';

  const isPublicPath = checkPublicPath(location.pathname);

  const isPublicView = isPublicPath && (!isEmployer || location.pathname !== '/jobs' || forcePublic);

  return (
    <div className={styles.appShell}>
      {/* Sidebar Layout */}
      <Sidebar expanded={!collapsed} onToggle={toggleNav} mobileOpen={isMobile && mobileNavOpen} />
      {isMobile && mobileNavOpen && (
        <div className={styles.mobileOverlay} onClick={() => setMobileNavOpen(false)} aria-hidden="true" />
      )}

      {/* Main Area */}
      <div className={`${styles.mainContainer} ${!collapsed ? styles.expanded : ''}`}>
        {/* Header Layout */}
        <header className={styles.header}>
          <div className={styles.headerLeft}>
            <button
              type="button"
              onClick={toggleNav}
              className={styles.hamburgerBtn}
              title="Menu"
              aria-label="Mở / thu gọn menu"
              aria-expanded={isMobile ? mobileNavOpen : !collapsed}
            >
              <Menu size={20} />
            </button>
          </div>

          {/* Header Right Widgets */}
          <div className={styles.headerRight}>
            {!isAuth ? (
              <div className={styles.guestActions}>
                <button
                  type="button"
                  className={styles.postJobBtn}
                  onClick={() => {
                    toast.info('Vui lòng đăng nhập tài khoản nhà tuyển dụng để đăng tin.');
                    navigate('/auth/login?redirect=' + encodeURIComponent('/employer/jobs/new'));
                  }}
                >
                  Đăng tin tuyển dụng
                </button>

                <ThemeToggle />
                <LanguageSelector />

                <Link
                  to={`/auth/login?redirect=${encodeURIComponent(location.pathname + location.search)}`}
                  className={styles.loginBtn}
                >
                  {t('auth.submit_login', 'Đăng nhập')}
                </Link>
                <div className={styles.registerDropdownWrapper} ref={registerDropdownRef}>
                  <button
                    type="button"
                    onClick={() => setShowRegisterDropdown((prev) => !prev)}
                    className={styles.registerBtn}
                    aria-expanded={showRegisterDropdown}
                    aria-haspopup="true"
                  >
                    <span>{t('auth.register', 'Đăng ký')}</span>
                    <ChevronDown size={14} className={`${styles.dropdownChevron} ${showRegisterDropdown ? styles.chevronOpen : ''}`} />
                  </button>

                  {showRegisterDropdown && (
                    <div className={styles.registerDropdownMenu} role="menu">
                      <Link
                        to="/auth/register/candidate"
                        className={styles.registerMenuItem}
                        role="menuitem"
                        onClick={() => setShowRegisterDropdown(false)}
                      >
                        <div className={`${styles.menuItemIcon} ${styles.iconCandidate}`}>
                          <User size={18} />
                        </div>
                        <div className={styles.menuItemText}>
                          <div className={styles.menuItemTitle}>Đăng ký Ứng viên</div>
                          <div className={styles.menuItemSubtitle}>Dành cho người tìm việc làm</div>
                        </div>
                      </Link>

                      <div className={styles.menuDivider} />

                      <Link
                        to="/auth/register/employer"
                        className={styles.registerMenuItem}
                        role="menuitem"
                        onClick={() => setShowRegisterDropdown(false)}
                      >
                        <div className={`${styles.menuItemIcon} ${styles.iconEmployer}`}>
                          <Building2 size={18} />
                        </div>
                        <div className={styles.menuItemText}>
                          <div className={styles.menuItemTitle}>Đăng ký Nhà tuyển dụng</div>
                          <div className={styles.menuItemSubtitle}>Dành cho doanh nghiệp đăng tin</div>
                        </div>
                      </Link>
                    </div>
                  )}
                </div>
              </div>
            ) : (
              <>
                <div className={styles.iconsRow}>
                  {/* Theme Toggle (Dark / Light) */}
                  <ThemeToggle />

                  {/* Language Switcher (VI / EN) */}
                  <LanguageSelector />

                  {/* Realtime Notification Bell with Popover Dropdown */}
                  <NotificationBell />

                  {/* Messages & Chat Quick Link */}
                  <button 
                    className={styles.iconBtn} 
                    title={t('sidebar.menu_messages', 'Tin nhắn & Trò chuyện')} 
                    onClick={() => navigate('/messages')}
                  >
                    <MessageSquare size={18} />
                  </button>

                  {/* Context-aware Quick Shortcut */}
                  {isCandidate ? (
                    <button 
                      className={styles.iconBtn} 
                      title={t('sidebar.menu_saved_jobs', 'Việc làm đã lưu')} 
                      onClick={() => navigate('/saved-jobs')}
                    >
                      <Bookmark size={18} />
                    </button>
                  ) : (
                    <button 
                      className={styles.iconBtn} 
                      title={t('sidebar.menu_applications', 'Quản lý hồ sơ ứng tuyển')} 
                      onClick={() => navigate('/employer/applications')}
                    >
                      <Users size={18} />
                    </button>
                  )}
                </div>

                {/* Profile Dropdown */}
                <div className={styles.profileWidget} ref={profileRef}>
                  <button
                    onClick={() => setShowProfileDropdown(!showProfileDropdown)}
                    className={styles.profileBtn}
                  >
                    <div className={styles.avatar}>
                      {avatarUrl ? (
                        <img src={avatarUrl} alt={displayName} className={styles.avatarImg} />
                      ) : (
                        <span className={styles.avatarInitials}>{initials}</span>
                      )}
                    </div>
                    <div className={styles.userInfo}>
                      <span className={styles.userName}>{displayName}</span>
                      {roleName && <span className={styles.userRole}>{roleName}</span>}
                    </div>
                    <ChevronRight size={12} className={styles.dropdownArrow} />
                  </button>
                  {showProfileDropdown && (
                    <div className={styles.dropdownMenu}>
                      <button onClick={() => navigate('/profile')}>{t('header.profile', 'Thông tin cá nhân')}</button>
                      <button onClick={handleLogout}>{t('header.logout', 'Đăng xuất')}</button>
                    </div>
                  )}
                </div>
              </>
            )}
          </div>
        </header>

        {/* Content Workspace */}
        <main className={styles.workspace} ref={workspaceRef}>
          <div className={styles.pageContent}>
            <Outlet />
          </div>
          {isPublicView && <PublicFooter />}
        </main>
      </div>

      {/* Floating AI Chat Assistant */}
      <AiChatWidget isAuthenticated={isAuth} />
    </div>
  );
};
