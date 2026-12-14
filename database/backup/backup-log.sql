-- =====================================================================================================================
-- CONBASE – transaction log backup (point-in-time recovery). Requires the FULL recovery model, which is a production
-- change to plan and approve first (ALTER DATABASE ... SET RECOVERY FULL, then a new full backup starts the chain).
--   sqlcmd ... -i backup-log.sql -v DbName="Conbase" BackupFile="/var/opt/mssql/backup/Conbase_LOG_202612141500.trn"
-- =====================================================================================================================
SET NOCOUNT ON;
IF (SELECT recovery_model_desc FROM sys.databases WHERE name = N'$(DbName)') <> N'FULL'
    THROW 50010, N'Database is not in FULL recovery: log backups are not possible (see docs/14-backup-recovery.md).', 1;
BACKUP LOG [$(DbName)] TO DISK = N'$(BackupFile)' WITH CHECKSUM, INIT, FORMAT, NAME = N'$(DbName) log', STATS = 50;
RESTORE VERIFYONLY FROM DISK = N'$(BackupFile)' WITH CHECKSUM;
