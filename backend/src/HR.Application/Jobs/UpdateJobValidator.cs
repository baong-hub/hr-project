using FluentValidation;
using System;

namespace HR.Application.Jobs;

/// <summary>
/// Cùng quy tắc với CreateJobValidator: trước đây sửa tin không validate nên lách được giới hạn hạn nộp,
/// lương âm / lương từ > lương đến, tiêu đề quá dài (lỗi MySQL -> 500).
/// </summary>
public class UpdateJobValidator : AbstractValidator<UpdateJobCommand>
{
    public UpdateJobValidator()
    {
        RuleFor(x => x.Title)
            .NotEmpty().WithMessage("Tiêu đề không được để trống.")
            .MaximumLength(150).WithMessage("Tiêu đề không quá 150 ký tự.");

        RuleFor(x => x.Description)
            .NotEmpty().WithMessage("Mô tả công việc không được để trống.");

        RuleFor(x => x.Requirements)
            .NotEmpty().WithMessage("Yêu cầu công việc không được để trống.");

        RuleFor(x => x.City)
            .NotEmpty().WithMessage("Thành phố không được để trống.")
            .MaximumLength(50).WithMessage("Thành phố không quá 50 ký tự.");

        // [BUG-JOB-03] Tách rule: >= 0 áp dụng cả khi không có SalaryTo (trước đây .When áp cho cả chuỗi)
        RuleFor(x => x.SalaryFrom)
            .GreaterThanOrEqualTo(0).WithMessage("Lương tối thiểu phải >= 0.")
            .When(x => x.SalaryFrom.HasValue);

        RuleFor(x => x.SalaryFrom)
            .LessThanOrEqualTo(x => x.SalaryTo)
            .When(x => x.SalaryFrom.HasValue && x.SalaryTo.HasValue)
            .WithMessage("Lương tối thiểu không được lớn hơn lương tối đa.");

        RuleFor(x => x.SalaryTo)
            .GreaterThanOrEqualTo(0).WithMessage("Lương tối đa phải >= 0.");

        // Tin đang chạy có thể còn < 7 ngày, nên khi sửa chỉ yêu cầu không ở quá khứ và không quá 90 ngày
        RuleFor(x => x.ExpiredAt)
            .Must(date => date.Date >= DateTime.Today && date.Date <= DateTime.Today.AddDays(90))
            .WithMessage("Hạn ứng tuyển phải từ hôm nay đến tối đa 90 ngày tới.");

        RuleFor(x => x.Openings)
            .GreaterThan(0).When(x => x.Openings.HasValue)
            .WithMessage("Số lượng tuyển phải lớn hơn 0.");
    }
}
