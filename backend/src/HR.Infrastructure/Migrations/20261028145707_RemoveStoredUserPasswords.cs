using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HR.Infrastructure.Migrations
{
    /// <summary>
    /// Xóa các bản mã hóa 2 chiều của mật khẩu user (tính năng "xem mật khẩu" đã bị gỡ).
    /// Mật khẩu chỉ còn lưu dạng bcrypt hash trong users.password_hash.
    /// </summary>
    public partial class RemoveStoredUserPasswords : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM `encrypted_data` WHERE `module_name` = 'user' AND `field_name` = 'password';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Không thể khôi phục: dữ liệu đã xóa có chủ đích.
        }
    }
}
