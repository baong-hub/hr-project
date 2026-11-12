import type React from 'react';
import {
  AlertTriangle,
  ArrowLeft,
  Award,
  BarChart3,
  Bell,
  BookOpen,
  Briefcase,
  Building2,
  Calendar,
  Check,
  Circle,
  Compass,
  CreditCard,
  Database,
  Edit,
  FileText,
  GraduationCap,
  Heart,
  HelpCircle,
  Home,
  Info,
  Lock,
  MessageSquare,
  MoreVertical,
  Network,
  Plus,
  Save,
  Search,
  Send,
  Settings,
  Shield,
  ShieldAlert,
  ShieldCheck,
  Sliders,
  Trash2,
  UserCheck,
  UserCog,
  UserPlus,
  Users,
  UserSearch,
  type LucideIcon,
} from 'lucide-react';

/**
 * Bảng icon theo tên (menu từ API/DB, cấu hình sidebar, ActionMenu...).
 * Trước đây dùng `import * as LucideIcons` => kéo toàn bộ ~1.500 icon vào bundle.
 * Thêm icon mới: import ở trên và khai báo vào ICONS. Tên lạ (vd menu mới trong DB) hiển thị Circle thay vì biến mất.
 */
const ICONS: Record<string, LucideIcon> = {
  AlertTriangle,
  ArrowLeft,
  Award,
  BarChart3,
  Bell,
  BookOpen,
  Briefcase,
  Building2,
  Calendar,
  Check,
  Circle,
  Compass,
  CreditCard,
  Database,
  Edit,
  FileText,
  GraduationCap,
  Heart,
  HelpCircle,
  Home,
  Info,
  Lock,
  MessageSquare,
  MoreVertical,
  Network,
  Plus,
  Save,
  Search,
  Send,
  Settings,
  Shield,
  ShieldAlert,
  ShieldCheck,
  Sliders,
  Trash2,
  UserCheck,
  UserCog,
  UserPlus,
  Users,
  UserSearch,
};

interface IconProps extends React.SVGProps<SVGSVGElement> {
  name: string;
  size?: string | number;
  color?: string;
  strokeWidth?: string | number;
}

export const Icon = ({ name, size = 24, color = 'currentColor', strokeWidth = 2, ...props }: IconProps) => {
  if (!name) return null;
  const LucideIconComponent = ICONS[name] ?? Circle;
  if (import.meta.env.DEV && !ICONS[name]) console.warn(`[Icon] "${name}" chưa có trong bảng ICONS (shared/ui/Icon/Icon.tsx)`);
  return <LucideIconComponent size={size} color={color} strokeWidth={strokeWidth} {...(props as any)} />;
};
