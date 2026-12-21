-- Rollback V125 (D6-04): bỏ schema res (tổ đội, ca, chấm công).
-- Từ chối (THROW) khi đã có dữ liệu người dùng: tổ đội, ca hoặc chấm công (kể cả đã xóa mềm – còn là lịch sử chi phí khoán) – rollback sẽ làm mất.
-- Phải chạy rollback V126 trước (prj.ProjectTask.CrewId tham chiếu res.Crew).
-- Guard and changes are one batch (the THROW stops it). Run with the migration login: sqlcmd -b -I -i V125__site_crews_attendance.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF COL_LENGTH(N'prj.ProjectTask', N'CrewId') IS NOT NULL
    THROW 50125, N'V125 rollback refused: roll back V126 first (prj.ProjectTask.CrewId references res.Crew).', 1;
IF OBJECT_ID(N'res.Crew', N'U') IS NOT NULL
    EXEC (N'IF EXISTS (SELECT 1 FROM res.Crew) OR EXISTS (SELECT 1 FROM res.Shift) OR EXISTS (SELECT 1 FROM res.CrewAttendance)
        THROW 50125, N''V125 rollback refused: crews, shifts or crew attendance exist (res.*).'', 1;');
BEGIN TRANSACTION;
IF OBJECT_ID(N'res.CrewAttendanceLine', N'U') IS NOT NULL DROP TABLE res.CrewAttendanceLine;
IF OBJECT_ID(N'res.CrewAttendance', N'U') IS NOT NULL DROP TABLE res.CrewAttendance;
IF OBJECT_ID(N'res.CrewMember', N'U') IS NOT NULL DROP TABLE res.CrewMember;
IF OBJECT_ID(N'res.Crew', N'U') IS NOT NULL DROP TABLE res.Crew;
IF OBJECT_ID(N'res.Shift', N'U') IS NOT NULL DROP TABLE res.Shift;
DELETE dbo.SchemaVersion WHERE Version = 125;
COMMIT;
GO
IF SCHEMA_ID(N'res') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.objects WHERE schema_id = SCHEMA_ID(N'res'))
    EXEC (N'DROP SCHEMA res');
GO
