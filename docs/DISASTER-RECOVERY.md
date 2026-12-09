# DISASTER RECOVERY & BACKUP VERIFICATION GUIDE

## Backup Strategy
- **Source of Truth**: PostgreSQL relational database (bookings, factory topology, road graphs, dispatch rules, OTP verification hashes, tracking history, alerts, integration checkpoints, and audit logs).
- **Backup Format**: PostgreSQL custom binary archive (`pg_dump -F c -b`) capturing full schema, indexes, constraints, and row data consistently across tables.
- **Automation Script**: [`backup-restore-postgres.ps1`](file:///c:/Users/gsven/mheBookingApp/infrastructure/scripts/backup-restore-postgres.ps1).

## Running Backup & Clean Recovery Verification
```powershell
.\infrastructure\scripts\backup-restore-postgres.ps1 `
  -PgBinDir "C:\Program Files\PostgreSQL\18\bin" `
  -HostName "127.0.0.1" -Port 5432 -Username "postgres" `
  -SourceDatabase "mhe_booking" `
  -RestoreDatabase "mhe_booking_dr_verify" `
  -BackupFilePath "C:\backups\mhe_booking_$(Get-Date -Format yyyyMMddHHmm).dump"
```

## Recovery Procedure
1. Provision a clean PostgreSQL database instance (matching PostgreSQL 17/18 compatibility).
2. Restore the latest verified `.dump` binary using `pg_restore --no-owner --no-privileges -d <target_db> <dump_file>`.
3. Verify table schema migrations (`__EFMigrationsHistory`) and row-count parity on `factories`, `mhe_assets`, `drivers`, `bookings`, and `audit_logs`.
4. Point `ConnectionStrings__DefaultConnection` at the restored host, confirm `/health/ready` returns `200 Healthy` (Database + `DynamicDispatchWorker` + Circuit Breakers), and resume dispatch.

## Measured DR Verification Result (Local Host Test)
Executed automatically in [`Phase12ProductionAndDrTests.PostgresBackupAndRestore_PreservesFullSchemaAndExactRowParity`](file:///c:/Users/gsven/mheBookingApp/backend/tests/MHE.IntegrationTests/Phase12ProductionAndDrTests.cs) using PostgreSQL 18.6 (`pg_dump.exe` / `pg_restore.exe`):
- **Backup Size**: `140,477 bytes`
- **Backup Duration (`pg_dump`)**: `868 ms`
- **Restore Duration (`createdb` + `pg_restore`)**: `2,846 ms`
- **Parity Result**: Exact row-count and EF Core query parity verified (`Factories`, `MheTypes`, `MheAssets`, `Bookings`, `AuditLogs`).
