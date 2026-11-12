using System.Threading.Tasks;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using HR.Infrastructure.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using HR.Application.Common.Models;
using HR.Application.Auth.Dtos;
using HR.Application.Auth.Commands.RegisterCandidate;
using HR.Application.Auth.Commands.RegisterEmployer;
using HR.Application.Auth.Commands.Login;
using HR.Application.Auth.Commands.RefreshToken;
using HR.Application.Auth.Commands.Logout;

namespace HR.Api.Controllers;

[ApiController]
[Route("api/v1/auth")]
[EnableRateLimiting("AuthLimiter")]
public class AuthController : ControllerBase
{
    private readonly IMediator _mediator;

    public AuthController(IMediator mediator)
    {
        _mediator = mediator;
    }

    [HttpPost("register/candidate")]
    [AllowAnonymous]
    public async Task<IActionResult> RegisterCandidate([FromBody] RegisterCandidateCommand command)
    {
        var result = await _mediator.Send(command);
        return StatusCode(201, ApiResponse<UserDto>.Ok(result));
    }

    [HttpPost("register/employer")]
    [AllowAnonymous]
    public async Task<IActionResult> RegisterEmployer([FromBody] RegisterEmployerCommand command)
    {
        var result = await _mediator.Send(command);
        return StatusCode(201, ApiResponse<UserDto>.Ok(result));
    }

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login([FromBody] LoginCommand command)
    {
        var result = await _mediator.Send(command);
        return Ok(ApiResponse<LoginResultDto>.Ok(result));
    }

    [HttpPost("refresh")]
    [AllowAnonymous]
    public async Task<IActionResult> RefreshToken([FromBody] RefreshTokenCommand command)
    {
        var result = await _mediator.Send(command);
        return Ok(ApiResponse<LoginResultDto>.Ok(result));
    }

    [HttpPost("forgot-password")]
    [AllowAnonymous]
    public async Task<IActionResult> ForgotPassword([FromBody] HR.Application.Auth.Commands.ForgotPassword.ForgotPasswordCommand command)
    {
        var result = await _mediator.Send(command);
        return Ok(ApiResponse<bool>.Ok(result));
    }

    [HttpPost("reset-password")]
    [AllowAnonymous]
    public async Task<IActionResult> ResetPassword([FromBody] HR.Application.Auth.Commands.ResetPasswordWithToken.ResetPasswordWithTokenCommand command)
    {
        var result = await _mediator.Send(command);
        return Ok(ApiResponse<bool>.Ok(result));
    }

    [HttpPost("verify-email")]
    [AllowAnonymous]
    public async Task<IActionResult> VerifyEmail([FromBody] HR.Application.Auth.Commands.VerifyEmail.VerifyEmailCommand command)
    {
        var result = await _mediator.Send(command);
        return Ok(ApiResponse<bool>.Ok(result));
    }

    [HttpPost("resend-verification")]
    [AllowAnonymous]
    public async Task<IActionResult> ResendVerification([FromBody] HR.Application.Auth.Commands.ResendVerificationEmail.ResendVerificationEmailCommand command)
    {
        var result = await _mediator.Send(command);
        return Ok(ApiResponse<bool>.Ok(result));
    }

    [HttpPost("google")]
    [HttpPost("google-login")]
    [AllowAnonymous]
    public async Task<IActionResult> GoogleLogin([FromBody] HR.Application.Auth.Commands.GoogleLogin.GoogleLoginCommand command)
    {
        var result = await _mediator.Send(command);
        return Ok(ApiResponse<LoginResultDto>.Ok(result));
    }

    [HttpPost("logout")]
    [Authorize]
    public async Task<IActionResult> Logout([FromBody] LogoutRequest request)
    {
        await _mediator.Send(new LogoutCommand(request.RefreshToken));
        return Ok(ApiResponse<bool>.Ok(true));
    }

    [HttpGet("menus")]
    [DisableRateLimiting]
    [Authorize]
    public async Task<IActionResult> GetAuthorizedMenus()
    {
        var result = await _mediator.Send(new HR.Application.Auth.Queries.GetAuthorizedMenus.GetAuthorizedMenusQuery());
        return Ok(ApiResponse<System.Collections.Generic.IEnumerable<HR.Application.Auth.Queries.GetAuthorizedMenus.MenuDto>>.Ok(result));
    }

    [HttpGet("me")]
    [DisableRateLimiting]
    [Authorize]
    public async Task<IActionResult> GetMe()
    {
        var result = await _mediator.Send(new HR.Application.Auth.Queries.GetCurrentUserInfo.GetCurrentUserInfoQuery());
        return Ok(ApiResponse<UserInfoDto>.Ok(result));
    }

    // --- Quản lý phiên đăng nhập (trang Quản lý người dùng) ---

    [HttpGet("sessions")]
    [DisableRateLimiting]
    [RequirePermission("user:view")]
    public async Task<IActionResult> GetActiveSessions([FromQuery] string? search, [FromQuery] int? userId,
        [FromServices] HR.Application.Common.Interfaces.ICurrentUserService currentUser)
    {
        var result = await _mediator.Send(new HR.Application.Auth.Sessions.GetActiveSessionsQuery(search, userId, currentUser.SessionId));
        return Ok(result);
    }

    [HttpDelete("sessions/{sessionId}")]
    [DisableRateLimiting]
    [RequirePermission("user:update")]
    public async Task<IActionResult> RevokeSession(string sessionId,
        [FromServices] HR.Application.Common.Interfaces.ICurrentUserService currentUser)
    {
        var result = await _mediator.Send(new HR.Application.Auth.Sessions.RevokeSessionCommand(sessionId, currentUser.UserId));
        return Ok(result);
    }

    [HttpDelete("sessions/user/{userId:int}")]
    [DisableRateLimiting]
    [RequirePermission("user:update")]
    public async Task<IActionResult> RevokeAllUserSessions(int userId, [FromQuery] bool exceptCurrent,
        [FromServices] HR.Application.Common.Interfaces.ICurrentUserService currentUser)
    {
        var result = await _mediator.Send(new HR.Application.Auth.Sessions.RevokeAllUserSessionsCommand(
            userId, currentUser.UserId, exceptCurrent ? currentUser.SessionId : null));
        return Ok(result);
    }
}

public record LogoutRequest(string RefreshToken);
