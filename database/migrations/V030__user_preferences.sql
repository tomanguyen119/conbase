-- Per-user preferences (first use: the user's own menu layout, key "nav.layout").
--   * One row per (tenant, user, key); the value is a small JSON document validated by the API (whitelisted keys, size and shape).
--   * Tenant and user always come from the authenticated identity, never from the client.
-- Nothing here stores passwords, codes, tokens or secrets. Rollback: database/rollback/V030__user_preferences.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'core.UserPreference', N'U') IS NULL
CREATE TABLE core.UserPreference (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_core_UserPreference PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_core_UserPreference_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    UserId bigint NOT NULL CONSTRAINT FK_core_UserPreference_UserId FOREIGN KEY REFERENCES core.AppUser (Id),
    PrefKey nvarchar(50) NOT NULL,
    PrefValue nvarchar(max) NOT NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_core_UserPreference_CreatedAt DEFAULT (sysutcdatetime()),
    UpdatedAt datetime2(3) NULL,
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_core_UserPreference_Value CHECK (ISJSON(PrefValue) = 1 AND LEN(PrefValue) <= 32000)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_core_UserPreference_1' AND object_id = OBJECT_ID(N'core.UserPreference'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_core_UserPreference_1 ON core.UserPreference (TenantId, UserId, PrefKey);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_UserPreference_UserId' AND object_id = OBJECT_ID(N'core.UserPreference'))
    CREATE NONCLUSTERED INDEX IX_core_UserPreference_UserId ON core.UserPreference (UserId);
GO
