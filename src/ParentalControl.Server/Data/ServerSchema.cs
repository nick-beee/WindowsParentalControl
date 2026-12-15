using Microsoft.Data.Sqlite;

namespace ParentalControl.Server.Data;

/// <summary>
/// The schema of <c>server.db</c> (design "New tables and columns"). <c>PRAGMA user_version</c> holds the version.
/// Each step of <see cref="Steps"/> brings the schema one version up in one transaction. To change the schema, add a
/// step at the end; never change a step that a release has. A database with a version above
/// <see cref="CurrentVersion"/> comes from a newer server, and the start stops.
/// </summary>
/// <remarks>
/// The columns follow the tables of the PC (<c>ParentalControl.Core/Data/DatabaseManager.cs</c>), so a revision maps
/// one to one. The differences: a user is (device, SID), so the per-user tables reference <c>policy_users.id</c>; an
/// App Rule has a device scope (design D10); the admin secrets are in <c>admin</c>, never in <c>settings</c>, because
/// <c>settings</c> goes into each revision. Times are ISO 8601 text in UTC (<see cref="DbSession.Time"/>); a day is
/// "yyyy-MM-dd" in the Control Time Zone of the device; a time of day is "HH:mm".
/// </remarks>
public static class ServerSchema
{
    private static readonly string[] Steps =
    [
        // Version 1: central-policy-server.
        """
        -- A paired PC. device_id is the Device ID of the protocol (DeviceIds). public_key is the DER
        -- SubjectPublicKeyInfo of the Device Key. control_time_zone is the Windows time zone ID that the PC sent last
        -- (design D8). confirmed is 0 until the PC confirmed the fingerprint (task 5.4). removed_at_utc is set when the
        -- parent removed the device: it gets 410 and no further revision.
        CREATE TABLE devices (
            device_id TEXT PRIMARY KEY,
            name TEXT NOT NULL,
            public_key BLOB NOT NULL,
            control_time_zone TEXT NULL,
            paired_at_utc TEXT NOT NULL,
            confirmed INTEGER NOT NULL DEFAULT 0,
            last_contact_utc TEXT NULL,
            applied_revision INTEGER NULL,
            removed_at_utc TEXT NULL
        );

        -- The local Windows users that the PC reported (table users of the PC).
        CREATE TABLE device_users (
            device_id TEXT NOT NULL REFERENCES devices(device_id) ON DELETE CASCADE,
            sid TEXT NOT NULL,
            username TEXT NOT NULL,
            is_restricted INTEGER NOT NULL DEFAULT 0,
            reported_at_utc TEXT NOT NULL,
            PRIMARY KEY (device_id, sid)
        );

        -- A user in the policy of one device (design D11). The per-user tables reference its id, as the tables of the
        -- PC reference users(id). removed = 1: the parent removed the user, and the revision says so (design D8).
        CREATE TABLE policy_users (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            device_id TEXT NOT NULL REFERENCES devices(device_id) ON DELETE CASCADE,
            sid TEXT NOT NULL,
            display_name TEXT NOT NULL,
            is_restricted INTEGER NOT NULL DEFAULT 0,
            removed INTEGER NOT NULL DEFAULT 0,
            UNIQUE (device_id, sid)
        );

        CREATE TABLE limits (
            user_id INTEGER PRIMARY KEY REFERENCES policy_users(id) ON DELETE CASCADE,
            daily_minutes INTEGER NOT NULL DEFAULT 120,
            schedule_start TEXT NOT NULL DEFAULT '08:00',
            schedule_end TEXT NOT NULL DEFAULT '22:00'
        );

        CREATE TABLE schedule_days (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            user_id INTEGER NOT NULL REFERENCES policy_users(id) ON DELETE CASCADE,
            day_of_week INTEGER NOT NULL,
            daily_minutes INTEGER NOT NULL DEFAULT 120,
            schedule_start TEXT NOT NULL DEFAULT '08:00',
            schedule_end TEXT NOT NULL DEFAULT '22:00',
            UNIQUE (user_id, day_of_week)
        );

        CREATE TABLE schedule_exceptions (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            user_id INTEGER NOT NULL REFERENCES policy_users(id) ON DELETE CASCADE,
            exception_date TEXT NOT NULL,
            daily_minutes INTEGER NOT NULL,
            schedule_start TEXT NOT NULL,
            schedule_end TEXT NOT NULL,
            created_at TEXT NOT NULL,
            UNIQUE (user_id, exception_date)
        );

        CREATE TABLE break_rules (
            user_id INTEGER PRIMARY KEY REFERENCES policy_users(id) ON DELETE CASCADE,
            enabled INTEGER NOT NULL,
            use_minutes INTEGER NOT NULL,
            break_minutes INTEGER NOT NULL,
            updated_at TEXT NOT NULL
        );

        -- The App Categories and their limits, for all devices (spec "The first policy comes from the PC").
        CREATE TABLE app_categories (
            category TEXT PRIMARY KEY,
            weekday_minutes INTEGER NULL,
            weekend_minutes INTEGER NULL
        );

        -- device_scope: NULL for all devices, else the Device ID of the one device (design D10).
        CREATE TABLE app_rules (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            match_type TEXT NOT NULL CHECK (match_type IN ('file', 'folder', 'package')),
            pattern TEXT NOT NULL,
            category TEXT NOT NULL,
            weekday_minutes INTEGER NULL,
            weekend_minutes INTEGER NULL,
            is_default INTEGER NOT NULL DEFAULT 0,
            created_at TEXT NOT NULL,
            is_blocked INTEGER NOT NULL DEFAULT 0,
            device_scope TEXT NULL REFERENCES devices(device_id) ON DELETE CASCADE
        );
        -- SQLite treats two NULLs as different in a UNIQUE constraint, so the index uses '' for "all devices".
        CREATE UNIQUE INDEX ux_app_rules_pattern ON app_rules (match_type, pattern COLLATE NOCASE, IFNULL(device_scope, ''));

        -- The policy settings for all devices: only the keys of PolicySettings.AllowedKeys (design D8).
        CREATE TABLE settings (
            key TEXT PRIMARY KEY,
            value TEXT NOT NULL
        );

        -- A Bonus Grant of the server (design D8, D18). date is the day in the Control Time Zone of the device.
        CREATE TABLE bonus_grants (
            grant_id TEXT PRIMARY KEY,
            device_id TEXT NOT NULL REFERENCES devices(device_id) ON DELETE CASCADE,
            user_id INTEGER NOT NULL REFERENCES policy_users(id) ON DELETE CASCADE,
            date TEXT NOT NULL,
            minutes INTEGER NOT NULL,
            created_at_utc TEXT NOT NULL
        );
        CREATE INDEX ix_bonus_grants_device_date ON bonus_grants (device_id, date);

        -- A signed Policy Revision (design D6): the exact UTF-8 bytes of the document and the detached signature.
        CREATE TABLE revisions (
            device_id TEXT NOT NULL REFERENCES devices(device_id) ON DELETE CASCADE,
            revision INTEGER NOT NULL,
            document BLOB NOT NULL,
            signature BLOB NOT NULL,
            created_at_utc TEXT NOT NULL,
            PRIMARY KEY (device_id, revision)
        );

        -- A Server Command (design D18). parameters is JSON; document and signature are the signed command.
        CREATE TABLE commands (
            command_id TEXT PRIMARY KEY,
            device_id TEXT NOT NULL REFERENCES devices(device_id) ON DELETE CASCADE,
            kind TEXT NOT NULL CHECK (kind IN ('lock', 'sign_out', 'end_break')),
            sid TEXT NOT NULL,
            parameters TEXT NOT NULL DEFAULT '{}',
            document BLOB NOT NULL,
            signature BLOB NOT NULL,
            created_at_utc TEXT NOT NULL,
            not_after_utc TEXT NOT NULL,
            state TEXT NOT NULL DEFAULT 'waiting' CHECK (state IN ('waiting', 'delivered', 'done', 'failed', 'expired')),
            delivered_at_utc TEXT NULL,
            result TEXT NULL,
            result_detail TEXT NULL,
            result_at_utc TEXT NULL
        );
        CREATE INDEX ix_commands_device_state ON commands (device_id, state);

        -- A Pairing Code (design D7): one use, 10 minutes, 5 wrong tries.
        CREATE TABLE pairing_codes (
            code TEXT PRIMARY KEY,
            created_at_utc TEXT NOT NULL,
            expires_at_utc TEXT NOT NULL,
            wrong_tries INTEGER NOT NULL DEFAULT 0,
            used_at_utc TEXT NULL,
            device_id TEXT NULL
        );

        -- Each wrong Pairing Code, for the limit of 20 per hour from all sources (spec "One-time Pairing Codes").
        -- A wrong code has no row in pairing_codes, so it needs its own table.
        CREATE TABLE pairing_failures (
            id INTEGER PRIMARY KEY,
            source TEXT NOT NULL,
            failed_at_utc TEXT NOT NULL
        );
        CREATE INDEX ix_pairing_failures_time ON pairing_failures (failed_at_utc);

        -- The nonces of the device requests of the last 10 minutes (design D5, IRequestNonceStore).
        CREATE TABLE seen_nonces (
            device_id TEXT NOT NULL,
            nonce TEXT NOT NULL,
            seen_at_utc TEXT NOT NULL,
            PRIMARY KEY (device_id, nonce)
        );
        CREATE INDEX ix_seen_nonces_time ON seen_nonces (seen_at_utc);

        -- The day summary of one user (design D14). summary is the UsageDay JSON as the device sent it; the two
        -- minute columns are copies for the lists. The text in summary is untrusted: the web admin shows it as text.
        CREATE TABLE usage_days (
            device_id TEXT NOT NULL REFERENCES devices(device_id) ON DELETE CASCADE,
            sid TEXT NOT NULL,
            date TEXT NOT NULL,
            minutes_used INTEGER NOT NULL DEFAULT 0,
            bonus_minutes INTEGER NOT NULL DEFAULT 0,
            summary TEXT NOT NULL,
            received_at_utc TEXT NOT NULL,
            PRIMARY KEY (device_id, sid, date)
        );

        -- The admin sign-in of the server (design D15), one row. totp_secret is Base32 (TotpSecret). last_used_step is
        -- the replay guard of Totp. session_epoch ends all Admin Sessions when it changes. The Setup Token is kept only
        -- as its SHA-256. pending_secret is the new secret between the two steps of the setup.
        CREATE TABLE admin (
            id INTEGER PRIMARY KEY CHECK (id = 1),
            totp_secret TEXT NULL,
            last_used_step INTEGER NULL,
            session_epoch INTEGER NOT NULL DEFAULT 0,
            setup_token_hash BLOB NULL,
            setup_token_created_utc TEXT NULL,
            pending_secret TEXT NULL,
            pending_created_utc TEXT NULL,
            set_up_at_utc TEXT NULL
        );
        INSERT INTO admin (id) VALUES (1);

        CREATE TABLE admin_login_failures (
            id INTEGER PRIMARY KEY,
            source TEXT NOT NULL,
            failed_at_utc TEXT NOT NULL
        );
        CREATE INDEX idx_admin_login_failures_time ON admin_login_failures (failed_at_utc);

        -- Who changed what (design Risks: two parents). actor is "admin" plus the source, or "cli", or a Device ID.
        CREATE TABLE audit_log (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            at_utc TEXT NOT NULL,
            actor TEXT NOT NULL,
            action TEXT NOT NULL,
            device_id TEXT NULL,
            details TEXT NOT NULL DEFAULT ''
        );
        CREATE INDEX ix_audit_log_time ON audit_log (at_utc);
        """,

        // Version 2: server-telegram (design "New tables and columns"). SQLite cannot change a CHECK, so the step
        // rebuilds commands with the kind security_lock and keeps each row.
        """
        CREATE TABLE commands_v2 (
            command_id TEXT PRIMARY KEY,
            device_id TEXT NOT NULL REFERENCES devices(device_id) ON DELETE CASCADE,
            kind TEXT NOT NULL CHECK (kind IN ('lock', 'sign_out', 'end_break', 'security_lock')),
            sid TEXT NOT NULL,
            parameters TEXT NOT NULL DEFAULT '{}',
            document BLOB NOT NULL,
            signature BLOB NOT NULL,
            created_at_utc TEXT NOT NULL,
            not_after_utc TEXT NOT NULL,
            state TEXT NOT NULL DEFAULT 'waiting' CHECK (state IN ('waiting', 'delivered', 'done', 'failed', 'expired')),
            delivered_at_utc TEXT NULL,
            result TEXT NULL,
            result_detail TEXT NULL,
            result_at_utc TEXT NULL
        );
        INSERT INTO commands_v2 SELECT command_id, device_id, kind, sid, parameters, document, signature, created_at_utc,
            not_after_utc, state, delivered_at_utc, result, result_detail, result_at_utc FROM commands;
        DROP TABLE commands;
        ALTER TABLE commands_v2 RENAME TO commands;
        CREATE INDEX ix_commands_device_state ON commands (device_id, state);

        -- The bot of the server, at most one row. bot_token is a secret: no route returns it and no log line has it
        -- (design D2). chat_id is the bound Parent Chat (design D3). update_offset is the last handled update_id.
        CREATE TABLE telegram_bot (
            id INTEGER PRIMARY KEY CHECK (id = 1),
            bot_token TEXT NULL,
            bot_id INTEGER NULL,
            bot_username TEXT NULL,
            chat_id INTEGER NULL,
            chat_title TEXT NULL,
            chat_bound_at_utc TEXT NULL,
            update_offset INTEGER NOT NULL DEFAULT 0,
            last_ok_at_utc TEXT NULL,
            last_error TEXT NULL,
            last_error_at_utc TEXT NULL,
            retry_after_utc TEXT NULL
        );
        INSERT INTO telegram_bot (id) VALUES (1);

        -- A Chat Binding Code: only its SHA-256, one use, 10 minutes.
        CREATE TABLE telegram_binding_codes (
            code_hash BLOB PRIMARY KEY,
            created_at_utc TEXT NOT NULL,
            expires_at_utc TEXT NOT NULL
        );

        -- Each wrong Chat Binding Code, for the limit of 20 per hour from all chats.
        CREATE TABLE telegram_binding_failures (
            id INTEGER PRIMARY KEY,
            at_utc TEXT NOT NULL
        );

        -- A bot token that a device offered (design D11). The server uses it only after the parent confirms it.
        CREATE TABLE telegram_bot_offers (
            device_id TEXT PRIMARY KEY REFERENCES devices(device_id) ON DELETE CASCADE,
            bot_token TEXT NOT NULL,
            bot_id INTEGER NOT NULL,
            bot_username TEXT NOT NULL,
            offered_at_utc TEXT NOT NULL,
            expires_at_utc TEXT NOT NULL
        );

        -- The server side of a button (design D5): the callback data is t:<ticket_id>:<option>. No value from a device is
        -- in the callback data. command_id is the Server Command that a tap sent; the card shows its result. card_text is
        -- the HTML of the sent card, so an edit can add the answer below it.
        CREATE TABLE telegram_tickets (
            ticket_id INTEGER PRIMARY KEY AUTOINCREMENT,
            device_id TEXT NULL REFERENCES devices(device_id) ON DELETE CASCADE,
            sid TEXT NULL,
            kind TEXT NOT NULL CHECK (kind IN ('grace', 'break', 'admin_verify', 'device_pick')),
            ref_id TEXT NULL,
            options TEXT NOT NULL DEFAULT '[]',
            state TEXT NOT NULL DEFAULT 'open' CHECK (state IN ('open', 'awaiting_reason', 'awaiting_command', 'done', 'expired')),
            chat_id INTEGER NULL,
            chat_message_id INTEGER NULL,
            card_text TEXT NULL,
            command_id TEXT NULL,
            reason_until_utc TEXT NULL,
            created_at_utc TEXT NOT NULL,
            expires_at_utc TEXT NOT NULL,
            result TEXT NULL
        );
        CREATE INDEX ix_telegram_tickets_state ON telegram_tickets (state);

        -- A Parent Alert of a device (design D6). payload is the typed data as JSON; it is untrusted. dropped = 1: the
        -- alert came above the cap of 60 per hour and is never sent.
        CREATE TABLE parent_alerts (
            device_id TEXT NOT NULL REFERENCES devices(device_id) ON DELETE CASCADE,
            alert_id TEXT NOT NULL,
            kind TEXT NOT NULL,
            payload TEXT NOT NULL,
            event_time TEXT NOT NULL,
            received_at_utc TEXT NOT NULL,
            sent_at_utc TEXT NULL,
            attempts INTEGER NOT NULL DEFAULT 0,
            dropped INTEGER NOT NULL DEFAULT 0,
            PRIMARY KEY (device_id, alert_id)
        );
        CREATE INDEX ix_parent_alerts_unsent ON parent_alerts (sent_at_utc, dropped);

        CREATE TABLE alert_rate (
            device_id TEXT NOT NULL REFERENCES devices(device_id) ON DELETE CASCADE,
            hour_utc TEXT NOT NULL,
            count INTEGER NOT NULL DEFAULT 0,
            notice_sent INTEGER NOT NULL DEFAULT 0,
            PRIMARY KEY (device_id, hour_utc)
        );

        -- A Grace Request of a device (design D7). reason is the text of the child: untrusted, only for the card.
        CREATE TABLE grace_requests (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            device_id TEXT NOT NULL REFERENCES devices(device_id) ON DELETE CASCADE,
            local_id INTEGER NOT NULL,
            sid TEXT NOT NULL,
            username TEXT NOT NULL,
            kind TEXT NOT NULL CHECK (kind IN ('extension', 'schedule_change')),
            minutes INTEGER NOT NULL,
            date TEXT NOT NULL,
            target_date TEXT NULL,
            requested_start TEXT NULL,
            requested_end TEXT NULL,
            reason TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL,
            received_at_utc TEXT NOT NULL,
            state TEXT NOT NULL DEFAULT 'pending' CHECK (state IN ('pending', 'approved', 'declined')),
            decided_at_utc TEXT NULL,
            card_sent_at_utc TEXT NULL,
            card_attempts INTEGER NOT NULL DEFAULT 0,
            UNIQUE (device_id, local_id)
        );

        -- A signed Request Decision (design D8), delivered on the poll until the device confirms it, at most 7 days.
        CREATE TABLE request_decisions (
            decision_id TEXT PRIMARY KEY,
            device_id TEXT NOT NULL REFERENCES devices(device_id) ON DELETE CASCADE,
            grace_request_id INTEGER NOT NULL REFERENCES grace_requests(id) ON DELETE CASCADE,
            document BLOB NOT NULL,
            signature BLOB NOT NULL,
            created_at_utc TEXT NOT NULL,
            not_after_utc TEXT NOT NULL,
            delivered_at_utc TEXT NULL,
            acked_at_utc TEXT NULL
        );
        CREATE INDEX ix_request_decisions_device ON request_decisions (device_id, acked_at_utc);

        -- The Breaks that the server knows from the start notices (design D9).
        CREATE TABLE break_notices (
            device_id TEXT NOT NULL REFERENCES devices(device_id) ON DELETE CASCADE,
            sid TEXT NOT NULL,
            username TEXT NOT NULL,
            started_utc TEXT NOT NULL,
            ends_utc TEXT NOT NULL,
            PRIMARY KEY (device_id, sid, started_utc)
        );
        """,

        // Version 3: category-breaks (design D10, D12). SQLite cannot change a CHECK, so the step rebuilds commands with
        // the kind end_category_break and telegram_tickets with the kind category_break, and keeps each row.
        """
        -- The policy features that the device named in the query 'features' of its last valid signed poll (ADR 0017).
        -- NULL: the device never named one (an older PC).
        ALTER TABLE devices ADD COLUMN policy_features TEXT NULL;

        -- The Category Break Rules of each user of a device (table category_break_rules of the PC).
        CREATE TABLE category_break_rules (
            user_id INTEGER NOT NULL REFERENCES policy_users(id) ON DELETE CASCADE,
            category TEXT NOT NULL,
            enabled INTEGER NOT NULL,
            use_minutes INTEGER NOT NULL,
            break_minutes INTEGER NOT NULL,
            PRIMARY KEY (user_id, category)
        );

        CREATE TABLE commands_v3 (
            command_id TEXT PRIMARY KEY,
            device_id TEXT NOT NULL REFERENCES devices(device_id) ON DELETE CASCADE,
            kind TEXT NOT NULL CHECK (kind IN ('lock', 'sign_out', 'end_break', 'security_lock', 'end_category_break')),
            sid TEXT NOT NULL,
            parameters TEXT NOT NULL DEFAULT '{}',
            document BLOB NOT NULL,
            signature BLOB NOT NULL,
            created_at_utc TEXT NOT NULL,
            not_after_utc TEXT NOT NULL,
            state TEXT NOT NULL DEFAULT 'waiting' CHECK (state IN ('waiting', 'delivered', 'done', 'failed', 'expired')),
            delivered_at_utc TEXT NULL,
            result TEXT NULL,
            result_detail TEXT NULL,
            result_at_utc TEXT NULL
        );
        INSERT INTO commands_v3 SELECT command_id, device_id, kind, sid, parameters, document, signature, created_at_utc,
            not_after_utc, state, delivered_at_utc, result, result_detail, result_at_utc FROM commands;
        DROP TABLE commands;
        ALTER TABLE commands_v3 RENAME TO commands;
        CREATE INDEX ix_commands_device_state ON commands (device_id, state);

        -- ref_id of a category_break ticket: "<category>|<start>|<end>" (times as in DbSession.Time).
        CREATE TABLE telegram_tickets_v3 (
            ticket_id INTEGER PRIMARY KEY AUTOINCREMENT,
            device_id TEXT NULL REFERENCES devices(device_id) ON DELETE CASCADE,
            sid TEXT NULL,
            kind TEXT NOT NULL CHECK (kind IN ('grace', 'break', 'admin_verify', 'device_pick', 'category_break')),
            ref_id TEXT NULL,
            options TEXT NOT NULL DEFAULT '[]',
            state TEXT NOT NULL DEFAULT 'open' CHECK (state IN ('open', 'awaiting_reason', 'awaiting_command', 'done', 'expired')),
            chat_id INTEGER NULL,
            chat_message_id INTEGER NULL,
            card_text TEXT NULL,
            command_id TEXT NULL,
            reason_until_utc TEXT NULL,
            created_at_utc TEXT NOT NULL,
            expires_at_utc TEXT NOT NULL,
            result TEXT NULL
        );
        INSERT INTO telegram_tickets_v3 SELECT ticket_id, device_id, sid, kind, ref_id, options, state, chat_id, chat_message_id,
            card_text, command_id, reason_until_utc, created_at_utc, expires_at_utc, result FROM telegram_tickets;
        -- Keep the AUTOINCREMENT counter: a new ticket never gets the id of an old one, so an old button (t:<id>:<option>)
        -- never reaches a new ticket.
        INSERT INTO sqlite_sequence (name, seq)
            SELECT 'telegram_tickets_v3', seq FROM sqlite_sequence WHERE name = 'telegram_tickets'
            AND NOT EXISTS (SELECT 1 FROM sqlite_sequence WHERE name = 'telegram_tickets_v3');
        UPDATE sqlite_sequence SET seq = MAX(seq, IFNULL((SELECT seq FROM sqlite_sequence WHERE name = 'telegram_tickets'), 0))
            WHERE name = 'telegram_tickets_v3';
        DROP TABLE telegram_tickets;
        ALTER TABLE telegram_tickets_v3 RENAME TO telegram_tickets;
        CREATE INDEX ix_telegram_tickets_state ON telegram_tickets (state);
        """,

        // Version 4: bedtime-extension (design D4, D10). The day of Breaks Off Today of each user, and the ticket kind
        // today of the command /heute. SQLite cannot change a CHECK, so the step rebuilds telegram_tickets again.
        """
        -- The day (yyyy-MM-dd in the Control Time Zone of the device) with Breaks Off Today, or NULL.
        ALTER TABLE policy_users ADD COLUMN breaks_off_date TEXT NULL;

        -- ref_id of a today ticket: the SID of the user.
        CREATE TABLE telegram_tickets_v4 (
            ticket_id INTEGER PRIMARY KEY AUTOINCREMENT,
            device_id TEXT NULL REFERENCES devices(device_id) ON DELETE CASCADE,
            sid TEXT NULL,
            kind TEXT NOT NULL CHECK (kind IN ('grace', 'break', 'admin_verify', 'device_pick', 'category_break', 'today')),
            ref_id TEXT NULL,
            options TEXT NOT NULL DEFAULT '[]',
            state TEXT NOT NULL DEFAULT 'open' CHECK (state IN ('open', 'awaiting_reason', 'awaiting_command', 'done', 'expired')),
            chat_id INTEGER NULL,
            chat_message_id INTEGER NULL,
            card_text TEXT NULL,
            command_id TEXT NULL,
            reason_until_utc TEXT NULL,
            created_at_utc TEXT NOT NULL,
            expires_at_utc TEXT NOT NULL,
            result TEXT NULL
        );
        INSERT INTO telegram_tickets_v4 SELECT ticket_id, device_id, sid, kind, ref_id, options, state, chat_id, chat_message_id,
            card_text, command_id, reason_until_utc, created_at_utc, expires_at_utc, result FROM telegram_tickets;
        -- Keep the AUTOINCREMENT counter, as in version 3.
        INSERT INTO sqlite_sequence (name, seq)
            SELECT 'telegram_tickets_v4', seq FROM sqlite_sequence WHERE name = 'telegram_tickets'
            AND NOT EXISTS (SELECT 1 FROM sqlite_sequence WHERE name = 'telegram_tickets_v4');
        UPDATE sqlite_sequence SET seq = MAX(seq, IFNULL((SELECT seq FROM sqlite_sequence WHERE name = 'telegram_tickets'), 0))
            WHERE name = 'telegram_tickets_v4';
        DROP TABLE telegram_tickets;
        ALTER TABLE telegram_tickets_v4 RENAME TO telegram_tickets;
        CREATE INDEX ix_telegram_tickets_state ON telegram_tickets (state);
        """,
        // Version 5: telegram-menu (design D3). The ticket kind menu of the Parent Menu. SQLite cannot change a CHECK, so
        // the step rebuilds telegram_tickets again, as version 4.
        """
        -- ref_id of a menu ticket: the JSON state of the screen (function, screen, ids of a choice).
        CREATE TABLE telegram_tickets_v5 (
            ticket_id INTEGER PRIMARY KEY AUTOINCREMENT,
            device_id TEXT NULL REFERENCES devices(device_id) ON DELETE CASCADE,
            sid TEXT NULL,
            kind TEXT NOT NULL CHECK (kind IN ('grace', 'break', 'admin_verify', 'device_pick', 'category_break', 'today', 'menu')),
            ref_id TEXT NULL,
            options TEXT NOT NULL DEFAULT '[]',
            state TEXT NOT NULL DEFAULT 'open' CHECK (state IN ('open', 'awaiting_reason', 'awaiting_command', 'done', 'expired')),
            chat_id INTEGER NULL,
            chat_message_id INTEGER NULL,
            card_text TEXT NULL,
            command_id TEXT NULL,
            reason_until_utc TEXT NULL,
            created_at_utc TEXT NOT NULL,
            expires_at_utc TEXT NOT NULL,
            result TEXT NULL
        );
        INSERT INTO telegram_tickets_v5 SELECT ticket_id, device_id, sid, kind, ref_id, options, state, chat_id, chat_message_id,
            card_text, command_id, reason_until_utc, created_at_utc, expires_at_utc, result FROM telegram_tickets;
        -- Keep the AUTOINCREMENT counter, as in version 4.
        INSERT INTO sqlite_sequence (name, seq)
            SELECT 'telegram_tickets_v5', seq FROM sqlite_sequence WHERE name = 'telegram_tickets'
            AND NOT EXISTS (SELECT 1 FROM sqlite_sequence WHERE name = 'telegram_tickets_v5');
        UPDATE sqlite_sequence SET seq = MAX(seq, IFNULL((SELECT seq FROM sqlite_sequence WHERE name = 'telegram_tickets'), 0))
            WHERE name = 'telegram_tickets_v5';
        DROP TABLE telegram_tickets;
        ALTER TABLE telegram_tickets_v5 RENAME TO telegram_tickets;
        CREATE INDEX ix_telegram_tickets_state ON telegram_tickets (state);
        """,
        // Version 6: category-allow-deny (design D6, D17). The same migration as CategoryDefaults.PlanCategoryModeMigration
        // on the PC: the block switch becomes the exception "block", and an untouched default browser rule moves to Browser.
        // The browser names are literal: a step never changes after a release.
        """
        -- mode: the Category Mode. Browser is Blocked by default, each other category is Allowed.
        ALTER TABLE app_categories ADD COLUMN mode TEXT NOT NULL DEFAULT 'allowed' CHECK (mode IN ('allowed', 'blocked'));
        -- Only if the server has categories: an empty table means that the first Pairing gives the categories and the settings.
        INSERT INTO app_categories (category, weekday_minutes, weekend_minutes, mode)
            SELECT 'Browser', NULL, NULL, 'blocked' WHERE EXISTS (SELECT 1 FROM app_categories);

        -- exception: the Rule Exception. It replaces is_blocked.
        ALTER TABLE app_rules ADD COLUMN exception TEXT NOT NULL DEFAULT 'inherit' CHECK (exception IN ('inherit', 'allow', 'block'));
        UPDATE app_rules SET exception = 'block' WHERE is_blocked <> 0;
        UPDATE app_rules SET category = 'Browser', exception = 'inherit'
            WHERE match_type = 'file' AND is_blocked <> 0 AND category = 'Unknown'
            AND weekday_minutes IS NULL AND weekend_minutes IS NULL
            AND pattern COLLATE NOCASE IN (
            'chrome.exe', 'firefox.exe', 'msedge.exe', 'opera.exe', 'brave.exe', 'vivaldi.exe', 'browser.exe',
            'iexplore.exe', 'chromium.exe', 'waterfox.exe', 'librewolf.exe', 'floorp.exe', 'palemoon.exe',
            'thorium.exe', 'DuckDuckGo.exe');
        ALTER TABLE app_rules DROP COLUMN is_blocked;
        """,
    ];

    public static int CurrentVersion => Steps.Length;

    public static int ReadVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Brings the schema to <see cref="CurrentVersion"/>. Each step and its version number commit together.</summary>
    /// <param name="targetVersion">A lower version for a test of a later step; null for the current version.</param>
    public static void Migrate(SqliteConnection connection, int? targetVersion = null)
    {
        using (var wal = connection.CreateCommand())
        {
            wal.CommandText = "PRAGMA journal_mode = WAL;";
            wal.ExecuteNonQuery();
        }

        var version = ReadVersion(connection);
        if (version > CurrentVersion)
            throw new InvalidOperationException(
                $"server.db has schema version {version}, but this server knows only up to {CurrentVersion}. Use a newer image.");

        for (var next = version + 1; next <= (targetVersion ?? CurrentVersion); next++)
        {
            using var transaction = connection.BeginTransaction(deferred: false);
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = Steps[next - 1] + $"\nPRAGMA user_version = {next};";
            command.ExecuteNonQuery();
            transaction.Commit();
        }
    }
}
