using System;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using ApplicationEntity = HR.Domain.Entities.Application;

namespace HR.UnitTests.Interviews;

/// <summary>
/// Dữ liệu mẫu dùng chung cho test module Phỏng vấn:
/// Công ty 1 (VNG Tech) có NTD user 100 (employer 10), đăng tin 5, ứng viên user 200 nộp đơn 50.
/// Công ty 2 (Other Co) có NTD user 300 (employer 30), đăng tin 6, ứng viên user 201 nộp đơn 51.
/// </summary>
internal static class InterviewTestData
{
    public const int CompanyId = 1;
    public const int OtherCompanyId = 2;
    public const int EmployerUserId = 100;
    public const int EmployerId = 10;
    public const int OtherEmployerUserId = 300;
    public const int OtherEmployerId = 30;
    public const int CandidateUserId = 200;
    public const int OtherCandidateUserId = 201;
    public const int StrangerUserId = 999;
    public const int AppId = 50;
    public const int OtherAppId = 51;
    public const int InterviewId = 70;
    public const int OtherInterviewId = 71;

    public static ApplicationDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    /// <summary>Tạo công ty, NTD, tin tuyển dụng, ứng viên và đơn ứng tuyển của cả hai công ty.</summary>
    public static void SeedRecruitment(
        ApplicationDbContext context,
        ApplicationStatus applicationStatus = ApplicationStatus.SHORTLISTED,
        string? employerFullName = "Tran Thi HR")
    {
        var company = new Company { Id = CompanyId, Name = "VNG Tech" };
        var otherCompany = new Company { Id = OtherCompanyId, Name = "Other Co" };

        var employerUser = new User { Id = EmployerUserId, Email = "hr@vng.vn", FullName = employerFullName };
        var otherEmployerUser = new User { Id = OtherEmployerUserId, Email = "hr@other.vn", FullName = "Other HR" };
        var candidateUser = new User { Id = CandidateUserId, Email = "candidate@example.com", FullName = "Le Van C", Phone = "0901234567" };
        var otherCandidateUser = new User { Id = OtherCandidateUserId, Email = "other@example.com", FullName = "Pham Van D" };

        var employer = new Employer { Id = EmployerId, UserId = EmployerUserId, CompanyId = CompanyId, User = employerUser };
        var otherEmployer = new Employer { Id = OtherEmployerId, UserId = OtherEmployerUserId, CompanyId = OtherCompanyId, User = otherEmployerUser };

        var candidate = new Candidate { Id = CandidateUserId, FullName = "Le Van C", User = candidateUser };
        var otherCandidate = new Candidate { Id = OtherCandidateUserId, FullName = "Pham Van D", User = otherCandidateUser };

        var job = new Job { Id = 5, CompanyId = CompanyId, EmployerId = EmployerId, Title = "Senior .NET Developer", Company = company };
        var otherJob = new Job { Id = 6, CompanyId = OtherCompanyId, EmployerId = OtherEmployerId, Title = "Marketing Lead", Company = otherCompany };

        context.Companies.AddRange(company, otherCompany);
        context.Users.AddRange(employerUser, otherEmployerUser, candidateUser, otherCandidateUser);
        context.Employers.AddRange(employer, otherEmployer);
        context.Candidates.AddRange(candidate, otherCandidate);
        context.Jobs.AddRange(job, otherJob);
        context.Applications.AddRange(
            new ApplicationEntity { Id = AppId, JobId = 5, CandidateId = CandidateUserId, Status = applicationStatus, Job = job, Candidate = candidate },
            new ApplicationEntity { Id = OtherAppId, JobId = 6, CandidateId = OtherCandidateUserId, Status = ApplicationStatus.INTERVIEW, Job = otherJob, Candidate = otherCandidate });
        context.SaveChanges();
    }

    /// <summary>Thêm buổi phỏng vấn của đơn 50 (công ty 1) và đơn 51 (công ty 2).</summary>
    public static void SeedInterviews(
        ApplicationDbContext context,
        InterviewStatus status = InterviewStatus.INTERVIEW_INVITATION,
        string? notes = null)
    {
        var start = DateTime.Now.AddDays(2);
        context.Interviews.AddRange(
            new Interview
            {
                Id = InterviewId, ApplicationId = AppId, InterviewerId = EmployerId, RoundNumber = 1, RoundName = "Vòng 1",
                StartTime = start, EndTime = start.AddHours(1), InterviewType = InterviewType.ONLINE,
                LocationOrLink = "https://meet.example.com/abc", Notes = notes, Status = status, CreatedAt = DateTime.Now.AddDays(-2)
            },
            new Interview
            {
                Id = OtherInterviewId, ApplicationId = OtherAppId, InterviewerId = OtherEmployerId, RoundNumber = 1, RoundName = "Vòng 1",
                StartTime = start.AddDays(1), EndTime = start.AddDays(1).AddHours(1), InterviewType = InterviewType.OFFLINE,
                LocationOrLink = "Tầng 5, 123 Lê Lợi", Status = InterviewStatus.INTERVIEW_SCHEDULED, CreatedAt = DateTime.Now.AddDays(-1)
            });
        context.SaveChanges();
    }
}
