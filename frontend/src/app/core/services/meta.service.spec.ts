import { describe, it, expect, beforeEach, vi, type Mock } from 'vitest';

vi.mock('./api.service', () => ({
  default: { get: vi.fn(), post: vi.fn(), put: vi.fn(), delete: vi.fn(), patch: vi.fn() },
}));

// meta.service giữ cache ở cấp module: nạp lại module cho mỗi test
async function load() {
  vi.resetModules();
  const api = (await import('./api.service')).default as unknown as { get: Mock };
  const meta = await import('./meta.service');
  return { api, ...meta };
}

describe('metaService', () => {
  beforeEach(() => vi.clearAllMocks());

  it('getProvinces_ApiTraDuLieu_LuuCacheVaKhongGoiLai', async () => {
    const { api, metaService } = await load();
    const data = [{ code: 'ha-noi', name: 'Hà Nội', type: 'city', legacyNames: [], aliases: [], jobCount: 2 }];
    api.get.mockResolvedValue({ data: { success: true, data } });

    const first = await metaService.getProvinces();
    const second = await metaService.getProvinces();

    expect(api.get).toHaveBeenCalledTimes(1);
    expect(api.get).toHaveBeenCalledWith('/meta/provinces');
    expect(first).toEqual(data);
    expect(second).toBe(first);
  });

  it('getProvinces_ApiLoiHoacRong_DungDanhSachTinh', async () => {
    let m = await load();
    m.api.get.mockRejectedValue(new Error('network'));
    await expect(m.metaService.getProvinces()).resolves.toBe(m.STATIC_PROVINCES);

    m = await load();
    m.api.get.mockResolvedValue({ data: { success: true, data: [] } });
    await expect(m.metaService.getProvinces()).resolves.toBe(m.STATIC_PROVINCES);
  });

  it('getIndustries_ApiTraDuLieu_LuuCacheVaKhongGoiLai', async () => {
    const { api, metaService } = await load();
    const data = [{ code: 'cong-nghe-thong-tin', name: 'CNTT', jobCount: 3 }];
    api.get.mockResolvedValue({ data: { success: true, data } });

    const first = await metaService.getIndustries();
    const second = await metaService.getIndustries();

    expect(api.get).toHaveBeenCalledTimes(1);
    expect(api.get).toHaveBeenCalledWith('/meta/industries');
    expect(first).toEqual(data);
    expect(second).toBe(first);
  });

  it('getIndustries_ApiLoiHoacRong_DungDanhSachTinh', async () => {
    let m = await load();
    m.api.get.mockRejectedValue(new Error('network'));
    await expect(m.metaService.getIndustries()).resolves.toBe(m.STATIC_INDUSTRIES);

    m = await load();
    m.api.get.mockResolvedValue({ data: { success: true, data: [] } });
    await expect(m.metaService.getIndustries()).resolves.toBe(m.STATIC_INDUSTRIES);
  });

  it('getJobFacets_WhenCalled_ShouldReturnDataField', async () => {
    const { api, metaService } = await load();
    const params = { keyword: 'dev' };
    api.get.mockResolvedValueOnce({ data: { success: true, data: { provinces: [] } } });
    api.get.mockResolvedValueOnce({ data: { provinces: ['raw'] } });

    const wrapped = await metaService.getJobFacets(params);
    const raw = await metaService.getJobFacets(params);

    expect(api.get).toHaveBeenCalledWith('/jobs/facets', { params });
    expect(wrapped).toEqual({ provinces: [] });
    expect(raw).toEqual({ provinces: ['raw'] });
  });

  it('canonicalProvinceCode_MaCu_TraMaChuan', async () => {
    const { canonicalProvinceCode } = await load();
    expect(canonicalProvinceCode('HN')).toBe('ha-noi');
    expect(canonicalProvinceCode('ha-noi')).toBe('ha-noi');
    expect(canonicalProvinceCode('')).toBe('');
  });

  it('canonicalIndustryCode_MaCu_TraMaChuan', async () => {
    const { canonicalIndustryCode } = await load();
    expect(canonicalIndustryCode('IT')).toBe('cong-nghe-thong-tin');
    expect(canonicalIndustryCode('ma-la')).toBe('ma-la');
  });

  it('normalizeText_BoDau_ChuThuong', async () => {
    const { normalizeText } = await load();
    expect(normalizeText('Hà Nội')).toBe('ha noi');
    expect(normalizeText('')).toBe('');
  });

  it('matchProvince_MaTenAliasTenCu_TraDungTinh', async () => {
    const { matchProvince } = await load();
    expect(matchProvince('HN')?.code).toBe('ha-noi');
    expect(matchProvince('Hà Nội')?.code).toBe('ha-noi');
    expect(matchProvince('Sài Gòn')?.code).toBe('ho-chi-minh');
    expect(matchProvince('Quận 1, TP. Hồ Chí Minh')?.code).toBe('ho-chi-minh');
    expect(matchProvince('Bình Dương')?.code).toBe('ho-chi-minh');
    expect(matchProvince('Tokyo')).toBeUndefined();
  });

  it('matchIndustry_MaTenVaMaCu_TraDungNganh', async () => {
    const { matchIndustry } = await load();
    expect(matchIndustry('IT')?.code).toBe('cong-nghe-thong-tin');
    expect(matchIndustry('Công nghệ thông tin')?.code).toBe('cong-nghe-thong-tin');
    expect(matchIndustry('zzqqxxww')).toBeUndefined();
  });
});
