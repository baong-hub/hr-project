using FluentValidation;

namespace HR.Application.ViolationReports.Commands.ResolveViolationReport;

public class ResolveViolationReportValidator : AbstractValidator<ResolveViolationReportCommand>
{
    public ResolveViolationReportValidator()
    {
        RuleFor(x => x.Request)
            .NotNull().WithMessage("Yêu cầu xử lý báo cáo không được để trống.");

        When(x => x.Request != null, () =>
        {
            RuleFor(x => x.Request.Status)
                .IsInEnum().WithMessage("Trạng thái xử lý không hợp lệ.");

            RuleFor(x => x.Request.Resolution)
                .MaximumLength(1000).WithMessage("Ghi chú xử lý không được vượt quá 1000 ký tự.");
        });
    }
}
