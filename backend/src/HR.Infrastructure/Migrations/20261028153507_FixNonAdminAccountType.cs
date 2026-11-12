using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HR.Infrastructure.Migrations
{
    /// <summary>
    /// Sửa dữ liệu: User.AccountType trước đây không có giá trị mặc định (enum Admin = 0) và luồng đăng ký
    /// không gán, nên tài khoản tự đăng ký được lưu AccountType = 'Admin' -> CurrentUserService.IsAdmin = true (toàn quyền).
    /// Hạ về 'User' cho mọi tài khoản có vai trò chính không phải quản trị (role level >= 2: nhà tuyển dụng, ứng viên).
    /// </summary>
    public partial class FixNonAdminAccountType : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE `users` u
JOIN `roles` r ON r.`id` = u.`role_id`
SET u.`account_type` = 'User'
WHERE u.`account_type` = 'Admin' AND r.`level` >= 2;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Không hoàn tác: cấp lại quyền admin cho tài khoản thường là lỗ hổng bảo mật.
        }
    }
}
