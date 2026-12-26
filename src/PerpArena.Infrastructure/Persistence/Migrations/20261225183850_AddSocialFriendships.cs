using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PerpArena.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSocialFriendships : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "friendships",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    requester_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    addressee_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_low_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_high_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<short>(type: "smallint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_friendships", x => x.id);
                    table.CheckConstraint("ck_friendships_canonical_order", "user_low_id < user_high_id");
                    table.CheckConstraint("ck_friendships_no_self", "requester_user_id <> addressee_user_id");
                    table.ForeignKey(
                        name: "FK_friendships_users_addressee_user_id",
                        column: x => x.addressee_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_friendships_users_requester_user_id",
                        column: x => x.requester_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_friendships_addressee_status",
                table: "friendships",
                columns: new[] { "addressee_user_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_friendships_requester_status",
                table: "friendships",
                columns: new[] { "requester_user_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ux_friendships_pair",
                table: "friendships",
                columns: new[] { "user_low_id", "user_high_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "friendships");
        }
    }
}
