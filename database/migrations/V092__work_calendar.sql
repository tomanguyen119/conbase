-- V092: Work Management – tenant working calendar ("Lịch làm việc": public holidays / company days off and compensatory working days).
-- Checked before adding it: Conbase had no holiday or working-calendar data anywhere (HrOnline mirror = employees and departments only, no leave;
-- payroll = fin.LaborCostImport amounts; the Gantt engine and recurring tasks used calendar days; accounting tax deadlines only skip weekends; the
-- workload capacity is core.Setting work.capacity = hours per day + working week days). This migration adds the one missing piece:
--   prj.WorkCalendarDay – one row per date and scope (the whole tenant, or one company that overrides the tenant row of the same date):
--     HOLIDAY = a day off (WorkingHours NULL) or a half day (WorkingHours = the hours still worked), WORKDAY = an extra / compensatory working day
--     (WorkingHours NULL = the standard hours per day). Entered by the tenant's administrators (screen, Excel/CSV import, "copy from a year") –
--     no holiday date is seeded: lunar holidays move every year and the legal calendar is decided by the authorities.
--   prj.TaskRecurrence.HolidayPolicy – what a recurring rule does when an occurrence falls on a day off: KEEP (default = the behaviour before V092),
--     SHIFT to the next working day, SKIP. The idempotency key is unchanged (RecurrenceId, OccurrenceDate = the scheduled date);
--   prj.TaskRecurrenceOccurrence.TaskDate – the date the tasks of a shifted occurrence were created for (NULL = the occurrence date).
-- The working calendar is applied to workload capacity, timesheet week capacity, the calendar view and recurring tasks; the Gantt CPM engine
-- still schedules in calendar days (holidays are only displayed there).
-- Rollback: database/rollback/V092__work_calendar.down.sql (refuses once calendar days or non-default holiday policies exist).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'prj.TaskRecurrence', N'U') IS NULL OR OBJECT_ID(N'prj.TaskRecurrenceOccurrence', N'U') IS NULL
    THROW 50092, N'V092 requires V087 (task templates and recurring tasks).', 1;
GO

IF OBJECT_ID(N'prj.WorkCalendarDay', N'U') IS NULL
CREATE TABLE prj.WorkCalendarDay (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_prj_WorkCalendarDay PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_prj_WorkCalendarDay_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    -- NULL = the whole tenant; a company row overrides the tenant row of the same date for that company
    CompanyId bigint NULL CONSTRAINT FK_prj_WorkCalendarDay_CompanyId FOREIGN KEY REFERENCES core.Company (Id),
    ScopeCompanyId AS (ISNULL(CompanyId, CONVERT(bigint, 0))) PERSISTED,
    CalendarDate date NOT NULL,
    DayType nvarchar(10) NOT NULL,
    DayName nvarchar(200) NOT NULL,
    -- HOLIDAY: hours still worked on a half day (NULL = whole day off); WORKDAY: hours of the extra working day (NULL = standard hours per day)
    WorkingHours decimal(5,2) NULL,
    Note nvarchar(500) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_prj_WorkCalendarDay_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy bigint NULL CONSTRAINT FK_prj_WorkCalendarDay_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_prj_WorkCalendarDay_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_prj_WorkCalendarDay_Type CHECK (DayType IN (N'HOLIDAY', N'WORKDAY')),
    CONSTRAINT CK_prj_WorkCalendarDay_Date CHECK (CalendarDate BETWEEN '20000101' AND '21001231'),
    -- quarter hours; a half-day holiday keeps less than a full day
    CONSTRAINT CK_prj_WorkCalendarDay_Hours CHECK (WorkingHours IS NULL OR (WorkingHours >= 0.25 AND WorkingHours <= 24 AND WorkingHours * 4 = FLOOR(WorkingHours * 4)
        AND (DayType = N'WORKDAY' OR WorkingHours < 24)))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_prj_WorkCalendarDay_ScopeDate' AND object_id = OBJECT_ID(N'prj.WorkCalendarDay'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_prj_WorkCalendarDay_ScopeDate ON prj.WorkCalendarDay (TenantId, ScopeCompanyId, CalendarDate);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_WorkCalendarDay_TenantDate' AND object_id = OBJECT_ID(N'prj.WorkCalendarDay'))
    CREATE NONCLUSTERED INDEX IX_prj_WorkCalendarDay_TenantDate ON prj.WorkCalendarDay (TenantId, CalendarDate) INCLUDE (CompanyId, DayType, WorkingHours);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_prj_WorkCalendarDay_CompanyId' AND object_id = OBJECT_ID(N'prj.WorkCalendarDay'))
    CREATE NONCLUSTERED INDEX IX_prj_WorkCalendarDay_CompanyId ON prj.WorkCalendarDay (CompanyId) WHERE CompanyId IS NOT NULL;
GO

-- ---- recurring tasks: what to do on a day off (existing tables, additive) -----------------------------------------------------------------
IF COL_LENGTH(N'prj.TaskRecurrence', N'HolidayPolicy') IS NULL
    ALTER TABLE prj.TaskRecurrence ADD HolidayPolicy nvarchar(10) NOT NULL
        CONSTRAINT DF_prj_TaskRecurrence_HolidayPolicy DEFAULT (N'KEEP') WITH VALUES;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_prj_TaskRecurrence_HolidayPolicy')
    ALTER TABLE prj.TaskRecurrence ADD CONSTRAINT CK_prj_TaskRecurrence_HolidayPolicy CHECK (HolidayPolicy IN (N'KEEP', N'SHIFT', N'SKIP'));
GO
IF COL_LENGTH(N'prj.TaskRecurrenceOccurrence', N'TaskDate') IS NULL
    ALTER TABLE prj.TaskRecurrenceOccurrence ADD TaskDate date NULL;
GO
