using System;
using System.Collections.Generic;

namespace HR.Application.Cvs.Dtos;

public record CandidateProfileDto(
    int Id,
    string FullName,
    string? AvatarUrl,
    string? Gender,
    DateTime? BirthDate,
    string? Objective,
    List<string> Skills,
    string VisibilityStatus,
    string? ExperienceSummary = null,
    string? CurrentPosition = null,
    string? CurrentCompany = null,
    int TotalYearsExperience = 0,
    string? Location = null,
    string? DefaultCvUrl = null,
    string? DefaultCvTitle = null,
    string? Email = null,
    string? PhoneNumber = null,
    // NTD đã mở khóa (hoặc ứng viên đã ứng tuyển vào công ty): được xem email, SĐT, CV
    bool IsContactUnlocked = true,
    // Có DefaultCvUrl nhưng tệp CV không còn trên máy chủ → giao diện báo lỗi thay vì mở link 404
    bool DefaultCvFileMissing = false
);
