import React, { useState, useEffect, useCallback, useRef } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { Check, QrCode, Copy, CheckCircle2, Loader2, X } from 'lucide-react';
import {
  subscriptionService,
  planCode,
  YEARLY_DISCOUNT_RATE,
  type PlanDto,
  type CheckoutResultDto,
} from '../../core/services/subscription.service';
import { authService } from '../../core/services/auth.service';
import { toast } from '../../core/services/toast.service';
import { SeoHead } from '../../shared/components/SeoHead';
import styles from './PricingPage.module.scss';

type BillingCycle = 'monthly' | 'yearly';

const PLAN_ORDER: Record<string, number> = { FREE: 1, PRO: 2, BUSINESS: 3, ENTERPRISE: 4 };
const UNLIMITED = 9999;

const formatVnd = (n: number) => `${Math.round(n).toLocaleString('vi-VN')} đ`;

/** Tổng tiền thanh toán — cùng công thức với SubscriptionPlanCatalog.TotalPrice ở backend. */
const totalPrice = (plan: PlanDto, cycle: BillingCycle) =>
  cycle === 'yearly' ? Math.round(plan.monthlyPriceVnd * 12 * (1 - YEARLY_DISCOUNT_RATE)) : plan.monthlyPriceVnd;

const getRole = () => {
  const user = authService.getUser();
  const role = (user?.role || '').toString().toUpperCase();
  const roles: string[] = user?.roles || [];
  return {
    isEmployer: role === 'EMPLOYER' || roles.includes('Nhà tuyển dụng'),
    isAdmin: role === 'ADMIN' || roles.includes('Super Admin'),
  };
};

export const PricingPage: React.FC = () => {
  const navigate = useNavigate();
  const [searchParams, setSearchParams] = useSearchParams();
  const [plans, setPlans] = useState<PlanDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState(false);
  const [billingCycle, setBillingCycle] = useState<BillingCycle>(searchParams.get('cycle') === 'yearly' ? 'yearly' : 'monthly');
  const [currentPlan, setCurrentPlan] = useState<string | null>(null);
  const [selectedPlan, setSelectedPlan] = useState<PlanDto | null>(null);
  const [checkoutLoading, setCheckoutLoading] = useState(false);
  const [checkoutResult, setCheckoutResult] = useState<CheckoutResultDto | null>(null);
  const [copied, setCopied] = useState(false);
  const resumedRef = useRef(false);

  const loadPlans = useCallback(async () => {
    setLoading(true);
    setLoadError(false);
    try {
      const res = await subscriptionService.getPlans();
      if (res.success && Array.isArray(res.data)) {
        setPlans(
          [...res.data].sort(
            (a: PlanDto, b: PlanDto) => (PLAN_ORDER[planCode(a.plan)] ?? 99) - (PLAN_ORDER[planCode(b.plan)] ?? 99)
          )
        );
      } else {
        setLoadError(true);
      }
    } catch {
      setLoadError(true);
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    loadPlans();
    // NTD: đánh dấu gói đang dùng
    if (authService.isAuthenticated() && getRole().isEmployer) {
      subscriptionService
        .getCurrentSubscription()
        .then((res) => {
          if (res.success && res.data?.isActive) setCurrentPlan(planCode(res.data.planName));
        })
        .catch(() => {});
    }
  }, [loadPlans]);

  const startCheckout = useCallback(async (plan: PlanDto, cycle: BillingCycle) => {
    setSelectedPlan(plan);
    setCheckoutResult(null);
    setCheckoutLoading(true);
    try {
      const res = await subscriptionService.createCheckout({ plan: planCode(plan.plan), months: cycle === 'yearly' ? 12 : 1 });
      if (res.success && res.data) {
        setCheckoutResult(res.data);
      } else {
        setSelectedPlan(null);
      }
    } catch {
      // Interceptor đã hiển thị lỗi (vd. tài khoản chưa liên kết doanh nghiệp): đóng modal thay vì để trống
      setSelectedPlan(null);
    } finally {
      setCheckoutLoading(false);
    }
  }, []);

  const handleSelectPlan = useCallback((plan: PlanDto, cycle: BillingCycle) => {
    const code = planCode(plan.plan);
    const isFree = code === 'FREE' || plan.monthlyPriceVnd === 0;

    if (!authService.isAuthenticated()) {
      if (isFree) {
        navigate('/auth/register/employer');
      } else {
        // Sau khi đăng nhập quay lại đúng gói / chu kỳ và tự mở thanh toán
        toast.info('Vui lòng đăng nhập tài khoản nhà tuyển dụng để mua gói dịch vụ.');
        navigate(`/auth/login?redirect=${encodeURIComponent(`/pricing?plan=${code}&cycle=${cycle}`)}`);
      }
      return;
    }

    const { isEmployer, isAdmin } = getRole();
    if (!isEmployer || isAdmin) {
      toast.info('Gói dịch vụ dành cho tài khoản nhà tuyển dụng.');
      return;
    }

    if (isFree) {
      navigate('/employer/jobs/new');
      return;
    }

    startCheckout(plan, cycle);
  }, [navigate, startCheckout]);

  // Quay lại từ trang đăng nhập với ?plan=...: tự mở thanh toán gói đã chọn (chỉ 1 lần)
  useEffect(() => {
    const wanted = searchParams.get('plan');
    if (!wanted || resumedRef.current || plans.length === 0 || !authService.isAuthenticated()) return;
    resumedRef.current = true;
    const plan = plans.find((p) => planCode(p.plan) === wanted.toUpperCase());
    setSearchParams({}, { replace: true });
    if (plan) handleSelectPlan(plan, billingCycle);
  }, [plans, searchParams, setSearchParams, handleSelectPlan, billingCycle]);

  const copyToClipboard = (text: string) => {
    navigator.clipboard.writeText(text);
    setCopied(true);
    setTimeout(() => setCopied(false), 2000);
  };

  const closeModal = () => {
    setSelectedPlan(null);
    setCheckoutResult(null);
  };

  const isRecommendedPlan = (p: PlanDto) => planCode(p.plan) === 'PRO';
  const colClass = (p: PlanDto, extra = '') =>
    `${styles.valCell} ${isRecommendedPlan(p) ? `${styles.recommendedCol} ${extra}` : ''}`;

  const yesNo = (value: boolean) =>
    value ? <Check size={18} className={styles.iconCheck} aria-label="Có" /> : <span className={styles.dash} aria-label="Không">—</span>;

  const ctaLabel = (p: PlanDto) => {
    const code = planCode(p.plan);
    if (currentPlan === code) return 'Gói hiện tại';
    if (code === 'FREE' || p.monthlyPriceVnd === 0) return 'Bắt đầu miễn phí';
    return currentPlan ? 'Nâng cấp / gia hạn' : 'Chọn gói này';
  };

  return (
    <div className={styles.pricingPage}>
      <SeoHead
        title="Bảng Giá Dịch Vụ Tuyển Dụng | HR Portal"
        description="Bảng so sánh chi tiết các gói tuyển dụng dành cho doanh nghiệp. Minh bạch tính năng, không phát sinh chi phí ẩn."
        ogType="website"
      />

      {/* Hero */}
      <section className={styles.hero}>
        <div className="container-public">
          <span className={styles.eyebrow}>Bảng giá minh bạch</span>
          <h1 className={styles.heroTitle}>Bảng So Sánh Gói Dịch Vụ Tuyển Dụng</h1>
          <p className={styles.heroDesc}>
            Các gói dịch vụ được thiết kế theo đúng quy mô và nhu cầu tuyển dụng thực tế của doanh nghiệp, giúp bạn tối ưu chi phí và tiếp cận ứng viên nhanh chóng.
          </p>

          <div className={styles.cycleToggle} role="group" aria-label="Chu kỳ thanh toán">
            <button
              type="button"
              className={`${styles.cycleBtn} ${billingCycle === 'monthly' ? styles.active : ''}`}
              onClick={() => setBillingCycle('monthly')}
              aria-pressed={billingCycle === 'monthly'}
            >
              Thanh toán theo tháng
            </button>
            <button
              type="button"
              className={`${styles.cycleBtn} ${billingCycle === 'yearly' ? styles.active : ''}`}
              onClick={() => setBillingCycle('yearly')}
              aria-pressed={billingCycle === 'yearly'}
            >
              Thanh toán theo năm (Tiết kiệm {YEARLY_DISCOUNT_RATE * 100}%)
            </button>
          </div>
        </div>
      </section>

      {/* Comparison Table Section */}
      <section className={styles.section}>
        <div className="container-public">
          <div className={styles.tableCard}>
            {loading ? (
              <div className={styles.modalLoading}>
                <Loader2 size={32} className={styles.spinner} />
                <p>Đang tải bảng giá...</p>
              </div>
            ) : loadError ? (
              <div className={styles.modalLoading}>
                <p>Không tải được bảng giá. Vui lòng thử lại.</p>
                <button type="button" className={styles.btnSecondary} onClick={loadPlans}>Tải lại</button>
              </div>
            ) : (
              <div className={styles.tableWrapper}>
                <table className={styles.comparisonTable}>
                  <thead>
                    <tr>
                      <th className={styles.featureColHeader}>Tính năng & Quyền lợi</th>
                      {plans.map((p) => {
                        const isRec = isRecommendedPlan(p);
                        const code = planCode(p.plan);
                        const price = totalPrice(p, billingCycle);
                        return (
                          <th
                            key={code}
                            className={`${styles.planColHeader} ${isRec ? `${styles.recommendedCol} ${styles.recommendedTopBorder}` : ''}`}
                          >
                            <div className={styles.badgeWrap}>
                              {currentPlan === code ? (
                                <span className={styles.recommendedBadge}>Đang sử dụng</span>
                              ) : isRec ? (
                                <span className={styles.recommendedBadge}>Khuyên dùng</span>
                              ) : null}
                            </div>
                            <div className={styles.planName}>{p.displayName || p.name}</div>
                            <div className={styles.planPrice}>
                              <span className="tabular-nums">{formatVnd(price)}</span>
                              {price > 0 && <span className={styles.unit}>/ {billingCycle === 'yearly' ? 'năm' : 'tháng'}</span>}
                            </div>
                            {billingCycle === 'yearly' && price > 0 && (
                              <div className={styles.featureSub}>
                                ≈ {formatVnd(price / 12)} / tháng · thay vì {formatVnd(p.monthlyPriceVnd * 12)}
                              </div>
                            )}
                            <button
                              type="button"
                              className={isRec ? styles.btnPrimary : styles.btnSecondary}
                              onClick={() => handleSelectPlan(p, billingCycle)}
                              disabled={currentPlan === code && p.monthlyPriceVnd === 0}
                            >
                              {ctaLabel(p)}
                            </button>
                          </th>
                        );
                      })}
                    </tr>
                  </thead>

                  <tbody>
                    <tr className={styles.categoryRow}>
                      <td colSpan={plans.length + 1}>Đăng tin & Quảng bá</td>
                    </tr>
                    <tr className={styles.dataRow}>
                      <td className={styles.featureNameCell}>
                        Tin tuyển dụng đang mở cùng lúc
                        <span className={styles.featureSub}>Tin đã đăng, chờ duyệt hoặc tạm dừng</span>
                      </td>
                      {plans.map((p) => (
                        <td key={planCode(p.plan)} className={colClass(p)}>
                          <span className="tabular-nums">{p.maxJobs >= UNLIMITED ? 'Không giới hạn' : `${p.maxJobs} tin`}</span>
                        </td>
                      ))}
                    </tr>
                    <tr className={styles.dataRow}>
                      <td className={styles.featureNameCell}>
                        Đẩy tin Nổi bật / Tuyển gấp
                        <span className={styles.featureSub}>Ưu tiên vị trí hiển thị và thu hút ứng viên</span>
                      </td>
                      {plans.map((p) => (
                        <td key={planCode(p.plan)} className={colClass(p)}>{yesNo(p.monthlyPriceVnd > 0)}</td>
                      ))}
                    </tr>

                    <tr className={styles.categoryRow}>
                      <td colSpan={plans.length + 1}>Hồ sơ ứng viên & Đội tuyển dụng</td>
                    </tr>
                    <tr className={styles.dataRow}>
                      <td className={styles.featureNameCell}>
                        Mở khóa hồ sơ ứng viên mỗi tháng
                        <span className={styles.featureSub}>Xem email, số điện thoại và CV trong kho ứng viên</span>
                      </td>
                      {plans.map((p) => (
                        <td key={planCode(p.plan)} className={colClass(p)}>
                          <span className="tabular-nums">{p.maxCvViews.toLocaleString('vi-VN')} hồ sơ</span>
                        </td>
                      ))}
                    </tr>
                    <tr className={styles.dataRow}>
                      <td className={styles.featureNameCell}>
                        Tài khoản thành viên tuyển dụng
                        <span className={styles.featureSub}>Số tài khoản nhà tuyển dụng của doanh nghiệp</span>
                      </td>
                      {plans.map((p) => (
                        <td key={planCode(p.plan)} className={colClass(p)}>
                          <span className="tabular-nums">{p.maxRecruiters} tài khoản</span>
                        </td>
                      ))}
                    </tr>
                    <tr className={styles.dataRow}>
                      <td className={styles.featureNameCell}>
                        Quản lý ứng viên theo Pipeline
                        <span className={styles.featureSub}>Theo dõi ứng viên qua các giai đoạn phỏng vấn</span>
                      </td>
                      {plans.map((p) => (
                        <td key={planCode(p.plan)} className={colClass(p)}>{yesNo(true)}</td>
                      ))}
                    </tr>

                    <tr className={styles.categoryRow}>
                      <td colSpan={plans.length + 1}>Công nghệ & Trí tuệ nhân tạo (AI)</td>
                    </tr>
                    <tr className={styles.dataRow}>
                      <td className={styles.featureNameCell}>
                        AI sàng lọc, xếp hạng & sinh đề thi
                        <span className={styles.featureSub}>Chấm điểm CV theo JD, xếp hạng ứng viên, tạo câu hỏi tự động</span>
                      </td>
                      {plans.map((p) => (
                        <td key={planCode(p.plan)} className={colClass(p)}>{yesNo(p.aiScreening)}</td>
                      ))}
                    </tr>

                    <tr className={styles.categoryRow}>
                      <td colSpan={plans.length + 1}>Điểm nổi bật của gói</td>
                    </tr>
                    <tr className={styles.dataRow}>
                      <td className={styles.featureNameCell}>Quyền lợi đi kèm</td>
                      {plans.map((p) => (
                        <td key={planCode(p.plan)} className={colClass(p, styles.recommendedBottomBorder)}>
                          <ul className={styles.featureSub}>
                            {(p.highlights ?? []).map((h) => <li key={h}>{h}</li>)}
                          </ul>
                        </td>
                      ))}
                    </tr>
                  </tbody>
                </table>
              </div>
            )}

            <div className={styles.tableNote}>
              * Giá chưa bao gồm thuế GTGT (VAT). Thanh toán theo năm được giảm {YEARLY_DISCOUNT_RATE * 100}% và thanh toán một lần cho 12 tháng.
              Cần xuất hóa đơn hoặc giải pháp tích hợp riêng? <Link to="/contact?topic=SALES">Liên hệ bộ phận kinh doanh</Link>.
            </div>
          </div>
        </div>
      </section>

      {/* Checkout Modal */}
      {selectedPlan && (
        <div className={styles.modalOverlay} onClick={closeModal}>
          <div className={styles.modalBox} onClick={(e) => e.stopPropagation()} role="dialog" aria-modal="true" aria-label={`Thanh toán ${selectedPlan.displayName}`}>
            <div className={styles.modalHeader}>
              <div className={styles.modalTitle}>Thanh toán: {selectedPlan.displayName || selectedPlan.name}</div>
              <button type="button" className={styles.modalCloseBtn} onClick={closeModal} aria-label="Đóng">
                <X size={20} />
              </button>
            </div>

            {checkoutLoading ? (
              <div className={styles.modalLoading}>
                <Loader2 size={32} className={styles.spinner} />
                <p>Đang tạo thông tin giao dịch VietQR...</p>
              </div>
            ) : checkoutResult ? (
              <div className={styles.qrContainer}>
                <QrCode size={32} />
                <p>
                  Quét mã VietQR để thanh toán <strong>{formatVnd(checkoutResult.amountVnd)}</strong> cho {checkoutResult.months} tháng
                </p>
                {checkoutResult.qrCodeUrl && <img src={checkoutResult.qrCodeUrl} alt="Mã VietQR thanh toán" />}
                <div className={styles.transferContentText}>
                  Nội dung chuyển khoản: <strong>{checkoutResult.orderId}</strong>
                </div>
                <button
                  type="button"
                  className={`${styles.btnSecondary} ${styles.copyBtn}`}
                  onClick={() => copyToClipboard(checkoutResult.orderId)}
                >
                  {copied ? <CheckCircle2 size={16} /> : <Copy size={16} />}
                  {copied ? 'Đã sao chép' : 'Sao chép nội dung'}
                </button>
                <p className={styles.featureSub}>
                  Mã có hiệu lực đến {new Date(checkoutResult.expireAt).toLocaleTimeString('vi-VN', { hour: '2-digit', minute: '2-digit' })}.
                  Gói được kích hoạt tự động ngay khi ngân hàng xác nhận giao dịch.
                </p>
              </div>
            ) : null}

            <div className={styles.modalActions}>
              <button type="button" className={styles.closeBtn} onClick={closeModal}>Đóng</button>
            </div>
          </div>
        </div>
      )}
    </div>
  );
};
