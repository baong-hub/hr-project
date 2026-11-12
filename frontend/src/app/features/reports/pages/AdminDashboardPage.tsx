import React, { useState, useEffect, useRef } from 'react';
import { reportService } from '../../../core/services/report.service';
import type { AdminSummary } from '../../../core/models/report.model';
import { Users, Building, FileClock, ClipboardList, AlertCircle, RefreshCw, Calendar } from 'lucide-react';
import styles from './AdminDashboardPage.module.scss';

// Ngày theo giờ địa phương dạng yyyy-MM-dd (toISOString lệch ngày do UTC)
const toDateInput = (d: Date) =>
  `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;

export const AdminDashboardPage: React.FC = () => {
  const [summary, setSummary] = useState<AdminSummary | null>(null);
  const [isLoading, setIsLoading] = useState(false);
  const [hasError, setHasError] = useState(false);
  const [filterRange, setFilterRange] = useState<'7' | '30' | 'month' | 'custom'>('30');
  // Khoảng ngày tùy chọn (yyyy-MM-dd), mặc định 30 ngày gần nhất
  const [customFrom, setCustomFrom] = useState(() => toDateInput(new Date(Date.now() - 30 * 86400000)));
  const [customTo, setCustomTo] = useState(() => toDateInput(new Date()));
  const customInvalid = !customFrom || !customTo || customFrom > customTo;
  const requestIdRef = useRef(0);

  const fetchData = async () => {
    if (filterRange === 'custom' && customInvalid) return;
    // Bỏ qua phản hồi cũ khi đổi bộ lọc liên tục
    const requestId = ++requestIdRef.current;
    setIsLoading(true);
    setHasError(false);
    try {
      const res = await reportService.getAdminSummary(
        filterRange === 'custom' ? { from: customFrom, to: customTo } : { range: filterRange }
      );
      if (requestId !== requestIdRef.current) return;
      if (res.data?.success && res.data.data) {
        setSummary(res.data.data);
      } else {
        setHasError(true);
      }
    } catch (err) {
      if (requestId !== requestIdRef.current) return;
      console.error('Error fetching admin summary data', err);
      setHasError(true);
    } finally {
      if (requestId === requestIdRef.current) setIsLoading(false);
    }
  };

  useEffect(() => {
    fetchData();
  }, [filterRange, customFrom, customTo]);

  if (isLoading && !summary) {
    return (
      <div className={styles.stateContainer}>
        <div className={styles.loadingSpinner} />
        <p className={styles.stateText}>Đang tải thống kê toàn sàn...</p>
      </div>
    );
  }

  if (hasError) {
    return (
      <div className={styles.stateContainer}>
        <AlertCircle size={40} className={styles.errorIcon} />
        <p className={styles.stateText_error}>Không thể tải dữ liệu báo cáo hệ thống.</p>
        <button className={styles.btnRetry} onClick={fetchData}>
          <RefreshCw size={16} /> Thử lại
        </button>
      </div>
    );
  }

  // Dynamic calculations for SVG charts
  // Thang trục là bội số của 3 để 3 vạch lưới đều là số nguyên khác nhau (trước đây hiện '1, 1, 0, 0')
  const rawMax = Math.max(summary?.totalCandidates || 0, summary?.totalCompanies || 0);
  const maxVal = Math.max(3, Math.ceil(rawMax / 3) * 3);
  // Cột cao theo cùng thang với lưới: 0 = y160, maxVal = y20 (140px)
  const candHeight = Math.max(4, Math.round(((summary?.totalCandidates || 0) / maxVal) * 140));
  const candY = 160 - candHeight;
  const compHeight = Math.max(4, Math.round(((summary?.totalCompanies || 0) / maxVal) * 140));
  const compY = 160 - compHeight;

  // Active jobs rate from DB
  const activeRate = summary?.activeJobsRate ?? (
    summary && summary.totalJobs > 0 
      ? Math.round(((summary.activeJobs ?? summary.totalJobs) / summary.totalJobs) * 100) 
      : 0
  );
  const circumference = 251.327; // 2 * PI * 40
  const dashLength = (activeRate / 100) * circumference;

  return (
    <div className={styles.page}>
      <div className={styles.header}>
        <div className={styles.titleWrapper}>
          <h1>Dashboard Quản trị hệ thống</h1>
          <p className={styles.subtitle}>Giám sát chỉ số tăng trưởng và hoạt động toàn sàn</p>
        </div>
        <div className={styles.filterArea}>
        <div className={styles.filterGroup}>
          <button 
            className={`${styles.filterBtn} ${filterRange === '7' ? styles.filterBtn_active : ''}`}
            onClick={() => setFilterRange('7')}
          >
            7 ngày qua
          </button>
          <button 
            className={`${styles.filterBtn} ${filterRange === '30' ? styles.filterBtn_active : ''}`}
            onClick={() => setFilterRange('30')}
          >
            30 ngày qua
          </button>
          <button 
            className={`${styles.filterBtn} ${filterRange === 'month' ? styles.filterBtn_active : ''}`}
            onClick={() => setFilterRange('month')}
          >
            Tháng này
          </button>
          <button 
            className={`${styles.filterBtn} ${filterRange === 'custom' ? styles.filterBtn_active : ''}`}
            onClick={() => setFilterRange('custom')}
          >
            <Calendar size={14} /> Tùy chọn
          </button>
        </div>
        {filterRange === 'custom' && (
          <div className={styles.customRange}>
            <input type="date" aria-label="Từ ngày" value={customFrom} max={customTo || undefined}
              onChange={(e) => setCustomFrom(e.target.value)} />
            <span>–</span>
            <input type="date" aria-label="Đến ngày" value={customTo} min={customFrom || undefined}
              onChange={(e) => setCustomTo(e.target.value)} />
            {customInvalid && <span className={styles.customRangeError}>Khoảng ngày không hợp lệ</span>}
          </div>
        )}
        </div>
      </div>

      {summary && (
        <>
          <div className={styles.kpis}>
            <div className={styles.kpiCard}>
              <div className={`${styles.kpiIconWrapper} ${styles.iconInfo}`}>
                <Users size={22} />
              </div>
              <div className={styles.kpiInfo}>
                <span className={styles.kpiLabel}>Ứng viên đăng ký</span>
                <span className={styles.kpiVal}>{(summary.totalCandidates || 0).toLocaleString()}</span>
                {summary.candidatesTrendPercentage !== undefined && (
                  <span className={`${styles.trendText} ${summary.candidatesTrendPercentage >= 0 ? styles.trendPositive : styles.trendNegative}`}>
                    {summary.candidatesTrendPercentage >= 0 ? `+${summary.candidatesTrendPercentage}%` : `${summary.candidatesTrendPercentage}%`} so với kỳ trước
                  </span>
                )}
              </div>
            </div>

            <div className={styles.kpiCard}>
              <div className={`${styles.kpiIconWrapper} ${styles.iconSuccess}`}>
                <Building size={22} />
              </div>
              <div className={styles.kpiInfo}>
                <span className={styles.kpiLabel}>Doanh nghiệp đăng ký</span>
                <span className={styles.kpiVal}>{(summary.totalCompanies || 0).toLocaleString()}</span>
                {summary.companiesTrendPercentage !== undefined && (
                  <span className={`${styles.trendText} ${summary.companiesTrendPercentage >= 0 ? styles.trendPositive : styles.trendNegative}`}>
                    {summary.companiesTrendPercentage >= 0 ? `+${summary.companiesTrendPercentage}%` : `${summary.companiesTrendPercentage}%`} so với kỳ trước
                  </span>
                )}
              </div>
            </div>

            <div className={styles.kpiCard}>
              <div className={`${styles.kpiIconWrapper} ${styles.iconWarning}`}>
                <FileClock size={22} />
              </div>
              <div className={styles.kpiInfo}>
                <span className={styles.kpiLabel}>Tin tuyển dụng</span>
                <span className={styles.kpiVal}>{(summary.totalJobs || 0).toLocaleString()}</span>
                {summary.jobsTrendPercentage !== undefined && (
                  <span className={`${styles.trendText} ${summary.jobsTrendPercentage >= 0 ? styles.trendPositive : styles.trendNegative}`}>
                    {summary.jobsTrendPercentage >= 0 ? `+${summary.jobsTrendPercentage}%` : `${summary.jobsTrendPercentage}%`} so với kỳ trước
                  </span>
                )}
              </div>
            </div>

            <div className={styles.kpiCard}>
              <div className={`${styles.kpiIconWrapper} ${styles.iconPrimary}`}>
                <ClipboardList size={22} />
              </div>
              <div className={styles.kpiInfo}>
                <span className={styles.kpiLabel}>Tổng số đơn ứng tuyển</span>
                <span className={styles.kpiVal}>{(summary.totalApplications || 0).toLocaleString()}</span>
                {summary.applicationsTrendPercentage !== undefined && (
                  <span className={`${styles.trendText} ${summary.applicationsTrendPercentage >= 0 ? styles.trendPositive : styles.trendNegative}`}>
                    {summary.applicationsTrendPercentage >= 0 ? `+${summary.applicationsTrendPercentage}%` : `${summary.applicationsTrendPercentage}%`} so với kỳ trước
                  </span>
                )}
              </div>
            </div>
          </div>

          <div className={styles.chartsGrid}>
            <div className={styles.chartCard}>
              <h3>So sánh lượt đăng ký</h3>
              <p className={styles.chartSubtitle}>Biểu đồ cột biểu thị tương quan Ứng viên vs Nhà tuyển dụng (theo dữ liệu thực tế)</p>
              
              <div className={styles.barChartContainer}>
                <svg viewBox="0 0 400 200" width="100%" height="100%">
                  <line x1="40" y1="20" x2="380" y2="20" stroke="var(--color-border-default)" strokeWidth="1" />
                  <line x1="40" y1="66.7" x2="380" y2="66.7" stroke="var(--color-border-default)" strokeWidth="1" />
                  <line x1="40" y1="113.3" x2="380" y2="113.3" stroke="var(--color-border-default)" strokeWidth="1" />
                  <line x1="40" y1="160" x2="380" y2="160" stroke="var(--color-border-strong)" strokeWidth="1.5" />

                  <text x="10" y="25" fill="var(--color-text-muted)" fontSize="10">{maxVal}</text>
                  <text x="10" y="71" fill="var(--color-text-muted)" fontSize="10">{(maxVal * 2) / 3}</text>
                  <text x="10" y="117" fill="var(--color-text-muted)" fontSize="10">{maxVal / 3}</text>
                  <text x="10" y="165" fill="var(--color-text-muted)" fontSize="10">0</text>

                  <text x="80" y="180" fill="var(--color-text-secondary)" fontSize="10" fontWeight="bold">Ứng viên</text>
                  <text x="260" y="180" fill="var(--color-text-secondary)" fontSize="10" fontWeight="bold">Doanh nghiệp</text>

                  <rect 
                    x="85" 
                    y={candY} 
                    width="40" 
                    height={candHeight} 
                    rx="4" 
                    fill="var(--color-primary)" 
                  />
                  <text x="105" y={Math.max(16, candY - 8)} textAnchor="middle" fill="var(--color-primary)" fontSize="11" fontWeight="bold">
                    {summary.totalCandidates}
                  </text>

                  <rect 
                    x="275" 
                    y={compY} 
                    width="40" 
                    height={compHeight} 
                    rx="4" 
                    fill="var(--color-success)" 
                  />
                  <text x="295" y={Math.max(16, compY - 8)} textAnchor="middle" fill="var(--color-success)" fontSize="11" fontWeight="bold">
                    {summary.totalCompanies}
                  </text>
                </svg>
              </div>
            </div>

            <div className={styles.chartCard}>
              <h3>Tỷ lệ tin tuyển dụng đang hoạt động</h3>
              <p className={styles.chartSubtitle}>Tin đang mở (đã đăng, còn hạn) trên tổng số tin hiện có — số liệu tại thời điểm hiện tại</p>
              
              <div className={styles.pieContainer}>
                <div className={styles.pieChart}>
                  <svg viewBox="0 0 100 100" width="120" height="120">
                    <circle cx="50" cy="50" r="40" fill="transparent" stroke="var(--color-border-default)" strokeWidth="10" />
                    <circle 
                      cx="50" 
                      cy="50" 
                      r="40" 
                      fill="transparent" 
                      stroke="var(--color-brand-primary)" 
                      strokeWidth="10" 
                      strokeDasharray={`${dashLength.toFixed(1)} ${circumference.toFixed(1)}`} 
                      strokeDashoffset="0"
                      transform="rotate(-90 50 50)" 
                    />
                  </svg>
                  <div className={styles.pieCenter}>{activeRate}%</div>
                </div>
                <div className={styles.pieLegend}>
                  <div className={styles.legendItem}>
                    <span className={`${styles.legendDot} ${styles.dotPrimary}`} />
                    <span>Tin đang tuyển ({summary.activeJobs || 0})</span>
                  </div>
                  <div className={styles.legendItem}>
                    <span className={`${styles.legendDot} ${styles.dotMuted}`} />
                    <span>Đã đóng/Hết hạn/Tạm dừng ({Math.max(0, (summary.totalJobsAllTime ?? summary.totalJobs ?? 0) - (summary.activeJobs || 0))})</span>
                  </div>
                </div>
              </div>
            </div>
          </div>

          <div className={styles.tableCard}>
            <h3>Tăng trưởng tài nguyên</h3>
            <p className={styles.tableSubtitle}>Tổng quan số liệu bài đăng tuyển dụng và hồ sơ nộp</p>
            <div className={styles.tableWrapper}>
              <table className={styles.table}>
                <thead>
                  <tr>
                    <th>Chỉ số</th>
                    <th>Tổng số lượng</th>
                    <th>Tình trạng</th>
                  </tr>
                </thead>
                <tbody>
                  <tr>
                    <td className={styles.tableLabelCell}>Tin tuyển dụng đăng mới trong kỳ</td>
                    <td>{summary.totalJobs} tin đăng <span className={styles.tableMuted}>· đang mở hiện tại: {summary.activeJobs ?? 0}</span></td>
                    <td>
                      <span className={styles.badge_success}>
                        {summary.jobsTrendLabel || 'Ổn định'}
                      </span>
                    </td>
                  </tr>
                  <tr>
                    <td className={styles.tableLabelCell}>Hồ sơ ứng tuyển phát sinh</td>
                    <td>{summary.totalApplications} lượt nộp</td>
                    <td>
                      <span className={styles.badge_success}>
                        {summary.applicationsTrendLabel || 'Tăng trưởng ổn định'}
                      </span>
                    </td>
                  </tr>
                </tbody>
              </table>
            </div>
          </div>
        </>
      )}
    </div>
  );
};

