using MediatR;
using HR.Application.Common.Interfaces;

namespace HR.Application.Common.Behaviors;

/// <summary>
/// Xóa cache danh sách việc làm công khai ("jobs:public:*") sau mỗi command làm thay đổi tin tuyển dụng,
/// để tin vừa đóng / xóa / bị khóa / vừa được duyệt không còn sai lệch trên trang công khai.
/// </summary>
public class JobCacheInvalidationBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    public const string PublicJobsCachePrefix = "jobs:public:";

    // Command ngoài namespace Jobs nhưng cũng đổi trạng thái tin (đóng tin khi đủ người, ẩn tin vi phạm)
    private static readonly HashSet<string> ExtraJobMutations =
    [
        "RespondJobOfferCommand",
        "ResolveViolationReportCommand"
    ];

    private readonly ICacheService _cacheService;

    public JobCacheInvalidationBehavior(ICacheService cacheService)
    {
        _cacheService = cacheService;
    }

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        var response = await next();

        var type = typeof(TRequest);
        var isJobMutation = type.Name.EndsWith("Command", StringComparison.Ordinal)
            && ((type.Namespace?.StartsWith("HR.Application.Jobs", StringComparison.Ordinal) ?? false)
                || ExtraJobMutations.Contains(type.Name));

        if (isJobMutation)
        {
            await _cacheService.RemoveByPrefixAsync(PublicJobsCachePrefix, CancellationToken.None);
        }

        return response;
    }
}
