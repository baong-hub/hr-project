using System;
using FluentValidation;

namespace HR.Application.Reports.Queries.GetRecruitmentFunnel;

/// <summary>[BUG-RPT-04] Ngày sai định dạng → 400 VALIDATION_FAILED thay vì FormatException (500).</summary>
public class GetRecruitmentFunnelQueryValidator : AbstractValidator<GetRecruitmentFunnelQuery>
{
    public GetRecruitmentFunnelQueryValidator()
    {
        RuleFor(x => x.From)
            .Must(BeValidDate)
            .WithMessage("Ngày bắt đầu không đúng định dạng YYYY-MM-DD")
            .When(x => !string.IsNullOrEmpty(x.From));

        RuleFor(x => x.To)
            .Must(BeValidDate)
            .WithMessage("Ngày kết thúc không đúng định dạng YYYY-MM-DD")
            .When(x => !string.IsNullOrEmpty(x.To));
    }

    private static bool BeValidDate(string? dateStr) => DateTime.TryParse(dateStr, out _);
}
