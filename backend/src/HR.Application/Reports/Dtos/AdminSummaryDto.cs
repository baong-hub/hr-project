namespace HR.Application.Reports.Dtos;

public record AdminSummaryDto(
    int TotalCompanies,
    int TotalCandidates,
    int TotalJobs,
    int TotalApplications,
    int ActiveJobs,
    double ActiveJobsRate,
    int CandidatesTrendPercentage,
    int CompaniesTrendPercentage,
    int JobsTrendPercentage,
    int ApplicationsTrendPercentage,
    string JobsTrendLabel,
    string ApplicationsTrendLabel,
    int TotalJobsAllTime = 0 // tổng tin hiện có (mẫu số của tỷ lệ tin đang hoạt động)
);
