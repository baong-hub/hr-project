using System;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Auth.Commands.GoogleLogin;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace HR.UnitTests.Authentication;

public class GoogleLoginTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly IJwtService _jwtService;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IGoogleTokenValidator _googleTokenValidator;
    private readonly ILogger<GoogleLoginCommandHandler> _logger = NullLogger<GoogleLoginCommandHandler>.Instance;

    public GoogleLoginTests()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        _context = new ApplicationDbContext(options);
        _jwtService = Substitute.For<IJwtService>();
        _passwordHasher = Substitute.For<IPasswordHasher>();
        _googleTokenValidator = Substitute.For<IGoogleTokenValidator>();
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    [Fact]
    public async Task GoogleLogin_WithoutGoogleToken_ShouldThrowBadRequestException()
    {
        // Arrange
        var handler = new GoogleLoginCommandHandler(_context, _jwtService, _passwordHasher, _logger, Substitute.For<ICurrentUserService>(), _googleTokenValidator);
        var command = new GoogleLoginCommand(
            Email: "attacker@fake.com",
            GoogleToken: null,
            FullName: "Attacker",
            AvatarUrl: null
        );

        // Act
        var act = async () => await handler.Handle(command, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<BadRequestException>()
            .WithMessage("*Google Token là bắt buộc*");
    }

    [Fact]
    public async Task GoogleLogin_WithInvalidGoogleToken_ShouldThrowUnauthorizedException()
    {
        // Arrange
        _googleTokenValidator.ValidateAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<GoogleTokenPayload>(_ => throw new UnauthorizedException("GOOGLE_AUTH_FAILED", "Google Token không hợp lệ hoặc đã hết hạn."));
        var handler = new GoogleLoginCommandHandler(_context, _jwtService, _passwordHasher, _logger, Substitute.For<ICurrentUserService>(), _googleTokenValidator);
        var command = new GoogleLoginCommand(
            Email: "victim@example.com",
            GoogleToken: "invalid_unverified_bogus_token_12345",
            FullName: "Victim",
            AvatarUrl: null
        );

        // Act
        var act = async () => await handler.Handle(command, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<UnauthorizedException>();
    }
}
