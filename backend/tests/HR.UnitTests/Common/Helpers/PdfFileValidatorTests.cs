using System.Text;
using FluentAssertions;
using HR.Application.Common.Helpers;

namespace HR.UnitTests.Common.Helpers;

/// <summary>PdfFileValidator.IsPdfAsync (CV-UT-021 … CV-UT-029).</summary>
public class PdfFileValidatorTests
{
    private static MemoryStream Content(string text) => new(Encoding.UTF8.GetBytes(text));

    /// <summary>Stream chỉ trả tối đa <c>chunk</c> byte mỗi lần đọc, tuỳ chọn không seek được, đếm số lần đọc.</summary>
    private sealed class ChunkedStream(byte[] data, int chunk, bool canSeek = true) : Stream
    {
        private readonly MemoryStream _inner = new(data);
        public int ReadCalls { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => canSeek;
        public override bool CanWrite => false;
        public override long Length => canSeek ? _inner.Length : throw new NotSupportedException();
        public override long Position
        {
            get => canSeek ? _inner.Position : throw new NotSupportedException();
            set { if (!canSeek) throw new NotSupportedException(); _inner.Position = value; }
        }
        public override int Read(byte[] buffer, int offset, int count)
        {
            ReadCalls++;
            return _inner.Read(buffer, offset, Math.Min(count, chunk));
        }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            ReadCalls++;
            return _inner.ReadAsync(buffer[..Math.Min(buffer.Length, chunk)], cancellationToken);
        }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => canSeek ? _inner.Seek(offset, origin) : throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    // CV-UT-021
    [Theory]
    [InlineData("cv.docx")]
    [InlineData("cv")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("cv.pdf.exe")]
    public async Task IsPdfAsync_DuoiKhongPhaiPdf_TraFalse(string fileName)
    {
        var stream = new ChunkedStream(Encoding.ASCII.GetBytes("%PDF-1.7"), 1024);

        var result = await PdfFileValidator.IsPdfAsync(fileName, stream);

        result.Should().BeFalse();
        stream.ReadCalls.Should().Be(0); // không đọc stream
    }

    // CV-UT-022
    [Fact]
    public async Task IsPdfAsync_DuoiPdfVietHoa_ChapNhan()
    {
        (await PdfFileValidator.IsPdfAsync("CV.PDF", Content("%PDF-1.7"))).Should().BeTrue();
    }

    // CV-UT-023
    [Theory]
    [InlineData(new byte[] { 0xEF, 0xBB, 0xBF })]
    [InlineData(new byte[] { (byte)'\r', (byte)'\n' })]
    [InlineData(new byte[] { (byte)' ', (byte)' ', (byte)'\t' })]
    [InlineData(new byte[] { (byte)'%', (byte)'c', (byte)'o', (byte)'m', (byte)'m', (byte)'e', (byte)'n', (byte)'t', (byte)'\n' })]
    public async Task IsPdfAsync_TienToHopLe_ChapNhan(byte[] prefix)
    {
        var data = prefix.Concat(Encoding.ASCII.GetBytes("%PDF-1.7")).ToArray();

        var result = await PdfFileValidator.IsPdfAsync("cv.pdf", new MemoryStream(data));

        result.Should().BeTrue();
    }

    // CV-UT-024
    [Theory]
    [InlineData("<html>%PDF-")]
    [InlineData("<svg>%PDF-")]
    [InlineData("<?xml?>%PDF-")]
    public async Task IsPdfAsync_TienToHtmlSvgXml_TraFalse(string content)
    {
        (await PdfFileValidator.IsPdfAsync("cv.pdf", Content(content))).Should().BeFalse();
    }

    // CV-UT-025
    [Theory]
    [InlineData("")]
    [InlineData("%PD")]
    public async Task IsPdfAsync_NoiDungNganHonMagic_TraFalse(string content)
    {
        (await PdfFileValidator.IsPdfAsync("cv.pdf", Content(content))).Should().BeFalse();
    }

    // CV-UT-026
    [Fact]
    public async Task IsPdfAsync_MagicNamSau1024Byte_TraFalse()
    {
        var content = new string(' ', 1024) + "%PDF-1.7";

        (await PdfFileValidator.IsPdfAsync("cv.pdf", Content(content))).Should().BeFalse();
    }

    // CV-UT-027
    [Fact]
    public async Task IsPdfAsync_StreamTraVeTungPhan_VanDocDu1024Byte()
    {
        var data = Encoding.ASCII.GetBytes(new string(' ', 10) + "%PDF-1.7" + new string(' ', 2000));
        var stream = new ChunkedStream(data, chunk: 3);

        var result = await PdfFileValidator.IsPdfAsync("cv.pdf", stream);

        result.Should().BeTrue();
        stream.ReadCalls.Should().BeGreaterThan(300); // ~1024/3 lần đọc
    }

    // CV-UT-028
    [Fact]
    public async Task IsPdfAsync_StreamSeekDuoc_KhoiPhucViTriBanDau()
    {
        var stream = Content("%PDF-1.7 nội dung");
        stream.Position.Should().Be(0);

        await PdfFileValidator.IsPdfAsync("cv.pdf", stream);

        stream.Position.Should().Be(0);
    }

    // CV-UT-029
    [Fact]
    public async Task IsPdfAsync_StreamKhongSeekDuoc_KhongNemLoi()
    {
        var stream = new ChunkedStream(Encoding.ASCII.GetBytes("%PDF-1.7 nội dung"), 1024, canSeek: false);

        var act = () => PdfFileValidator.IsPdfAsync("cv.pdf", stream);

        (await act.Should().NotThrowAsync()).Subject.Should().BeTrue();
    }
}
