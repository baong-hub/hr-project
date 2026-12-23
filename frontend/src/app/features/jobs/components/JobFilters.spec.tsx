import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { JobFilters, type JobFacetsData } from './JobFilters';
import type { ProvinceItem, IndustryItem } from '../../../core/services/meta.service';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const provinces: ProvinceItem[] = [
  { code: 'ha-noi', name: 'Hà Nội', type: 'city', legacyNames: [], aliases: [], jobCount: 99 },
  { code: 'da-nang', name: 'Đà Nẵng', type: 'city', legacyNames: [], aliases: [], jobCount: 5 },
];
const industries: IndustryItem[] = [
  { code: 'cong-nghe-thong-tin', name: 'Công nghệ thông tin', jobCount: 50 },
  { code: 'ke-toan-kiem-toan', name: 'Kế toán / Kiểm toán', jobCount: 8 },
];
const facets: JobFacetsData = {
  totalJobs: 19,
  provinces: { 'ha-noi': 12 },
  categories: { 'cong-nghe-thong-tin': 7 },
  salaryRanges: {},
  experienceLevels: {},
  employmentTypes: {},
  workModes: {},
};

describe('JobFilters', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
  });

  const labelText = (name: string) =>
    Array.from(container.querySelectorAll('label'))
      .find((l) => l.querySelector('span')?.textContent === name)!
      .textContent!.replace(name, '')
      .trim();

  // JOB-FE-012
  it('JobFilters_CoFacets_BadgeSoDemTheoMaChuan', () => {
    act(() => {
      root.render(
        <JobFilters
          filters={{}}
          onFilterChange={vi.fn()}
          onClearAll={vi.fn()}
          provinces={provinces}
          industries={industries}
          facets={facets}
        />
      );
    });

    // Badge lấy từ facets theo mã chuẩn (không dùng jobCount toàn hệ thống)
    expect(labelText('Hà Nội')).toBe('12');
    expect(labelText('Công nghệ thông tin')).toBe('7');
    // Có facet nhưng thiếu khoá -> 0 tin -> không hiện badge
    expect(labelText('Đà Nẵng')).toBe('');
    expect(labelText('Kế toán / Kiểm toán')).toBe('');
  });
});
