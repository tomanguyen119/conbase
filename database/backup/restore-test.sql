-- =====================================================================================================================
-- CONBASE – restore drill: restores a full backup under a TEMPORARY name, checks it, reports, and drops the copy.
-- Never touches the source database. Run it on a test/standby server (or with care on production: it needs disk space).
--   sqlcmd ... -i restore-test.sql -v BackupFile="/var/opt/mssql/backup/Conbase_FULL_20261214.bak" TestDb="Conbase_RestoreTest" DataDir="/var/opt/mssql/data" KeepCopy="0"
-- KeepCopy="0" drops the copy at the end; "1" keeps it for inspection. All variables are required.
-- =====================================================================================================================
SET NOCOUNT ON;
IF DB_ID(N'$(TestDb)') IS NOT NULL THROW 50011, N'TestDb already exists: choose another name or drop it first.', 1;

DECLARE @files TABLE (LogicalName nvarchar(128), PhysicalName nvarchar(260), [Type] char(1), FileGroupName nvarchar(128), Size numeric(20,0),
    MaxSize numeric(20,0), FileId bigint, CreateLSN numeric(25,0), DropLSN numeric(25,0), UniqueId uniqueidentifier, ReadOnlyLSN numeric(25,0),
    ReadWriteLSN numeric(25,0), BackupSizeInBytes bigint, SourceBlockSize int, FileGroupId int, LogGroupGUID uniqueidentifier,
    DifferentialBaseLSN numeric(25,0), DifferentialBaseGUID uniqueidentifier, IsReadOnly bit, IsPresent bit, TDEThumbprint varbinary(32), SnapshotUrl nvarchar(360));
INSERT @files EXEC (N'RESTORE FILELISTONLY FROM DISK = N''$(BackupFile)''');

DECLARE @move nvarchar(max) = N'';
SELECT @move += N', MOVE N''' + REPLACE(LogicalName, N'''', N'''''') + N''' TO N''$(DataDir)/$(TestDb)_' + CAST(FileId AS nvarchar(10))
    + CASE [Type] WHEN 'L' THEN N'.ldf' ELSE N'.mdf' END + N''''
FROM @files;
DECLARE @sql nvarchar(max) = N'RESTORE DATABASE [$(TestDb)] FROM DISK = N''$(BackupFile)'' WITH CHECKSUM, RECOVERY, STATS = 25' + @move;
EXEC (@sql);

DBCC CHECKDB (N'$(TestDb)') WITH NO_INFOMSGS, ALL_ERRORMSGS;

EXEC (N'SELECT N''restored'' AS result, MAX(Version) AS schema_version, COUNT(*) AS migrations,
        (SELECT COUNT(*) FROM [$(TestDb)].core.Tenant) AS tenants, (SELECT COUNT(*) FROM [$(TestDb)].core.AppUser) AS users,
        (SELECT COUNT(*) FROM [$(TestDb)].doc.DocumentVersion) AS document_versions
      FROM [$(TestDb)].dbo.SchemaVersion');

IF N'$(KeepCopy)' <> N'1'
BEGIN
    ALTER DATABASE [$(TestDb)] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
    DROP DATABASE [$(TestDb)];
    PRINT N'Temporary copy dropped.';
END
