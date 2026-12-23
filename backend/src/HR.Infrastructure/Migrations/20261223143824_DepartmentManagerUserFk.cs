using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HR.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DepartmentManagerUserFk : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_departments_users_manager_id",
                table: "departments");

            migrationBuilder.DropIndex(
                name: "ix_departments_manager_id",
                table: "departments");

            // [BUG-RBAC-10] Giữ dữ liệu: bản ghi nào chỉ có manager_id (do EF ghi vào cột ẩn) thì chép sang manager_user_id
            migrationBuilder.Sql("UPDATE departments SET manager_user_id = manager_id WHERE manager_user_id IS NULL AND manager_id IS NOT NULL;");

            // Bỏ tham chiếu tới user không còn tồn tại để tạo được khoá ngoại
            migrationBuilder.Sql("UPDATE departments d LEFT JOIN users u ON u.id = d.manager_user_id SET d.manager_user_id = NULL WHERE d.manager_user_id IS NOT NULL AND u.id IS NULL;");

            migrationBuilder.DropColumn(
                name: "manager_id",
                table: "departments");

            migrationBuilder.CreateIndex(
                name: "ix_departments_manager_user_id",
                table: "departments",
                column: "manager_user_id");

            migrationBuilder.AddForeignKey(
                name: "fk_departments_users_manager_user_id",
                table: "departments",
                column: "manager_user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_departments_users_manager_user_id",
                table: "departments");

            migrationBuilder.DropIndex(
                name: "ix_departments_manager_user_id",
                table: "departments");

            migrationBuilder.AddColumn<int>(
                name: "manager_id",
                table: "departments",
                type: "int",
                nullable: true);

            migrationBuilder.Sql("UPDATE departments SET manager_id = manager_user_id;");

            migrationBuilder.CreateIndex(
                name: "ix_departments_manager_id",
                table: "departments",
                column: "manager_id");

            migrationBuilder.AddForeignKey(
                name: "fk_departments_users_manager_id",
                table: "departments",
                column: "manager_id",
                principalTable: "users",
                principalColumn: "id");
        }
    }
}
