import { describe, it, expect, afterEach, vi, type Mock } from 'vitest';
import { jobOfferService } from './job-offer.service';
import api from './api.service';
import type { CreateJobOfferRequest, RespondJobOfferRequest } from '../models/job-offer.model';

vi.mock('./api.service', () => ({
  default: {
    get: vi.fn(),
    post: vi.fn(),
    put: vi.fn(),
    delete: vi.fn(),
    patch: vi.fn(),
  }
}));

describe('jobOfferService Unit Tests', () => {
  afterEach(() => {
    vi.clearAllMocks();
  });

  // OFFER-FE-001
  it('createOffer_WhenCalled_ShouldPostBody', async () => {
    const data = { applicationId: 50, positionTitle: 'Dev', basicSalary: 30000000 } as unknown as CreateJobOfferRequest;
    const response = { data: { success: true, data: { id: 1 } } };
    (api.post as Mock).mockResolvedValue(response);

    const result = await jobOfferService.createOffer(data);

    expect(api.post).toHaveBeenCalledWith('/job-offers', data);
    expect(result).toEqual(response);
  });

  // OFFER-FE-002
  it('uploadOfferLetter_WhenCalled_ShouldPostMultipartFormData', async () => {
    (api.post as Mock).mockResolvedValue({ data: { success: true } });
    const file = new File(['%PDF-1.4'], 'offer.pdf', { type: 'application/pdf' });

    await jobOfferService.uploadOfferLetter(file);

    const [url, body, config] = (api.post as Mock).mock.calls[0];
    expect(url).toBe('/job-offers/upload-letter');
    expect(body).toBeInstanceOf(FormData);
    expect((body as FormData).get('file')).toBeInstanceOf(File);
    expect(((body as FormData).get('file') as File).name).toBe('offer.pdf');
    expect(config).toEqual({ headers: { 'Content-Type': 'multipart/form-data' } });
  });

  // OFFER-FE-003
  it('respondOffer_WhenCalled_ShouldPostToRespondUrl', async () => {
    (api.post as Mock).mockResolvedValue({ data: { success: true } });
    const data = { action: 'ACCEPT' } as RespondJobOfferRequest;

    await jobOfferService.respondOffer(7, data);

    expect(api.post).toHaveBeenCalledWith('/job-offers/7/respond', data);
  });

  // OFFER-FE-004
  it('cancelOffer_WithOrWithoutReason_ShouldPostDataOrEmptyObject', async () => {
    (api.post as Mock).mockResolvedValue({ data: { success: true } });

    await jobOfferService.cancelOffer(7, { reason: 'Đổi ngân sách' });
    await jobOfferService.cancelOffer(7);

    expect(api.post).toHaveBeenNthCalledWith(1, '/job-offers/7/cancel', { reason: 'Đổi ngân sách' });
    expect(api.post).toHaveBeenNthCalledWith(2, '/job-offers/7/cancel', {});
  });

  // OFFER-FE-005
  it('getOfferById_WhenApiFails_ShouldRethrow', async () => {
    const error = Object.assign(new Error('Not Found'), { response: { status: 404 } });
    (api.get as Mock).mockRejectedValue(error);

    await expect(jobOfferService.getOfferById(7)).rejects.toBe(error);
    expect(api.get).toHaveBeenCalledWith('/job-offers/7');
  });

  // OFFER-FE-006
  it('getOfferByApplication_BothAliases_ShouldGetApplicationUrl', async () => {
    (api.get as Mock).mockResolvedValue({ data: { success: true, data: null } });

    await jobOfferService.getOfferByApplicationId(50);
    await jobOfferService.getOfferByApplication(50);

    expect(api.get).toHaveBeenNthCalledWith(1, '/job-offers/application/50');
    expect(api.get).toHaveBeenNthCalledWith(2, '/job-offers/application/50');
  });

  // OFFER-FE-007
  it('getEmployerOffers_WithOptionalFilters_ShouldBuildQueryString', async () => {
    (api.get as Mock).mockResolvedValue({ data: { success: true, data: [] } });

    await jobOfferService.getEmployerOffers();
    await jobOfferService.getEmployerOffers(5);
    await jobOfferService.getEmployerOffers(5, 'PENDING');

    expect(api.get).toHaveBeenNthCalledWith(1, '/job-offers/employer?');
    expect(api.get).toHaveBeenNthCalledWith(2, '/job-offers/employer?jobId=5');
    expect(api.get).toHaveBeenNthCalledWith(3, '/job-offers/employer?jobId=5&status=PENDING');
  });

  // OFFER-FE-008
  it('getCandidateOffers_WithOptionalStatus_ShouldBuildQueryString', async () => {
    (api.get as Mock).mockResolvedValue({ data: { success: true, data: [] } });

    await jobOfferService.getCandidateOffers();
    await jobOfferService.getCandidateOffers('ACCEPTED');

    expect(api.get).toHaveBeenNthCalledWith(1, '/job-offers/candidate?');
    expect(api.get).toHaveBeenNthCalledWith(2, '/job-offers/candidate?status=ACCEPTED');
  });
});
