using System.Threading.Tasks;
using HR.Application.Common.Models;
using HR.Application.Contact;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace HR.API.Controllers;

[ApiController]
[Route("api/v1/contact")]
public class ContactController(IMediator mediator) : ControllerBase
{
    /// <summary>Gửi yêu cầu liên hệ / hỗ trợ từ trang "Liên hệ" (không cần đăng nhập, giới hạn tần suất theo IP).</summary>
    [HttpPost]
    [AllowAnonymous]
    [EnableRateLimiting("AuthLimiter")]
    public async Task<IActionResult> Submit([FromBody] SubmitContactRequestCommand command)
    {
        var result = await mediator.Send(command);
        return Ok(ApiResponse<object>.Ok(new { id = result.Id, emailSent = result.EmailSent }));
    }
}
