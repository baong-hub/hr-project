using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using HR.Domain.Enums;
using HR.Domain.Rules;
using Xunit;

namespace HR.UnitTests.Applications;

/// <summary>Kiểm thử quy tắc vòng đời hồ sơ ứng tuyển (domain, không cần mock).</summary>
public class ApplicationStatusRulesTests
{
    private static readonly ApplicationStatus[] Finals = [ApplicationStatus.HIRED, ApplicationStatus.REJECTED, ApplicationStatus.WITHDRAWN];

    public static IEnumerable<object[]> AllStatuses() =>
        Enum.GetValues<ApplicationStatus>().Select(s => new object[] { s });

    public static IEnumerable<object[]> FinalToOthers() =>
        from f in Finals
        from t in Enum.GetValues<ApplicationStatus>()
        where t != f
        select new object[] { f, t };

    public static IEnumerable<object[]> OpenToRejectOrWithdraw() =>
        from f in new[] { ApplicationStatus.APPLIED, ApplicationStatus.SCREENING, ApplicationStatus.SHORTLISTED, ApplicationStatus.INTERVIEW, ApplicationStatus.OFFER }
        from t in new[] { ApplicationStatus.REJECTED, ApplicationStatus.WITHDRAWN }
        select new object[] { f, t };

    [Theory]
    [MemberData(nameof(AllStatuses))]
    public void IsFinal_ChiHiredRejectedWithdrawn_LaTrangThaiCuoi(ApplicationStatus status)
    {
        ApplicationStatusRules.IsFinal(status).Should().Be(Finals.Contains(status));
    }

    [Theory]
    [MemberData(nameof(AllStatuses))]
    public void CanTransition_CungTrangThai_TraTrue(ApplicationStatus status)
    {
        ApplicationStatusRules.CanTransition(status, status).Should().BeTrue();
    }

    [Theory]
    [MemberData(nameof(FinalToOthers))]
    public void CanTransition_TuTrangThaiCuoi_TraFalse(ApplicationStatus from, ApplicationStatus to)
    {
        ApplicationStatusRules.CanTransition(from, to).Should().BeFalse();
    }

    [Theory]
    [MemberData(nameof(OpenToRejectOrWithdraw))]
    public void CanTransition_SangRejectedHoacWithdrawn_TuTrangThaiChuaCuoi_TraTrue(ApplicationStatus from, ApplicationStatus to)
    {
        ApplicationStatusRules.CanTransition(from, to).Should().BeTrue();
    }

    [Theory]
    [InlineData(ApplicationStatus.INTERVIEW, true)]
    [InlineData(ApplicationStatus.OFFER, true)]
    [InlineData(ApplicationStatus.APPLIED, false)]
    [InlineData(ApplicationStatus.SCREENING, false)]
    [InlineData(ApplicationStatus.SHORTLISTED, false)]
    public void CanTransition_SangHired_ChiTuInterviewHoacOffer(ApplicationStatus from, bool expected)
    {
        ApplicationStatusRules.CanTransition(from, ApplicationStatus.HIRED).Should().Be(expected);
    }

    [Theory]
    [InlineData(ApplicationStatus.APPLIED, ApplicationStatus.SCREENING, true)]
    [InlineData(ApplicationStatus.APPLIED, ApplicationStatus.INTERVIEW, true)]
    [InlineData(ApplicationStatus.OFFER, ApplicationStatus.SHORTLISTED, false)]
    [InlineData(ApplicationStatus.SCREENING, ApplicationStatus.APPLIED, false)]
    public void CanTransition_TrongPipeline_ChiDiTienKhongLui(ApplicationStatus from, ApplicationStatus to, bool expected)
    {
        ApplicationStatusRules.CanTransition(from, to).Should().Be(expected);
    }
}
