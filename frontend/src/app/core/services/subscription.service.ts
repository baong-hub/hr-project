import api from './api.service';

/** Khớp SubscriptionPlanDetailDto của backend (GET /subscriptions/plans). */
export interface PlanDto {
  plan: string | number;
  name: string;
  displayName: string;
  monthlyPriceVnd: number;
  maxJobs: number;
  maxCvViews: number;
  maxRecruiters: number;
  aiScreening: boolean;
  highlights: string[];
}

/** Khớp CompanySubscriptionStatusDto (GET /subscriptions/current). */
export interface CurrentSubscriptionDto {
  companyId: number;
  companyName: string;
  planName: string | number;
  maxJobs: number;
  currentJobCount: number;
  maxCvViews: number;
  currentCvViews: number;
  maxRecruiters: number;
  aiScreening: boolean;
  startDate: string;
  endDate: string;
  isActive: boolean;
  daysRemaining: number;
}

/** Khớp CheckoutResultDto (POST /subscriptions/checkout). */
export interface CheckoutResultDto {
  orderId: string;
  amountVnd: number;
  paymentUrl: string;
  qrCodeUrl: string;
  description: string;
  expireAt: string;
  months: number;
}

/** Giảm giá khi trả trọn năm — cùng tỉ lệ với SubscriptionPlanCatalog.YearlyDiscountRate ở backend. */
export const YEARLY_DISCOUNT_RATE = 0.2;

const PLAN_CODES = ['FREE', 'PRO', 'BUSINESS', 'ENTERPRISE'];
/** Backend có thể trả enum dạng số hoặc chuỗi. */
export const planCode = (plan: string | number): string =>
  typeof plan === 'number' ? PLAN_CODES[plan] ?? 'FREE' : plan.toUpperCase();

export const subscriptionService = {
  getPlans: async () => {
    const response = await api.get('/subscriptions/plans');
    return response.data;
  },

  getCurrentSubscription: async () => {
    const response = await api.get('/subscriptions/current', { headers: { 'X-Skip-Error-Toast': 'true' } });
    return response.data;
  },

  createCheckout: async (data: { plan: string; months: number }) => {
    const response = await api.post('/subscriptions/checkout', data, { headers: { 'X-Skip-Success-Toast': 'true' } });
    return response.data;
  }
};
