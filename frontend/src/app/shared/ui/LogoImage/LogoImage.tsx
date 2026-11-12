import React, { useState } from 'react';

interface LogoImageProps {
  src?: string | null;
  alt: string;
  /** Hiển thị khi không có ảnh hoặc ảnh lỗi (link hỏng/404) — thường là chữ cái đầu tên công ty */
  fallback: React.ReactNode;
  loading?: 'lazy' | 'eager';
}

/** Ảnh logo có dự phòng: tránh icon ảnh vỡ khi logo công ty trỏ tới URL không còn tồn tại */
export const LogoImage: React.FC<LogoImageProps> = ({ src, alt, fallback, loading }) => {
  const [failedSrc, setFailedSrc] = useState<string | null>(null);
  if (!src || failedSrc === src) return <>{fallback}</>;
  return <img src={src} alt={alt} loading={loading} onError={() => setFailedSrc(src)} />;
};
