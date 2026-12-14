-- =====================================================================================================================
-- CONBASE – full database backup (run with the backup operator / migration account, NEVER the runtime account).
--   sqlcmd -S <server> -U <login> -C -b -i backup-full.sql -v Compression="COMPRESSION" DbName="Conbase" BackupFile="/var/opt/mssql/backup/Conbase_FULL_20261214.bak"
-- CHECKSUM verifies every page while writing; RESTORE VERIFYONLY re-reads the file. The file is not encrypted here:
-- store it on an encrypted volume / bucket with restricted access, or add WITH ENCRYPTION (needs a server certificate
-- whose backup must be kept separately – see docs/14-backup-recovery.md). COMPRESSION is not available on Express edition:
-- pass Compression="NO_COMPRESSION" there. (All variables are required: a :setvar default would override -v.)
-- =====================================================================================================================
SET NOCOUNT ON;
BACKUP DATABASE [$(DbName)] TO DISK = N'$(BackupFile)'
    WITH CHECKSUM, $(Compression), INIT, FORMAT, NAME = N'$(DbName) full', STATS = 25;
RESTORE VERIFYONLY FROM DISK = N'$(BackupFile)' WITH CHECKSUM;
SELECT TOP (1) database_name, backup_finish_date, type, CAST(compressed_backup_size / 1048576.0 AS decimal(18,1)) AS size_mb, has_backup_checksums
FROM msdb.dbo.backupset WHERE database_name = N'$(DbName)' ORDER BY backup_finish_date DESC;
