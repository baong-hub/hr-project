using System.Collections.Generic;
using System.Threading.Tasks;
using HR.Application.Common.Models;
using HR.Application.Common.Exceptions;
using HR.Application.Applications;
using HR.Application.Applications.Commands.SubmitApplication;
using HR.Application.Applications.Commands.ChangeApplicationStatus;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using HR.Infrastructure.Security;

namespace HR.Api.Controllers;

[ApiController]
[Route("api/v1/applications")]
[Authorize]
public class ApplicationsController(IMediator mediator) : ControllerBase
{
    [HttpGet]
    [RequirePermission("applications:view", "job:apply", "job:manage")]
    public async Task<IActionResult> GetAll([FromQuery] GetApplicationsQuery query)
    {
        var result = await mediator.Send(query);
        return Ok(ApiResponse<List<ApplicationDto>>.Ok(result));
    }

    [HttpGet("{id:int}")]
    [RequirePermission("applications:view", "job:apply", "job:manage")]
    public async Task<IActionResult> GetById(int id)
    {
        var result = await mediator.Send(new GetApplicationByIdQuery(id));
        if (result == null)
        {
            throw new NotFoundException("APPLICATION_NOT_FOUND", "Đơn ứng tuyển không tồn tại.");
        }
        return Ok(ApiResponse<ApplicationDto>.Ok(result));
    }

    [HttpPost]
    [RequirePermission("job:apply")]
    public async Task<IActionResult> Create([FromBody] SubmitApplicationCommand command)
    {
        var result = await mediator.Send(command);
        return CreatedAtAction(nameof(GetById), new { id = result.Data!.Id }, result);
    }

    [HttpPatch("{id:int}/status")]
    [RequirePermission("job:manage")]
    public async Task<IActionResult> UpdateStatus(int id, [FromBody] ChangeApplicationStatusDto dto)
    {
        var result = await mediator.Send(new ChangeApplicationStatusCommand(id, dto.Status));
        return Ok(result);
    }

    // Ứng viên rút hồ sơ của chính mình
    [HttpPost("{id:int}/withdraw")]
    [RequirePermission("job:apply")]
    public async Task<IActionResult> Withdraw(int id, [FromBody] WithdrawApplicationRequest? request)
    {
        var result = await mediator.Send(new HR.Application.Applications.Commands.WithdrawApplication.WithdrawApplicationCommand(id, request?.Reason));
        return Ok(ApiResponse<bool>.Ok(result));
    }

    [HttpPost("{id:int}/evaluate-ai")]
    [RequirePermission("job:manage")]
    public async Task<IActionResult> EvaluateAi(int id)
    {
        var result = await mediator.Send(new HR.Application.Applications.Commands.EvaluateApplicationAi.EvaluateApplicationAiCommand(id));
        return Ok(ApiResponse<ApplicationDto>.Ok(result));
    }
}
public record WithdrawApplicationRequest(string? Reason);
