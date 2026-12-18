-- V083: each enterprise (tenant) signs in on its own link. core.TenantHost maps a host name (the link's domain, e.g. abc.conbase.vn) to its tenant;
-- the sign-in screens no longer ask for an enterprise code: the API resolves the tenant from the request's host. Host names are stored lower case,
-- without port or trailing dot, unique across all tenants (one link → one enterprise; an enterprise may have several links).
-- Nothing is inserted here: production mapping is an operator step (docs/13). Rollback: database/rollback/V083__tenant_host.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'core.TenantHost', N'U') IS NULL
CREATE TABLE core.TenantHost (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_core_TenantHost PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_core_TenantHost_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    HostName nvarchar(253) COLLATE Latin1_General_100_BIN2 NOT NULL, -- binary: the lower-case / character checks must not be case-insensitive
    IsActive bit NOT NULL CONSTRAINT DF_core_TenantHost_IsActive DEFAULT (1),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_core_TenantHost_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CONSTRAINT UQ_core_TenantHost_HostName UNIQUE (HostName),
    CONSTRAINT CK_core_TenantHost_HostName CHECK (LEN(HostName) BETWEEN 1 AND 253 AND HostName = LOWER(HostName) AND HostName NOT LIKE N'%[^a-z0-9.-]%'
        AND HostName NOT LIKE N'.%' AND HostName NOT LIKE N'%.')
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_TenantHost_TenantId' AND object_id = OBJECT_ID(N'core.TenantHost'))
    CREATE NONCLUSTERED INDEX IX_core_TenantHost_TenantId ON core.TenantHost (TenantId);
GO
