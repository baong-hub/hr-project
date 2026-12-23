import { describe, it, expect, beforeEach, afterEach, vi, type Mock } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { ThemeProvider, useTheme, useLanguage } from './ThemeContext';
import { userSettingService } from '../services/user-setting.service';
import i18n from '../../../core/i18n/i18n';

vi.mock('../services/user-setting.service', () => ({
  userSettingService: {
    getMySettings: vi.fn(),
    updateTheme: vi.fn(),
    updateLanguage: vi.fn(),
  },
}));

vi.mock('../../../core/i18n/i18n', () => ({
  default: { changeLanguage: vi.fn() },
}));

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

type Ctx = ReturnType<typeof useTheme> & ReturnType<typeof useLanguage>;

describe('ThemeContext', () => {
  let container: HTMLDivElement;
  let root: Root;
  let ctx: Ctx;

  const Probe = () => {
    ctx = { ...useTheme(), ...useLanguage() };
    return null;
  };

  const render = async () => {
    await act(async () => {
      root.render(
        <ThemeProvider>
          <Probe />
        </ThemeProvider>,
      );
    });
  };

  beforeEach(() => {
    localStorage.clear();
    document.documentElement.className = '';
    document.body.className = '';
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    (userSettingService.updateTheme as Mock).mockResolvedValue({});
    (userSettingService.updateLanguage as Mock).mockResolvedValue({});
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.clearAllMocks();
  });

  // SET-FE-008
  it('init_WithToken_ShouldLoadSettingsFromApi', async () => {
    localStorage.setItem('token', 'jwt');
    (userSettingService.getMySettings as Mock).mockResolvedValue({
      data: { success: true, data: { themeMode: 'Dark', language: 'en' } },
    });

    await render();

    expect(userSettingService.getMySettings).toHaveBeenCalledTimes(1);
    expect(ctx.theme).toBe('Dark');
    expect(ctx.language).toBe('en');
    expect(localStorage.getItem('themeMode')).toBe('Dark');
    expect(localStorage.getItem('language')).toBe('en');
    expect(i18n.changeLanguage).toHaveBeenCalledWith('en');
    expect(document.documentElement.classList.contains('dark-mode')).toBe(true);
  });

  it('init_WithoutToken_ShouldNotCallApi', async () => {
    await render();

    expect(userSettingService.getMySettings).not.toHaveBeenCalled();
    expect(ctx.theme).toBe('Light');
    expect(ctx.language).toBe('vi');
  });

  // SET-FE-009
  it('toggleTheme_FromLight_ShouldSwitchToDarkAndSync', async () => {
    localStorage.setItem('token', 'jwt');
    (userSettingService.getMySettings as Mock).mockResolvedValue({ data: { success: false } });
    await render();
    expect(ctx.theme).toBe('Light');

    await act(async () => ctx.toggleTheme());

    expect(ctx.theme).toBe('Dark');
    expect(localStorage.getItem('themeMode')).toBe('Dark');
    expect(document.documentElement.classList.contains('dark-mode')).toBe(true);
    expect(document.body.classList.contains('dark-mode')).toBe(true);
    expect(userSettingService.updateTheme).toHaveBeenCalledWith({ themeMode: 'Dark' });
  });

  // SET-FE-010
  it('changeLanguage_ShouldPersistAndSync', async () => {
    localStorage.setItem('token', 'jwt');
    (userSettingService.getMySettings as Mock).mockResolvedValue({ data: { success: false } });
    await render();

    await act(async () => ctx.changeLanguage('en'));

    expect(ctx.language).toBe('en');
    expect(localStorage.getItem('language')).toBe('en');
    expect(i18n.changeLanguage).toHaveBeenCalledWith('en');
    expect(userSettingService.updateLanguage).toHaveBeenCalledWith('en');
  });
});
