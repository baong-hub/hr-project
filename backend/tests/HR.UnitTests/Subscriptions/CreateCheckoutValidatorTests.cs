using FluentValidation.TestHelper;
using HR.Application.Subscriptions.Commands.CreateCheckout;
using HR.Application.Subscriptions.Dtos;
using HR.Domain.Enums;
using Xunit;

namespace HR.UnitTests.Subscriptions;

public class CreateCheckoutValidatorTests
{
    private readonly CreateCheckoutValidator _validator = new();

    private static CreateCheckoutCommand Command(SubscriptionPlan plan, int months) =>
        new(new CreateCheckoutRequest { Plan = plan, Months = months });

    [Fact]
    public void Should_Have_Error_When_Request_Is_Null()
    {
        var command = new CreateCheckoutCommand(null!);
        var result = _validator.TestValidate(command);
        result.ShouldHaveValidationErrorFor(x => x.Request);
    }

    [Fact]
    public void Should_Have_Error_When_Plan_Is_Free()
    {
        var request = new CreateCheckoutRequest { Plan = SubscriptionPlan.FREE, Months = 1 };
        var command = new CreateCheckoutCommand(request);
        var result = _validator.TestValidate(command);
        result.ShouldHaveValidationErrorFor(x => x.Request.Plan);
    }

    [Fact]
    public void Should_Have_Error_When_Months_Is_Invalid()
    {
        var request = new CreateCheckoutRequest { Plan = SubscriptionPlan.PRO, Months = 0 };
        var command = new CreateCheckoutCommand(request);
        var result = _validator.TestValidate(command);
        result.ShouldHaveValidationErrorFor(x => x.Request.Months);
    }

    [Fact]
    public void Should_Pass_When_Command_Is_Valid()
    {
        var request = new CreateCheckoutRequest { Plan = SubscriptionPlan.PRO, Months = 12 };
        var command = new CreateCheckoutCommand(request);
        var result = _validator.TestValidate(command);
        result.ShouldNotHaveAnyValidationErrors();
    }

    // SUB-UT-012
    [Fact]
    public void Validate_GoiNgoaiEnum_BaoLoi()
    {
        _validator.TestValidate(Command((SubscriptionPlan)99, 1)).ShouldHaveValidationErrorFor(x => x.Request.Plan);
    }

    // SUB-UT-013
    [Theory]
    [InlineData(1)]
    [InlineData(24)]
    public void Validate_SoThangBien_HopLe(int months)
    {
        _validator.TestValidate(Command(SubscriptionPlan.PRO, months)).ShouldNotHaveAnyValidationErrors();
    }

    // SUB-UT-014 [BUG-SUB-03]
    [Theory]
    [InlineData(25)]
    [InlineData(30)]
    [InlineData(36)]
    public void Validate_SoThangLonHon24_BaoLoi(int months)
    {
        _validator.TestValidate(Command(SubscriptionPlan.PRO, months))
            .ShouldHaveValidationErrorFor(x => x.Request.Months)
            .WithErrorMessage("Số tháng đăng ký phải từ 1 đến 24 tháng.");
    }

    // SUB-UT-015
    [Fact]
    public void Validate_SoThangAm_BaoLoi()
    {
        _validator.TestValidate(Command(SubscriptionPlan.PRO, -1)).ShouldHaveValidationErrorFor(x => x.Request.Months);
    }
}
