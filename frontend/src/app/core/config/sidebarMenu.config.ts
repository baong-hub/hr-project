export interface SidebarItem {
  label: string;
  shortName?: string;
  icon: string;
  route?: string;
  code?: string; // Mã module/menu để check quyền
  children?: SidebarItem[];
}

export const SIDEBAR_MENU: SidebarItem[] = [
  {
    label: 'Quản lý việc làm',
    shortName: 'Việc làm',
    icon: 'Briefcase',
    route: '/jobs',
    code: 'menu:jobs'
  },
  {
    label: 'Hồ sơ & CV',
    shortName: 'CV',
    icon: 'FileText',
    route: '/cvs',
    code: 'menu:cvs'
  },
  {
    label: 'Hồ sơ ứng tuyển',
    shortName: 'Ứng tuyển',
    icon: 'Send',
    route: '/employer/applications',
    code: 'menu:applications'
  },
  {
    label: 'Săn ứng viên (Talent Pool)',
    shortName: 'Săn ứng viên',
    icon: 'UserSearch',
    route: '/employer/candidates',
    code: 'menu:talent-pool'
  },
  {
    label: 'Đánh giá năng lực',
    shortName: 'Trắc nghiệm',
    icon: 'GraduationCap',
    route: '/employer/assessments',
    code: 'menu:assessments'
  },
  {
    label: 'Khu vực ứng viên',
    shortName: 'Ứng viên',
    icon: 'UserCheck',
    code: 'menu:candidate',
    children: [
      {
        label: 'Lịch sử ứng tuyển',
        shortName: 'Ứng tuyển',
        icon: 'Send',
        route: '/candidate/applications',
        code: 'menu:candidate-applications'
      },
      {
        label: 'Thư mời nhận việc',
        shortName: 'Job Offers',
        icon: 'Award',
        route: '/candidate/offers',
        code: 'menu:candidate-offers'
      },
      {
        label: 'Việc làm đã lưu',
        shortName: 'Đã lưu',
        icon: 'Heart',
        route: '/candidate/saved-jobs',
        code: 'menu:saved-jobs'
      }
    ]
  },
  {
    label: 'Lịch phỏng vấn',
    shortName: 'Lịch phỏng vấn',
    icon: 'Calendar',
    route: '/interviews',
    code: 'menu:interviews'
  },
  {
    label: 'Trang doanh nghiệp',
    shortName: 'Doanh nghiệp',
    icon: 'Building2',
    route: '/companies',
    code: 'menu:companies'
  },
  {
    label: 'Tin nhắn & Trò chuyện',
    shortName: 'Tin nhắn',
    icon: 'MessageSquare',
    route: '/messages',
    code: 'menu:messages'
  },
  {
    label: 'Trung tâm thông báo',
    shortName: 'Thông báo',
    icon: 'Bell',
    route: '/notifications',
    code: 'menu:notifications'
  },
  {
    label: 'Báo cáo & Thống kê',
    shortName: 'Báo cáo',
    icon: 'BarChart3',
    route: '/reports',
    code: 'menu:reports'
  },
  {
    label: 'Cấu hình hệ thống',
    shortName: 'Cấu hình',
    icon: 'Settings',
    code: 'menu:system',
    children: [
      { label: 'Kiểm duyệt & Phòng chống gian lận', shortName: 'Kiểm duyệt', icon: 'ShieldAlert', route: '/admin/moderation', code: 'module:moderation' },
      { label: 'Cấu hình hệ thống', shortName: 'Cấu hình', icon: 'Sliders', route: '/user-settings/system-configs', code: 'module:system-setting' },
      { label: 'Tài khoản', shortName: 'Tài khoản', icon: 'UserCog', route: '/users', code: 'module:user' },
      { label: 'Phân quyền', shortName: 'Phân quyền', icon: 'ShieldCheck', route: '/user-roles', code: 'module:user-role' },
      { label: 'Danh mục dùng chung', shortName: 'Danh mục', icon: 'Database', route: '/master-data', code: 'module:master-data' },
      { label: 'Cơ cấu tổ chức', shortName: 'Tổ chức', icon: 'Network', route: '/organization', code: 'module:organization' }
    ]
  }
];

export const GUEST_SIDEBAR_MENU: SidebarItem[] = [
  {
    label: 'Trang chủ',
    shortName: 'Trang chủ',
    icon: 'Home',
    route: '/',
    code: 'public:home'
  },
  {
    label: 'Tìm việc làm',
    shortName: 'Việc làm',
    icon: 'Briefcase',
    route: '/jobs',
    code: 'public:jobs'
  },
  {
    label: 'Tạo & Quản lý CV',
    shortName: 'Tạo CV',
    icon: 'FileText',
    route: '/cvs',
    code: 'public:cvs'
  },
  {
    label: 'Doanh nghiệp',
    shortName: 'Công ty',
    icon: 'Building2',
    route: '/companies',
    code: 'public:companies'
  },
  {
    label: 'Báo cáo thị trường lương',
    shortName: 'Báo cáo lương',
    icon: 'BarChart3',
    route: '/salary-insights',
    code: 'public:salary'
  },
  {
    label: 'Cẩm nang nghề nghiệp',
    shortName: 'Cẩm nang',
    icon: 'BookOpen',
    route: '/blog',
    code: 'public:blog'
  },
  {
    label: 'Bảng giá dịch vụ',
    shortName: 'Bảng giá',
    icon: 'CreditCard',
    route: '/pricing',
    code: 'public:pricing'
  },
  {
    label: 'Về chúng tôi',
    shortName: 'Giới thiệu',
    icon: 'Info',
    route: '/about',
    code: 'public:about'
  },
  {
    label: 'Liên hệ & Hỗ trợ',
    shortName: 'Liên hệ',
    icon: 'HelpCircle',
    route: '/contact',
    code: 'public:contact'
  }
];


/**
 * Nhóm "Khám phá" cho người ĐÃ đăng nhập: các trang công khai (trang chủ, báo cáo lương, cẩm nang...)
 * vẫn truy cập được từ sidebar, không bị "biến mất" sau khi đăng nhập như trước.
 */
export const buildExploreMenu = (showPricing: boolean): SidebarItem => ({
  label: 'Khám phá',
  shortName: 'Khám phá',
  icon: 'Compass',
  code: 'public:explore',
  children: GUEST_SIDEBAR_MENU.filter(
    (item) => ['public:home', 'public:salary', 'public:blog', 'public:about', 'public:contact'].includes(item.code ?? '')
      || (showPricing && item.code === 'public:pricing')
  ),
});
