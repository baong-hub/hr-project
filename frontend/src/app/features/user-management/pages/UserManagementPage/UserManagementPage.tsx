import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { User, GetUsersParams } from '../../models/user.model';
import { userService } from '../../services/user.service';
import { Button } from '../../../../shared/ui/Button/Button';
import { UserFormModal } from '../../components/UserFormModal/UserFormModal';
import { UserResetPasswordModal } from '../../components/UserResetPasswordModal/UserResetPasswordModal';
import { ActiveSessionsModal } from '../../components/ActiveSessionsModal/ActiveSessionsModal';
import { Edit, Key, Trash2, UserPlus, RefreshCw, ShieldAlert, Monitor } from 'lucide-react';
import styles from './UserManagementPage.module.scss';
import { useHasPermission } from '../../../../core/hooks/useHasPermission';

export const UserManagementPage = () => {
  const { t } = useTranslation();
  // [BUG-USER-11] Ẩn thao tác khi không có quyền tương ứng
  const canCreate = useHasPermission('user:create');
  const canDelete = useHasPermission('user:delete');
  const [users, setUsers] = useState<User[]>([]);
  const [loading, setLoading] = useState(false);
  const [params, setParams] = useState<GetUsersParams>({ page: 1, pageSize: 20, keyword: '' });
  const [keywordInput, setKeywordInput] = useState('');
  const [total, setTotal] = useState(0);
  const requestIdRef = useRef(0);

  // Modals state
  const [isFormOpen, setIsFormOpen] = useState(false);
  const [isResetPassOpen, setIsResetPassOpen] = useState(false);
  const [isActiveSessionsOpen, setIsActiveSessionsOpen] = useState(false);
  const [selectedUser, setSelectedUser] = useState<User | undefined>(undefined);
  const [targetSessionUserId, setTargetSessionUserId] = useState<number | undefined>(undefined);
  const [targetSessionUserName, setTargetSessionUserName] = useState<string | undefined>(undefined);

  const loadUsers = async () => {
    // Bỏ qua phản hồi cũ khi gõ nhanh / đổi trang liên tục
    const requestId = ++requestIdRef.current;
    setLoading(true);
    try {
      const response = await userService.getAll({ ...params, keyword: params.keyword?.trim() || undefined });
      if (requestId !== requestIdRef.current) return;
      if (response.success) {
        setUsers(response.data.items);
        setTotal(response.data.meta?.total ?? response.data.items.length);
      }
    } finally {
      if (requestId === requestIdRef.current) setLoading(false);
    }
  };

  useEffect(() => {
    loadUsers();
  }, [params]);

  // Debounce ô tìm kiếm, đổi từ khóa thì quay về trang 1
  useEffect(() => {
    const timer = setTimeout(() => {
      setParams(prev => (prev.keyword === keywordInput ? prev : { ...prev, keyword: keywordInput, page: 1 }));
    }, 300);
    return () => clearTimeout(timer);
  }, [keywordInput]);

  const totalPages = Math.max(1, Math.ceil(total / params.pageSize));

  const handleAdd = () => {
    setSelectedUser(undefined);
    setIsFormOpen(true);
  };

  const handleEdit = async (user: User) => {
    setLoading(true);
    try {
      const response = await userService.getById(user.id);
      if (response.success) {
        setSelectedUser(response.data);
        setIsFormOpen(true);
      }
    } finally {
      setLoading(false);
    }
  };

  const handleResetPass = (user: User) => {
    setSelectedUser(user);
    setIsResetPassOpen(true);
  };

  const handleOpenUserSessions = (user?: User) => {
    if (user) {
      setTargetSessionUserId(user.id);
      setTargetSessionUserName(user.fullName || user.username);
    } else {
      setTargetSessionUserId(undefined);
      setTargetSessionUserName(undefined);
    }
    setIsActiveSessionsOpen(true);
  };

  const handleDelete = async (id: number) => {
    if (window.confirm(t('user.disable_confirm') || 'Bạn có chắc chắn muốn vô hiệu hóa tài khoản này?')) {
      const response = await userService.delete(id);
      if (response.success) {
        loadUsers();
      }
    }
  };

  return (
    <div className={styles.container}>
      <div className={styles.header}>
        <div className={styles.titleGroup}>
          <h2>{t('sidebar.module_user') || 'Quản lý tài khoản'}</h2>
          <p>{t('user.subtitle') || 'Danh sách nhân viên sử dụng hệ thống'}</p>
        </div>
        <div className={styles.headerActions}>
          <Button variant="outline" onClick={() => handleOpenUserSessions()} icon={<ShieldAlert size={18} />}>
            Giám sát phiên đăng nhập
          </Button>
          {canCreate && (
            <Button onClick={handleAdd} icon={<UserPlus size={18} />}>{t('user.add') || 'Thêm tài khoản'}</Button>
          )}
        </div>
      </div>

      <div className={styles.filterBar}>
        <div className={styles.searchBox}>
          <input 
            type="text" 
            placeholder={t('user.search_placeholder') || 'Tìm kiếm tài khoản, họ tên...'} 
            value={keywordInput}
            onChange={(e) => setKeywordInput(e.target.value)}
            onKeyDown={(e) => { if (e.key === 'Enter') setParams(prev => ({ ...prev, keyword: keywordInput, page: 1 })); }}
          />
        </div>
        <Button variant="secondary" onClick={loadUsers} icon={<RefreshCw size={18} />}>{t('common.refresh') || 'Làm mới'}</Button>
      </div>

      <div className={styles.content}>
        {loading ? (
          <div className={styles.loading}>{t('common.loading') || 'Đang tải dữ liệu...'}</div>
        ) : (
          <div className={styles.tableWrapper}>
            <table className={styles.table}>
              <thead>
                <tr>
                  <th>{t('user.username') || 'Tên đăng nhập'}</th>
                  <th>{t('user.fullName') || 'Họ và tên'}</th>
                  <th>Máy nhánh SIP</th>
                  <th>{t('user.accountType') || 'Loại'}</th>
                  <th>{t('user.role') || 'Vai trò'}</th>
                  <th>Phòng ban CRM</th>
                  <th>{t('user.site') || 'Chi nhánh'}</th>
                  <th>{t('common.status') || 'Trạng thái'}</th>
                  <th className={styles.colActions}>{t('common.actions') || 'Thao tác'}</th>
                </tr>
              </thead>
              <tbody>
                {users.length > 0 ? users.map(u => (
                  <tr key={u.id} className={!u.isActive ? styles.inactiveRow : ''}>
                    <td className={styles.username}>{u.username}</td>
                    <td className={styles.fullName}>{u.fullName}</td>
                    <td>{u.sipUsername ? <span className={styles.sipCode}>{u.sipUsername}</span> : <span className={styles.textMuted}>--</span>}</td>
                    <td>
                      <span className={`${styles.badge} ${u.accountType === 'Admin' ? styles.admin : styles.user}`}>
                        {u.accountType}
                      </span>
                    </td>
                    <td>
                      {u.roles && u.roles.length > 0 ? (
                        <span>{u.roles.join(', ')}</span>
                      ) : (
                        <span className={styles.textMuted}>--</span>
                      )}
                    </td>
                    <td>
                      {u.departmentName ? (
                        <span>{u.departmentName}</span>
                      ) : (
                        <span className={styles.textMuted}>--</span>
                      )}
                    </td>
                    <td>{u.siteName}</td>
                    <td>
                      <span className={`${styles.status} ${u.isActive ? styles.active : styles.inactive}`}>
                        {u.isActive ? (t('user.active') || 'Đang hoạt động') : (t('user.inactive') || 'Đã khóa')}
                      </span>
                    </td>
                    <td className={styles.actions}>
                      <button onClick={() => handleOpenUserSessions(u)} title="Giám sát phiên & Đăng xuất từ xa"><Monitor size={16} /></button>
                      <button onClick={() => handleEdit(u)} title={t('common.edit') || 'Sửa thông tin'}><Edit size={16} /></button>
                      <button onClick={() => handleResetPass(u)} title={t('user.reset_password') || 'Đặt lại mật khẩu'}><Key size={16} /></button>
                      {canDelete && (
                        <button onClick={() => handleDelete(u.id)} title={t('user.disable') || 'Vô hiệu hóa'} className={styles.deleteBtn}><Trash2 size={16} /></button>
                      )}
                    </td>
                  </tr>
                )) : (
                  <tr>
                    <td colSpan={9} className={styles.tableEmpty}>{t('user.empty') || 'Không có dữ liệu người dùng'}</td>
                  </tr>
                )}
              </tbody>
            </table>
          </div>
        )}
        {total > 0 && (
          <div className={styles.pagination}>
            <span>Hiển thị {users.length} / {total} tài khoản</span>
            <div className={styles.paginationButtons}>
              <button
                type="button"
                disabled={params.page <= 1 || loading}
                onClick={() => setParams(prev => ({ ...prev, page: prev.page - 1 }))}
              >
                ‹ Trước
              </button>
              <span>Trang {params.page} / {totalPages}</span>
              <button
                type="button"
                disabled={params.page >= totalPages || loading}
                onClick={() => setParams(prev => ({ ...prev, page: prev.page + 1 }))}
              >
                Sau ›
              </button>
            </div>
          </div>
        )}
      </div>

      {/* Modals */}
      <UserFormModal 
        isOpen={isFormOpen} 
        onClose={() => setIsFormOpen(false)} 
        onSave={loadUsers} 
        user={selectedUser} 
      />
      
      <UserResetPasswordModal 
        isOpen={isResetPassOpen} 
        onClose={() => setIsResetPassOpen(false)} 
        userId={selectedUser?.id} 
        username={selectedUser?.username}
      />
      
      <ActiveSessionsModal
        isOpen={isActiveSessionsOpen}
        onClose={() => setIsActiveSessionsOpen(false)}
        userId={targetSessionUserId}
        userName={targetSessionUserName}
      />
    </div>
  );
};
