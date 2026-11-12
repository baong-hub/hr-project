using System.Collections.Generic;
using System.Threading.Tasks;
using HR.Application.Common.Models;
using HR.Application.Companies.Dtos;
using HR.Application.Companies.Team;
using HR.Application.Companies.Commands.UpdateCompany;
using HR.Application.Companies.Commands.FollowCompany;
using HR.Application.Companies.Queries.GetCompanyById;
using HR.Application.Companies.Queries.GetCompanies;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using HR.Infrastructure.Security;
using HR.Application.Common.Exceptions;

namespace HR.Api.Controllers;

[ApiController]
[Route("api/v1/companies")]
[Authorize]
public class CompaniesController(IMediator mediator) : ControllerBase
{
    [HttpGet]
    [AllowAnonymous]
    [ResponseCache(Duration = 30, VaryByQueryKeys = new[] { "*" }, VaryByHeader = "Authorization")] // nội dung khác nhau giữa khách và người đã đăng nhập
    public async Task<IActionResult> GetAll([FromQuery] GetCompaniesQuery query)
    {
        var result = await mediator.Send(query);
        return Ok(ApiResponse<PagedResult<CompanyDto>>.Ok(result));
    }

    [HttpGet("{id:int}")]
    [AllowAnonymous]
    [ResponseCache(Duration = 30, VaryByQueryKeys = new[] { "id" }, VaryByHeader = "Authorization")] // nội dung khác nhau giữa khách và người đã đăng nhập
    public async Task<IActionResult> GetById(int id)
    {
        var result = await mediator.Send(new GetCompanyByIdQuery(id));
        return Ok(ApiResponse<CompanyDto>.Ok(result));
    }

    [HttpPut("{id:int}")]
    [RequirePermission("company:update")]
    public async Task<IActionResult> Update(int id, [FromBody] UpdateCompanyCommand command)
    {
        if (id != command.Id)
        {
            throw new ValidationException(new Dictionary<string, string[]>
            {
                { "id", new[] { "ID không khớp." } }
            });
        }

        var result = await mediator.Send(command);
        return Ok(ApiResponse<CompanyDto>.Ok(result));
    }

    [HttpPost("{id:int}/follow")]
    [RequirePermission("job:save")]
    public async Task<IActionResult> Follow(int id)
    {
        var result = await mediator.Send(new FollowCompanyCommand(id));
        return Ok(ApiResponse<FollowResultDto>.Ok(result));
    }

    [HttpPost("{id:int}/verify")]
    [RequirePermission("company:update", "user-role:manage")]
    public async Task<IActionResult> Verify(int id, [FromBody] VerifyCompanyRequest request)
    {
        var result = await mediator.Send(new HR.Application.Companies.Commands.VerifyCompany.VerifyCompanyCommand(id, request.Action, request.TaxCode));
        return Ok(ApiResponse<CompanyDto>.Ok(result));
    }

    // --- Đội tuyển dụng của doanh nghiệp (giới hạn số tài khoản theo gói dịch vụ) ---

    [HttpGet("my/team")]
    [RequirePermission("company:update")]
    public async Task<IActionResult> GetMyTeam()
        => Ok(ApiResponse<RecruiterTeamDto>.Ok(await mediator.Send(new GetMyRecruiterTeamQuery())));

    [HttpPost("my/team")]
    [RequirePermission("company:update")]
    public async Task<IActionResult> AddRecruiter([FromBody] AddRecruiterCommand command)
        => Ok(ApiResponse<RecruiterMemberDto>.Ok(await mediator.Send(command)));

    [HttpDelete("my/team/{employerId:int}")]
    [RequirePermission("company:update")]
    public async Task<IActionResult> RemoveRecruiter(int employerId)
        => Ok(ApiResponse<bool>.Ok(await mediator.Send(new RemoveRecruiterCommand(employerId))));
}

public record VerifyCompanyRequest(string Action, string? TaxCode = null);
