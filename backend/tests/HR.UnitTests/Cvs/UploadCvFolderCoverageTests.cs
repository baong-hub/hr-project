using System.Text;
using FluentAssertions;
using HR.Application.Common.Interfaces;
using HR.Application.Cvs.Commands.UploadCv;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;

namespace HR.UnitTests.Cvs;

// Test xóa thư mục upload dùng chung nên chạy tuần tự, sau khi các test song song khác đã xong
[CollectionDefinition(nameof(UploadCvFolderCollection), DisableParallelization = true)]
public class UploadCvFolderCollection;

[Collection(nameof(UploadCvFolderCollection))]
public class UploadCvFolderCoverageTests : IDisposable
{
    private readonly ApplicationDbContext _context = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private readonly string _uploadsFolder = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads", "cvs");

    public void Dispose()
    {
        // Dọn file do các test upload để lại trong thư mục output của test
        if (IsTestOutputFolder() && Directory.Exists(_uploadsFolder)) Directory.Delete(_uploadsFolder, recursive: true);
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    // Chỉ xóa khi thư mục hiện tại đúng là thư mục output của project test (tránh xóa nhầm wwwroot thật của API)
    private static bool IsTestOutputFolder() =>
        File.Exists(Path.Combine(Directory.GetCurrentDirectory(), "HR.UnitTests.dll"));

    [Fact]
    public async Task UploadCv_ThuMucUploadChuaTonTai_TuTaoThuMucVaLuuFile()
    {
        IsTestOutputFolder().Should().BeTrue();
        if (Directory.Exists(_uploadsFolder)) Directory.Delete(_uploadsFolder, recursive: true);
        var currentUser = Substitute.For<ICurrentUserService>();
        currentUser.UserId.Returns(5);
        var stream = new MemoryStream(Encoding.UTF8.GetBytes("%PDF-1.4 thư mục mới"));

        var dto = await new UploadCvHandler(_context, currentUser)
            .Handle(new UploadCvCommand("CV", stream, "cv.pdf", "application/pdf", stream.Length), CancellationToken.None);

        Directory.Exists(_uploadsFolder).Should().BeTrue();
        var saved = Path.Combine(_uploadsFolder, Path.GetFileName(dto.FileUrl!));
        (await File.ReadAllTextAsync(saved)).Should().Be("%PDF-1.4 thư mục mới");
    }
}
