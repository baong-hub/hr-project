using FluentAssertions;
using FluentValidation.TestHelper;
using HR.Application.Auth.Commands.Login;
using HR.Application.Auth.Commands.Logout;
using HR.Application.Auth.Commands.RefreshToken;
using HR.Application.Auth.Commands.RegisterCandidate;
using HR.Application.Auth.Commands.RegisterEmployer;
using HR.Application.Profile;
using Xunit;

namespace HR.UnitTests.Authentication;

/// <summary>Validator của đăng nhập, làm mới token, đăng xuất, đăng ký và đổi mật khẩu.</summary>
public class AuthValidatorsTests
{
    private const string GoodPassword = "Abcdefg1";

    // ================= Login =================

    // AUTH-UT-013
    [Theory]
    [InlineData("", "Abc12345", "Email", "Email không được để trống")]
    [InlineData("abc", "Abc12345", "Email", "Email không hợp lệ")]
    [InlineData("a@x.com", "", "Password", "Mật khẩu không được để trống")]
    public void ValidatorDangNhap_EmailHoacMatKhauKhongHopLe_BaoLoiDungTruong(string email, string password, string field, string message)
    {
        var result = new LoginValidator().TestValidate(new LoginCommand(email, password));

        result.ShouldHaveValidationErrorFor(field).WithErrorMessage(message);
    }

    // AUTH-UT-014
    [Fact]
    public void ValidatorDangNhap_DuLieuHopLe_KhongCoLoi()
    {
        new LoginValidator().TestValidate(new LoginCommand("a@x.com", "Abc12345")).IsValid.Should().BeTrue();
    }

    // ================= Refresh / Logout =================

    // AUTH-UT-026
    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void ValidatorLamMoiToken_TokenRong_BaoLoi(string? token)
    {
        var result = new RefreshTokenValidator().TestValidate(new RefreshTokenCommand(token!));

        result.ShouldHaveValidationErrorFor(x => x.RefreshToken).WithErrorMessage("Refresh Token không được để trống");
    }

    // AUTH-UT-032
    [Fact]
    public void ValidatorDangXuat_TokenRong_BaoLoi()
    {
        var result = new LogoutValidator().TestValidate(new LogoutCommand(""));

        result.ShouldHaveValidationErrorFor(x => x.RefreshToken).WithErrorMessage("Refresh Token không được để trống");
    }

    // ================= RegisterCandidate =================

    private static RegisterCandidateCommand Candidate(string? email = null, string? password = null, string? phone = null, string? fullName = null) =>
        new(email ?? "uv@example.com", password ?? GoodPassword, phone ?? "0901234567", fullName ?? "Nguyễn Văn A");

    // AUTH-UT-042
    [Theory]
    [InlineData("Abcdef1", "Mật khẩu tối thiểu 8 ký tự")]           // 7 ký tự (biên)
    [InlineData("TOOLONG", "Mật khẩu tối đa 50 ký tự")]              // 51 ký tự (biên) - dựng trong test
    [InlineData("abcdefg1", "Mật khẩu phải chứa ít nhất một chữ hoa")]
    [InlineData("ABCDEFG1", "Mật khẩu phải chứa ít nhất một chữ thường")]
    [InlineData("Abcdefgh", "Mật khẩu phải chứa ít nhất một chữ số")]
    [InlineData("Abcdefg1", null)]                                    // 8 ký tự hợp lệ (biên đúng)
    public void ValidatorDangKyUngVien_MatKhauTungQuyTac_BaoDungThongDiep(string password, string? expectedMessage)
    {
        if (password == "TOOLONG") password = "Ab1" + new string('x', 48); // 51 ký tự

        var result = new RegisterCandidateValidator().TestValidate(Candidate(password: password));

        if (expectedMessage == null)
            result.ShouldNotHaveValidationErrorFor(x => x.Password);
        else
            result.ShouldHaveValidationErrorFor(x => x.Password).WithErrorMessage(expectedMessage);
    }

    // AUTH-UT-043
    [Theory]
    [InlineData("0123456789", "Số điện thoại không hợp lệ")]
    [InlineData("090123456", "Số điện thoại không hợp lệ")]
    [InlineData("+84901234567", null)]
    [InlineData("0901234567", null)]
    [InlineData("", "Số điện thoại không được để trống")]
    public void ValidatorDangKyUngVien_SoDienThoai_BaoLoiKhiSaiDinhDang(string phone, string? expectedMessage)
    {
        var result = new RegisterCandidateValidator().TestValidate(Candidate(phone: phone));

        if (expectedMessage == null)
            result.ShouldNotHaveValidationErrorFor(x => x.PhoneNumber);
        else
            result.ShouldHaveValidationErrorFor(x => x.PhoneNumber).WithErrorMessage(expectedMessage);
    }

    // AUTH-UT-044
    [Fact]
    public void ValidatorDangKyUngVien_DoDaiEmailVaHoTen_BaoLoiKhiVuot100()
    {
        var validator = new RegisterCandidateValidator();
        var email101 = new string('a', 92) + "@test.com";
        var email100 = new string('a', 91) + "@test.com";
        email101.Length.Should().Be(101);
        email100.Length.Should().Be(100);

        validator.TestValidate(Candidate(email: email101)).ShouldHaveValidationErrorFor(x => x.Email).WithErrorMessage("Email tối đa 100 ký tự");
        validator.TestValidate(Candidate(fullName: new string('A', 101))).ShouldHaveValidationErrorFor(x => x.FullName).WithErrorMessage("Họ tên tối đa 100 ký tự");
        validator.TestValidate(Candidate(fullName: "")).ShouldHaveValidationErrorFor(x => x.FullName).WithErrorMessage("Họ tên không được để trống");

        var ok = validator.TestValidate(Candidate(email: email100, fullName: new string('A', 100)));
        ok.ShouldNotHaveValidationErrorFor(x => x.Email);
        ok.ShouldNotHaveValidationErrorFor(x => x.FullName);
    }

    // ================= RegisterEmployer =================

    private static RegisterEmployerCommand Employer(string? position = null, string? company = null) =>
        new("ntd@example.com", GoodPassword, "Trần B", "0901234567", position ?? "Trưởng phòng", company ?? "Công ty A");

    // AUTH-UT-050
    [Theory]
    [InlineData("Position", 0, "Chức vụ không được để trống")]
    [InlineData("Position", 101, "Chức vụ tối đa 100 ký tự")]
    [InlineData("Position", 100, null)]
    [InlineData("CompanyName", 0, "Tên công ty không được để trống")]
    [InlineData("CompanyName", 151, "Tên công ty tối đa 150 ký tự")]
    [InlineData("CompanyName", 150, null)]
    public void ValidatorDangKyNhaTuyenDung_ChucVuVaTenCongTy_BaoLoiKhiRongHoacQuaDai(string field, int length, string? expectedMessage)
    {
        var value = new string('x', length);
        var command = field == "Position" ? Employer(position: value) : Employer(company: value);

        var result = new RegisterEmployerValidator().TestValidate(command);

        if (expectedMessage == null)
            result.ShouldNotHaveValidationErrorFor(field);
        else
            result.ShouldHaveValidationErrorFor(field).WithErrorMessage(expectedMessage);
    }

    // AUTH-UT-051
    [Fact]
    public void ValidatorDangKyNhaTuyenDung_DuLieuHopLe_KhongCoLoi()
    {
        new RegisterEmployerValidator().TestValidate(Employer()).IsValid.Should().BeTrue();
    }

    // ================= ChangePassword =================

    // AUTH-UT-153
    [Fact]
    public void ValidatorDoiMatKhau_MatKhauMoiQuaDai_BaoLoi()
    {
        var newPassword = "Ab1!" + new string('x', 47); // 51 ký tự, đủ hoa/thường/số/ký tự đặc biệt
        newPassword.Length.Should().Be(51);

        var result = new ChangePasswordValidator().TestValidate(new ChangePasswordCommand("Old123!a", newPassword, newPassword));

        result.ShouldHaveValidationErrorFor(x => x.NewPassword);
    }
}
