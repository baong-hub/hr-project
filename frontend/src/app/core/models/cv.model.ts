export interface CandidateCvDto {
  id: number;
  candidateId: number;
  cvTitle: string;
  fileUrl?: string;
  /** true: có đường dẫn nhưng tệp không còn trên máy chủ (không mở được) */
  fileMissing?: boolean;
  isDefault: boolean;
  fileSizeBytes?: number;
  cvType: string;
  createdAt: string;
  updatedAt: string;
}

export interface CandidateProfileDto {
  id: number;
  fullName: string;
  avatarUrl?: string;
  gender?: string;
  birthDate?: string;
  objective?: string;
  experienceSummary?: string;
  skills: string[];
  visibilityStatus: string;
  currentPosition?: string;
  currentCompany?: string;
  totalYearsExperience?: number;
  location?: string;
  defaultCvUrl?: string;
  defaultCvTitle?: string;
  email?: string;
  phoneNumber?: string;
  /** false: thông tin liên hệ + CV đang ẩn, cần mở khóa (trừ lượt xem hồ sơ theo gói) */
  isContactUnlocked?: boolean;
  /** true: CV mặc định có đường dẫn nhưng tệp không còn trên máy chủ */
  defaultCvFileMissing?: boolean;
}

export interface CandidateContactDto {
  candidateId: number;
  email?: string;
  phoneNumber?: string;
  defaultCvUrl?: string;
  defaultCvTitle?: string;
  defaultCvFileMissing?: boolean;
  chargedThisTime: boolean;
  usedThisMonth: number;
  monthlyLimit: number;
}

export interface UpdateProfileDto {
  skills?: string;
  experienceSummary?: string;
  visibilityStatus: 'PUBLIC' | 'PRIVATE';
}

export interface SearchCandidatesParams {
  page?: number;
  pageSize?: number;
  skill?: string;
  search?: string;
  location?: string;
  level?: string;
  minYearsExp?: number;
  maxYearsExp?: number;
}

export interface InviteCandidateRequest {
  jobId: number;
  message?: string;
}
