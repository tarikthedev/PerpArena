using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace PerpArena.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "instruments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    symbol = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    external_symbol = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    asset_type = table.Column<short>(type: "smallint", nullable: false),
                    quote_currency = table.Column<string>(type: "char(3)", nullable: false),
                    tick_size = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false),
                    lot_size = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false),
                    min_quantity = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false),
                    max_quantity = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false),
                    fee_rate = table.Column<decimal>(type: "numeric(10,6)", precision: 10, scale: 6, nullable: false),
                    max_leverage = table.Column<int>(type: "integer", nullable: false, defaultValue: 20),
                    maintenance_margin_rate = table.Column<decimal>(type: "numeric(10,6)", precision: 10, scale: 6, nullable: false, defaultValue: 0.005m),
                    is_active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_instruments", x => x.id);
                    table.CheckConstraint("ck_instruments_fee_rate_bounds", "fee_rate >= 0 AND fee_rate < 1");
                    table.CheckConstraint("ck_instruments_lot_size_positive", "lot_size > 0");
                    table.CheckConstraint("ck_instruments_max_leverage_bounds", "max_leverage >= 1 AND max_leverage <= 100");
                    table.CheckConstraint("ck_instruments_max_qty_gte_min", "max_quantity >= min_quantity");
                    table.CheckConstraint("ck_instruments_min_qty_positive", "min_quantity > 0");
                    table.CheckConstraint("ck_instruments_mmr_bounds", "maintenance_margin_rate > 0 AND maintenance_margin_rate < 1");
                    table.CheckConstraint("ck_instruments_tick_size_positive", "tick_size > 0");
                });

            migrationBuilder.CreateTable(
                name: "outbox_messages",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence_number = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    event_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    target_group = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    retry_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    last_error = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_outbox_messages", x => x.id);
                    table.CheckConstraint("ck_outbox_retry_non_negative", "retry_count >= 0");
                });

            migrationBuilder.CreateTable(
                name: "users",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    email = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    password_hash = table.Column<string>(type: "text", nullable: false),
                    security_stamp = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    failed_login_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    lockout_end_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_users", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "refresh_tokens",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    token_hash = table.Column<string>(type: "char(64)", nullable: false),
                    family_id = table.Column<Guid>(type: "uuid", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    replaced_by_token_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_refresh_tokens", x => x.id);
                    table.ForeignKey(
                        name: "FK_refresh_tokens_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "trading_accounts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    currency = table.Column<string>(type: "char(3)", nullable: false),
                    available_balance = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false),
                    reserved_balance = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false),
                    position_margin = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false, defaultValue: 0m),
                    default_leverage = table.Column<int>(type: "integer", nullable: false, defaultValue: 5),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_trading_accounts", x => x.id);
                    table.CheckConstraint("ck_trading_accounts_available_non_negative", "available_balance >= 0");
                    table.CheckConstraint("ck_trading_accounts_default_leverage_bounds", "default_leverage BETWEEN 1 AND 20");
                    table.CheckConstraint("ck_trading_accounts_position_margin_non_negative", "position_margin >= 0");
                    table.CheckConstraint("ck_trading_accounts_reserved_non_negative", "reserved_balance >= 0");
                    table.ForeignKey(
                        name: "FK_trading_accounts_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "idempotency_records",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    request_hash = table.Column<string>(type: "char(64)", nullable: false),
                    status = table.Column<short>(type: "smallint", nullable: false),
                    http_status_code = table.Column<int>(type: "integer", nullable: true),
                    response_body = table.Column<string>(type: "jsonb", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_idempotency_records", x => x.id);
                    table.ForeignKey(
                        name: "FK_idempotency_records_trading_accounts_account_id",
                        column: x => x.account_id,
                        principalTable: "trading_accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ledger_entries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence_number = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    entry_type = table.Column<short>(type: "smallint", nullable: false),
                    available_delta = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false),
                    reserved_delta = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false),
                    position_margin_delta = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false, defaultValue: 0m),
                    available_balance_after = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false),
                    reserved_balance_after = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false),
                    position_margin_after = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false, defaultValue: 0m),
                    reference_type = table.Column<short>(type: "smallint", nullable: false),
                    reference_id = table.Column<Guid>(type: "uuid", nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ledger_entries", x => x.id);
                    table.CheckConstraint("ck_ledger_entries_available_after_non_negative", "available_balance_after >= 0");
                    table.CheckConstraint("ck_ledger_entries_pos_margin_after_non_negative", "position_margin_after >= 0");
                    table.CheckConstraint("ck_ledger_entries_reserved_after_non_negative", "reserved_balance_after >= 0");
                    table.ForeignKey(
                        name: "FK_ledger_entries_trading_accounts_account_id",
                        column: x => x.account_id,
                        principalTable: "trading_accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "orders",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence_number = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    instrument_id = table.Column<Guid>(type: "uuid", nullable: false),
                    side = table.Column<short>(type: "smallint", nullable: false),
                    order_type = table.Column<short>(type: "smallint", nullable: false),
                    status = table.Column<short>(type: "smallint", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false),
                    filled_quantity = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false),
                    limit_price = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: true),
                    stop_price = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: true),
                    effective_cap_price = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: true),
                    initial_reserved_amount = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false),
                    remaining_reserved_amount = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false),
                    leverage = table.Column<int>(type: "integer", nullable: false, defaultValue: 5),
                    reduce_only = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    is_liquidation = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    average_fill_price = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: true),
                    rejection_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    triggered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_orders", x => x.id);
                    table.CheckConstraint("ck_orders_effective_cap_price_positive", "effective_cap_price IS NULL OR effective_cap_price > 0");
                    table.CheckConstraint("ck_orders_filled_qty_bounds", "filled_quantity >= 0 AND filled_quantity <= quantity");
                    table.CheckConstraint("ck_orders_initial_reserved_non_negative", "initial_reserved_amount >= 0");
                    table.CheckConstraint("ck_orders_leverage_bounds", "leverage BETWEEN 1 AND 20");
                    table.CheckConstraint("ck_orders_limit_price_positive", "limit_price IS NULL OR limit_price > 0");
                    table.CheckConstraint("ck_orders_limit_requires_limit_price", "order_type <> 2 OR limit_price IS NOT NULL");
                    table.CheckConstraint("ck_orders_quantity_positive", "quantity > 0");
                    table.CheckConstraint("ck_orders_remaining_reserved_non_negative", "remaining_reserved_amount >= 0");
                    table.CheckConstraint("ck_orders_stop_price_positive", "stop_price IS NULL OR stop_price > 0");
                    table.CheckConstraint("ck_orders_stop_requires_stop_price", "order_type <> 3 OR stop_price IS NOT NULL");
                    table.ForeignKey(
                        name: "FK_orders_instruments_instrument_id",
                        column: x => x.instrument_id,
                        principalTable: "instruments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_orders_trading_accounts_account_id",
                        column: x => x.account_id,
                        principalTable: "trading_accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "positions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    instrument_id = table.Column<Guid>(type: "uuid", nullable: false),
                    net_quantity = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false),
                    leverage = table.Column<int>(type: "integer", nullable: false, defaultValue: 5),
                    initial_margin = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false, defaultValue: 0m),
                    average_entry_price = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false),
                    cumulative_realized_pnl = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_positions", x => x.id);
                    table.CheckConstraint("ck_positions_avg_entry_non_negative", "average_entry_price >= 0");
                    table.CheckConstraint("ck_positions_initial_margin_non_negative", "initial_margin >= 0");
                    table.CheckConstraint("ck_positions_leverage_bounds", "leverage BETWEEN 1 AND 20");
                    table.CheckConstraint("ck_positions_margin_matches_open_state", "(net_quantity = 0 AND initial_margin = 0) OR (net_quantity <> 0 AND initial_margin > 0)");
                    table.ForeignKey(
                        name: "FK_positions_instruments_instrument_id",
                        column: x => x.instrument_id,
                        principalTable: "instruments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_positions_trading_accounts_account_id",
                        column: x => x.account_id,
                        principalTable: "trading_accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "trades",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence_number = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    instrument_id = table.Column<Guid>(type: "uuid", nullable: false),
                    side = table.Column<short>(type: "smallint", nullable: false),
                    execution_price = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false),
                    gross_amount = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false),
                    fee_amount = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false),
                    realized_pnl = table.Column<decimal>(type: "numeric(20,8)", precision: 20, scale: 8, nullable: false),
                    is_liquidation = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    executed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_trades", x => x.id);
                    table.CheckConstraint("ck_trades_fee_non_negative", "fee_amount >= 0");
                    table.CheckConstraint("ck_trades_gross_non_negative", "gross_amount >= 0");
                    table.CheckConstraint("ck_trades_price_positive", "execution_price > 0");
                    table.CheckConstraint("ck_trades_quantity_positive", "quantity > 0");
                    table.ForeignKey(
                        name: "FK_trades_instruments_instrument_id",
                        column: x => x.instrument_id,
                        principalTable: "instruments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_trades_orders_order_id",
                        column: x => x.order_id,
                        principalTable: "orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_trades_trading_accounts_account_id",
                        column: x => x.account_id,
                        principalTable: "trading_accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_idempotency_records_expires_at",
                table: "idempotency_records",
                column: "expires_at");

            migrationBuilder.CreateIndex(
                name: "ux_idempotency_account_key",
                table: "idempotency_records",
                columns: new[] { "account_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_instruments_symbol",
                table: "instruments",
                column: "symbol",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_ledger_entries_account_seq",
                table: "ledger_entries",
                columns: new[] { "account_id", "sequence_number" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ux_ledger_entries_sequence_number",
                table: "ledger_entries",
                column: "sequence_number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_orders_account_created",
                table: "orders",
                columns: new[] { "account_id", "created_at", "id" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "ix_orders_active_matching",
                table: "orders",
                columns: new[] { "instrument_id", "side", "order_type", "limit_price", "sequence_number" },
                filter: "status IN (2, 3)");

            migrationBuilder.CreateIndex(
                name: "ix_orders_pending_stop",
                table: "orders",
                columns: new[] { "instrument_id", "side", "stop_price", "sequence_number" },
                filter: "status = 1");

            migrationBuilder.CreateIndex(
                name: "ux_orders_sequence_number",
                table: "orders",
                column: "sequence_number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_outbox_messages_unprocessed",
                table: "outbox_messages",
                column: "sequence_number",
                filter: "processed_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ux_outbox_messages_sequence_number",
                table: "outbox_messages",
                column: "sequence_number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_positions_open_instrument",
                table: "positions",
                columns: new[] { "instrument_id", "account_id" },
                filter: "net_quantity <> 0");

            migrationBuilder.CreateIndex(
                name: "ux_positions_account_instrument",
                table: "positions",
                columns: new[] { "account_id", "instrument_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_refresh_tokens_family_id",
                table: "refresh_tokens",
                column: "family_id");

            migrationBuilder.CreateIndex(
                name: "ix_refresh_tokens_user_id",
                table: "refresh_tokens",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ux_refresh_tokens_token_hash",
                table: "refresh_tokens",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_trades_instrument_id",
                table: "trades",
                column: "instrument_id");

            migrationBuilder.CreateIndex(
                name: "ix_trades_account_executed",
                table: "trades",
                columns: new[] { "account_id", "executed_at", "id" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "ix_trades_order_id",
                table: "trades",
                column: "order_id");

            migrationBuilder.CreateIndex(
                name: "ux_trades_sequence_number",
                table: "trades",
                column: "sequence_number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_trading_accounts_user_id",
                table: "trading_accounts",
                column: "user_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_users_email",
                table: "users",
                column: "email",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "idempotency_records");

            migrationBuilder.DropTable(
                name: "ledger_entries");

            migrationBuilder.DropTable(
                name: "outbox_messages");

            migrationBuilder.DropTable(
                name: "positions");

            migrationBuilder.DropTable(
                name: "refresh_tokens");

            migrationBuilder.DropTable(
                name: "trades");

            migrationBuilder.DropTable(
                name: "orders");

            migrationBuilder.DropTable(
                name: "instruments");

            migrationBuilder.DropTable(
                name: "trading_accounts");

            migrationBuilder.DropTable(
                name: "users");
        }
    }
}
