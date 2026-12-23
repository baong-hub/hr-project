import { describe, it, expect, afterEach, vi, type Mock } from 'vitest';
import { subscriptionService, planCode, YEARLY_DISCOUNT_RATE } from './subscription.service';
import api from './api.service';

vi.mock('./api.service', () => ({
  default: {
    get: vi.fn(),
    post: vi.fn(),
    put: vi.fn(),
    delete: vi.fn(),
    patch: vi.fn(),
  },
}));

describe('subscriptionService Unit Tests', () => {
  afterEach(() => {
    vi.clearAllMocks();
  });

  // SUB-FE-001
  it('getPlans_WhenCalled_ShouldCallApiGetAndReturnBody', async () => {
    const body = { success: true, data: [{ plan: 'PRO', monthlyPriceVnd: 1990000 }] };
    (api.get as Mock).mockResolvedValue({ data: body });

    const result = await subscriptionService.getPlans();

    expect(api.get).toHaveBeenCalledWith('/subscriptions/plans');
    expect(result).toEqual(body);
  });

  // SUB-FE-002
  it('getCurrentSubscription_WhenCalled_ShouldSkipErrorToast', async () => {
    const body = { success: true, data: { planName: 'FREE' } };
    (api.get as Mock).mockResolvedValue({ data: body });

    const result = await subscriptionService.getCurrentSubscription();

    expect(api.get).toHaveBeenCalledWith('/subscriptions/current', { headers: { 'X-Skip-Error-Toast': 'true' } });
    expect(result).toEqual(body);
  });

  // SUB-FE-003
  it('createCheckout_WhenCalled_ShouldPostWithSkipSuccessToast', async () => {
    const body = { success: true, data: { orderId: 'HR_SUB_1_1_PRO_abcd1234' } };
    (api.post as Mock).mockResolvedValue({ data: body });

    const result = await subscriptionService.createCheckout({ plan: 'PRO', months: 12 });

    expect(api.post).toHaveBeenCalledWith(
      '/subscriptions/checkout',
      { plan: 'PRO', months: 12 },
      { headers: { 'X-Skip-Success-Toast': 'true' } },
    );
    expect(result).toEqual(body);
  });

  // SUB-FE-004
  it('planCode_WhenNumber_ShouldMapToCode', () => {
    expect(planCode(0)).toBe('FREE');
    expect(planCode(1)).toBe('PRO');
    expect(planCode(3)).toBe('ENTERPRISE');
    expect(planCode(9)).toBe('FREE');
  });

  // SUB-FE-005
  it('planCode_WhenString_ShouldUppercase', () => {
    expect(planCode('pro')).toBe('PRO');
  });

  // SUB-FE-006
  it('yearlyDiscountRate_ShouldMatchBackend', () => {
    expect(YEARLY_DISCOUNT_RATE).toBe(0.2);
  });

  // SUB-FE-007
  it('subscriptionService_WhenApiRejects_ShouldPropagateError', async () => {
    const error = new Error('Network Error');
    (api.get as Mock).mockRejectedValue(error);
    (api.post as Mock).mockRejectedValue(error);

    await expect(subscriptionService.getPlans()).rejects.toBe(error);
    await expect(subscriptionService.getCurrentSubscription()).rejects.toBe(error);
    await expect(subscriptionService.createCheckout({ plan: 'PRO', months: 1 })).rejects.toBe(error);
  });
});
