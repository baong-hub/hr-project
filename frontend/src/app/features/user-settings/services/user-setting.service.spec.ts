import { describe, it, expect, afterEach, vi, type Mock } from 'vitest';
import { userSettingService } from './user-setting.service';
import api from '../../../core/services/api.service';

vi.mock('../../../core/services/api.service', () => ({
  default: {
    get: vi.fn(),
    post: vi.fn(),
    put: vi.fn(),
    delete: vi.fn(),
    patch: vi.fn(),
  },
}));

const ok = { data: { success: true, data: {} } };

describe('userSettingService', () => {
  afterEach(() => {
    vi.clearAllMocks();
  });

  // SET-FE-001
  it('getMySettings_ShouldCallMeEndpoint', async () => {
    (api.get as Mock).mockResolvedValue(ok);

    const result = await userSettingService.getMySettings();

    expect(api.get).toHaveBeenCalledWith('/user-settings/me');
    expect(result).toBe(ok);
  });

  // SET-FE-002
  it('updateTheme_ShouldPutDto', async () => {
    (api.put as Mock).mockResolvedValue(ok);
    const dto = { themeMode: 'Dark' as const };

    await userSettingService.updateTheme(dto);

    expect(api.put).toHaveBeenCalledWith('/user-settings/me/theme', dto);
  });

  // SET-FE-003
  it('updateLanguage_ShouldPutLanguageBody', async () => {
    (api.put as Mock).mockResolvedValue(ok);

    await userSettingService.updateLanguage('en');

    expect(api.put).toHaveBeenCalledWith('/user-settings/me/language', { language: 'en' });
  });

  // SET-FE-004
  it('getColumnSettings_ShouldCallGridKeyUrl', async () => {
    (api.get as Mock).mockResolvedValue(ok);

    await userSettingService.getColumnSettings('jobs');

    expect(api.get).toHaveBeenCalledWith('/user-settings/columns/jobs');
  });

  // SET-FE-005
  it('updateColumnSettings_ShouldPutJsonBody', async () => {
    (api.put as Mock).mockResolvedValue(ok);
    const json = '["title","salary"]';

    await userSettingService.updateColumnSettings('jobs', json);

    expect(api.put).toHaveBeenCalledWith('/user-settings/columns/jobs', { columnSettingsJson: json });
  });

  // SET-FE-006
  it('getSystemConfigsGrouped_ShouldCallSystemConfigs', async () => {
    (api.get as Mock).mockResolvedValue(ok);

    await userSettingService.getSystemConfigsGrouped();

    expect(api.get).toHaveBeenCalledWith('/user-settings/system-configs');
  });

  // SET-FE-007
  it('updateSystemConfigs_ShouldPutItems', async () => {
    (api.put as Mock).mockResolvedValue(ok);
    const items = [{ configKey: 'smtp.host', configValue: 'smtp.gmail.com' }];

    await userSettingService.updateSystemConfigs(items);

    expect(api.put).toHaveBeenCalledWith('/user-settings/system-configs', { items });
  });
});
