import React, { useState, useEffect } from 'react';
import { useParams, useNavigate, Link, useLocation } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { companiesService } from '../../../core/services/companies.service';
import { jobsService } from '../../../core/services/jobs.service';
import { authService } from '../../../core/services/auth.service';
import type { CompanyDto, CultureHighlight, CompanyFaq, CompanyTestimonial } from '../../../core/models/company.model';
import type { JobDto } from '../../../core/models/job.model';
import { toast } from '../../../core/services/toast.service';
import { normalizeCityKey, CITY_OPTIONS } from '../../../core/utils/city.utils';
import { normalizeText } from '../../../core/services/meta.service';
import styles from './CompanyCareersPage.module.scss';
import { LogoImage } from '../../../shared/ui/LogoImage/LogoImage';
import {
  Building2,
  MapPin,
  Users,
  Globe,
  Calendar,
  Heart,
  Briefcase,
  Search,
  CheckCircle2,
  Star,
  ChevronDown,
  ChevronUp,
  Sparkles,
  ShieldCheck,
  ExternalLink,
  ArrowRight,
  ArrowLeft,
  Loader2
} from 'lucide-react';

const DEFAULT_GALLERY: string[] = [];


export const CompanyCareersPage: React.FC = () => {
  const { t } = useTranslation();
  const { id } = useParams<{ id: string }>();
  const navigate = useNavigate();
  const location = useLocation();
  const companyId = Number(id);

  const [company, setCompany] = useState<CompanyDto | null>(null);
  const [jobs, setJobs] = useState<JobDto[]>([]);
  const [filteredJobs, setFilteredJobs] = useState<JobDto[]>([]);
  const [loading, setLoading] = useState<boolean>(true);
  const [error, setError] = useState<string | null>(null);

  // Follow State
  const [isFollowing, setIsFollowing] = useState<boolean>(false);
  const [followersCount, setFollowersCount] = useState<number>(0);
  const [followLoading, setFollowLoading] = useState<boolean>(false);

  // Job Search Filter States
  const [jobSearch, setJobSearch] = useState<string>('');
  const [selectedCity, setSelectedCity] = useState<string>('');

  // FAQs Accordion state
  const [openFaqIndex, setOpenFaqIndex] = useState<number | null>(0);

  const isAuthenticated = authService.isAuthenticated();
  // Theo dõi công ty là tính năng của ứng viên (NTD / Admin bấm sẽ bị từ chối): khách vẫn thấy để được mời đăng nhập
  const canFollow = !isAuthenticated || authService.getUser()?.role === 'CANDIDATE';

  useEffect(() => {
    if (!companyId) return;

    const fetchCareersData = async () => {
      setLoading(true);
      setError(null);
      try {
        const compRes = await companiesService.getCompanyById(companyId);
        if (compRes.data.success && compRes.data.data) {
          const cData = compRes.data.data;
          setCompany(cData);
          setIsFollowing(!!cData.isFollowing);
          setFollowersCount(cData.followersCount || 0);

          // Fetch Jobs
          try {
            // Lọc theo công ty ở server (trước đây so tên trên 100 tin đầu toàn hệ thống)
            const jobsRes = await jobsService.getJobs({ page: 1, pageSize: 100, companyId: cData.id, view: 'public' });
            if (jobsRes.data.success && jobsRes.data.data) {
              const matchedJobs = jobsRes.data.data.items || [];
              setJobs(matchedJobs);
              setFilteredJobs(matchedJobs);
            }
          } catch (jobErr) {
            console.error(jobErr);
          }
        } else {
          setError(compRes.data.error?.message || t('companies.empty_title', 'Không tìm thấy thông tin doanh nghiệp.'));
        }
      } catch (err: any) {
        setError(t('companies.careers_load_error', 'Có lỗi xảy ra khi kết nối máy chủ trang tuyển dụng.'));
      } finally {
        setLoading(false);
      }
    };

    fetchCareersData();
  }, [companyId]);

  // Filter Jobs when search or city changes
  useEffect(() => {
    let result = [...jobs];
    // Không phân biệt hoa/thường, có/không dấu; bỏ khoảng trắng thừa
    const q = normalizeText(jobSearch);
    if (q) {
      result = result.filter(j =>
        [j.title, j.department, j.category].some(f => !!f && normalizeText(f).includes(q))
      );
    }
    if (selectedCity) {
      result = result.filter(j => normalizeCityKey(j.city || '') === selectedCity);
    }
    setFilteredJobs(result);
  }, [jobSearch, selectedCity, jobs]);

  // Handle Follow Toggle
  const handleFollowToggle = async () => {
    if (!isAuthenticated) {
      toast.info(t('companies.login_to_follow', 'Vui lòng đăng nhập để theo dõi doanh nghiệp.'));
      navigate(`/auth/login?redirect=${encodeURIComponent(location.pathname + location.search)}`);
      return;
    }

    setFollowLoading(true);
    try {
      const res = await companiesService.followCompany(companyId);
      if (res.data.success && res.data.data) {
        setIsFollowing(res.data.data.isFollowing);
        setFollowersCount(res.data.data.followersCount);
        toast.success(
          res.data.data.isFollowing
            ? t('companies.follow_success', 'Đã theo dõi doanh nghiệp thành công!')
            : t('companies.unfollow_success', 'Đã hủy theo dõi doanh nghiệp.')
        );
      }
    } catch (err) {
      toast.error(t('companies.follow_error', 'Có lỗi xảy ra khi cập nhật theo dõi.'));
    } finally {
      setFollowLoading(false);
    }
  };

  if (loading) {
    return (
      <div className={styles.loadingContainer}>
        <Loader2 className={styles.loadingIcon} />
        <span>{t('companies.loading', 'Đang tải Cổng tuyển dụng & Thương hiệu doanh nghiệp...')}</span>
      </div>
    );
  }

  if (error || !company) {
    return (
      <div className={styles.emptyContainer}>
        <Building2 size={48} className={styles.emptyIcon} />
        <h2 className={styles.emptyTitle}>{t('companies.empty_title', 'Không tìm thấy trang tuyển dụng')}</h2>
        <p className={styles.emptyDesc}>{error || t('companies.careers_not_found', 'Doanh nghiệp này không tồn tại hoặc chưa kích hoạt trang thương hiệu.')}</p>
        <Link to="/companies" className={styles.btnEmptyBack}>
          {t('companies.back_to_list', 'Xem danh sách doanh nghiệp khác')}
        </Link>
      </div>
    );
  }

  // Parse custom highlights, faqs, testimonials or use default
  let galleryList: string[] = DEFAULT_GALLERY;
  if (company.officeGallery) {
    try {
      const parsed = JSON.parse(company.officeGallery);
      if (Array.isArray(parsed) && parsed.length > 0) galleryList = parsed;
    } catch { }
  }

  // Chỉ hiển thị nội dung doanh nghiệp tự khai báo (không dùng nội dung mẫu như thể là của công ty)
  let cultureHighlights: CultureHighlight[] = [];
  if (company.cultureHighlights) {
    try {
      const parsed = JSON.parse(company.cultureHighlights);
      if (Array.isArray(parsed) && parsed.length > 0) cultureHighlights = parsed;
    } catch { }
  }

  let faqsList: CompanyFaq[] = [];
  if (company.companyFaqs) {
    try {
      const parsed = JSON.parse(company.companyFaqs);
      if (Array.isArray(parsed) && parsed.length > 0) faqsList = parsed;
    } catch { }
  }

  let testimonialsList: CompanyTestimonial[] = [];
  // Địa điểm lấy từ chính các tin của công ty (danh sách cố định bỏ sót tỉnh khác như Bắc Ninh)
  const cityOptions = [{ value: '', label: 'Tất cả địa điểm' }];
  for (const job of jobs) {
    const key = normalizeCityKey(job.city || '');
    if (!key || cityOptions.some(o => o.value === key)) continue;
    const known = CITY_OPTIONS.find(o => o.value === key);
    cityOptions.push({ value: key, label: known?.label ?? job.city.trim() });
  }

  // Phúc lợi do công ty tự khai báo (mỗi dòng / dấu ";" / "•" là một mục)
  const benefitItems = (company.benefits ?? '')
    .split(/\r?\n|;|•/)
    .map((s) => s.replace(/^[-*\s]+/, '').trim())
    .filter(Boolean);
  if (company.testimonials) {
    try {
      const parsed = JSON.parse(company.testimonials);
      if (Array.isArray(parsed) && parsed.length > 0) testimonialsList = parsed;
    } catch { }
  }

  // Check if videoUrl is YouTube and format to embed
  const getEmbedVideoUrl = (url?: string) => {
    if (!url) return null;
    if (url.includes('youtube.com/watch?v=')) {
      return url.replace('watch?v=', 'embed/');
    }
    if (url.includes('youtu.be/')) {
      return url.replace('youtu.be/', 'www.youtube.com/embed/');
    }
    return url;
  };

  const embedUrl = getEmbedVideoUrl(company.videoUrl);

  return (
    <div className={styles.careersPortal}>
      {/* Back Button */}
      <div className={styles.backButtonWrapper}>
        <button
          onClick={() => navigate('/companies')}
          className={styles.btnBackTop}
        >
          <ArrowLeft size={16} /> {t('companies.back_to_list', 'Quay lại danh sách doanh nghiệp')}
        </button>
      </div>

      {/* 1. HERO BRANDING SECTION */}
      <section className={styles.heroBanner}>
        <div className={styles.coverWrapper}>
          {company.bannerUrl && <img src={company.bannerUrl} alt={company.name} />}
          <div className={styles.coverOverlay} />
        </div>

        <div className={styles.brandingBar}>
          <div className={styles.logoCol}>
            <div className={styles.logoBox}>
              <LogoImage src={company.logoUrl} alt={company.name} fallback={company.name.charAt(0)} />
            </div>
            <div className={styles.companyTitle}>
              <div className={styles.nameRow}>
                <h1>{company.name}</h1>
                <span className={styles.verifiedBadge}>
                  <CheckCircle2 size={12} /> {t('companies.verified_badge', 'DOANH NGHIỆP XÁC THỰC')}
                </span>
              </div>
              <p className={styles.tagline}>
                {company.industry} • {company.sizeRange} • {t('companies.followers_count', { count: followersCount })}
              </p>
            </div>
          </div>

          <div className={styles.ctaActions}>
            {canFollow && (
            <button 
              type="button" 
              className={`${styles.btnFollow} ${isFollowing ? styles.following : ''}`}
              disabled={followLoading}
              onClick={handleFollowToggle}
            >
              <Heart size={16} fill={isFollowing ? 'var(--color-primary)' : 'none'} color={isFollowing ? 'var(--color-primary)' : 'var(--color-text-muted)'} />
              {isFollowing ? t('companies.btn_following', 'Đang theo dõi') : t('companies.btn_follow', 'Theo dõi')} ({followersCount})
            </button>
            )}

            <a href="#active-jobs" className={styles.btnViewJobs}>
              <Briefcase size={16} /> {t('companies.tab_jobs', { count: jobs.length, defaultValue: `Xem ${jobs.length} việc làm đang tuyển` })}
            </a>
          </div>
        </div>

        {/* METADATA PILLS BAR */}
        <div className={styles.metaPillsBar}>
          <div className={styles.metaPill}>
            <Building2 />
            <span>{t('companies.industry_prefix', { industry: company.industry, defaultValue: `Ngành: ${company.industry}` })}</span>
          </div>
          <div className={styles.metaPill}>
            <Users />
            <span>{t('companies.size_prefix', { size: /nhân viên|employees/i.test(company.sizeRange ?? '') ? company.sizeRange : `${company.sizeRange} nhân viên`, defaultValue: `Quy mô: ${company.sizeRange}` })}</span>
          </div>
          {company.foundedYear && (
            <div className={styles.metaPill}>
              <Calendar />
              <span>{t('companies.founded_prefix', { year: company.foundedYear, defaultValue: `Thành lập: Năm ${company.foundedYear}` })}</span>
            </div>
          )}
          <div className={styles.metaPill}>
            <MapPin />
            <span>{t('companies.headquarters', 'Trụ sở')}: <strong>{company.address}</strong></span>
          </div>
          {company.website && (
            <div className={styles.metaPill}>
              <Globe />
              <a href={company.website.startsWith('http') ? company.website : `https://${company.website}`} target="_blank" rel="noreferrer">
                {t('companies.website_link', 'Website công ty')} <ExternalLink size={12} className={styles.inlineIcon} />
              </a>
            </div>
          )}
        </div>
      </section>

      {/* 2. CULTURE & VIDEO SHOWCASE */}
      <section>
        <div className={styles.sectionHeader}>
          <span className={styles.subBadge}><Sparkles size={12} /> {t('companies.culture_sub', 'Văn hóa & Con người')}</span>
          <h2>{t('companies.culture_title', 'Môi Trường Làm Việc Chuyên Nghiệp')}</h2>
          <p>
            {t('companies.culture_desc', { name: company.name, defaultValue: `Tại ${company.name}, chúng tôi tin rằng thành công bắt đầu từ việc trao quyền, nuôi dưỡng tài năng và tạo ra một không gian nơi mỗi cá nhân đều có thể phát triển bền vững.` })}
          </p>
        </div>

        <div className={styles.showcaseGrid}>
          {/* Video Showcase Player */}
          <div className={styles.videoCard}>
            {embedUrl ? (
              <iframe
                src={embedUrl}
                title={`Video giới thiệu ${company.name}`}
                allow="accelerometer; autoplay; clipboard-write; encrypted-media; gyroscope; picture-in-picture"
                allowFullScreen
              />
            ) : company.bannerUrl ? (
              <img src={company.bannerUrl} alt={`Không gian làm việc tại ${company.name}`} />
            ) : null}
          </div>

          {/* Culture highlights & values */}
          <div className={styles.cultureTextCol}>
            <p className={styles.cultureIntro}>
              {company.description} 
            </p>

            <div className={styles.valuesList}>
              {cultureHighlights.map((h, i) => (
                <div key={i} className={styles.valueItem}>
                  <div className={styles.valueIcon}>
                    <Sparkles size={20} />
                  </div>
                  <div className={styles.valueInfo}>
                    <h4>{h.title}</h4>
                    <p>{h.description}</p>
                  </div>
                </div>
              ))}
            </div>
          </div>
        </div>
      </section>

      {/* 3. OFFICE & WORKING ENVIRONMENT GALLERY (Only when uploaded by company) */}
      {galleryList.length > 0 && (
        <section>
          <div className={styles.sectionHeader}>
            <span className={styles.subBadge}><Building2 size={12} /> {t('companies.workspace_sub', 'Không gian làm việc')}</span>
            <h2>{t('companies.workspace_title', 'Góc Nhìn Thực Tế Tại Văn Phòng')}</h2>
            <p>{t('companies.workspace_desc', 'Không gian làm việc mở, trang thiết bị làm việc hiện đại và khu vực sinh hoạt chung tiện nghi.')}</p>
          </div>

          <div className={styles.galleryGrid}>
            {galleryList.slice(0, 6).map((imgUrl, idx) => (
              <div key={idx} className={styles.galleryItem}>
                <img src={imgUrl} alt={`Office photo ${idx + 1}`} />
                <div className={styles.galleryOverlay}>
                  <span>{t('companies.workspace_photo', { index: idx + 1, defaultValue: `Không gian làm việc #${idx + 1}` })}</span>
                </div>
              </div>
            ))}
          </div>
        </section>
      )}

      {/* 4. PERKS & BENEFITS */}
      {benefitItems.length > 0 && (<section>
        <div className={styles.sectionHeader}>
          <span className={styles.subBadge}><ShieldCheck size={12} /> {t('companies.benefits_sub', 'Chế độ & Đãi ngộ')}</span>
          <h2>{t('companies.benefits_title', 'Lợi Ích Đặc Quyền Cho Nhân Sự')}</h2>
          <p>{t('companies.benefits_desc', 'Chúng tôi cam kết mang lại chính sách đãi ngộ xứng đáng, đồng hành cùng sự an tâm và phát triển dài hạn của bạn.')}</p>
        </div>

        <div className={styles.benefitsGrid}>
          {benefitItems.map((item, idx) => (
            <div key={idx} className={styles.benefitCard}>
              <div className={styles.bIcon}><ShieldCheck /></div>
              <div className={styles.bContent}>
                <p>{item}</p>
              </div>
            </div>
          ))}
        </div>
      </section>)}

      {/* 5. ACTIVE JOB OPENINGS */}
      <section id="active-jobs" className={styles.jobsSection}>
        <div className={styles.sectionHeader}>
          <span className={styles.subBadge}><Briefcase size={12} /> {t('companies.jobs_sub', 'Tuyển dụng trực tiếp')}</span>
          <h2>{t('companies.jobs_title', 'Cơ Hội Nghề Nghiệp Đang Mở')}</h2>
          <p>{t('companies.jobs_desc', 'Khám phá các vị trí công việc phù hợp với kỹ năng và định hướng phát triển của bạn.')}</p>
        </div>

        {/* Filter bar */}
        <div className={styles.jobFiltersBar}>
          <div className={styles.filterInput}>
            <Search />
            <input 
              type="text" 
              placeholder={t('companies.jobs_search_placeholder', 'Tìm theo tên vị trí hoặc từ khóa...')} 
              value={jobSearch}
              onChange={e => setJobSearch(e.target.value)}
            />
          </div>

          <div className={styles.filterInput}>
            <MapPin />
            <select value={selectedCity} onChange={e => setSelectedCity(e.target.value)} aria-label="Lọc theo địa điểm">
              {cityOptions.map(opt => (
                <option key={opt.value} value={opt.value}>{opt.label}</option>
              ))}
            </select>
          </div>

          <div className={styles.jobsMatchingCount}>
            {t('companies.jobs_matching_count', { count: filteredJobs.length, defaultValue: `Hiển thị ${filteredJobs.length} vị trí phù hợp` })}
          </div>
        </div>

        {/* Jobs List */}
        {filteredJobs.length === 0 ? (
          <div className={styles.jobsEmptyFilter}>
            <Briefcase size={40} />
            <p>{t('companies.jobs_empty_filter', 'Hiện chưa có vị trí nào khớp với bộ lọc tìm kiếm của bạn.')}</p>
          </div>
        ) : (
          <div className={styles.jobCardsList}>
            {filteredJobs.map(job => (
              <div key={job.id} className={styles.jobCard}>
                <div className={styles.jobMainInfo}>
                  <h3>{job.title}</h3>
                  <div className={styles.jobBadges}>
                    {job.department && (
                      <span className={styles.jBadge}>
                        <Building2 size={13} /> {job.department}
                      </span>
                    )}
                    <span className={styles.jBadge}>
                      <MapPin size={13} /> {job.city || t('common.all', 'Toàn quốc')}
                    </span>
                    <span className={`${styles.jBadge} ${styles.salary}`}>
                      💰 {job.salaryFrom && job.salaryTo 
                        ? `${job.salaryFrom.toLocaleString()} - ${job.salaryTo.toLocaleString()} VND`
                        : t('jobs.salary_negotiable', 'Mức lương thỏa thuận')}
                    </span>
                    {job.expiredAt && (
                      <span className={styles.jBadge}>
                        📅 {t('jobs.deadline', { date: job.expiredAt.split('T')[0], defaultValue: `Hạn nộp: ${job.expiredAt.split('T')[0]}` })}
                      </span>
                    )}
                  </div>
                </div>

                <Link to={`/jobs/${job.id}`} className={styles.btnApply}>
                  {t('jobs.btn_apply_now', 'Ứng tuyển ngay')} <ArrowRight size={14} />
                </Link>
              </div>
            ))}
          </div>
        )}
      </section>

      {/* 6. EMPLOYEE TESTIMONIALS & REVIEWS */}
      {testimonialsList.length > 0 && (<section>
        <div className={styles.sectionHeader}>
          <span className={styles.subBadge}><Star size={12} /> {t('companies.testimonials_sub', 'Đánh giá nội bộ')}</span>
          <h2>{t('companies.testimonials_title', 'Đội Ngũ Nói Gì Về Chúng Tôi?')}</h2>
          <p>{t('companies.testimonials_desc', { name: company.name, defaultValue: `Lắng nghe những trải nghiệm thực tế từ các kỹ sư và chuyên viên đang cống hiến tại ${company.name}.` })}</p>
        </div>

        <div className={styles.testimonialsGrid}>
          {testimonialsList.map((item, idx) => (
            <div key={idx} className={styles.testimonialCard}>
              <div className={styles.starsRow}>
                {[...Array(item.rating || 5)].map((_, sIdx) => (
                  <Star key={sIdx} size={15} fill="var(--color-warning)" color="var(--color-warning)" />
                ))}
              </div>

              <p className={styles.testContent}>"{item.content}"</p>

              <div className={styles.authorRow}>
                <div className={styles.authorAvatar}>
                  {item.avatarUrl ? (
                    <img src={item.avatarUrl} alt={item.authorName} />
                  ) : (
                    item.authorName.charAt(0)
                  )}
                </div>
                <div className={styles.authorDetails}>
                  <h4>{item.authorName}</h4>
                  <span>{item.authorRole}</span>
                </div>
              </div>
            </div>
          ))}
        </div>
      </section>)}

      {/* 7. COMPANY FAQS & Q&A ACCORDION */}
      {faqsList.length > 0 && (<section>
        <div className={styles.sectionHeader}>
          <span className={styles.subBadge}><Sparkles size={12} /> {t('companies.faqs_sub', 'Hỏi & Đáp')}</span>
          <h2>{t('companies.faqs_title', 'Câu Hỏi Thường Gặp Về Văn Hóa & Tuyển Dụng')}</h2>
          <p>{t('companies.faqs_desc', { name: company.name, defaultValue: `Giải đáp nhanh những thắc mắc của ứng viên về quy trình phỏng vấn và cuộc sống tại ${company.name}.` })}</p>
        </div>

        <div className={styles.faqsContainer}>
          {faqsList.map((faq, index) => {
            const isOpen = openFaqIndex === index;
            return (
              <div key={index} className={`${styles.faqItem} ${isOpen ? styles.faqOpen : ''}`}>
                <div 
                  className={styles.faqQuestion} 
                  onClick={() => setOpenFaqIndex(isOpen ? null : index)}
                >
                  <span>{faq.question}</span>
                  {isOpen ? <ChevronUp size={18} /> : <ChevronDown size={18} />}
                </div>
                {isOpen && (
                  <div className={styles.faqAnswer}>
                    {faq.answer}
                  </div>
                )}
              </div>
            );
          })}
        </div>
      </section>)}
    </div>
  );
};
