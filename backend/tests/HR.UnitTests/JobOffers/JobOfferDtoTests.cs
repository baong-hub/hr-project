using System;
using FluentAssertions;
using HR.Application.JobOffers.Dtos;
using HR.Domain.Entities;
using HR.Domain.Enums;
using Xunit;

namespace HR.UnitTests.JobOffers;

public class JobOfferDtoTests
{
    // OFFER-UT-066
    [Theory]
    [InlineData(JobOfferStatus.PENDING, -1, true)]
    [InlineData(JobOfferStatus.PENDING, 1, false)]
    [InlineData(JobOfferStatus.ACCEPTED, -1, false)]
    public void IsExpired_PendingQuaHan_TraVeTrue(JobOfferStatus status, int expiryOffsetDays, bool expected)
    {
        var dto = new JobOfferDto { Status = status, ExpiryDate = DateTime.Now.AddDays(expiryOffsetDays) };

        dto.IsExpired.Should().Be(expected);
    }

    // OFFER-UT-067
    [Fact]
    public void FromEntity_ThieuNavigation_TraChuoiRong()
    {
        var dto = JobOfferDto.FromEntity(new JobOffer { Id = 1, PositionTitle = "Dev", Job = null!, Candidate = null! });

        dto.JobTitle.Should().BeEmpty();
        dto.CompanyName.Should().BeEmpty();
        dto.CandidateName.Should().BeEmpty();
        dto.CandidateEmail.Should().BeEmpty();
        dto.CandidatePhone.Should().BeNull();

        var withPhoneNumber = JobOfferDto.FromEntity(new JobOffer
        {
            Candidate = new Candidate { FullName = "UV", User = new User { Email = "uv@x.vn", Phone = null, PhoneNumber = "0902000002" } },
        });
        withPhoneNumber.CandidatePhone.Should().Be("0902000002");

        var withPhone = JobOfferDto.FromEntity(new JobOffer
        {
            Candidate = new Candidate { FullName = "UV", User = new User { Phone = "0901000001", PhoneNumber = "0902000002" } },
        });
        withPhone.CandidatePhone.Should().Be("0901000001");
    }
}
