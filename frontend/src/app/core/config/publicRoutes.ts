/**
 * Các trang xem được khi chưa đăng nhập (dùng chung cho AppShell: hiện footer công khai,
 * và api.service: hết phiên ở trang công khai thì KHÔNG ép chuyển sang trang đăng nhập).
 * Thêm trang công khai mới thì chỉ sửa ở đây.
 */
const PUBLIC_EXACT = new Set([
  '/', '/jobs', '/cvs', '/companies', '/blog', '/salary-insights',
  '/pricing', '/about', '/contact', '/privacy', '/terms',
]);
const PUBLIC_PREFIXES = ['/jobs/', '/companies/', '/company/', '/blog/'];

export const isPublicPath = (pathname: string): boolean =>
  PUBLIC_EXACT.has(pathname) || PUBLIC_PREFIXES.some((p) => pathname.startsWith(p));
