using FluentAssertions;
using HR.Application.Common.Interfaces;
using HR.Application.Cvs.Commands.UnlockCandidateContact;
using HR.Application.Cvs.Queries.GetCandidateCvs;
using HR.Application.Cvs.Queries.SearchCandidates;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using HR.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using NSubstitute;

namespace HR.UnitTests.Cvs;

/// <summary>
/// Tệp CV có trong DB nhưng không còn trên máy chủ (vd. mất khi dựng lại container trước khi có volume uploads):
/// API phải báo cờ "file mất" để giao diện không mở link 404.
/// </summary>
public class CvFileMissingTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();
    private readonly IStorageService _storage = Substitute.For<IStorageService>();
    private readonly string _webRoot;

    public CvFileMissingTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _webRoot = Path.Combine(Path.GetTempPath(), "hr-cvfile-" + Guid.NewGuid().ToString("N"), "wwwroot");
        Directory.CreateDirectory(Path.Combine(_webRoot, "uploads", "cvs"));
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
        var root = Directory.GetParent(_webRoot)!.FullName;
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }

    private LocalStorageService NewLocalStorage()
    {
        var env = Substitute.For<IWebHostEnvironment>();
        env.WebRootPath.Returns(_webRoot);
        return new LocalStorageService(env);
    }

    private void FileAt(string relative, string content = "%PDF-1.4")
    {
        var full = Path.Combine(_webRoot, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    private void SeedPublicCandidateWithDefaultCv(int id, string? fileUrl)
    {
        _context.Candidates.Add(new Candidate
        {
            Id = id,
            FullName = $"Ứng viên {id}",
            VisibilityStatus = CandidateVisibilityStatus.PUBLIC,
            User = new User { Id = id, Username = $"u{id}", Email = $"u{id}@test.com" }
        });
        _context.CandidateCvs.Add(new CandidateCv { Id = id * 10, CandidateId = id, CvTitle = "CV chính", FileUrl = fileUrl, IsDefault = true });
        _context.SaveChanges();
    }

    // ===== LocalStorageService.FileExists =====

    [Fact]
    public void FileExists_TepConTrenMayChu_TraVeTrue()
    {
        FileAt("uploads/cvs/abc.pdf");

        NewLocalStorage().FileExists("/uploads/cvs/abc.pdf").Should().BeTrue();
    }

    [Fact]
    public void FileExists_TepDaMat_TraVeFalse()
    {
        NewLocalStorage().FileExists("/uploads/cvs/bdafb729-d780-4715-a15d-e31f6b662bf8_cv.pdf").Should().BeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void FileExists_DuongDanRong_TraVeFalse(string? url)
    {
        NewLocalStorage().FileExists(url).Should().BeFalse();
    }

    [Theory]
    [InlineData("https://cdn.example.com/cv.pdf")]
    [InlineData("http://cdn.example.com/cv.pdf")]
    public void FileExists_UrlNgoai_KhongKiemDuocNenCoiLaCon(string url)
    {
        NewLocalStorage().FileExists(url).Should().BeTrue();
    }

    [Fact]
    public void FileExists_DuongDanThoatRaNgoaiWwwroot_TraVeFalse()
    {
        // Tệp có thật nhưng nằm ngoài wwwroot: không được coi là tệp upload hợp lệ
        var outside = Path.Combine(Directory.GetParent(_webRoot)!.FullName, "secret.txt");
        File.WriteAllText(outside, "x");

        NewLocalStorage().FileExists("/../secret.txt").Should().BeFalse();
        NewLocalStorage().FileExists("/uploads/../../secret.txt").Should().BeFalse();
    }

    [Fact]
    public void IsFileMissing_ChiDungKhiCoDuongDanMaTepKhongCon()
    {
        var storage = NewLocalStorage();
        FileAt("uploads/cvs/con.pdf");

        storage.IsFileMissing("/uploads/cvs/con.pdf").Should().BeFalse();
        storage.IsFileMissing("/uploads/cvs/mat.pdf").Should().BeTrue();
        storage.IsFileMissing(null).Should().BeFalse(); // chưa có CV: không phải "mất tệp"
        storage.IsFileMissing("").Should().BeFalse();
    }

    // ===== SearchCandidates (trang săn ứng viên) =====

    [Fact]
    public async Task SearchCandidates_CvMacDinhMatTep_BaoDefaultCvFileMissing()
    {
        SeedPublicCandidateWithDefaultCv(1, "/uploads/cvs/mat.pdf");
        _storage.FileExists("/uploads/cvs/mat.pdf").Returns(false);
        _currentUser.IsAdmin.Returns(true);

        var result = await new SearchCandidatesHandler(_context, _currentUser, _storage)
            .Handle(new SearchCandidatesQuery(), CancellationToken.None);

        var item = result.Items.Single();
        item.DefaultCvUrl.Should().Be("/uploads/cvs/mat.pdf");
        item.DefaultCvFileMissing.Should().BeTrue();
    }

    [Fact]
    public async Task SearchCandidates_CvMacDinhConTep_KhongBaoMat()
    {
        SeedPublicCandidateWithDefaultCv(1, "/uploads/cvs/con.pdf");
        _storage.FileExists("/uploads/cvs/con.pdf").Returns(true);
        _currentUser.IsAdmin.Returns(true);

        var result = await new SearchCandidatesHandler(_context, _currentUser, _storage)
            .Handle(new SearchCandidatesQuery(), CancellationToken.None);

        result.Items.Single().DefaultCvFileMissing.Should().BeFalse();
    }

    [Fact]
    public async Task SearchCandidates_ChuaMoKhoa_KhongLoDuongDanVaKhongKiemTep()
    {
        SeedPublicCandidateWithDefaultCv(1, "/uploads/cvs/mat.pdf");
        _currentUser.IsAdmin.Returns(false);
        _currentUser.UserId.Returns(999); // không phải NTD của công ty nào

        var result = await new SearchCandidatesHandler(_context, _currentUser, _storage)
            .Handle(new SearchCandidatesQuery(), CancellationToken.None);

        var item = result.Items.Single();
        item.DefaultCvUrl.Should().BeNull();
        item.DefaultCvFileMissing.Should().BeFalse();
        _storage.DidNotReceive().FileExists(Arg.Any<string?>());
    }

    // ===== UnlockCandidateContact (mở khoá xem CV) =====

    [Fact]
    public async Task UnlockContact_CvMacDinhMatTep_BaoDefaultCvFileMissing()
    {
        SeedPublicCandidateWithDefaultCv(1, "/uploads/cvs/mat.pdf");
        _storage.FileExists("/uploads/cvs/mat.pdf").Returns(false);
        _currentUser.IsAdmin.Returns(true);

        var result = await new UnlockCandidateContactCommandHandler(_context, _currentUser, _storage)
            .Handle(new UnlockCandidateContactCommand(1), CancellationToken.None);

        result.DefaultCvUrl.Should().Be("/uploads/cvs/mat.pdf");
        result.DefaultCvFileMissing.Should().BeTrue();
    }

    // ===== GetCandidateCvs (ứng viên xem danh sách CV của mình) =====

    [Fact]
    public async Task GetCandidateCvs_DanhDauDungCvMatTep()
    {
        _context.Candidates.Add(new Candidate { Id = 1, FullName = "A" });
        _context.CandidateCvs.AddRange(
            new CandidateCv { Id = 11, CandidateId = 1, CvTitle = "Còn tệp", FileUrl = "/uploads/cvs/con.pdf", IsDefault = true },
            new CandidateCv { Id = 12, CandidateId = 1, CvTitle = "Mất tệp", FileUrl = "/uploads/cvs/mat.pdf" },
            new CandidateCv { Id = 13, CandidateId = 1, CvTitle = "Chưa có tệp", FileUrl = null });
        await _context.SaveChangesAsync();
        _storage.FileExists("/uploads/cvs/con.pdf").Returns(true);
        _storage.FileExists("/uploads/cvs/mat.pdf").Returns(false);
        _currentUser.UserId.Returns(1);

        var result = await new GetCandidateCvsHandler(_context, _currentUser, _storage)
            .Handle(new GetCandidateCvsQuery(), CancellationToken.None);

        result.Single(c => c.Id == 11).FileMissing.Should().BeFalse();
        result.Single(c => c.Id == 12).FileMissing.Should().BeTrue();
        result.Single(c => c.Id == 13).FileMissing.Should().BeFalse();
    }
}
