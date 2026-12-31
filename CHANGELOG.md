# Changelog

## v1.3.0 — 2026-12-31

- **Choose the local log folder:** the settings window now has an editable “日志目录” field, a “浏览…” folder picker, “恢复默认目录” and “应用日志设置”. `settings.json` persists an optional absolute `logDirectory`. Applying only the log settings keeps the account/provider intact and restarts the daemon. Existing logs in the old folder are left untouched; new logs go to the new folder. Invalid paths are rejected; unavailable configured directories fall back and log a warning.
- **Export logs on demand:** “导出日志…” opens a Save dialog for a local `.zip`, and `--export-logs <destination.zip>` provides the same export without the UI. The archive contains only `campusnet-*.log` from the current actual log folder plus `export-info.txt` (version, export time, folder, retention policy, file list). It never includes credentials.dat, settings.json, passwords, cookies or tickets, and never uploads anything. Choosing an existing file replaces it after a successful export.
- **Local-only controls:** log directory and retention controls are disabled during login tests/saves; the app continues bounded daily logs, 1 MiB rotation, retention-day pruning and oldest-first total-size pruning in the configured folder.
- **Build:** added .NET compression assembly references. The exe remains a single unsigned WinForms executable; no installer, service, scheduled task, telemetry or new dependency.
- **Verified:** v1.3.0 is 82,944 bytes, SHA-256 `9e4ca27962f86d50a08f8b3f0b9728321123ab0888094c7c69674caba79787e2`. Isolated `--self-test` passed (`PASS v1.3.0 selftest done`): directory persistence/normalization, invalid-path rejection, actual writes to a custom folder, log pruning, and ZIP manifest/log-only contents checked. Isolated `--export-logs` produced a 670-byte ZIP with one log plus manifest and recorded `export: success`. On the real installation the v1.2.0 daemon was stopped, the EXE upgraded, and v1.3.0 started as pid 27988 at 22:12 (`startup: internet already online`; no main window; ~35.6 MiB working set). The production `--export-logs` exit code was 0, producing a 2,238-byte ZIP containing only `export-info.txt`, the active daily log and `campusnet-legacy.log`; it recorded `export: success`. Empty/configured UI previews rendered correctly at 606×725. v1.3.0 does not change the v1.2.0 authentication flow; its controlled reconnect test and prior daemon/self-test evidence remain recorded below. No real reboot or signed-binary reputation change was claimed.

## v1.2.0 — 2026-12-31

- **Local log folder:** daily logs are written under `<EXE folder>\logs\`, by default `campusnet-YYYY-MM-DD.log`. Files stay local; no upload or telemetry. If the EXE folder is read-only, logging falls back to `%LOCALAPPDATA%\CampusNetAutoLogin\logs`.
- **Configurable retention:** keep days defaults to 7 (allowed 1–365), total size defaults to 20 MB (allowed 1–1024 MB). Both are edited in the settings window and saved in `settings.json` as `logRetentionDays` / `logMaxTotalMB`. Older settings without those fields use defaults.
- **Bounded rotation:** rotate an individual log at 1 MiB to `campusnet-YYYY-MM-DD-partNNN.log`; on each write, expired files are removed and the oldest non-active logs are removed when total size exceeds the configured cap. The active file for today is never deleted by cleanup.
- **Migration:** previous `campusnet.log` / `campusnet.log.old` beside the data files move into `logs\campusnet-legacy.log` / `campusnet-legacy-old.log`; legacy logs are also subject to the same cleanup policy. Old settings and encrypted credentials stay compatible.
- **Settings UI:** added “日志保留 ___ 天”, “最多占用 ___ MB” and “打开日志文件夹”; controls are read-only while a login test is underway. The save confirmation shows the resolved log folder and policy.
- **Self-test:** checks legacy settings defaults, log settings roundtrip, path beside EXE, expired-file deletion, size-cap oldest-first cleanup, active/newer-file retention, and that plaintext passwords are not logged.
- **Docs:** README now explains SmartScreen for the unsigned EXE and the limits of removing it. Reliable removal needs trusted code signing and reputation; do not disable SmartScreen.
- **Verified:** v1.2.0 SHA-256 `3c5a9271969873c66d419c133197d7994dcd080793c5a85fd2651747a85c6b29`, 64,000 bytes. On this machine the upgraded daemon detected a portal logout at 21:52:58, logged the three offered providers, and logged `login success: 电信 (ctcc) + internet verified` at 21:53:01; an independent Microsoft connectivity request then returned HTTP 200. Startup shortcut target checked with `--daemon`; no real reboot was performed.

## v1.1.0

- Single WinForms EXE setup wizard, DPAPI credentials, dynamic portal provider list, save-after-successful-login, Startup shortcut and silent daemon. Earlier `campusnet.log` in the data folder with 2 MB rotation.

## v1.0.0

- First pure-HTTP CAS + ePortal auto-login daemon and credential setup for the campus network.