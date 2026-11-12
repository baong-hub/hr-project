import React, { useEffect, useMemo, useState } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { ArrowRight, ChevronRight, FileText, PlusCircle, ShieldCheck, Sparkles, TrendingUp, Zap, Flame } from 'lucide-react';
import { SeoHead } from '../../shared/components/SeoHead';
import { SearchBar } from '../../shared/components/search/SearchBar';
import { JobCard } from '../../shared/components/cards/JobCard';
import { jobsService } from '../../core/services/jobs.service';
import { companiesService } from '../../core/services/companies.service';
import { articlesService, type ArticleSummary } from '../../core/services/articles.service';
import { salaryInsightsService, type SalaryInsightsResult } from '../../core/services/salary-insights.service';
import { authService } from '../../core/services/auth.service';
import { savedJobService } from '../../core/services/saved-job.service';
import { toast } from '../../core/services/toast.service';
import {
  metaService,
  type ProvinceItem,
  type IndustryItem,
  STATIC_PROVINCES,
  STATIC_INDUSTRIES,
  canonicalIndustryCode
} from '../../core/services/meta.service';
import type { JobDto } from '../../core/models/job.model';
import type { CompanyDto } from '../../core/models/company.model';
import styles from './LandingPage.module.scss';

export const LandingPage: React.FC = () => {
  const navigate = useNavigate();
  const [searchParams] = useSearchParams();

  // Reference Data
  const [industries, setIndustries] = useState<IndustryItem[]>(STATIC_INDUSTRIES);
  const [provinces, setProvinces] = useState<ProvinceItem[]>(STATIC_PROVINCES);
  const [savedJobIds, setSavedJobIds] = useState<Set<number>>(new Set());
  const [sortAlphabetical, setSortAlphabetical] = useState(false);

  // Active Search Filters
  const [searchFilter, setSearchFilter] = useState<{
    q: string;
    industries: string[];
    provinces: string[];
    mode?: string;
  }>({
    q: searchParams.get('q') || searchParams.get('keyword') || searchParams.get('search') || '',
    industries: (searchParams.get('industry') || searchParams.get('industries') || searchParams.get('category') || '').split(',').map(s => s.trim()).filter(Boolean),
    provinces: (searchParams.get('province') || searchParams.get('provinces') || searchParams.get('location') || '').split(',').map(s => s.trim()).filter(Boolean),
    mode: searchParams.get('mode') || searchParams.get('workMode') || undefined,
  });

  // Real Counts
  const [totalJobs, setTotalJobs] = useState<number>(0);
  const [totalCompanies, setTotalCompanies] = useState<number>(0);

  // Tabbed Jobs
  const [activeTab, setActiveTab] = useState<'newest' | 'featured' | 'urgent'>('newest');
  const [newestJobs, setNewestJobs] = useState<JobDto[]>([]);
  const [featuredJobs, setFeaturedJobs] = useState<JobDto[]>([]);
  const [urgentJobs, setUrgentJobs] = useState<JobDto[]>([]);

  // "Tìm nhiều": ngành đang có nhiều tin mở nhất (đếm theo categoryCode của các tin đã tải — cùng mã mà bộ lọc /jobs hiểu),
  // thay vì 5 ngành đầu theo bảng chữ cái của danh mục tham chiếu
  const popularIndustries = useMemo(() => {
    const stats = new Map<string, { code: string; name: string; count: number }>();
    const seen = new Set<number>();
    for (const j of [...newestJobs, ...featuredJobs, ...urgentJobs]) {
      if (seen.has(j.id) || !j.categoryCode) continue;
      seen.add(j.id);
      // Gộp mã cũ (IT, SALES...) vào mã ngành chuẩn để link /jobs?industry= khớp ô chọn ngành và ra đủ tin
      const code = canonicalIndustryCode(j.categoryCode);
      const name = industries.find((i) => i.code === code)?.name || j.category || code;
      const cur = stats.get(code) ?? { code, name, count: 0 };
      cur.count += 1;
      stats.set(code, cur);
    }
    const ranked = [...stats.values()].sort((a, b) => b.count - a.count);
    return (ranked.length > 0 ? ranked : industries).slice(0, 5);
  }, [industries, newestJobs, featuredJobs, urgentJobs]);

  // Companies
  const [companies, setCompanies] = useState<CompanyDto[]>([]);
  const [failedCompanyLogos, setFailedCompanyLogos] = useState<Set<number>>(new Set());

  // Articles & Salary
  const [articles, setArticles] = useState<ArticleSummary[]>([]);
  const [salarySample, setSalarySample] = useState<SalaryInsightsResult | null>(null);

  // 1. Fetch metadata on mount
  useEffect(() => {
    let isMounted = true;
    metaService.getIndustries().then((data) => {
      if (isMounted && data && data.length > 0) setIndustries(data);
    });
    metaService.getProvinces().then((data) => {
      if (isMounted && data && data.length > 0) setProvinces(data);
    });
    return () => { isMounted = false; };
  }, []);

  // 2. Fetch Jobs dynamically based on search filters
  useEffect(() => {
    let isMounted = true;

    const fetchJobsForSort = (sort: 'newest' | 'featured' | 'urgent') => {
      const params: Record<string, any> = {
        page: 1,
        pageSize: 8,
        sort,
        // Trang chủ luôn là bảng tin công khai (NTD/Admin đăng nhập không bị thay bằng tin của công ty mình)
        view: 'public'
      };
      if (searchFilter.q.trim()) params.search = searchFilter.q.trim();
      if (searchFilter.industries.length > 0) params.categories = searchFilter.industries.join(',');
      if (searchFilter.provinces.length > 0) params.provinces = searchFilter.provinces.join(',');
      if (searchFilter.mode) params.workMode = searchFilter.mode;
      return jobsService.getJobs(params);
    };

    // Debounce: gõ từ khóa không bắn 3 request cho mỗi phím
    const timer = setTimeout(() => {
      fetchJobsForSort('newest')
        .then((res) => {
          if (isMounted && res.data?.success && res.data.data) {
            const data = res.data.data;
            setNewestJobs(data.items || []);
            setTotalJobs(data.meta?.total || data.items?.length || 0);
          }
        })
        .catch(() => {});

      fetchJobsForSort('featured')
        .then((res) => {
          if (isMounted && res.data?.success && res.data.data) {
            setFeaturedJobs(res.data.data.items || []);
          }
        })
        .catch(() => {});

      fetchJobsForSort('urgent')
        .then((res) => {
          if (isMounted && res.data?.success && res.data.data) {
            setUrgentJobs(res.data.data.items || []);
          }
        })
        .catch(() => {});
    }, 300);

    return () => {
      isMounted = false;
      clearTimeout(timer);
    };
  }, [searchFilter]);

  // 3. Fetch auxiliary data on mount
  useEffect(() => {
    let isMounted = true;

    // Companies
    companiesService
      .getCompanies({ page: 1, pageSize: 8 })
      .then((res) => {
        if (isMounted && res.data?.success && res.data.data) {
          const data = res.data.data;
          setCompanies(data.items || []);
          setTotalCompanies(data.meta?.total || data.items?.length || 0);
        }
      })
      .catch(() => {});

    // Articles
    articlesService
      .getArticles({ page: 1, pageSize: 3, sortBy: 'newest' })
      .then((res) => {
        if (isMounted && res?.items) {
          setArticles(res.items);
        }
      })
      .catch(() => {});

    // Salary Insights
    salaryInsightsService
      .getSalaryInsights('cong-nghe-thong-tin')
      .then((res) => {
        if (isMounted && res && res.totalJobsAnalyzed >= 5) {
          setSalarySample(res);
        }
      })
      .catch(() => {});

    // Việc đã lưu: chỉ ứng viên có (API /jobs/saved trả 403 với NTD/Admin => từng hiện toast "Có lỗi xảy ra")
    const savedRoles: string[] = authService.getUser()?.roles ?? [];
    if (authService.isAuthenticated() && !savedRoles.includes('Nhà tuyển dụng') && !savedRoles.includes('Super Admin')) {
      savedJobService.getSavedJobs({ page: 1, pageSize: 200 })
        .then((res) => {
          if (res.data?.success && res.data.data?.items) {
            setSavedJobIds(new Set(res.data.data.items.map((item: any) => item.jobId)));
          }
        })
        .catch(() => {});
    }

    return () => {
      isMounted = false;
    };
  }, []);

  // CTA theo vai trò: tránh đưa người dùng sai vai trò vào route bị chặn rồi bị đá về trang chủ không lời giải thích
  const userRoles: string[] = authService.getUser()?.roles ?? [];
  const isEmployerUser = userRoles.includes('Nhà tuyển dụng') || userRoles.includes('Super Admin');

  const handleCreateCv = () => {
    if (!authService.isAuthenticated()) {
      toast.info('Vui lòng đăng nhập tài khoản ứng viên để tạo và quản lý CV.');
      navigate('/auth/login?redirect=%2Fcvs');
    } else if (isEmployerUser) {
      toast.info('Tạo CV dành cho tài khoản ứng viên. Bạn đang đăng nhập bằng tài khoản nhà tuyển dụng.');
    } else {
      navigate('/cvs');
    }
  };

  const handlePostJob = () => {
    if (!authService.isAuthenticated()) {
      toast.info('Vui lòng đăng nhập tài khoản nhà tuyển dụng để đăng tin.');
      navigate('/auth/login?redirect=%2Femployer%2Fjobs%2Fnew');
    } else if (!isEmployerUser) {
      toast.info('Đăng tin dành cho tài khoản nhà tuyển dụng. Vui lòng đăng ký tài khoản doanh nghiệp.');
      navigate('/auth/register/employer');
    } else {
      navigate('/employer/jobs/new');
    }
  };

  const handleToggleSaveJob = async (jobId: number, e: React.MouseEvent) => {
    e.stopPropagation();
    if (!authService.isAuthenticated()) {
      toast.info('Vui lòng đăng nhập để lưu việc làm yêu thích.');
      navigate(`/auth/login?redirect=${encodeURIComponent('/jobs/' + jobId)}`);
      return;
    }
    if (isEmployerUser) {
      toast.info('Lưu việc làm dành cho tài khoản ứng viên.');
      return;
    }

    const wasSaved = savedJobIds.has(jobId);
    setSavedJobIds((prev) => {
      const next = new Set(prev);
      if (wasSaved) next.delete(jobId);
      else next.add(jobId);
      return next;
    });

    try {
      const res = await savedJobService.toggleSave(jobId);
      if (res.data?.success && res.data.data) {
        const { isSaved } = res.data.data;
        setSavedJobIds((prev) => {
          const next = new Set(prev);
          if (isSaved) next.add(jobId);
          else next.delete(jobId);
          return next;
        });
        toast.success(isSaved ? 'Đã lưu việc làm!' : 'Đã bỏ lưu việc làm.');
      }
    } catch {
      setSavedJobIds((prev) => {
        const next = new Set(prev);
        if (wasSaved) next.add(jobId);
        else next.delete(jobId);
        return next;
      });
      toast.error('Lỗi khi lưu việc làm.');
    }
  };

  // Filter industries to display
  const displayedIndustries = [...industries].sort((a, b) => {
    if (sortAlphabetical) {
      return a.name.localeCompare(b.name, 'vi');
    }
    return (b.jobCount || 0) - (a.jobCount || 0);
  });

  // 6 Central Cities
  const centralCities = provinces.filter((p) => p.type === 'city');

  // Active jobs to display in grid
  const currentJobs =
    activeTab === 'featured'
      ? featuredJobs
      : activeTab === 'urgent'
        ? urgentJobs
        : newestJobs;

  return (
    <div className={styles.page}>
      <SeoHead
        title="HR Portal — Bảng Tin Việc Làm & Tuyển Dụng Nhân Sự Toàn Quốc"
        description="Tìm kiếm việc làm minh bạch, cập nhật liên tục từ doanh nghiệp uy tín trên toàn quốc. Tra cứu lương theo ngành nghề và địa điểm."
        keywords="việc làm, tuyển dụng, tìm việc làm, bảng tin tuyển dụng, HR portal, báo cáo lương"
      />

      {/* 1. Dải tìm kiếm nền trắng */}
      <section className={styles.searchStrip}>
        <div className="container-public">
          <div className={styles.searchHeader}>
            <h1 className={styles.searchTitle}>Tìm việc làm trên toàn quốc</h1>
            <p className={styles.searchSubtitle}>
              Khám phá các vị trí tuyển dụng mới nhất được xác thực từ doanh nghiệp
            </p>
          </div>

          <SearchBar
            onSearch={(params) => {
              setSearchFilter(params);
              const next = new URLSearchParams();
              if (params.q) next.set('q', params.q);
              if (params.industries.length > 0) next.set('industry', params.industries.join(','));
              if (params.provinces.length > 0) next.set('province', params.provinces.join(','));
              if (params.mode) next.set('mode', params.mode);
              navigate(`/jobs?${next.toString()}`);
            }}
            onChangeParams={(params) => setSearchFilter(params)}
            autoSyncUrl={false}
          />

          <div className={styles.searchMetaRow}>
            {/* Dòng gợi ý tìm nhiều */}
            <div className={styles.popularTags}>
              <span className={styles.popularLabel}>Tìm nhiều:</span>
              {popularIndustries.map((ind) => (
                <Link
                  key={ind.code}
                  to={`/jobs?industry=${encodeURIComponent(ind.code)}`}
                  className={styles.popularTagLink}
                >
                  {ind.name.split('/')[0].trim()}
                </Link>
              ))}
            </div>

            {/* Dòng số thật */}
            {totalJobs > 0 && (
              <div className={styles.statsNote}>
                Đang có <strong>{totalJobs.toLocaleString()}</strong> việc làm phù hợp từ{' '}
                <strong>{totalCompanies > 0 ? totalCompanies.toLocaleString() : 'hàng trăm'}</strong> công ty.
              </div>
            )}
          </div>
        </div>
      </section>

      {/* 2. Tab Việc làm mới | Nổi bật | Tuyển gấp */}
      <section className={styles.section}>
        <div className="container-public">
          <div className={styles.sectionHeader}>
            <div className={styles.sectionTitleGroup}>
              <h2 className={styles.sectionTitle}>Cơ hội nghề nghiệp đang mở</h2>
            </div>

            <div className={styles.tabsRow} role="tablist">
              <button
                type="button"
                role="tab"
                aria-selected={activeTab === 'newest'}
                className={`${styles.tabBtn} ${activeTab === 'newest' ? styles.tabActive : ''}`}
                onClick={() => setActiveTab('newest')}
              >
                Mới nhất {newestJobs.length > 0 ? `(${newestJobs.length})` : ''}
              </button>

              <button
                type="button"
                role="tab"
                aria-selected={activeTab === 'featured'}
                className={`${styles.tabBtn} ${activeTab === 'featured' ? styles.tabActive : ''}`}
                onClick={() => setActiveTab('featured')}
              >
                Nổi bật ({featuredJobs.length})
              </button>

              <button
                type="button"
                role="tab"
                aria-selected={activeTab === 'urgent'}
                className={`${styles.tabBtn} ${activeTab === 'urgent' ? styles.tabActive : ''}`}
                onClick={() => setActiveTab('urgent')}
              >
                Tuyển gấp ({urgentJobs.length})
              </button>
            </div>
          </div>

          <div className={styles.jobsGrid}>
            {currentJobs.length === 0 ? (
              <div style={{ gridColumn: '1 / -1', textAlign: 'center', padding: '36px 16px', backgroundColor: 'var(--color-bg-card, #ffffff)', borderRadius: '8px', border: '1px solid var(--color-border-default, #e5e7eb)' }}>
                <p style={{ color: 'var(--color-text-secondary, #4b5563)', margin: 0, fontSize: '0.9375rem' }}>
                  Không tìm thấy việc làm phù hợp với từ khóa hoặc bộ lọc đã chọn.
                </p>
              </div>
            ) : (
              currentJobs.map((job) => (
                <JobCard
                  key={job.id}
                  job={job}
                  isSaved={savedJobIds.has(job.id)}
                  onToggleSave={handleToggleSaveJob}
                />
              ))
            )}
          </div>

          <div className={styles.sectionFooter}>
            <Link
              to={`/jobs?${new URLSearchParams({
                ...(searchFilter.q ? { q: searchFilter.q } : {}),
                ...(searchFilter.industries.length > 0 ? { industry: searchFilter.industries.join(',') } : {}),
                ...(searchFilter.provinces.length > 0 ? { province: searchFilter.provinces.join(',') } : {}),
                ...(searchFilter.mode ? { mode: searchFilter.mode } : {}),
                sort: activeTab
              }).toString()}`}
              className={styles.viewAllBtn}
            >
              Xem tất cả việc làm <ArrowRight size={14} />
            </Link>
          </div>
        </div>
      </section>

      {/* 3. Việc làm theo ngành nghề (danh sách chữ 4 cột) */}
      <section className={styles.section}>
        <div className="container-public">
          <div className={styles.sectionHeader}>
            <h2 className={styles.sectionTitle}>Việc làm theo ngành nghề</h2>
            <button
              type="button"
              className={styles.sortToggleBtn}
              onClick={() => setSortAlphabetical(!sortAlphabetical)}
            >
              {sortAlphabetical ? 'Sắp xếp theo số lượng tin' : 'Xem theo bảng chữ cái'}
            </button>
          </div>

          <ul className={styles.industriesList}>
            {displayedIndustries.map((ind) => (
              <li key={ind.code}>
                <Link
                  to={`/jobs?industry=${encodeURIComponent(ind.code)}`}
                  className={styles.industryItem}
                >
                  <span>{ind.name}</span>
                  {ind.jobCount !== undefined && ind.jobCount > 0 && (
                    <span className={styles.locationCount}>{ind.jobCount}</span>
                  )}
                </Link>
              </li>
            ))}
          </ul>
        </div>
      </section>

      {/* 4. Việc làm theo địa điểm (6 thành phố trung ương) */}
      <section className={styles.section}>
        <div className="container-public">
          <div className={styles.sectionHeader}>
            <h2 className={styles.sectionTitle}>Việc làm theo địa điểm trọng điểm</h2>
            <Link to="/jobs" className={styles.sortToggleBtn}>
              Xem tất cả 34 tỉnh, thành →
            </Link>
          </div>

          <div className={styles.locationsGrid}>
            {centralCities.map((city) => (
              <Link
                key={city.code}
                to={`/jobs?province=${encodeURIComponent(city.code)}`}
                className={styles.locationCard}
              >
                <h3 className={styles.locationName}>{city.name}</h3>
                <span className={styles.locationCount}>
                  {city.jobCount ? `${city.jobCount} việc làm` : 'Xem việc làm'}
                </span>
              </Link>
            ))}
          </div>
        </div>
      </section>

      {/* 5. Công ty đang tuyển */}
      {companies.length > 0 && (
        <section className={styles.section}>
          <div className="container-public">
            <div className={styles.sectionHeader}>
              <h2 className={styles.sectionTitle}>Doanh nghiệp đang tuyển dụng</h2>
              <Link to="/companies" className={styles.sortToggleBtn}>
                Tất cả công ty →
              </Link>
            </div>

            <div className={styles.companiesGrid}>
              {companies.map((comp) => {
                const initial = comp.name.trim().charAt(0).toUpperCase() || 'C';
                return (
                  <Link
                    key={comp.id}
                    to={`/companies/${comp.id}`}
                    className={styles.companyCard}
                  >
                    {comp.logoUrl && !failedCompanyLogos.has(comp.id) ? (
                      <img
                        src={comp.logoUrl}
                        alt={comp.name}
                        className={styles.companyLogo}
                        onError={() => {
                          setFailedCompanyLogos((prev) => new Set(prev).add(comp.id));
                        }}
                      />
                    ) : (
                      <span className={styles.companyInitial}>{initial}</span>
                    )}

                    <div className={styles.companyInfo}>
                      <h3 className={styles.companyCardName} title={comp.name}>
                        {comp.name}
                      </h3>
                      <p className={styles.companyCardMeta}>
                        {comp.industry || 'Doanh nghiệp'}
                      </p>
                      {comp.activeJobsCount !== undefined && comp.activeJobsCount > 0 && (
                        <span className={styles.companyJobBadge}>
                          {comp.activeJobsCount} việc đang tuyển
                        </span>
                      )}
                    </div>
                  </Link>
                );
              })}
            </div>
          </div>
        </section>
      )}

      {/* 6. Hai lối vào chia đôi bằng đường kẻ dọc */}
      <section className={styles.section}>
        <div className="container-public">
          <div className={styles.dualEntranceCard}>
            <div className={styles.dualCol}>
              <div>
                <h3 className={styles.dualColTitle}>Dành Cho Ứng Viên</h3>
                <p className={styles.dualColText}>
                  Tạo hồ sơ trực tuyến, tìm kiếm việc làm minh bạch và nhận phân tích mức độ tương thích kỹ năng với từng vị trí tuyển dụng.
                </p>
              </div>
              <div style={{ display: 'flex', gap: '10px', flexWrap: 'wrap', marginTop: '12px' }}>
                <Link to="/jobs" className={styles.dualColBtn}>
                  Tìm việc ngay <ChevronRight size={15} />
                </Link>
                <button
                  type="button"
                  className={styles.dualColBtnSecondary}
                  onClick={handleCreateCv}
                  style={{ cursor: 'pointer' }}
                >
                  <FileText size={15} /> Tạo CV ngay
                </button>
              </div>
            </div>

            <div className={styles.dualDivider} />

            <div className={styles.dualCol}>
              <div>
                <h3 className={styles.dualColTitle}>Dành Cho Nhà Tuyển Dụng</h3>
                <p className={styles.dualColText}>
                  Đăng tin tuyển dụng nhanh chóng, tiếp cận ứng viên tiềm năng và quản lý quy trình xét duyệt hồ sơ trên một hệ thống tập trung.
                </p>
              </div>
              <div style={{ display: 'flex', gap: '10px', flexWrap: 'wrap', marginTop: '12px' }}>
                <Link to="/pricing" className={styles.dualColBtnSecondary}>
                  Xem bảng giá đăng tin <ChevronRight size={15} />
                </Link>
                <button
                  type="button"
                  className={styles.dualColBtn}
                  onClick={handlePostJob}
                  style={{ cursor: 'pointer' }}
                >
                  <PlusCircle size={15} /> Đăng tin ngay
                </button>
              </div>
            </div>
          </div>
        </div>
      </section>

      {/* 7. Cẩm nang & Số liệu lương */}
      {(articles.length > 0 || salarySample) && (
        <section className={styles.section}>
          <div className="container-public">
            <div className={styles.sectionHeader}>
              <h2 className={styles.sectionTitle}>Thông tin thị trường & Nghề nghiệp</h2>
            </div>

            <div className={styles.articlesRow}>
              {/* Articles 3 items */}
              <div className={styles.articlesList}>
                {articles.map((art) => (
                  <Link
                    key={art.id}
                    to={`/blog/${art.slug}`}
                    className={styles.articleItem}
                  >
                    <h3 className={styles.articleTitle}>{art.title}</h3>
                    <div className={styles.articleMeta}>
                      <span>{art.category}</span>
                      <span>•</span>
                      <span>{new Date(art.publishedAt).toLocaleDateString('vi-VN')}</span>
                      {art.readingTimeMinutes && (
                        <>
                          <span>•</span>
                          <span>{art.readingTimeMinutes} phút đọc</span>
                        </>
                      )}
                    </div>
                  </Link>
                ))}
              </div>

              {/* Salary Snippet if sample count >= 5 */}
              {salarySample && (
                <div className={styles.salaryWidget}>
                  <div>
                    <h3 className={styles.salaryWidgetTitle}>Mức lương tham chiếu</h3>
                    <span className={styles.salaryWidgetSample}>
                      Ngành: Công nghệ thông tin (Cỡ mẫu: {salarySample.totalJobsAnalyzed} tin)
                    </span>
                    <div className={styles.salaryWidgetAmount}>
                      {salarySample.overallMedianMillionVnd} triệu
                    </div>
                    <p className={styles.searchSubtitle}>
                      Mức lương trung vị được tổng hợp từ dữ liệu tin tuyển dụng thực tế.
                    </p>
                  </div>
                  <Link to="/salary-insights" className={styles.sortToggleBtn}>
                    Tra cứu báo cáo lương chi tiết →
                  </Link>
                </div>
              )}
            </div>
          </div>
        </section>
      )}

      {/* 8. Giá trị hệ sinh thái & Từ khóa xu hướng (Section riêng nằm trên Xem bảng giá dịch vụ) */}
      <section className={styles.valuePillarsSection}>
        <div className="container-public">
          <div className={styles.pillarsGrid}>
            <div className={styles.pillarCard}>
              <div className={styles.pillarIconBox}>
                <Sparkles size={20} />
              </div>
              <h4 className={styles.pillarTitle}>AI So Khớp Nhanh Chóng</h4>
              <p className={styles.pillarDesc}>
                Tự động chấm điểm và so khớp kỹ năng giữa hồ sơ ứng viên và yêu cầu tuyển dụng với độ chính xác cao.
              </p>
            </div>
            <div className={styles.pillarCard}>
              <div className={styles.pillarIconBox}>
                <ShieldCheck size={20} />
              </div>
              <h4 className={styles.pillarTitle}>Doanh Nghiệp Đã Xác Thực</h4>
              <p className={styles.pillarDesc}>
                Tin tuyển dụng được chấm điểm rủi ro và kiểm duyệt trước khi hiển thị; doanh nghiệp đã xác thực có huy hiệu riêng.
              </p>
            </div>
            <div className={styles.pillarCard}>
              <div className={styles.pillarIconBox}>
                <TrendingUp size={20} />
              </div>
              <h4 className={styles.pillarTitle}>Thị Trường Lương Minh Bạch</h4>
              <p className={styles.pillarDesc}>
                Mức lương tổng hợp từ các tin tuyển dụng đang mở trên nền tảng, giúp bạn nắm bắt mức thu nhập xứng đáng.
              </p>
            </div>
            <div className={styles.pillarCard}>
              <div className={styles.pillarIconBox}>
                <Zap size={20} />
              </div>
              <h4 className={styles.pillarTitle}>Quy Trình Ứng Tuyển 1-Chạm</h4>
              <p className={styles.pillarDesc}>
                Nộp hồ sơ trực tiếp tới nhà tuyển dụng, nhận phản hồi trạng thái hồ sơ theo thời gian thực.
              </p>
            </div>
          </div>

          <div className={styles.trendingStrip}>
            <span className={styles.trendingLabel}>
              <Flame size={15} color="#f97316" /> Từ khóa xu hướng:
            </span>
            <div className={styles.trendingTagsList}>
              {[
                { label: 'ReactJS', query: 'React' },
                { label: 'Node.js', query: 'Node' },
                { label: 'Java', query: 'Java' },
                { label: 'Python / AI', query: 'Python' },
                { label: 'Frontend Developer', query: 'Frontend' },
                { label: 'Marketing Online', query: 'Marketing' },
                { label: 'Kế toán tổng hợp', query: 'Kế toán' },
                { label: 'Nhân viên kinh doanh', query: 'Kinh doanh' },
                { label: 'Chuyên viên Nhân sự', query: 'HR' },
                { label: 'Việc làm Remote', query: 'Remote' },
              ].map((item, idx) => (
                <Link
                  key={idx}
                  to={`/jobs?q=${encodeURIComponent(item.query)}`}
                  className={styles.trendingTag}
                >
                  {item.label}
                </Link>
              ))}
            </div>
          </div>
        </div>
      </section>

      {/* 9. Dải nhà tuyển dụng (Xem bảng giá dịch vụ) nằm NGAY TRÊN Footer xanh đậm */}
      <section className={styles.employerStrip}>
        <div className="container-public">
          <div className={styles.employerStripContainer}>
            <p className={styles.employerStripText}>
              Doanh nghiệp của bạn đang tìm kiếm nhân sự chất lượng cao? Đăng tin ngay hôm nay.
            </p>
            <Link to="/pricing" className={styles.employerStripBtn}>
              Xem bảng giá dịch vụ <ArrowRight size={14} />
            </Link>
          </div>
        </div>
      </section>
    </div>
  );
};

export default LandingPage;
