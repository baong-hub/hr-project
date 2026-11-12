import React, { useCallback, useEffect, useState } from 'react';
import { companiesService, type RecruiterTeamDto } from '../../../core/services/companies.service';
import { toast } from '../../../core/services/toast.service';
import styles from '../pages/CompanyEditPage.module.scss';

const ROLE_LABELS: Record<string, string> = {
  OWNER: 'Chủ doanh nghiệp',
  HR_MANAGER: 'Trưởng nhân sự',
  RECRUITER: 'Chuyên viên tuyển dụng',
  HIRING_MANAGER: 'Quản lý tuyển dụng',
};

/** Đội tuyển dụng của doanh nghiệp: số tài khoản giới hạn theo gói dịch vụ (MaxRecruiters). */
export const RecruiterTeamSection: React.FC = () => {
  const [team, setTeam] = useState<RecruiterTeamDto | null>(null);
  const [fullName, setFullName] = useState('');
  const [email, setEmail] = useState('');
  const [position, setPosition] = useState('');
  const [submitting, setSubmitting] = useState(false);

  const loadTeam = useCallback(async () => {
    try {
      const res = await companiesService.getMyTeam();
      if (res.data?.success && res.data.data) setTeam(res.data.data);
    } catch (err) {
      console.error(err);
    }
  }, []);

  useEffect(() => {
    loadTeam();
  }, [loadTeam]);

  if (!team) return null;

  const activeCount = team.members.filter((m) => m.isActive).length;
  const isFull = activeCount >= team.maxRecruiters;

  const handleAdd = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!fullName.trim() || !email.trim()) return;
    setSubmitting(true);
    try {
      const res = await companiesService.addRecruiter({ fullName: fullName.trim(), email: email.trim(), position: position.trim() || undefined });
      if (res.data?.success) {
        toast.success(`Đã thêm ${email.trim()}. Thư mời đặt mật khẩu đã được gửi.`);
        setFullName('');
        setEmail('');
        setPosition('');
        await loadTeam();
      }
    } catch (err) {
      console.error(err);
    } finally {
      setSubmitting(false);
    }
  };

  const handleRemove = async (employerId: number, name: string) => {
    if (!window.confirm(`Vô hiệu hóa tài khoản tuyển dụng của ${name}? Người này sẽ bị đăng xuất ngay.`)) return;
    try {
      const res = await companiesService.removeRecruiter(employerId);
      if (res.data?.success) {
        toast.success('Đã vô hiệu hóa tài khoản thành viên.');
        await loadTeam();
      }
    } catch (err) {
      console.error(err);
    }
  };

  return (
    <div className={styles.card}>
      <h3 className={styles.cardTitle}>
        Đội tuyển dụng ({activeCount}/{team.maxRecruiters} tài khoản theo gói dịch vụ)
      </h3>

      <div className={styles.fieldGroupVertical}>
        {team.members.map((m) => (
          <div key={m.employerId} className={styles.addressRow}>
            <span>
              <strong>{m.fullName}</strong> — {m.email}
              {m.position ? ` · ${m.position}` : ''} · {ROLE_LABELS[m.roleInCompany] ?? m.roleInCompany}
              {m.isMe ? ' (bạn)' : ''}
              {!m.isActive ? ' · đã vô hiệu hóa' : ''}
            </span>
            {team.canManage && !m.isMe && m.roleInCompany !== 'OWNER' && m.isActive && (
              <button type="button" className={styles.btnDeleteAddress} onClick={() => handleRemove(m.employerId, m.fullName)}>
                Vô hiệu hóa
              </button>
            )}
          </div>
        ))}
      </div>

      {team.canManage && (
        isFull ? (
          <p className={styles.label}>Đã đạt giới hạn số tài khoản của gói hiện tại. Nâng cấp gói để thêm thành viên.</p>
        ) : (
          // Không dùng <form> lồng trong form của trang: xử lý bằng nút riêng
          <div className={styles.fieldGroupGrid}>
            <input className={styles.input} placeholder="Họ và tên *" value={fullName} onChange={(e) => setFullName(e.target.value)} aria-label="Họ và tên thành viên" />
            <input className={styles.input} type="email" placeholder="Email *" value={email} onChange={(e) => setEmail(e.target.value)} aria-label="Email thành viên" />
            <input className={styles.input} placeholder="Chức danh" value={position} onChange={(e) => setPosition(e.target.value)} aria-label="Chức danh thành viên" />
            <button type="button" className={styles.btnAddAddress} onClick={handleAdd} disabled={submitting || !fullName.trim() || !email.trim()}>
              {submitting ? 'Đang thêm...' : '+ Thêm thành viên'}
            </button>
          </div>
        )
      )}
    </div>
  );
};
