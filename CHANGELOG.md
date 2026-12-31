# Changelog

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