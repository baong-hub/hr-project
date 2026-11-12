import { useState, useEffect } from 'react';
import { userSettingService } from '../../services/user-setting.service';
import { Settings, Server, Wrench, Shield, Save, CheckCircle, RefreshCw, PhoneCall, Sparkles, MessageCircle, CreditCard, X } from 'lucide-react';
import styles from './SystemSettingsPage.module.scss';

interface ConfigItem {
  id: number;
  configKey: string;
  configValue: string;
  group?: string;
  description?: string;
  updatedAt: string;
  /** Ô bí mật: API không bao giờ trả giá trị thật */
  isSecret?: boolean;
  /** Đã nhập giá trị trên phần mềm (đang được ưu tiên) */
  hasValue?: boolean;
  /** File cấu hình (.env/appsettings) có giá trị dự phòng */
  hasFileFallback?: boolean;
}

// Nhóm tích hợp: ưu tiên giá trị nhập ở đây, để trống thì hệ thống dùng file cấu hình (.env)
const INTEGRATION_PREFIXES = ['ai.', 'smtp.', 'zalo.', 'payment.'];
const isIntegrationKey = (key: string) => INTEGRATION_PREFIXES.some((p) => key.startsWith(p));
const BOOLEAN_KEYS = new Set(['smtp.enable_ssl', 'zalo.enabled', 'zalo.simulation_mode', 'callcenter.auto_close_popup', 'callcenter.enable_wrap_up', 'callcenter.enable_missed_call_task', 'callcenter.enable_recall_reminder', 'callcenter.enable_pitel_webhook']);

interface ConfigGroup {
  groupName: string;
  items: ConfigItem[];
}

export const SystemSettingsPage = () => {
  const [groups, setGroups] = useState<ConfigGroup[]>([]);
  const [activeGroupName, setActiveGroupName] = useState<string>('System');
  const [formData, setFormData] = useState<Record<string, string>>({});
  // Ô bí mật admin bấm "Xoá" để quay về dùng file cấu hình
  const [clearKeys, setClearKeys] = useState<Set<string>>(new Set());
  const [loading, setLoading] = useState<boolean>(true);
  const [saving, setSaving] = useState<boolean>(false);
  const [message, setMessage] = useState<{ type: 'success' | 'error'; text: string } | null>(null);

  const fetchConfigs = async () => {
    setLoading(true);
    try {
      const response = await userSettingService.getSystemConfigsGrouped();
      if (response.data.success && response.data.data) {
        const fetchedGroups = response.data.data;
        setGroups(fetchedGroups);

        const initialForm: Record<string, string> = {};
        fetchedGroups.forEach(g => {
          g.items.forEach(item => {
            // Ô bí mật luôn để trống: chỉ gửi khi admin nhập giá trị mới
            initialForm[item.configKey] = item.isSecret ? '' : (item.configValue ?? '');
          });
        });
        setFormData(initialForm);
        setClearKeys(new Set());

        if (fetchedGroups.length > 0 && !fetchedGroups.some(g => g.groupName === activeGroupName)) {
          setActiveGroupName(fetchedGroups[0].groupName);
        }
      }
    } catch (err) {
      console.error('Failed to load system configs:', err);
      setMessage({ type: 'error', text: 'Không thể tải danh sách cấu hình hệ thống.' });
    } finally {
      setLoading(false);
    }
  };

  useEffect(() => {
    fetchConfigs();
  }, []);

  const handleChange = (key: string, value: string) => {
    setFormData(prev => ({
      ...prev,
      [key]: value
    }));
  };

  const activeGroup = groups.find(g => g.groupName === activeGroupName);

  const handleSave = async () => {
    if (!activeGroup) return;
    setSaving(true);
    setMessage(null);

    try {
      const itemsToUpdate = activeGroup.items.map(item => ({
        configKey: item.configKey,
        configValue: formData[item.configKey] ?? '',
        clear: clearKeys.has(item.configKey)
      }));

      const response = await userSettingService.updateSystemConfigs(itemsToUpdate);
      if (response.data.success && response.data.data) {
        // Cập nhật lại localStorage systemConfigs lập tức
        const currentLocalStorage = localStorage.getItem('systemConfigs');
        let existingMap = currentLocalStorage ? JSON.parse(currentLocalStorage) : {};
        const updatedMap = { ...existingMap, ...response.data.data };
        localStorage.setItem('systemConfigs', JSON.stringify(updatedMap));

        setMessage({ type: 'success', text: `Lưu cấu hình nhóm "${activeGroupName}" thành công!` });
        await fetchConfigs();
      } else {
        setMessage({ type: 'error', text: response.data.error?.message || 'Lưu cấu hình thất bại.' });
      }
    } catch (err) {
      console.error('Save error:', err);
      setMessage({ type: 'error', text: 'Đã xảy ra lỗi khi lưu cấu hình.' });
    } finally {
      setSaving(false);
    }
  };

  const getGroupIcon = (name: string) => {
    switch (name.toUpperCase()) {
      case 'SYSTEM': return <Settings size={18} />;
      case 'SMTP': return <Server size={18} />;
      case 'CALLCENTER': return <PhoneCall size={18} />;
      case 'BUSINESS': return <Wrench size={18} />;
      case 'AI': return <Sparkles size={18} />;
      case 'ZALO ZNS': return <MessageCircle size={18} />;
      case 'THANH TOÁN': return <CreditCard size={18} />;
      default: return <Shield size={18} />;
    }
  };

  const renderFieldInput = (item: ConfigItem) => {
    const key = item.configKey;
    const value = formData[key] ?? '';

    // Specialized renderers for System group
    if (key === 'system.timezone') {
      return (
        <select value={value} onChange={e => handleChange(key, e.target.value)}>
          <option value="Asia/Ho_Chi_Minh">Asia/Ho_Chi_Minh (GMT+7)</option>
          <option value="UTC">UTC (GMT+0)</option>
          <option value="Asia/Bangkok">Asia/Bangkok (GMT+7)</option>
          <option value="Asia/Singapore">Asia/Singapore (GMT+8)</option>
          <option value="Asia/Tokyo">Asia/Tokyo (GMT+9)</option>
        </select>
      );
    }

    if (key === 'system.date_format') {
      return (
        <select value={value} onChange={e => handleChange(key, e.target.value)}>
          <option value="DD/MM/YYYY">DD/MM/YYYY (Ví dụ: 31/12/2026)</option>
          <option value="MM/DD/YYYY">MM/DD/YYYY (Ví dụ: 12/31/2026)</option>
          <option value="YYYY-MM-DD">YYYY-MM-DD (Ví dụ: 2026-12-31)</option>
        </select>
      );
    }

    if (key === 'system.datetime_format') {
      return (
        <select value={value} onChange={e => handleChange(key, e.target.value)}>
          <option value="DD/MM/YYYY HH:mm">DD/MM/YYYY HH:mm (31/12/2026 14:30)</option>
          <option value="MM/DD/YYYY HH:mm">MM/DD/YYYY HH:mm (12/31/2026 14:30)</option>
          <option value="YYYY-MM-DD HH:mm">YYYY-MM-DD HH:mm (2026-12-31 14:30)</option>
        </select>
      );
    }

    if (key === 'system.time_format') {
      return (
        <select value={value} onChange={e => handleChange(key, e.target.value)}>
          <option value="HH:mm">HH:mm (24 giờ, Ví dụ: 14:30)</option>
          <option value="hh:mm A">hh:mm A (12 giờ, Ví dụ: 02:30 PM)</option>
        </select>
      );
    }

    if (BOOLEAN_KEYS.has(key)) {
      return (
        <select value={value} onChange={e => handleChange(key, e.target.value)}>
          {isIntegrationKey(key) && <option value="">Theo file cấu hình (.env)</option>}
          <option value="true">Bật (True)</option>
          <option value="false">Tắt (False)</option>
        </select>
      );
    }

    if (key === 'callcenter.fallback_routing_strategy') {
      return (
        <select value={value} onChange={e => handleChange(key, e.target.value)}>
          <option value="RoundRobin">Xoay vòng (RoundRobin)</option>
          <option value="Queue">Hàng đợi (Queue)</option>
          <option value="Extension">Máy nhánh (Extension)</option>
        </select>
      );
    }

    if (item.isSecret || key === 'callcenter.pitel_secret_key' || key === 'callcenter.api_key') {
      const willClear = clearKeys.has(key);
      return (
        <div className={styles.secretRow}>
          <input
            type="password"
            autoComplete="new-password"
            value={value}
            disabled={willClear}
            onChange={e => handleChange(key, e.target.value)}
            placeholder={willClear
              ? 'Sẽ xoá khi lưu — quay về dùng file cấu hình'
              : item.hasValue ? '•••••••• Đã lưu — để trống nếu không đổi' : 'Chưa nhập — dán giá trị mới vào đây'}
          />
          {item.hasValue && (
            <button
              type="button"
              className={styles.clearBtn}
              title={willClear ? 'Huỷ xoá' : 'Xoá giá trị đã lưu (dùng lại file cấu hình)'}
              onClick={() => {
                setClearKeys(prev => {
                  const next = new Set(prev);
                  if (next.has(key)) next.delete(key); else next.add(key);
                  return next;
                });
                handleChange(key, '');
              }}
            >
              <X size={14} /> {willClear ? 'Huỷ' : 'Xoá'}
            </button>
          )}
        </div>
      );
    }

    return (
      <input
        type="text"
        value={value}
        onChange={e => handleChange(key, e.target.value)}
        placeholder={`Nhập ${item.description || item.configKey}...`}
      />
    );
  };

  if (loading) {
    return (
      <div className={styles.pageContainer}>
        <div className={styles.loadingContainer}>
          <RefreshCw className="animate-spin" size={20} />
          <span>Đang tải cấu hình hệ thống...</span>
        </div>
      </div>
    );
  }

  return (
    <div className={styles.pageContainer}>
      <div className={styles.header}>
        <div>
          <h1 className={styles.title}>Cấu hình Hệ thống</h1>
          <p className={styles.subtitle}>Quản lý các thông số toàn hệ thống. Với AI, SMTP, Zalo, Thanh toán: giá trị nhập ở đây được ưu tiên, để trống thì dùng file cấu hình (.env); có hiệu lực ngay sau khi lưu.</p>
        </div>
      </div>

      {message && (
        <div className={`${styles.alert} ${message.type === 'success' ? styles.alertSuccess : styles.alertDanger}`}>
          {message.type === 'success' && <CheckCircle size={16} />}
          <span>{message.text}</span>
        </div>
      )}

      <div className={styles.contentLayout}>
        <div className={styles.groupList}>
          {groups.map(group => {
            const isActive = group.groupName === activeGroupName;
            return (
              <button
                key={group.groupName}
                type="button"
                className={`${styles.groupCard} ${isActive ? styles.active : ''}`}
                onClick={() => setActiveGroupName(group.groupName)}
              >
                <div className={styles.groupInfo}>
                  {getGroupIcon(group.groupName)}
                  <span className={styles.groupTitle}>{group.groupName}</span>
                </div>
                <span className={styles.countBadge}>{group.items.length} mục</span>
              </button>
            );
          })}
        </div>

        <div className={styles.detailPanel}>
          <div className={styles.panelHeader}>
            <span className={styles.panelTitle}>Chi tiết Cấu hình — Nhóm {activeGroupName}</span>
          </div>

          {activeGroup ? (
            <>
              <div className={styles.formGrid}>
                {activeGroup.items.map(item => (
                  <div key={item.configKey} className={styles.fieldGroup}>
                    <label className={styles.fieldLabelBlock}>
                      {item.configKey === 'system.company_email_domain' ? (
                        <div className={styles.fieldLabelPrimary}>
                          Cho phép sử dụng đuôi mail của công ty để thực hiện login vào hệ thống
                        </div>
                      ) : (
                        item.description || item.configKey
                      )}
                    </label>
                    <span className={styles.description}>Key: {item.configKey}</span>
                    {renderFieldInput(item)}
                    {isIntegrationKey(item.configKey) && (() => {
                      const typed = (formData[item.configKey] ?? '').trim() !== '';
                      const fromApp = !clearKeys.has(item.configKey) && (item.isSecret ? (item.hasValue || typed) : typed);
                      const cls = fromApp ? styles.sourceApp : item.hasFileFallback ? styles.sourceFile : styles.sourceNone;
                      return (
                        <span className={`${styles.sourceHint} ${cls}`}>
                          {fromApp
                            ? '● Đang dùng giá trị nhập trên phần mềm'
                            : item.hasFileFallback
                              ? '○ Để trống → đang dùng giá trị trong file cấu hình (.env)'
                              : '○ Chưa cấu hình ở đâu — tính năng sẽ chạy chế độ dự phòng'}
                        </span>
                      );
                    })()}
                  </div>
                ))}
              </div>

              <div className={styles.actionFooter}>
                <button
                  type="button"
                  onClick={handleSave}
                  disabled={saving}
                  className={styles.saveBtn}
                >
                  <Save size={16} />
                  <span>{saving ? 'Đang lưu...' : 'Lưu cấu hình'}</span>
                </button>
              </div>
            </>
          ) : (
            <div>Vui lòng chọn một nhóm cấu hình.</div>
          )}
        </div>
      </div>
    </div>
  );
};
