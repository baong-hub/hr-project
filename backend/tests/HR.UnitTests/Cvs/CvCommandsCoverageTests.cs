using System.Text;
using FluentAssertions;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Application.Cvs.Commands.DeleteCv;
using HR.Application.Cvs.Commands.InviteCandidateToJob;
using HR.Application.Cvs.Commands.SetDefaultCv;
using HR.Application.Cvs.Commands.UpdateProfile;
using HR.Application.Cvs.Commands.UploadCv;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using ApplicationEntity = HR.Domain.Entities.Application;

namespace HR.UnitTests.Cvs;

public class CvCommandsCoverageTests : IDisposable
{
    private const int CandidateA = 1;
    private const int CandidateB = 2;

    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();
    private readonly List<string> _createdFiles = [];

    public CvCommandsCoverageTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    }

    public void Dispose()
    {
        // UploadCvHandler ghi file vào <thư mục hiện tại>/wwwroot/uploads/cvs: dọn các file do test tạo ra
        foreach (var file in _createdFiles.Where(File.Exists)) File.Delete(file);
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private void LoginAs(int userId, bool isAdmin = false, string? username = null)
    {
        _currentUser.UserId.Returns(userId);
        _currentUser.IsAdmin.Returns(isAdmin);
        _currentUser.Username.Returns(username);
    }

    // Ứng viên A có CV 11 (mặc định), 12; ứng viên B có CV 21 (mặc định)
    private async Task SeedCvsAsync()
    {
        _context.Users.AddRange(
            new User { Id = CandidateA, Username = "a", Email = "a@test.com" },
            new User { Id = CandidateB, Username = "b", Email = "b@test.com" });
        _context.Candidates.AddRange(
            new Candidate { Id = CandidateA, FullName = "A" },
            new Candidate { Id = CandidateB, FullName = "B" });
        _context.CandidateCvs.AddRange(
            new CandidateCv { Id = 11, CandidateId = CandidateA, CvTitle = "A1", IsDefault = true },
            new CandidateCv { Id = 12, CandidateId = CandidateA, CvTitle = "A2" },
            new CandidateCv { Id = 21, CandidateId = CandidateB, CvTitle = "B1", IsDefault = true });
        await _context.SaveChangesAsync();
    }

    // ===== DeleteCv =====

    private DeleteCvHandler DeleteHandler => new(_context, _currentUser);

    [Fact]
    public async Task DeleteCv_ChuaDangNhap_NemForbidden()
    {
        LoginAs(0);

        var act = () => DeleteHandler.Handle(new DeleteCvCommand(11), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("UNAUTHORIZED");
    }

    [Fact]
    public async Task DeleteCv_CvKhongTonTai_NemNotFound()
    {
        await SeedCvsAsync();
        LoginAs(CandidateA);

        var act = () => DeleteHandler.Handle(new DeleteCvCommand(999), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("CV_NOT_FOUND");
    }

    [Fact]
    public async Task DeleteCv_CvCuaUngVienKhac_NemForbiddenVaKhongXoa()
    {
        await SeedCvsAsync();
        LoginAs(CandidateA);

        var act = () => DeleteHandler.Handle(new DeleteCvCommand(21), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("CV_FORBIDDEN_DELETE");
        (await _context.CandidateCvs.AnyAsync(c => c.Id == 21)).Should().BeTrue();
    }

    [Fact]
    public async Task DeleteCv_ChuSoHuu_XoaMemCv()
    {
        await SeedCvsAsync();
        LoginAs(CandidateA);

        var result = await DeleteHandler.Handle(new DeleteCvCommand(12), CancellationToken.None);

        result.Should().BeTrue();
        (await _context.CandidateCvs.AnyAsync(c => c.Id == 12)).Should().BeFalse();
        var deleted = await _context.CandidateCvs.IgnoreQueryFilters().SingleAsync(c => c.Id == 12);
        deleted.DeletedAt.Should().NotBeNull();
        deleted.DeletedBy.Should().Be(CandidateA);
        (await _context.CandidateCvs.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task DeleteCv_Admin_XoaDuocCvCuaUngVienBatKy()
    {
        await SeedCvsAsync();
        LoginAs(99, isAdmin: true);

        var result = await DeleteHandler.Handle(new DeleteCvCommand(21), CancellationToken.None);

        result.Should().BeTrue();
        (await _context.CandidateCvs.IgnoreQueryFilters().SingleAsync(c => c.Id == 21)).DeletedBy.Should().Be(99);
    }

    [Theory]
    [InlineData(ApplicationStatus.APPLIED)]
    [InlineData(ApplicationStatus.INTERVIEW)]
    public async Task DeleteCv_DangDungChoHoSoDangXuLy_NemBadRequest(ApplicationStatus status)
    {
        await SeedCvsAsync();
        _context.Applications.Add(new ApplicationEntity { Id = 1, JobId = 1, CandidateId = CandidateA, CandidateCvId = 12, Status = status });
        await _context.SaveChangesAsync();
        LoginAs(CandidateA);

        var act = () => DeleteHandler.Handle(new DeleteCvCommand(12), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("CV_IN_USE");
        (await _context.CandidateCvs.AnyAsync(c => c.Id == 12)).Should().BeTrue();
    }

    [Theory]
    [InlineData(ApplicationStatus.HIRED)]
    [InlineData(ApplicationStatus.REJECTED)]
    [InlineData(ApplicationStatus.WITHDRAWN)]
    public async Task DeleteCv_HoSoDaKetThuc_VanXoaDuoc(ApplicationStatus status)
    {
        await SeedCvsAsync();
        _context.Applications.Add(new ApplicationEntity { Id = 1, JobId = 1, CandidateId = CandidateA, CandidateCvId = 12, Status = status });
        await _context.SaveChangesAsync();
        LoginAs(CandidateA);

        var result = await DeleteHandler.Handle(new DeleteCvCommand(12), CancellationToken.None);

        result.Should().BeTrue();
    }

    // ===== SetDefaultCv =====

    private SetDefaultCvHandler SetDefaultHandler => new(_context, _currentUser);

    [Fact]
    public async Task SetDefaultCv_ChuaDangNhap_NemForbidden()
    {
        LoginAs(0);

        var act = () => SetDefaultHandler.Handle(new SetDefaultCvCommand(11), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("UNAUTHORIZED");
    }

    [Fact]
    public async Task SetDefaultCv_CvKhongTonTai_NemNotFound()
    {
        await SeedCvsAsync();
        LoginAs(CandidateA);

        var act = () => SetDefaultHandler.Handle(new SetDefaultCvCommand(999), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task SetDefaultCv_CvCuaUngVienKhac_NemForbiddenVaKhongDoiMacDinh()
    {
        await SeedCvsAsync();
        LoginAs(CandidateA);

        var act = () => SetDefaultHandler.Handle(new SetDefaultCvCommand(21), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("CV_FORBIDDEN_UPDATE");
        (await _context.CandidateCvs.FindAsync(11))!.IsDefault.Should().BeTrue();
    }

    [Fact]
    public async Task SetDefaultCv_ChuSoHuu_ChiMotCvMacDinhVaKhongAnhHuongUngVienKhac()
    {
        await SeedCvsAsync();
        LoginAs(CandidateA);

        var result = await SetDefaultHandler.Handle(new SetDefaultCvCommand(12), CancellationToken.None);

        result.Should().BeTrue();
        var cvs = await _context.CandidateCvs.OrderBy(c => c.Id).ToListAsync();
        cvs.Select(c => (c.Id, c.IsDefault)).Should().Equal((11, false), (12, true), (21, true));
    }

    // ===== UpdateProfile =====

    private UpdateProfileHandler UpdateProfileHandler => new(_context, _currentUser);

    [Fact]
    public async Task UpdateProfile_ChuaDangNhap_NemForbidden()
    {
        LoginAs(0);

        var act = () => UpdateProfileHandler.Handle(new UpdateProfileCommand(null, null, "PUBLIC"), CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenException>();
    }

    [Theory]
    [InlineData("nguyenvana", "nguyenvana")]
    [InlineData(null, "Ứng viên mới")]
    public async Task UpdateProfile_ChuaCoHoSo_TaoUngVienMoiVoiKyNang(string? username, string expectedName)
    {
        // Kỹ năng "Java" đã có (so khớp không phân biệt hoa thường), "Docker" chưa có -> tạo mới
        _context.Skills.Add(new Skill { Id = 5, SkillName = "Java", Category = "Backend" });
        await _context.SaveChangesAsync();
        LoginAs(7, username: username);

        var result = await UpdateProfileHandler.Handle(new UpdateProfileCommand(" java , Docker,, ", "3 năm .NET", "PUBLIC"), CancellationToken.None);

        result.Should().BeTrue();
        var candidate = await _context.Candidates.SingleAsync();
        candidate.Id.Should().Be(7);
        candidate.FullName.Should().Be(expectedName);
        candidate.Objective.Should().Be("3 năm .NET");
        candidate.VisibilityStatus.Should().Be(CandidateVisibilityStatus.PUBLIC);

        var docker = await _context.Skills.SingleAsync(s => s.SkillName == "Docker");
        docker.Category.Should().Be("General");
        (await _context.Skills.CountAsync()).Should().Be(2);
        (await _context.CandidateSkills.Where(cs => cs.CandidateId == 7).Select(cs => cs.SkillId).ToListAsync())
            .Should().BeEquivalentTo([5, docker.Id]);
    }

    [Fact]
    public async Task UpdateProfile_DaCoHoSo_ThayTheKyNangVaKhongDungHoSoNguoiKhac()
    {
        await SeedCvsAsync();
        _context.Skills.AddRange(
            new Skill { Id = 5, SkillName = "Java", Category = "Backend" },
            new Skill { Id = 6, SkillName = "PHP", Category = "Backend" });
        _context.CandidateSkills.AddRange(
            new CandidateSkill { CandidateId = CandidateA, SkillId = 5 },
            new CandidateSkill { CandidateId = CandidateA, SkillId = 6 },
            new CandidateSkill { CandidateId = CandidateB, SkillId = 6 });
        await _context.SaveChangesAsync();
        LoginAs(CandidateA);

        // Giữ Java, bỏ PHP
        await UpdateProfileHandler.Handle(new UpdateProfileCommand("Java", "Tóm tắt", "PRIVATE"), CancellationToken.None);

        (await _context.Candidates.CountAsync()).Should().Be(2);
        var a = await _context.Candidates.FindAsync(CandidateA);
        a!.Objective.Should().Be("Tóm tắt");
        a.VisibilityStatus.Should().Be(CandidateVisibilityStatus.PRIVATE);
        (await _context.CandidateSkills.Where(cs => cs.CandidateId == CandidateA).Select(cs => cs.SkillId).ToListAsync())
            .Should().Equal(5);
        (await _context.CandidateSkills.AnyAsync(cs => cs.CandidateId == CandidateB && cs.SkillId == 6)).Should().BeTrue();
    }

    // CV-UT-047 [BUG-CV-01]
    [Fact]
    public async Task UpdateProfile_KyNangTrungTenKhacHoaThuong_KhuTrungKhongLoi()
    {
        await SeedCvsAsync();
        _context.Skills.Add(new Skill { Id = 5, SkillName = "Java", Category = "Backend" });
        await _context.SaveChangesAsync();
        LoginAs(CandidateA);

        var act = () => UpdateProfileHandler.Handle(new UpdateProfileCommand("Java, java", null, "PUBLIC"), CancellationToken.None);

        await act.Should().NotThrowAsync();
        (await _context.CandidateSkills.Where(cs => cs.CandidateId == CandidateA).Select(cs => cs.SkillId).ToListAsync())
            .Should().Equal(5);
    }

    // CV-UT-048 [BUG-CV-01]
    [Fact]
    public async Task UpdateProfile_KyNangMoiLapLai_TaoMotSkillVaMotLienKet()
    {
        await SeedCvsAsync();
        LoginAs(CandidateA);

        var act = () => UpdateProfileHandler.Handle(new UpdateProfileCommand("Docker, DOCKER, docker", null, "PUBLIC"), CancellationToken.None);

        await act.Should().NotThrowAsync();
        var docker = await _context.Skills.SingleAsync();
        docker.SkillName.Should().Be("Docker", "giữ cách viết của lần xuất hiện đầu");
        (await _context.CandidateSkills.Where(cs => cs.CandidateId == CandidateA).Select(cs => cs.SkillId).ToListAsync())
            .Should().Equal(docker.Id);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public async Task UpdateProfile_KhongCoKyNang_XoaHetKyNangCu(string? skills)
    {
        await SeedCvsAsync();
        _context.Skills.Add(new Skill { Id = 5, SkillName = "Java", Category = "Backend" });
        _context.CandidateSkills.Add(new CandidateSkill { CandidateId = CandidateA, SkillId = 5 });
        await _context.SaveChangesAsync();
        LoginAs(CandidateA);

        await UpdateProfileHandler.Handle(new UpdateProfileCommand(skills, null, "PUBLIC"), CancellationToken.None);

        (await _context.CandidateSkills.AnyAsync(cs => cs.CandidateId == CandidateA)).Should().BeFalse();
        (await _context.Skills.CountAsync()).Should().Be(1); // không xóa danh mục kỹ năng
    }

    [Fact]
    public void UpdateProfileValidator_DuLieuHopLe_KhongCoLoi()
    {
        new UpdateProfileValidator().Validate(new UpdateProfileCommand("C#", "Tóm tắt", "PRIVATE")).IsValid.Should().BeTrue();
        new UpdateProfileValidator().Validate(new UpdateProfileCommand(null, null, "PUBLIC")).IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("", "VisibilityStatus")]
    [InlineData("public", "VisibilityStatus")]
    [InlineData("HIDDEN", "VisibilityStatus")]
    public void UpdateProfileValidator_TrangThaiKhongHopLe_BaoLoi(string status, string field)
    {
        var result = new UpdateProfileValidator().Validate(new UpdateProfileCommand(null, null, status));

        result.Errors.Should().Contain(e => e.PropertyName == field);
    }

    [Fact]
    public void UpdateProfileValidator_VuotDoDai_BaoLoi()
    {
        var result = new UpdateProfileValidator().Validate(
            new UpdateProfileCommand(new string('a', 501), new string('b', 4001), "PUBLIC"));

        result.Errors.Select(e => e.ErrorMessage).Should().BeEquivalentTo(
            ["Kỹ năng không được vượt quá 500 ký tự.", "Tóm tắt kinh nghiệm không được vượt quá 4000 ký tự."]);
    }

    // ===== UploadCv =====

    private static MemoryStream PdfStream(string text = "%PDF-1.4 nội dung") => new(Encoding.UTF8.GetBytes(text));

    private async Task<HR.Application.Cvs.Dtos.CandidateCvDto> UploadAsync(UploadCvCommand command)
    {
        var dto = await new UploadCvHandler(_context, _currentUser).Handle(command, CancellationToken.None);
        _createdFiles.Add(Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads", "cvs", Path.GetFileName(dto.FileUrl!)));
        return dto;
    }

    [Fact]
    public async Task UploadCv_ChuaDangNhap_NemForbidden()
    {
        LoginAs(0);
        var stream = PdfStream();

        var act = () => new UploadCvHandler(_context, _currentUser)
            .Handle(new UploadCvCommand("CV", stream, "cv.pdf", "application/pdf", stream.Length), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("UNAUTHORIZED");
    }

    [Fact]
    public async Task UploadCv_UngVienMoiKhongCoUsername_TaoHoSoTenMacDinhVaLuuNoiDungFile()
    {
        LoginAs(8, username: null);
        var stream = PdfStream("%PDF-1.7 abc");
        var command = new UploadCvCommand("CV đầu tiên", stream, "cv.pdf", "application/pdf", stream.Length);
        command.ContentType.Should().Be("application/pdf");

        var dto = await UploadAsync(command);

        (await _context.Candidates.SingleAsync()).Should().BeEquivalentTo(new { Id = 8, FullName = "Ứng viên" });
        dto.CandidateId.Should().Be(8);
        dto.IsDefault.Should().BeTrue();
        dto.CvType.Should().Be("UPLOAD");
        dto.FileSizeBytes.Should().Be(stream.Length);
        dto.FileUrl.Should().MatchRegex("^/uploads/cvs/[0-9a-f]{32}\\.pdf$");
        (await File.ReadAllTextAsync(_createdFiles[0])).Should().Be("%PDF-1.7 abc");
    }

    [Fact]
    public async Task UploadCv_UngVienMoiCoUsername_DungUsernameLamHoTen()
    {
        LoginAs(9, username: "tranb");
        var stream = PdfStream();

        await UploadAsync(new UploadCvCommand("CV", stream, "cv.pdf", "application/pdf", stream.Length));

        (await _context.Candidates.SingleAsync()).FullName.Should().Be("tranb");
    }

    [Theory]
    [InlineData("CV thường", CvType.BUILDER, "BUILDER")]
    [InlineData("CV từ cv builder", CvType.UPLOAD, "BUILDER")]
    [InlineData("CV thường", CvType.UPLOAD, "UPLOAD")]
    public async Task UploadCv_XacDinhLoaiCv_TheoKieuHoacTieuDe(string title, CvType type, string expected)
    {
        await SeedCvsAsync();
        LoginAs(CandidateA);
        var stream = PdfStream();

        var dto = await UploadAsync(new UploadCvCommand(title, stream, "cv.pdf", "application/pdf", stream.Length, type));

        dto.CvType.Should().Be(expected);
        dto.IsDefault.Should().BeFalse(); // đã có CV -> không tự đặt mặc định
        (await _context.CandidateCvs.FindAsync(dto.Id))!.CvType.ToString().Should().Be(expected);
    }

    // ===== InviteCandidateToJob (các nhánh còn thiếu) =====

    private readonly IEmailService _emailService = Substitute.For<IEmailService>();
    private readonly INotificationSender _notificationSender = Substitute.For<INotificationSender>();

    private InviteCandidateToJobCommandHandler InviteHandler => new(_context, _currentUser, _emailService, _notificationSender);

    // Công ty 1 (NTD user 100) đăng tin 10; công ty 2 (NTD user 200); ứng viên 3 công khai
    private async Task SeedInviteAsync(string candidateFullName = "Nguyễn Văn Dev", string? userFullName = "Dev User", string email = "dev@test.com")
    {
        _context.Companies.AddRange(
            new Company { Id = 1, Code = "C1", Name = "Tech Corp", Industry = "IT", SizeRange = "1", Address = "HN", AddressList = "HN" },
            new Company { Id = 2, Code = "C2", Name = "Other Corp", Industry = "IT", SizeRange = "1", Address = "HN", AddressList = "HN" });
        _context.Users.AddRange(
            new User { Id = 100, Username = "emp1", Email = "emp1@test.com", FullName = "HR Một" },
            new User { Id = 200, Username = "emp2", Email = "emp2@test.com", FullName = "HR Hai" },
            new User { Id = 3, Username = "dev", Email = email, FullName = userFullName });
        _context.Employers.AddRange(
            new Employer { Id = 50, UserId = 100, CompanyId = 1 },
            new Employer { Id = 60, UserId = 200, CompanyId = 2 });
        _context.Jobs.Add(new Job { Id = 10, Title = "Senior .NET", CompanyId = 1, EmployerId = 50 });
        _context.Candidates.Add(new Candidate { Id = 3, FullName = candidateFullName, VisibilityStatus = CandidateVisibilityStatus.PUBLIC });
        await _context.SaveChangesAsync();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task InviteCandidate_ChuaDangNhap_NemUnauthorized(int userId)
    {
        LoginAs(userId);

        var act = () => InviteHandler.Handle(new InviteCandidateToJobCommand(3, 10), CancellationToken.None);

        await act.Should().ThrowAsync<UnauthorizedAccessException>();
    }

    [Fact]
    public async Task InviteCandidate_NtdCongTyKhacMoiVaoTin_NemNotFoundVaKhongGuiGi()
    {
        await SeedInviteAsync();
        LoginAs(200);

        var act = () => InviteHandler.Handle(new InviteCandidateToJobCommand(3, 10, "Mời"), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("JOB_NOT_FOUND");
        await _notificationSender.DidNotReceiveWithAnyArgs().SendNotificationAsync(default, default!, default!, default, default, default);
        (await _context.Conversations.AnyAsync()).Should().BeFalse();
        (await _context.ChatMessages.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task InviteCandidate_DaCoHoiThoai_TaiSuDungVaTangSoChuaDoc()
    {
        await SeedInviteAsync();
        _context.Conversations.Add(new Conversation
        {
            Id = 5, CandidateUserId = 3, EmployerUserId = 100, CandidateUnreadCount = 2, LastMessageContent = "cũ",
            LastMessageAt = DateTime.Now.AddDays(-1)
        });
        await _context.SaveChangesAsync();
        LoginAs(100);

        var result = await InviteHandler.Handle(new InviteCandidateToJobCommand(3, 10, "  Mời bạn ứng tuyển  "), CancellationToken.None);

        result.Should().BeTrue();
        var convo = await _context.Conversations.SingleAsync();
        convo.Id.Should().Be(5);
        convo.JobId.Should().Be(10);
        convo.CandidateUnreadCount.Should().Be(3);
        convo.LastMessageContent.Should().Be("Mời bạn ứng tuyển");
        convo.LastSenderId.Should().Be(100);
        var msg = await _context.ChatMessages.SingleAsync();
        msg.ConversationId.Should().Be(5);
        msg.Content.Should().Contain("[Lời mời ứng tuyển vị trí: Senior .NET]").And.Contain("/jobs/10");
    }

    [Fact]
    public async Task InviteCandidate_AdminKhongCoTaiKhoanUser_DungTenMacDinhVaLoiMoiMacDinh()
    {
        // Ứng viên không có họ tên trong hồ sơ -> dùng họ tên tài khoản; người gửi không có user -> "Nhà tuyển dụng"
        await SeedInviteAsync(candidateFullName: " ", userFullName: "Dev User");
        var emailSent = new TaskCompletionSource();
        _emailService.SendJobInvitationEmailAsync(default!, default!, default!, default!, default!, default, default!, default)
            .ReturnsForAnyArgs(_ => { emailSent.TrySetResult(); return true; });
        LoginAs(999, isAdmin: true);

        var result = await InviteHandler.Handle(new InviteCandidateToJobCommand(3, 10), CancellationToken.None);

        result.Should().BeTrue();
        await emailSent.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await _emailService.Received(1).SendJobInvitationEmailAsync(
            "dev@test.com", "Dev User", "Senior .NET", "Tech Corp", "Nhà tuyển dụng",
            Arg.Is<string?>(m => m!.StartsWith("Chào bạn Dev User, chúng tôi từ Tech Corp")),
            "http://localhost:5175/jobs/10", Arg.Any<CancellationToken>());
        (await _context.ChatMessages.SingleAsync()).SenderId.Should().Be(999);
    }

    [Fact]
    public async Task InviteCandidate_KhongCoHoTenNaoVaKhongCoEmail_DungTenUngVienMacDinhVaKhongGuiEmail()
    {
        await SeedInviteAsync(candidateFullName: "", userFullName: null, email: "");
        LoginAs(100);

        await InviteHandler.Handle(new InviteCandidateToJobCommand(3, 10), CancellationToken.None);

        (await _context.Conversations.SingleAsync()).LastMessageContent.Should().StartWith("Chào bạn Ứng viên,");
        await _emailService.DidNotReceiveWithAnyArgs()
            .SendJobInvitationEmailAsync(default!, default!, default!, default!, default!, default, default!, default);
    }

    [Fact]
    public async Task InviteCandidate_GuiEmailLoi_KhongLamHongLoiMoi()
    {
        // Email chạy nền: lỗi SMTP bị nuốt, lời mời vẫn thành công
        await SeedInviteAsync();
        var emailCalled = new TaskCompletionSource();
        _emailService.SendJobInvitationEmailAsync(default!, default!, default!, default!, default!, default, default!, default)
            .ReturnsForAnyArgs<Task<bool>>(_ => { emailCalled.TrySetResult(); throw new InvalidOperationException("SMTP down"); });
        LoginAs(100);

        var result = await InviteHandler.Handle(new InviteCandidateToJobCommand(3, 10, "Mời"), CancellationToken.None);

        result.Should().BeTrue();
        await emailCalled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(50); // cho khối catch của tác vụ nền chạy xong
        (await _context.ChatMessages.CountAsync()).Should().Be(1);
    }

    // ===== Bổ sung các ca còn thiếu trong test plan =====

    // CV-UT-005
    [Fact]
    public async Task UploadCv_DungBang5MB_ChapNhan()
    {
        LoginAs(CandidateA);
        var stream = PdfStream();

        var dto = await UploadAsync(new UploadCvCommand("CV 5MB", stream, "cv.pdf", "application/pdf", 5 * 1024 * 1024));

        dto.FileSizeBytes.Should().Be(5 * 1024 * 1024);
        (await _context.CandidateCvs.CountAsync(c => c.CandidateId == CandidateA)).Should().Be(1);
    }

    // CV-UT-007
    [Fact]
    public async Task UploadCv_CvDaXoaMem_KhongTinhVaoGioiHan()
    {
        _context.Candidates.Add(new Candidate { Id = CandidateA, FullName = "A" });
        for (var i = 1; i <= 5; i++)
        {
            _context.CandidateCvs.Add(new CandidateCv
            {
                Id = 30 + i, CandidateId = CandidateA, CvTitle = $"CV {i}", IsDefault = i == 1,
                DeletedAt = i == 5 ? DateTime.Now.AddDays(-1) : null
            });
        }
        await _context.SaveChangesAsync();
        LoginAs(CandidateA);
        var stream = PdfStream();

        var dto = await UploadAsync(new UploadCvCommand("CV mới", stream, "cv.pdf", "application/pdf", stream.Length));

        dto.Id.Should().BeGreaterThan(0);
        (await _context.CandidateCvs.CountAsync(c => c.CandidateId == CandidateA)).Should().Be(5); // 4 còn hiệu lực + 1 mới
    }

    // CV-UT-010
    [Fact]
    public async Task UploadCv_CvThuHai_KhongDatMacDinh()
    {
        _context.Candidates.Add(new Candidate { Id = CandidateA, FullName = "A" });
        _context.CandidateCvs.Add(new CandidateCv { Id = 41, CandidateId = CandidateA, CvTitle = "CV đầu", IsDefault = true });
        await _context.SaveChangesAsync();
        LoginAs(CandidateA);
        var stream = PdfStream();

        var dto = await UploadAsync(new UploadCvCommand("CV thứ hai", stream, "cv.pdf", "application/pdf", stream.Length));

        dto.IsDefault.Should().BeFalse();
        (await _context.CandidateCvs.FindAsync(41))!.IsDefault.Should().BeTrue();
    }

    // CV-UT-015
    [Fact]
    public async Task UploadCv_TenFileGocChuaDuongDan_LuuTenNgauNhien()
    {
        LoginAs(CandidateA);
        var uploads = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads", "cvs");
        var outside = Path.GetFullPath(Path.Combine(uploads, "../../evil.pdf"));
        var outsideExisted = File.Exists(outside);
        var stream = PdfStream();

        var dto = await UploadAsync(new UploadCvCommand("CV", stream, "../../evil.pdf", "application/pdf", stream.Length));

        dto.FileUrl.Should().MatchRegex("^/uploads/cvs/[0-9a-f]{32}\\.pdf$");
        File.Exists(Path.Combine(uploads, Path.GetFileName(dto.FileUrl!))).Should().BeTrue();
        if (!outsideExisted) File.Exists(outside).Should().BeFalse();
    }

    // CV-UT-037
    [Fact]
    public async Task DeleteCv_CvDaXoaMem_NemNotFound()
    {
        await SeedCvsAsync();
        (await _context.CandidateCvs.FindAsync(12))!.DeletedAt = DateTime.Now.AddDays(-1);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        LoginAs(CandidateA);

        var act = () => DeleteHandler.Handle(new DeleteCvCommand(12), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("CV_NOT_FOUND");
    }

    // CV-UT-042
    [Fact]
    public async Task SetDefaultCv_Admin_NemForbidden()
    {
        await SeedCvsAsync();
        LoginAs(999, isAdmin: true);

        var act = () => SetDefaultHandler.Handle(new SetDefaultCvCommand(12), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("CV_FORBIDDEN_UPDATE");
        (await _context.CandidateCvs.FindAsync(11))!.IsDefault.Should().BeTrue();
    }

    // CV-UT-052
    [Fact]
    public void UpdateProfileValidator_DungGioiHan_HopLe()
    {
        var result = new UpdateProfileValidator().Validate(
            new UpdateProfileCommand(new string('s', 500), new string('e', 4000), "PUBLIC"));

        result.IsValid.Should().BeTrue();
    }
}
