import React, { useCallback, useEffect, useRef, useState } from 'react';
import { RefreshCw, ShieldCheck, X } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { PERMISSIONS_CHANGED_EVENT } from '../../core/services/api.service';
import styles from './AppUpdateBanner.module.scss';

const CHECK_INTERVAL_MS = 5 * 60 * 1000; // kiểm tra phiên bản mới mỗi 5 phút
const MIN_CHECK_GAP_MS = 60 * 1000; // focus / mở lại tab: không kiểm tra dồn dập

/** Lấy mã phiên bản của bản build đang chạy trên máy chủ (không qua cache trình duyệt / service worker). */
const fetchServerVersion = async (): Promise<string | null> => {
  try {
    const res = await fetch(`/version.json?t=${Date.now()}`, { cache: 'no-store' });
    if (!res.ok) return null;
    const data = await res.json();
    return typeof data?.version === 'string' ? data.version : null;
  } catch {
    return null;
  }
};

/** Tải bản mới nhất: cập nhật service worker, xoá cache tĩnh cũ rồi tải lại trang. */
const applyUpdate = async () => {
  try {
    const registration = await navigator.serviceWorker?.getRegistration();
    await registration?.update();
    if ('caches' in window) {
      const keys = await caches.keys();
      await Promise.all(keys.map((key) => caches.delete(key)));
    }
  } catch {
    // vẫn tải lại trang dù không dọn được cache
  }
  window.location.reload();
};

/**
 * Banner "cập nhật" giống PWA trên mobile, dùng cho cả bản web:
 * - Có bản build mới trên máy chủ (so /version.json với __APP_VERSION__) -> nút "Cập nhật ngay".
 * - Quản trị viên vừa đổi vai trò / quyền của tài khoản (từ máy khác) -> token & menu đã tự làm mới,
 *   gợi ý "Tải lại trang" để màn hình đang mở hiển thị đúng theo quyền mới.
 */
export const AppUpdateBanner: React.FC = () => {
  const { t } = useTranslation();
  const [newVersion, setNewVersion] = useState(false);
  const [permissionsChanged, setPermissionsChanged] = useState(false);
  const lastCheck = useRef(0);

  const checkVersion = useCallback(async () => {
    if (!import.meta.env.PROD) return; // dev server không có version.json
    if (Date.now() - lastCheck.current < MIN_CHECK_GAP_MS) return;
    lastCheck.current = Date.now();
    const serverVersion = await fetchServerVersion();
    if (serverVersion && serverVersion !== __APP_VERSION__) setNewVersion(true);
  }, []);

  useEffect(() => {
    const firstCheck = setTimeout(checkVersion, 10_000);
    const interval = setInterval(checkVersion, CHECK_INTERVAL_MS);
    const onVisible = () => {
      if (document.visibilityState === 'visible') void checkVersion();
    };
    document.addEventListener('visibilitychange', onVisible);
    window.addEventListener('focus', onVisible);
    return () => {
      clearTimeout(firstCheck);
      clearInterval(interval);
      document.removeEventListener('visibilitychange', onVisible);
      window.removeEventListener('focus', onVisible);
    };
  }, [checkVersion]);

  useEffect(() => {
    const onPermissionsChanged = () => setPermissionsChanged(true);
    window.addEventListener(PERMISSIONS_CHANGED_EVENT, onPermissionsChanged);
    return () => window.removeEventListener(PERMISSIONS_CHANGED_EVENT, onPermissionsChanged);
  }, []);

  // Bản mới ưu tiên hơn: tải bản mới cũng đồng thời áp dụng quyền mới
  if (newVersion) {
    return (
      <aside className={styles.banner} role="status" aria-live="polite">
        <div className={styles.iconBox}>
          <RefreshCw size={20} />
        </div>
        <div className={styles.body}>
          <h2 className={styles.title}>{t('appUpdate.newVersionTitle', 'Đã có phiên bản mới')}</h2>
          <p className={styles.desc}>
            {t('appUpdate.newVersionDesc', 'HR Portal vừa được cập nhật. Tải phiên bản mới nhất để dùng các tính năng và bản sửa lỗi mới.')}
          </p>
          <div className={styles.actions}>
            <button type="button" className={styles.primaryBtn} onClick={applyUpdate}>
              <RefreshCw size={14} />
              {t('appUpdate.updateNow', 'Cập nhật ngay')}
            </button>
            <button type="button" className={styles.secondaryBtn} onClick={() => setNewVersion(false)}>
              {t('appUpdate.later', 'Để sau')}
            </button>
          </div>
        </div>
        <button type="button" className={styles.closeBtn} onClick={() => setNewVersion(false)} title={t('common.close', 'Đóng')}>
          <X size={16} />
        </button>
      </aside>
    );
  }

  if (permissionsChanged) {
    return (
      <aside className={styles.banner} role="status" aria-live="polite">
        <div className={styles.iconBox}>
          <ShieldCheck size={20} />
        </div>
        <div className={styles.body}>
          <h2 className={styles.title}>{t('appUpdate.permissionsTitle', 'Quyền truy cập đã được cập nhật')}</h2>
          <p className={styles.desc}>
            {t('appUpdate.permissionsDesc', 'Quản trị viên vừa thay đổi vai trò hoặc quyền của tài khoản. Menu đã được làm mới; tải lại trang để màn hình hiện tại hiển thị theo quyền mới.')}
          </p>
          <div className={styles.actions}>
            <button type="button" className={styles.primaryBtn} onClick={() => window.location.reload()}>
              <RefreshCw size={14} />
              {t('appUpdate.reloadPage', 'Tải lại trang')}
            </button>
            <button type="button" className={styles.secondaryBtn} onClick={() => setPermissionsChanged(false)}>
              {t('appUpdate.later', 'Để sau')}
            </button>
          </div>
        </div>
        <button type="button" className={styles.closeBtn} onClick={() => setPermissionsChanged(false)} title={t('common.close', 'Đóng')}>
          <X size={16} />
        </button>
      </aside>
    );
  }

  return null;
};
