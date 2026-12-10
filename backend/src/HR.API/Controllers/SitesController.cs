using HR.Application.Sites.Queries.GetSites;
using HR.Infrastructure.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace HR.API.Controllers;

[ApiController]
[Route("api/v1/sites")]
public class SitesController(IMediator mediator) : ControllerBase
{
    [HttpGet]
    [RequirePermission("site:view", "user:view")] // Chỉ màn quản trị tài khoản dùng danh sách chi nhánh, không public
    public async Task<IActionResult> GetSites()
        => Ok(await mediator.Send(new GetSitesQuery()));
}
