using System.Threading;
using System.Threading.Tasks;

namespace HR.Application.Common.Interfaces;

public interface IJobOfferExpiryService
{
    /// <summary>
    /// Chuyển các thư mời nhận việc còn chờ phản hồi (PENDING / NEGOTIATING) đã quá hạn sang EXPIRED
    /// và báo cho ứng viên lẫn nhà tuyển dụng. Trả về số thư mời đã chuyển.
    /// </summary>
    Task<int> ExpireOverdueOffersAsync(CancellationToken cancellationToken = default);
}
