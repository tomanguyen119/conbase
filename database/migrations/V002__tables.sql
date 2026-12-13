-- =============================================================================
-- CONBASE – V002 tables
-- GENERATED from database/model/conbase.model.mjs – DO NOT EDIT BY HAND
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'core.Tenant', N'U') IS NULL
CREATE TABLE [core].[Tenant] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_Tenant] PRIMARY KEY CLUSTERED,
    [TenantCode] nvarchar(50) NOT NULL,
    [TenantName] nvarchar(255) NOT NULL,
    [TaxCode] nvarchar(20) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_core_Tenant_Status] DEFAULT ('ACTIVE'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_Tenant_CreatedAt] DEFAULT (sysutcdatetime()),
    CONSTRAINT [CK_core_Tenant_Status] CHECK ([Status] IN (N'ACTIVE', N'SUSPENDED', N'CLOSED'))
);
GO
IF OBJECT_ID(N'core.Currency', N'U') IS NULL
CREATE TABLE [core].[Currency] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_Currency] PRIMARY KEY CLUSTERED,
    [CurrencyCode] nvarchar(3) NOT NULL,
    [CurrencyName] nvarchar(100) NOT NULL,
    [DecimalPlaces] smallint NOT NULL CONSTRAINT [DF_core_Currency_DecimalPlaces] DEFAULT (0)
);
GO
IF OBJECT_ID(N'core.Country', N'U') IS NULL
CREATE TABLE [core].[Country] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_Country] PRIMARY KEY CLUSTERED,
    [CountryCode] nvarchar(2) NOT NULL,
    [CountryName] nvarchar(100) NOT NULL
);
GO
IF OBJECT_ID(N'core.Company', N'U') IS NULL
CREATE TABLE [core].[Company] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_Company] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyCode] nvarchar(50) NOT NULL,
    [CompanyName] nvarchar(255) NOT NULL,
    [ShortName] nvarchar(100) NULL,
    [TaxCode] nvarchar(20) NULL,
    [Address] nvarchar(500) NULL,
    [Phone] nvarchar(30) NULL,
    [Email] nvarchar(255) NULL,
    [ParentCompanyId] bigint NULL,
    [BaseCurrencyId] bigint NOT NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_core_Company_Status] DEFAULT ('ACTIVE'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_Company_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_core_Company_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_core_Company_Status] CHECK ([Status] IN (N'ACTIVE', N'INACTIVE'))
);
GO
IF OBJECT_ID(N'core.Branch', N'U') IS NULL
CREATE TABLE [core].[Branch] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_Branch] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [BranchCode] nvarchar(50) NOT NULL,
    [BranchName] nvarchar(255) NOT NULL,
    [Address] nvarchar(500) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_core_Branch_Status] DEFAULT ('ACTIVE'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_Branch_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_core_Branch_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_core_Branch_Status] CHECK ([Status] IN (N'ACTIVE', N'INACTIVE'))
);
GO
IF OBJECT_ID(N'core.Department', N'U') IS NULL
CREATE TABLE [core].[Department] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_Department] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [DepartmentCode] nvarchar(50) NOT NULL,
    [DepartmentName] nvarchar(255) NOT NULL,
    [ParentDepartmentId] bigint NULL,
    [BranchId] bigint NULL,
    [HeadUserId] bigint NULL,
    [HrOnlineRef] nvarchar(100) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_core_Department_Status] DEFAULT ('ACTIVE'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_Department_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_core_Department_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_core_Department_Status] CHECK ([Status] IN (N'ACTIVE', N'INACTIVE'))
);
GO
IF OBJECT_ID(N'core.Partner', N'U') IS NULL
CREATE TABLE [core].[Partner] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_Partner] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [PartnerCode] nvarchar(50) NOT NULL,
    [PartnerName] nvarchar(255) NOT NULL,
    [ShortName] nvarchar(100) NULL,
    [PartnerType] nvarchar(30) NOT NULL CONSTRAINT [DF_core_Partner_PartnerType] DEFAULT ('ORGANIZATION'),
    [TaxCode] nvarchar(20) NULL,
    [Address] nvarchar(500) NULL,
    [CountryId] bigint NULL,
    [Phone] nvarchar(30) NULL,
    [Email] nvarchar(255) NULL,
    [Website] nvarchar(255) NULL,
    [LegalRepresentative] nvarchar(150) NULL,
    [IsCustomer] bit NOT NULL CONSTRAINT [DF_core_Partner_IsCustomer] DEFAULT (0),
    [IsInvestor] bit NOT NULL CONSTRAINT [DF_core_Partner_IsInvestor] DEFAULT (0),
    [IsSupplier] bit NOT NULL CONSTRAINT [DF_core_Partner_IsSupplier] DEFAULT (0),
    [IsSubcontractor] bit NOT NULL CONSTRAINT [DF_core_Partner_IsSubcontractor] DEFAULT (0),
    [IsCompetitor] bit NOT NULL CONSTRAINT [DF_core_Partner_IsCompetitor] DEFAULT (0),
    [SourceId] bigint NULL,
    [Note] nvarchar(max) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_core_Partner_Status] DEFAULT ('ACTIVE'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_Partner_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_core_Partner_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_core_Partner_PartnerType] CHECK ([PartnerType] IN (N'ORGANIZATION', N'INDIVIDUAL')),
    CONSTRAINT [CK_core_Partner_Status] CHECK ([Status] IN (N'ACTIVE', N'INACTIVE', N'BLACKLISTED'))
);
GO
IF OBJECT_ID(N'core.PartnerContact', N'U') IS NULL
CREATE TABLE [core].[PartnerContact] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_PartnerContact] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [PartnerId] bigint NOT NULL,
    [FullName] nvarchar(150) NOT NULL,
    [Position] nvarchar(100) NULL,
    [Phone] nvarchar(30) NULL,
    [Email] nvarchar(255) NULL,
    [IsPrimary] bit NOT NULL CONSTRAINT [DF_core_PartnerContact_IsPrimary] DEFAULT (0),
    [IsActive] bit NOT NULL CONSTRAINT [DF_core_PartnerContact_IsActive] DEFAULT (1),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_PartnerContact_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'core.PartnerBankAccount', N'U') IS NULL
CREATE TABLE [core].[PartnerBankAccount] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_PartnerBankAccount] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [PartnerId] bigint NOT NULL,
    [BankName] nvarchar(150) NOT NULL,
    [BankBranch] nvarchar(150) NULL,
    [AccountNo] nvarchar(50) NOT NULL,
    [AccountName] nvarchar(150) NOT NULL,
    [IsDefault] bit NOT NULL CONSTRAINT [DF_core_PartnerBankAccount_IsDefault] DEFAULT (0),
    [IsActive] bit NOT NULL CONSTRAINT [DF_core_PartnerBankAccount_IsActive] DEFAULT (1),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_PartnerBankAccount_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'core.PartnerEvaluation', N'U') IS NULL
CREATE TABLE [core].[PartnerEvaluation] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_PartnerEvaluation] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [PartnerId] bigint NOT NULL,
    [ProjectId] bigint NULL,
    [ContractId] bigint NULL,
    [EvaluationDate] date NOT NULL,
    [QualityScore] decimal(18,4) NULL,
    [ScheduleScore] decimal(18,4) NULL,
    [FinancialScore] decimal(18,4) NULL,
    [SafetyScore] decimal(18,4) NULL,
    [ServiceScore] decimal(18,4) NULL,
    [OverallScore] decimal(18,4) NULL,
    [Comment] nvarchar(max) NULL,
    [EvaluatorUserId] bigint NOT NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_PartnerEvaluation_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_core_PartnerEvaluation_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_core_PartnerEvaluation_1] CHECK (OverallScore IS NULL OR OverallScore BETWEEN 0 AND 100)
);
GO
IF OBJECT_ID(N'core.AppUser', N'U') IS NULL
CREATE TABLE [core].[AppUser] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_AppUser] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [UserName] nvarchar(100) NOT NULL,
    [Email] nvarchar(255) NOT NULL,
    [NormalizedEmail] nvarchar(255) NOT NULL,
    [PasswordHash] nvarchar(500) NOT NULL,
    [FullName] nvarchar(150) NOT NULL,
    [Phone] nvarchar(30) NULL,
    [UserType] nvarchar(30) NOT NULL CONSTRAINT [DF_core_AppUser_UserType] DEFAULT ('INTERNAL'),
    [PartnerId] bigint NULL,
    [DefaultCompanyId] bigint NULL,
    [DepartmentId] bigint NULL,
    [HrOnlineEmployeeRef] nvarchar(100) NULL,
    [IsTenantAdmin] bit NOT NULL CONSTRAINT [DF_core_AppUser_IsTenantAdmin] DEFAULT (0),
    [IsLocked] bit NOT NULL CONSTRAINT [DF_core_AppUser_IsLocked] DEFAULT (0),
    [FailedLoginCount] int NOT NULL CONSTRAINT [DF_core_AppUser_FailedLoginCount] DEFAULT (0),
    [LockoutEndAt] datetime2(3) NULL,
    [LastLoginAt] datetime2(3) NULL,
    [MustChangePassword] bit NOT NULL CONSTRAINT [DF_core_AppUser_MustChangePassword] DEFAULT (0),
    [SecurityStamp] uniqueidentifier NOT NULL CONSTRAINT [DF_core_AppUser_SecurityStamp] DEFAULT (newid()),
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_core_AppUser_Status] DEFAULT ('ACTIVE'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_AppUser_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_core_AppUser_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_core_AppUser_UserType] CHECK ([UserType] IN (N'INTERNAL', N'SUPPLIER', N'SUBCONTRACTOR', N'SYSTEM')),
    CONSTRAINT [CK_core_AppUser_Status] CHECK ([Status] IN (N'ACTIVE', N'INACTIVE')),
    CONSTRAINT [CK_core_AppUser_1] CHECK (UserType = 'INTERNAL' OR UserType = 'SYSTEM' OR PartnerId IS NOT NULL)
);
GO
IF OBJECT_ID(N'core.UserCompany', N'U') IS NULL
CREATE TABLE [core].[UserCompany] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_UserCompany] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [UserId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [IsDefault] bit NOT NULL CONSTRAINT [DF_core_UserCompany_IsDefault] DEFAULT (0),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_UserCompany_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'core.Role', N'U') IS NULL
CREATE TABLE [core].[Role] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_Role] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [RoleCode] nvarchar(50) NOT NULL,
    [RoleName] nvarchar(255) NOT NULL,
    [Description] nvarchar(500) NULL,
    [IsSystem] bit NOT NULL CONSTRAINT [DF_core_Role_IsSystem] DEFAULT (0),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_Role_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_core_Role_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'core.Permission', N'U') IS NULL
CREATE TABLE [core].[Permission] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_Permission] PRIMARY KEY CLUSTERED,
    [PermissionCode] nvarchar(150) NOT NULL,
    [ModuleCode] nvarchar(50) NOT NULL,
    [FeatureCode] nvarchar(50) NOT NULL,
    [ActionCode] nvarchar(50) NOT NULL,
    [Description] nvarchar(500) NULL
);
GO
IF OBJECT_ID(N'core.RolePermission', N'U') IS NULL
CREATE TABLE [core].[RolePermission] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_RolePermission] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [RoleId] bigint NOT NULL,
    [PermissionId] bigint NOT NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_RolePermission_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'core.UserGroup', N'U') IS NULL
CREATE TABLE [core].[UserGroup] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_UserGroup] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [GroupCode] nvarchar(50) NOT NULL,
    [GroupName] nvarchar(255) NOT NULL,
    [Description] nvarchar(500) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_UserGroup_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_core_UserGroup_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'core.UserGroupMember', N'U') IS NULL
CREATE TABLE [core].[UserGroupMember] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_UserGroupMember] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [GroupId] bigint NOT NULL,
    [UserId] bigint NOT NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_UserGroupMember_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'core.RoleAssignment', N'U') IS NULL
CREATE TABLE [core].[RoleAssignment] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_RoleAssignment] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [UserId] bigint NULL,
    [GroupId] bigint NULL,
    [RoleId] bigint NOT NULL,
    [ScopeType] nvarchar(30) NOT NULL,
    [CompanyId] bigint NULL,
    [BranchId] bigint NULL,
    [DepartmentId] bigint NULL,
    [ProjectId] bigint NULL,
    [ValidFrom] date NULL,
    [ValidTo] date NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_RoleAssignment_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_core_RoleAssignment_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_core_RoleAssignment_ScopeType] CHECK ([ScopeType] IN (N'TENANT', N'COMPANY', N'BRANCH', N'DEPARTMENT', N'PROJECT', N'ASSIGNED_PROJECTS', N'OWN')),
    CONSTRAINT [CK_core_RoleAssignment_1] CHECK ((UserId IS NOT NULL AND GroupId IS NULL) OR (UserId IS NULL AND GroupId IS NOT NULL)),
    CONSTRAINT [CK_core_RoleAssignment_2] CHECK (ScopeType <> 'COMPANY' OR CompanyId IS NOT NULL),
    CONSTRAINT [CK_core_RoleAssignment_3] CHECK (ScopeType <> 'BRANCH' OR BranchId IS NOT NULL),
    CONSTRAINT [CK_core_RoleAssignment_4] CHECK (ScopeType <> 'DEPARTMENT' OR DepartmentId IS NOT NULL),
    CONSTRAINT [CK_core_RoleAssignment_5] CHECK (ScopeType <> 'PROJECT' OR ProjectId IS NOT NULL)
);
GO
IF OBJECT_ID(N'core.RefreshToken', N'U') IS NULL
CREATE TABLE [core].[RefreshToken] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_RefreshToken] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [UserId] bigint NOT NULL,
    [TokenHash] nvarchar(128) NOT NULL,
    [FamilyId] uniqueidentifier NOT NULL,
    [ExpiresAt] datetime2(3) NOT NULL,
    [CreatedByIp] nvarchar(64) NULL,
    [RevokedAt] datetime2(3) NULL,
    [RevokedReason] nvarchar(100) NULL,
    [ReplacedByTokenId] bigint NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_RefreshToken_CreatedAt] DEFAULT (sysutcdatetime())
);
GO
IF OBJECT_ID(N'core.LoginLog', N'U') IS NULL
CREATE TABLE [core].[LoginLog] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_LoginLog] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [UserId] bigint NULL,
    [UserName] nvarchar(255) NOT NULL,
    [IsSuccess] bit NOT NULL,
    [FailureReason] nvarchar(100) NULL,
    [IpAddress] nvarchar(64) NULL,
    [UserAgent] nvarchar(500) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_LoginLog_CreatedAt] DEFAULT (sysutcdatetime())
);
GO
IF OBJECT_ID(N'core.AuditLog', N'U') IS NULL
CREATE TABLE [core].[AuditLog] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_AuditLog] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NULL,
    [UserId] bigint NULL,
    [Action] nvarchar(50) NOT NULL,
    [EntityName] nvarchar(100) NOT NULL,
    [EntityId] bigint NULL,
    [BeforeJson] nvarchar(max) NULL,
    [AfterJson] nvarchar(max) NULL,
    [IpAddress] nvarchar(64) NULL,
    [CorrelationId] nvarchar(64) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_AuditLog_CreatedAt] DEFAULT (sysutcdatetime())
);
GO
IF OBJECT_ID(N'core.LookupType', N'U') IS NULL
CREATE TABLE [core].[LookupType] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_LookupType] PRIMARY KEY CLUSTERED,
    [TypeCode] nvarchar(50) NOT NULL,
    [TypeName] nvarchar(255) NOT NULL,
    [IsSystem] bit NOT NULL CONSTRAINT [DF_core_LookupType_IsSystem] DEFAULT (1)
);
GO
IF OBJECT_ID(N'core.LookupValue', N'U') IS NULL
CREATE TABLE [core].[LookupValue] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_LookupValue] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NULL,
    [LookupTypeId] bigint NOT NULL,
    [ValueCode] nvarchar(50) NOT NULL,
    [ValueName] nvarchar(255) NOT NULL,
    [SortOrder] int NOT NULL CONSTRAINT [DF_core_LookupValue_SortOrder] DEFAULT (0),
    [IsActive] bit NOT NULL CONSTRAINT [DF_core_LookupValue_IsActive] DEFAULT (1)
);
GO
IF OBJECT_ID(N'core.Setting', N'U') IS NULL
CREATE TABLE [core].[Setting] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_Setting] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NULL,
    [SettingKey] nvarchar(150) NOT NULL,
    [SettingValue] nvarchar(max) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_Setting_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_core_Setting_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'core.NumberSequence', N'U') IS NULL
CREATE TABLE [core].[NumberSequence] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_NumberSequence] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [SequenceCode] nvarchar(50) NOT NULL,
    [PeriodKey] nvarchar(10) NOT NULL CONSTRAINT [DF_core_NumberSequence_PeriodKey] DEFAULT (''),
    [Prefix] nvarchar(20) NOT NULL,
    [Padding] smallint NOT NULL CONSTRAINT [DF_core_NumberSequence_Padding] DEFAULT (5),
    [CurrentValue] bigint NOT NULL CONSTRAINT [DF_core_NumberSequence_CurrentValue] DEFAULT (0),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_NumberSequence_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'core.FiscalPeriod', N'U') IS NULL
CREATE TABLE [core].[FiscalPeriod] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_FiscalPeriod] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [PeriodCode] nvarchar(10) NOT NULL,
    [StartDate] date NOT NULL,
    [EndDate] date NOT NULL,
    [IsClosed] bit NOT NULL CONSTRAINT [DF_core_FiscalPeriod_IsClosed] DEFAULT (0),
    [ClosedAt] datetime2(3) NULL,
    [ClosedBy] bigint NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_FiscalPeriod_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_core_FiscalPeriod_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_core_FiscalPeriod_1] CHECK (EndDate >= StartDate)
);
GO
IF OBJECT_ID(N'core.Notification', N'U') IS NULL
CREATE TABLE [core].[Notification] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_Notification] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [UserId] bigint NOT NULL,
    [Category] nvarchar(50) NOT NULL,
    [Title] nvarchar(255) NOT NULL,
    [Body] nvarchar(2000) NULL,
    [EntityName] nvarchar(100) NULL,
    [EntityId] bigint NULL,
    [IsRead] bit NOT NULL CONSTRAINT [DF_core_Notification_IsRead] DEFAULT (0),
    [ReadAt] datetime2(3) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_Notification_CreatedAt] DEFAULT (sysutcdatetime())
);
GO
IF OBJECT_ID(N'core.NotificationTemplate', N'U') IS NULL
CREATE TABLE [core].[NotificationTemplate] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_NotificationTemplate] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [TemplateCode] nvarchar(50) NOT NULL,
    [Channel] nvarchar(30) NOT NULL,
    [Subject] nvarchar(255) NULL,
    [Body] nvarchar(max) NOT NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_NotificationTemplate_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_core_NotificationTemplate_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_core_NotificationTemplate_Channel] CHECK ([Channel] IN (N'EMAIL', N'SMS', N'INAPP'))
);
GO
IF OBJECT_ID(N'core.OutboxMessage', N'U') IS NULL
CREATE TABLE [core].[OutboxMessage] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_OutboxMessage] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [Channel] nvarchar(30) NOT NULL,
    [Recipient] nvarchar(255) NOT NULL,
    [Subject] nvarchar(255) NULL,
    [Body] nvarchar(max) NOT NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_core_OutboxMessage_Status] DEFAULT ('PENDING'),
    [Attempts] int NOT NULL CONSTRAINT [DF_core_OutboxMessage_Attempts] DEFAULT (0),
    [NextAttemptAt] datetime2(3) NULL,
    [SentAt] datetime2(3) NULL,
    [LastError] nvarchar(2000) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_OutboxMessage_CreatedAt] DEFAULT (sysutcdatetime()),
    CONSTRAINT [CK_core_OutboxMessage_Channel] CHECK ([Channel] IN (N'EMAIL', N'SMS')),
    CONSTRAINT [CK_core_OutboxMessage_Status] CHECK ([Status] IN (N'PENDING', N'SENT', N'FAILED'))
);
GO
IF OBJECT_ID(N'core.IntegrationEndpoint', N'U') IS NULL
CREATE TABLE [core].[IntegrationEndpoint] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_IntegrationEndpoint] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [EndpointCode] nvarchar(50) NOT NULL,
    [EndpointName] nvarchar(255) NOT NULL,
    [SystemType] nvarchar(30) NOT NULL,
    [BaseUrl] nvarchar(500) NULL,
    [AuthType] nvarchar(30) NOT NULL CONSTRAINT [DF_core_IntegrationEndpoint_AuthType] DEFAULT ('NONE'),
    [SecretEncrypted] nvarchar(2000) NULL,
    [IsActive] bit NOT NULL CONSTRAINT [DF_core_IntegrationEndpoint_IsActive] DEFAULT (1),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_IntegrationEndpoint_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_core_IntegrationEndpoint_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_core_IntegrationEndpoint_SystemType] CHECK ([SystemType] IN (N'HRONLINE', N'ACCOUNTING', N'BANK', N'EMAIL', N'SMS', N'AI', N'OTHER')),
    CONSTRAINT [CK_core_IntegrationEndpoint_AuthType] CHECK ([AuthType] IN (N'NONE', N'API_KEY', N'OAUTH2', N'BASIC'))
);
GO
IF OBJECT_ID(N'core.ApiClient', N'U') IS NULL
CREATE TABLE [core].[ApiClient] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_core_ApiClient] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [ClientId] nvarchar(100) NOT NULL,
    [ClientName] nvarchar(255) NOT NULL,
    [ClientSecretHash] nvarchar(500) NOT NULL,
    [Scopes] nvarchar(2000) NULL,
    [IsActive] bit NOT NULL CONSTRAINT [DF_core_ApiClient_IsActive] DEFAULT (1),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_core_ApiClient_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_core_ApiClient_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'wf.WorkflowDefinition', N'U') IS NULL
CREATE TABLE [wf].[WorkflowDefinition] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_wf_WorkflowDefinition] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [WorkflowCode] nvarchar(50) NOT NULL,
    [WorkflowName] nvarchar(255) NOT NULL,
    [DocumentType] nvarchar(50) NOT NULL,
    [CompanyId] bigint NULL,
    [BranchId] bigint NULL,
    [ProjectId] bigint NULL,
    [MinAmount] decimal(19,4) NULL,
    [MaxAmount] decimal(19,4) NULL,
    [Priority] int NOT NULL CONSTRAINT [DF_wf_WorkflowDefinition_Priority] DEFAULT (0),
    [VersionNo] int NOT NULL CONSTRAINT [DF_wf_WorkflowDefinition_VersionNo] DEFAULT (1),
    [IsActive] bit NOT NULL CONSTRAINT [DF_wf_WorkflowDefinition_IsActive] DEFAULT (1),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_wf_WorkflowDefinition_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_wf_WorkflowDefinition_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'wf.WorkflowStep', N'U') IS NULL
CREATE TABLE [wf].[WorkflowStep] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_wf_WorkflowStep] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [DefinitionId] bigint NOT NULL,
    [StepNo] int NOT NULL,
    [StepName] nvarchar(255) NOT NULL,
    [ApprovalMode] nvarchar(30) NOT NULL CONSTRAINT [DF_wf_WorkflowStep_ApprovalMode] DEFAULT ('ANY'),
    [ApproverType] nvarchar(30) NOT NULL,
    [ApproverRoleId] bigint NULL,
    [ApproverUserId] bigint NULL,
    [MinAmount] decimal(19,4) NULL,
    [SlaHours] int NULL,
    [AllowDelegate] bit NOT NULL CONSTRAINT [DF_wf_WorkflowStep_AllowDelegate] DEFAULT (1),
    [EscalateToRoleId] bigint NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_wf_WorkflowStep_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_wf_WorkflowStep_ApprovalMode] CHECK ([ApprovalMode] IN (N'ANY', N'ALL')),
    CONSTRAINT [CK_wf_WorkflowStep_ApproverType] CHECK ([ApproverType] IN (N'ROLE', N'USER', N'PROJECT_MANAGER', N'DEPARTMENT_HEAD', N'REQUESTER_MANAGER')),
    CONSTRAINT [CK_wf_WorkflowStep_1] CHECK (ApproverType <> 'ROLE' OR ApproverRoleId IS NOT NULL),
    CONSTRAINT [CK_wf_WorkflowStep_2] CHECK (ApproverType <> 'USER' OR ApproverUserId IS NOT NULL)
);
GO
IF OBJECT_ID(N'wf.WorkflowInstance', N'U') IS NULL
CREATE TABLE [wf].[WorkflowInstance] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_wf_WorkflowInstance] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [DefinitionId] bigint NOT NULL,
    [DocumentType] nvarchar(50) NOT NULL,
    [DocumentId] bigint NOT NULL,
    [DocumentNo] nvarchar(50) NULL,
    [Title] nvarchar(255) NULL,
    [Amount] decimal(19,4) NULL,
    [ProjectId] bigint NULL,
    [CurrentStepNo] int NOT NULL,
    [SubmittedBy] bigint NOT NULL,
    [SubmittedAt] datetime2(3) NOT NULL,
    [CompletedAt] datetime2(3) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_wf_WorkflowInstance_Status] DEFAULT ('PENDING'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_wf_WorkflowInstance_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_wf_WorkflowInstance_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_wf_WorkflowInstance_Status] CHECK ([Status] IN (N'PENDING', N'APPROVED', N'REJECTED', N'RETURNED', N'CANCELLED'))
);
GO
IF OBJECT_ID(N'wf.WorkflowTask', N'U') IS NULL
CREATE TABLE [wf].[WorkflowTask] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_wf_WorkflowTask] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [InstanceId] bigint NOT NULL,
    [StepId] bigint NOT NULL,
    [StepNo] int NOT NULL,
    [AssigneeUserId] bigint NOT NULL,
    [DelegatedFromUserId] bigint NULL,
    [DueAt] datetime2(3) NULL,
    [ActedAt] datetime2(3) NULL,
    [Comment] nvarchar(2000) NULL,
    [ReminderCount] int NOT NULL CONSTRAINT [DF_wf_WorkflowTask_ReminderCount] DEFAULT (0),
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_wf_WorkflowTask_Status] DEFAULT ('PENDING'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_wf_WorkflowTask_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_wf_WorkflowTask_Status] CHECK ([Status] IN (N'PENDING', N'APPROVED', N'REJECTED', N'RETURNED', N'SKIPPED', N'CANCELLED'))
);
GO
IF OBJECT_ID(N'wf.WorkflowHistory', N'U') IS NULL
CREATE TABLE [wf].[WorkflowHistory] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_wf_WorkflowHistory] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [InstanceId] bigint NOT NULL,
    [TaskId] bigint NULL,
    [Action] nvarchar(30) NOT NULL,
    [ActorUserId] bigint NULL,
    [Comment] nvarchar(2000) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_wf_WorkflowHistory_CreatedAt] DEFAULT (sysutcdatetime()),
    CONSTRAINT [CK_wf_WorkflowHistory_Action] CHECK ([Action] IN (N'SUBMIT', N'APPROVE', N'REJECT', N'RETURN', N'DELEGATE', N'ESCALATE', N'CANCEL', N'COMMENT', N'REMIND'))
);
GO
IF OBJECT_ID(N'wf.ApprovalDelegation', N'U') IS NULL
CREATE TABLE [wf].[ApprovalDelegation] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_wf_ApprovalDelegation] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [FromUserId] bigint NOT NULL,
    [ToUserId] bigint NOT NULL,
    [DocumentType] nvarchar(50) NULL,
    [StartDate] date NOT NULL,
    [EndDate] date NOT NULL,
    [IsActive] bit NOT NULL CONSTRAINT [DF_wf_ApprovalDelegation_IsActive] DEFAULT (1),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_wf_ApprovalDelegation_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_wf_ApprovalDelegation_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_wf_ApprovalDelegation_1] CHECK (EndDate >= StartDate),
    CONSTRAINT [CK_wf_ApprovalDelegation_2] CHECK (FromUserId <> ToUserId)
);
GO
IF OBJECT_ID(N'doc.Folder', N'U') IS NULL
CREATE TABLE [doc].[Folder] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_doc_Folder] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [ParentFolderId] bigint NULL,
    [FolderName] nvarchar(255) NOT NULL,
    [ProjectId] bigint NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_doc_Folder_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_doc_Folder_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'doc.Document', N'U') IS NULL
CREATE TABLE [doc].[Document] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_doc_Document] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [DocumentNo] nvarchar(50) NOT NULL,
    [Title] nvarchar(255) NOT NULL,
    [Category] nvarchar(30) NOT NULL,
    [FolderId] bigint NULL,
    [ProjectId] bigint NULL,
    [PartnerId] bigint NULL,
    [CurrentVersionNo] int NOT NULL CONSTRAINT [DF_doc_Document_CurrentVersionNo] DEFAULT (1),
    [Confidentiality] nvarchar(30) NOT NULL CONSTRAINT [DF_doc_Document_Confidentiality] DEFAULT ('INTERNAL'),
    [Tags] nvarchar(500) NULL,
    [Description] nvarchar(2000) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_doc_Document_Status] DEFAULT ('ACTIVE'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_doc_Document_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_doc_Document_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_doc_Document_Category] CHECK ([Category] IN (N'PROJECT', N'CONTRACT', N'LEGAL', N'DESIGN', N'TECHNICAL', N'ACCEPTANCE', N'PAYMENT', N'ASBUILT', N'SUPPLIER', N'SUBCONTRACTOR', N'TENDER', N'PHOTO', N'OTHER')),
    CONSTRAINT [CK_doc_Document_Confidentiality] CHECK ([Confidentiality] IN (N'PUBLIC', N'INTERNAL', N'CONFIDENTIAL', N'RESTRICTED')),
    CONSTRAINT [CK_doc_Document_Status] CHECK ([Status] IN (N'ACTIVE', N'ARCHIVED'))
);
GO
IF OBJECT_ID(N'doc.DocumentVersion', N'U') IS NULL
CREATE TABLE [doc].[DocumentVersion] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_doc_DocumentVersion] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [DocumentId] bigint NOT NULL,
    [VersionNo] int NOT NULL,
    [FileName] nvarchar(255) NOT NULL,
    [ContentType] nvarchar(100) NOT NULL,
    [FileSize] bigint NOT NULL,
    [StorageKey] nvarchar(500) NOT NULL,
    [Sha256] nvarchar(64) NOT NULL,
    [ChangeNote] nvarchar(500) NULL,
    [CreatedBy] bigint NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_doc_DocumentVersion_CreatedAt] DEFAULT (sysutcdatetime()),
    CONSTRAINT [CK_doc_DocumentVersion_1] CHECK (FileSize >= 0)
);
GO
IF OBJECT_ID(N'doc.DocumentLink', N'U') IS NULL
CREATE TABLE [doc].[DocumentLink] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_doc_DocumentLink] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [DocumentId] bigint NOT NULL,
    [EntityName] nvarchar(100) NOT NULL,
    [EntityId] bigint NOT NULL,
    [Purpose] nvarchar(50) NULL,
    [CreatedBy] bigint NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_doc_DocumentLink_CreatedAt] DEFAULT (sysutcdatetime())
);
GO
IF OBJECT_ID(N'doc.DocumentAccess', N'U') IS NULL
CREATE TABLE [doc].[DocumentAccess] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_doc_DocumentAccess] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [DocumentId] bigint NOT NULL,
    [UserId] bigint NULL,
    [RoleId] bigint NULL,
    [AccessLevel] nvarchar(30) NOT NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_doc_DocumentAccess_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_doc_DocumentAccess_AccessLevel] CHECK ([AccessLevel] IN (N'VIEW', N'EDIT', N'MANAGE')),
    CONSTRAINT [CK_doc_DocumentAccess_1] CHECK (UserId IS NOT NULL OR RoleId IS NOT NULL)
);
GO
IF OBJECT_ID(N'crm.Opportunity', N'U') IS NULL
CREATE TABLE [crm].[Opportunity] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_crm_Opportunity] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [OpportunityCode] nvarchar(50) NOT NULL,
    [OpportunityName] nvarchar(255) NOT NULL,
    [CustomerPartnerId] bigint NOT NULL,
    [InvestorPartnerId] bigint NULL,
    [ContactId] bigint NULL,
    [SourceId] bigint NULL,
    [ProjectTypeId] bigint NULL,
    [Location] nvarchar(255) NULL,
    [EstimatedValue] decimal(19,4) NOT NULL CONSTRAINT [DF_crm_Opportunity_EstimatedValue] DEFAULT (0),
    [WinProbability] decimal(9,4) NOT NULL CONSTRAINT [DF_crm_Opportunity_WinProbability] DEFAULT (0),
    [ExpectedAwardDate] date NULL,
    [OwnerUserId] bigint NOT NULL,
    [Stage] nvarchar(30) NOT NULL CONSTRAINT [DF_crm_Opportunity_Stage] DEFAULT ('LEAD'),
    [LostReason] nvarchar(1000) NULL,
    [ConvertedProjectId] bigint NULL,
    [Description] nvarchar(max) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_crm_Opportunity_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_crm_Opportunity_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    [ExpectedRevenue] AS CAST(EstimatedValue * WinProbability / 100 AS decimal(19,4)) PERSISTED,
    CONSTRAINT [CK_crm_Opportunity_Stage] CHECK ([Stage] IN (N'LEAD', N'QUALIFIED', N'PROPOSAL', N'TENDERING', N'NEGOTIATION', N'WON', N'LOST', N'CANCELLED')),
    CONSTRAINT [CK_crm_Opportunity_1] CHECK (WinProbability BETWEEN 0 AND 100),
    CONSTRAINT [CK_crm_Opportunity_2] CHECK (EstimatedValue >= 0)
);
GO
IF OBJECT_ID(N'crm.Activity', N'U') IS NULL
CREATE TABLE [crm].[Activity] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_crm_Activity] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [ActivityType] nvarchar(30) NOT NULL,
    [Subject] nvarchar(255) NOT NULL,
    [Description] nvarchar(max) NULL,
    [PartnerId] bigint NULL,
    [ContactId] bigint NULL,
    [OpportunityId] bigint NULL,
    [ScheduledAt] datetime2(3) NULL,
    [CompletedAt] datetime2(3) NULL,
    [OwnerUserId] bigint NOT NULL,
    [Outcome] nvarchar(1000) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_crm_Activity_Status] DEFAULT ('PLANNED'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_crm_Activity_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_crm_Activity_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_crm_Activity_ActivityType] CHECK ([ActivityType] IN (N'CALL', N'MEETING', N'EMAIL', N'VISIT', N'TASK', N'NOTE')),
    CONSTRAINT [CK_crm_Activity_Status] CHECK ([Status] IN (N'PLANNED', N'DONE', N'CANCELLED'))
);
GO
IF OBJECT_ID(N'crm.CapabilityProfile', N'U') IS NULL
CREATE TABLE [crm].[CapabilityProfile] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_crm_CapabilityProfile] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [ProfileName] nvarchar(255) NOT NULL,
    [Description] nvarchar(max) NULL,
    [ValidUntil] date NULL,
    [DocumentId] bigint NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_crm_CapabilityProfile_Status] DEFAULT ('ACTIVE'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_crm_CapabilityProfile_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_crm_CapabilityProfile_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_crm_CapabilityProfile_Status] CHECK ([Status] IN (N'ACTIVE', N'EXPIRED'))
);
GO
IF OBJECT_ID(N'prj.Project', N'U') IS NULL
CREATE TABLE [prj].[Project] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_prj_Project] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [ProjectCode] nvarchar(50) NOT NULL,
    [ProjectName] nvarchar(255) NOT NULL,
    [InvestorPartnerId] bigint NOT NULL,
    [MainContractorPartnerId] bigint NULL,
    [ProjectTypeId] bigint NULL,
    [BranchId] bigint NULL,
    [OpportunityId] bigint NULL,
    [Location] nvarchar(500) NULL,
    [ContractValue] decimal(19,4) NOT NULL CONSTRAINT [DF_prj_Project_ContractValue] DEFAULT (0),
    [BudgetAmount] decimal(19,4) NOT NULL CONSTRAINT [DF_prj_Project_BudgetAmount] DEFAULT (0),
    [CurrencyId] bigint NOT NULL,
    [StartDate] date NULL,
    [PlannedEndDate] date NULL,
    [ActualEndDate] date NULL,
    [ProjectManagerUserId] bigint NULL,
    [ProgressPercent] decimal(9,4) NOT NULL CONSTRAINT [DF_prj_Project_ProgressPercent] DEFAULT (0),
    [Description] nvarchar(max) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_prj_Project_Status] DEFAULT ('PLANNING'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_prj_Project_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_prj_Project_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_prj_Project_Status] CHECK ([Status] IN (N'PLANNING', N'ACTIVE', N'ON_HOLD', N'COMPLETED', N'CLOSED', N'CANCELLED')),
    CONSTRAINT [CK_prj_Project_1] CHECK (ProgressPercent BETWEEN 0 AND 100),
    CONSTRAINT [CK_prj_Project_2] CHECK (PlannedEndDate IS NULL OR StartDate IS NULL OR PlannedEndDate >= StartDate)
);
GO
IF OBJECT_ID(N'prj.ProjectMember', N'U') IS NULL
CREATE TABLE [prj].[ProjectMember] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_prj_ProjectMember] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [UserId] bigint NOT NULL,
    [ProjectRole] nvarchar(30) NOT NULL,
    [HrOnlineEmployeeRef] nvarchar(100) NULL,
    [FromDate] date NULL,
    [ToDate] date NULL,
    [IsActive] bit NOT NULL CONSTRAINT [DF_prj_ProjectMember_IsActive] DEFAULT (1),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_prj_ProjectMember_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_prj_ProjectMember_ProjectRole] CHECK ([ProjectRole] IN (N'DIRECTOR', N'PROJECT_MANAGER', N'SITE_COMMANDER', N'QS', N'ENGINEER', N'QA_QC', N'SAFETY', N'ACCOUNTANT', N'PROCUREMENT', N'VIEWER'))
);
GO
IF OBJECT_ID(N'prj.Phase', N'U') IS NULL
CREATE TABLE [prj].[Phase] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_prj_Phase] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [PhaseCode] nvarchar(50) NOT NULL,
    [PhaseName] nvarchar(255) NOT NULL,
    [SortOrder] int NOT NULL CONSTRAINT [DF_prj_Phase_SortOrder] DEFAULT (0),
    [PlannedStart] date NULL,
    [PlannedEnd] date NULL,
    [ActualStart] date NULL,
    [ActualEnd] date NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_prj_Phase_Status] DEFAULT ('NOT_STARTED'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_prj_Phase_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_prj_Phase_Status] CHECK ([Status] IN (N'NOT_STARTED', N'IN_PROGRESS', N'DONE'))
);
GO
IF OBJECT_ID(N'prj.WbsItem', N'U') IS NULL
CREATE TABLE [prj].[WbsItem] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_prj_WbsItem] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [ParentId] bigint NULL,
    [PhaseId] bigint NULL,
    [WbsCode] nvarchar(50) NOT NULL,
    [WbsName] nvarchar(255) NOT NULL,
    [Level] smallint NOT NULL CONSTRAINT [DF_prj_WbsItem_Level] DEFAULT (1),
    [SortOrder] int NOT NULL CONSTRAINT [DF_prj_WbsItem_SortOrder] DEFAULT (0),
    [PlannedStart] date NULL,
    [PlannedEnd] date NULL,
    [ActualStart] date NULL,
    [ActualEnd] date NULL,
    [Weight] decimal(9,4) NOT NULL CONSTRAINT [DF_prj_WbsItem_Weight] DEFAULT (0),
    [ProgressPercent] decimal(9,4) NOT NULL CONSTRAINT [DF_prj_WbsItem_ProgressPercent] DEFAULT (0),
    [ResponsibleUserId] bigint NULL,
    [IsMilestone] bit NOT NULL CONSTRAINT [DF_prj_WbsItem_IsMilestone] DEFAULT (0),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_prj_WbsItem_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_prj_WbsItem_1] CHECK (ProgressPercent BETWEEN 0 AND 100)
);
GO
IF OBJECT_ID(N'prj.WbsDependency', N'U') IS NULL
CREATE TABLE [prj].[WbsDependency] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_prj_WbsDependency] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [PredecessorId] bigint NOT NULL,
    [SuccessorId] bigint NOT NULL,
    [DependencyType] nvarchar(30) NOT NULL CONSTRAINT [DF_prj_WbsDependency_DependencyType] DEFAULT ('FS'),
    [LagDays] int NOT NULL CONSTRAINT [DF_prj_WbsDependency_LagDays] DEFAULT (0),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_prj_WbsDependency_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_prj_WbsDependency_DependencyType] CHECK ([DependencyType] IN (N'FS', N'SS', N'FF', N'SF')),
    CONSTRAINT [CK_prj_WbsDependency_1] CHECK (PredecessorId <> SuccessorId)
);
GO
IF OBJECT_ID(N'prj.Milestone', N'U') IS NULL
CREATE TABLE [prj].[Milestone] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_prj_Milestone] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [WbsItemId] bigint NULL,
    [MilestoneName] nvarchar(255) NOT NULL,
    [MilestoneType] nvarchar(30) NOT NULL,
    [PlannedDate] date NOT NULL,
    [ActualDate] date NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_prj_Milestone_Status] DEFAULT ('PLANNED'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_prj_Milestone_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_prj_Milestone_MilestoneType] CHECK ([MilestoneType] IN (N'ACCEPTANCE', N'PAYMENT', N'HANDOVER', N'OTHER')),
    CONSTRAINT [CK_prj_Milestone_Status] CHECK ([Status] IN (N'PLANNED', N'ACHIEVED', N'DELAYED', N'CANCELLED'))
);
GO
IF OBJECT_ID(N'prj.ProjectTask', N'U') IS NULL
CREATE TABLE [prj].[ProjectTask] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_prj_ProjectTask] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [WbsItemId] bigint NULL,
    [Title] nvarchar(255) NOT NULL,
    [Description] nvarchar(max) NULL,
    [AssigneeUserId] bigint NULL,
    [DueDate] date NULL,
    [Priority] nvarchar(30) NOT NULL CONSTRAINT [DF_prj_ProjectTask_Priority] DEFAULT ('MEDIUM'),
    [CompletedAt] datetime2(3) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_prj_ProjectTask_Status] DEFAULT ('TODO'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_prj_ProjectTask_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_prj_ProjectTask_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_prj_ProjectTask_Priority] CHECK ([Priority] IN (N'LOW', N'MEDIUM', N'HIGH', N'URGENT')),
    CONSTRAINT [CK_prj_ProjectTask_Status] CHECK ([Status] IN (N'TODO', N'IN_PROGRESS', N'DONE', N'CANCELLED'))
);
GO
IF OBJECT_ID(N'prj.Risk', N'U') IS NULL
CREATE TABLE [prj].[Risk] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_prj_Risk] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [RiskCode] nvarchar(50) NOT NULL,
    [Title] nvarchar(255) NOT NULL,
    [Category] nvarchar(30) NOT NULL,
    [Probability] smallint NOT NULL,
    [Impact] smallint NOT NULL,
    [MitigationPlan] nvarchar(max) NULL,
    [OwnerUserId] bigint NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_prj_Risk_Status] DEFAULT ('OPEN'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_prj_Risk_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_prj_Risk_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    [Score] AS CAST(Probability * Impact AS int) PERSISTED,
    CONSTRAINT [CK_prj_Risk_Category] CHECK ([Category] IN (N'SCHEDULE', N'COST', N'QUALITY', N'SAFETY', N'LEGAL', N'FINANCIAL', N'OTHER')),
    CONSTRAINT [CK_prj_Risk_Status] CHECK ([Status] IN (N'OPEN', N'MITIGATING', N'CLOSED')),
    CONSTRAINT [CK_prj_Risk_1] CHECK (Probability BETWEEN 1 AND 5),
    CONSTRAINT [CK_prj_Risk_2] CHECK (Impact BETWEEN 1 AND 5)
);
GO
IF OBJECT_ID(N'est.CostCode', N'U') IS NULL
CREATE TABLE [est].[CostCode] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_est_CostCode] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CostCode] nvarchar(50) NOT NULL,
    [CostName] nvarchar(255) NOT NULL,
    [ParentId] bigint NULL,
    [CostElement] nvarchar(30) NOT NULL,
    [IsActive] bit NOT NULL CONSTRAINT [DF_est_CostCode_IsActive] DEFAULT (1),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_est_CostCode_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_est_CostCode_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_est_CostCode_CostElement] CHECK ([CostElement] IN (N'MATERIAL', N'LABOR', N'EQUIPMENT', N'SUBCONTRACT', N'OVERHEAD', N'OTHER'))
);
GO
IF OBJECT_ID(N'est.Boq', N'U') IS NULL
CREATE TABLE [est].[Boq] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_est_Boq] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [BoqNo] nvarchar(50) NOT NULL,
    [BoqName] nvarchar(255) NOT NULL,
    [BoqType] nvarchar(30) NOT NULL,
    [ProjectId] bigint NULL,
    [TenderPackageId] bigint NULL,
    [SourceBoqId] bigint NULL,
    [VersionNo] int NOT NULL CONSTRAINT [DF_est_Boq_VersionNo] DEFAULT (1),
    [CurrencyId] bigint NOT NULL,
    [TotalAmount] decimal(19,4) NOT NULL CONSTRAINT [DF_est_Boq_TotalAmount] DEFAULT (0),
    [IsLocked] bit NOT NULL CONSTRAINT [DF_est_Boq_IsLocked] DEFAULT (0),
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_est_Boq_Status] DEFAULT ('DRAFT'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_est_Boq_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_est_Boq_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_est_Boq_BoqType] CHECK ([BoqType] IN (N'TENDER', N'CONTRACT', N'BASELINE', N'VARIATION')),
    CONSTRAINT [CK_est_Boq_Status] CHECK ([Status] IN (N'DRAFT', N'APPROVED', N'LOCKED', N'SUPERSEDED')),
    CONSTRAINT [CK_est_Boq_1] CHECK (ProjectId IS NOT NULL OR TenderPackageId IS NOT NULL)
);
GO
IF OBJECT_ID(N'est.BoqItem', N'U') IS NULL
CREATE TABLE [est].[BoqItem] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_est_BoqItem] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [BoqId] bigint NOT NULL,
    [ParentItemId] bigint NULL,
    [ItemNo] nvarchar(50) NOT NULL,
    [ItemType] nvarchar(30) NOT NULL,
    [Description] nvarchar(1000) NOT NULL,
    [Specification] nvarchar(2000) NULL,
    [UomId] bigint NULL,
    [Quantity] decimal(19,6) NOT NULL CONSTRAINT [DF_est_BoqItem_Quantity] DEFAULT (0),
    [UnitPrice] decimal(19,4) NOT NULL CONSTRAINT [DF_est_BoqItem_UnitPrice] DEFAULT (0),
    [MaterialId] bigint NULL,
    [WbsItemId] bigint NULL,
    [CostCodeId] bigint NULL,
    [SourceItemId] bigint NULL,
    [SortOrder] int NOT NULL CONSTRAINT [DF_est_BoqItem_SortOrder] DEFAULT (0),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_est_BoqItem_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    [Amount] AS CAST(Quantity * UnitPrice AS decimal(19,4)) PERSISTED,
    CONSTRAINT [CK_est_BoqItem_ItemType] CHECK ([ItemType] IN (N'SECTION', N'WORK', N'MATERIAL', N'LABOR', N'EQUIPMENT', N'PROVISIONAL')),
    CONSTRAINT [CK_est_BoqItem_1] CHECK (Quantity >= 0),
    CONSTRAINT [CK_est_BoqItem_2] CHECK (UnitPrice >= 0)
);
GO
IF OBJECT_ID(N'est.Estimate', N'U') IS NULL
CREATE TABLE [est].[Estimate] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_est_Estimate] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [EstimateNo] nvarchar(50) NOT NULL,
    [EstimateType] nvarchar(30) NOT NULL,
    [ProjectId] bigint NULL,
    [TenderPackageId] bigint NULL,
    [BoqId] bigint NOT NULL,
    [VersionNo] int NOT NULL CONSTRAINT [DF_est_Estimate_VersionNo] DEFAULT (1),
    [DirectCost] decimal(19,4) NOT NULL CONSTRAINT [DF_est_Estimate_DirectCost] DEFAULT (0),
    [OverheadPct] decimal(9,4) NOT NULL CONSTRAINT [DF_est_Estimate_OverheadPct] DEFAULT (0),
    [ProfitPct] decimal(9,4) NOT NULL CONSTRAINT [DF_est_Estimate_ProfitPct] DEFAULT (0),
    [VatPct] decimal(9,4) NOT NULL CONSTRAINT [DF_est_Estimate_VatPct] DEFAULT (0),
    [TotalAmount] decimal(19,4) NOT NULL CONSTRAINT [DF_est_Estimate_TotalAmount] DEFAULT (0),
    [WorkflowInstanceId] bigint NULL,
    [ApprovedAt] datetime2(3) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_est_Estimate_Status] DEFAULT ('DRAFT'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_est_Estimate_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_est_Estimate_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_est_Estimate_EstimateType] CHECK ([EstimateType] IN (N'TENDER', N'BUDGET', N'REVISED')),
    CONSTRAINT [CK_est_Estimate_Status] CHECK ([Status] IN (N'DRAFT', N'PENDING_APPROVAL', N'APPROVED', N'REJECTED', N'SUPERSEDED'))
);
GO
IF OBJECT_ID(N'est.EstimateLine', N'U') IS NULL
CREATE TABLE [est].[EstimateLine] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_est_EstimateLine] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [EstimateId] bigint NOT NULL,
    [BoqItemId] bigint NOT NULL,
    [CostElement] nvarchar(30) NOT NULL,
    [MaterialId] bigint NULL,
    [CostCodeId] bigint NULL,
    [Description] nvarchar(1000) NOT NULL,
    [UomId] bigint NULL,
    [NormQuantity] decimal(19,6) NOT NULL CONSTRAINT [DF_est_EstimateLine_NormQuantity] DEFAULT (0),
    [Quantity] decimal(19,6) NOT NULL CONSTRAINT [DF_est_EstimateLine_Quantity] DEFAULT (0),
    [UnitCost] decimal(19,4) NOT NULL CONSTRAINT [DF_est_EstimateLine_UnitCost] DEFAULT (0),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_est_EstimateLine_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    [Amount] AS CAST(Quantity * UnitCost AS decimal(19,4)) PERSISTED,
    CONSTRAINT [CK_est_EstimateLine_CostElement] CHECK ([CostElement] IN (N'MATERIAL', N'LABOR', N'EQUIPMENT', N'SUBCONTRACT', N'OTHER')),
    CONSTRAINT [CK_est_EstimateLine_1] CHECK (Quantity >= 0),
    CONSTRAINT [CK_est_EstimateLine_2] CHECK (UnitCost >= 0)
);
GO
IF OBJECT_ID(N'tnd.TenderPackage', N'U') IS NULL
CREATE TABLE [tnd].[TenderPackage] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_tnd_TenderPackage] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [PackageCode] nvarchar(50) NOT NULL,
    [PackageName] nvarchar(255) NOT NULL,
    [ProjectId] bigint NULL,
    [OpportunityId] bigint NULL,
    [InvestorPartnerId] bigint NOT NULL,
    [EstimatedValue] decimal(19,4) NOT NULL CONSTRAINT [DF_tnd_TenderPackage_EstimatedValue] DEFAULT (0),
    [PlannedBudget] decimal(19,4) NOT NULL CONSTRAINT [DF_tnd_TenderPackage_PlannedBudget] DEFAULT (0),
    [BidSecurityAmount] decimal(19,4) NOT NULL CONSTRAINT [DF_tnd_TenderPackage_BidSecurityAmount] DEFAULT (0),
    [IssueDate] date NULL,
    [SubmissionDeadline] datetime2(3) NULL,
    [OpeningDate] datetime2(3) NULL,
    [OwnerUserId] bigint NOT NULL,
    [ContractType] nvarchar(30) NULL,
    [BidPrice] decimal(19,4) NULL,
    [BidPriceApprovedAt] datetime2(3) NULL,
    [ResultDate] date NULL,
    [ResultNote] nvarchar(2000) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_tnd_TenderPackage_Status] DEFAULT ('PREPARING'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_tnd_TenderPackage_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_tnd_TenderPackage_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_tnd_TenderPackage_ContractType] CHECK ([ContractType] IN (N'LUMP_SUM', N'UNIT_PRICE', N'COST_PLUS', N'MIXED')),
    CONSTRAINT [CK_tnd_TenderPackage_Status] CHECK ([Status] IN (N'PREPARING', N'PRICE_APPROVAL', N'SUBMITTED', N'OPENED', N'WON', N'LOST', N'CANCELLED'))
);
GO
IF OBJECT_ID(N'tnd.TenderTask', N'U') IS NULL
CREATE TABLE [tnd].[TenderTask] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_tnd_TenderTask] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [TenderPackageId] bigint NOT NULL,
    [Title] nvarchar(255) NOT NULL,
    [AssigneeUserId] bigint NULL,
    [DueDate] date NULL,
    [DoneAt] datetime2(3) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_tnd_TenderTask_Status] DEFAULT ('TODO'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_tnd_TenderTask_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_tnd_TenderTask_Status] CHECK ([Status] IN (N'TODO', N'IN_PROGRESS', N'DONE'))
);
GO
IF OBJECT_ID(N'tnd.PriceRevision', N'U') IS NULL
CREATE TABLE [tnd].[PriceRevision] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_tnd_PriceRevision] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [TenderPackageId] bigint NOT NULL,
    [RevisionNo] int NOT NULL,
    [EstimateId] bigint NULL,
    [BidPrice] decimal(19,4) NOT NULL,
    [DiscountPct] decimal(9,4) NOT NULL CONSTRAINT [DF_tnd_PriceRevision_DiscountPct] DEFAULT (0),
    [Reason] nvarchar(2000) NULL,
    [WorkflowInstanceId] bigint NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_tnd_PriceRevision_Status] DEFAULT ('DRAFT'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_tnd_PriceRevision_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_tnd_PriceRevision_Status] CHECK ([Status] IN (N'DRAFT', N'PENDING_APPROVAL', N'APPROVED', N'REJECTED')),
    CONSTRAINT [CK_tnd_PriceRevision_1] CHECK (BidPrice >= 0)
);
GO
IF OBJECT_ID(N'tnd.Competitor', N'U') IS NULL
CREATE TABLE [tnd].[Competitor] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_tnd_Competitor] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [TenderPackageId] bigint NOT NULL,
    [PartnerId] bigint NULL,
    [CompetitorName] nvarchar(255) NOT NULL,
    [BidPrice] decimal(19,4) NULL,
    [TechnicalScore] decimal(18,4) NULL,
    [Rank] int NULL,
    [IsWinner] bit NOT NULL CONSTRAINT [DF_tnd_Competitor_IsWinner] DEFAULT (0),
    [Note] nvarchar(1000) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_tnd_Competitor_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'mat.Uom', N'U') IS NULL
CREATE TABLE [mat].[Uom] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_mat_Uom] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NULL,
    [UomCode] nvarchar(20) NOT NULL,
    [UomName] nvarchar(100) NOT NULL,
    [UomType] nvarchar(30) NOT NULL,
    CONSTRAINT [CK_mat_Uom_UomType] CHECK ([UomType] IN (N'LENGTH', N'AREA', N'VOLUME', N'WEIGHT', N'COUNT', N'TIME', N'SET', N'OTHER'))
);
GO
IF OBJECT_ID(N'mat.UomConversion', N'U') IS NULL
CREATE TABLE [mat].[UomConversion] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_mat_UomConversion] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [MaterialId] bigint NULL,
    [FromUomId] bigint NOT NULL,
    [ToUomId] bigint NOT NULL,
    [Factor] decimal(19,6) NOT NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_mat_UomConversion_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_mat_UomConversion_1] CHECK (Factor > 0),
    CONSTRAINT [CK_mat_UomConversion_2] CHECK (FromUomId <> ToUomId)
);
GO
IF OBJECT_ID(N'mat.Category', N'U') IS NULL
CREATE TABLE [mat].[Category] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_mat_Category] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CategoryCode] nvarchar(50) NOT NULL,
    [CategoryName] nvarchar(255) NOT NULL,
    [EnglishName] nvarchar(255) NULL,
    [SortOrder] int NOT NULL CONSTRAINT [DF_mat_Category_SortOrder] DEFAULT (0),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_mat_Category_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_mat_Category_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'mat.MaterialGroup', N'U') IS NULL
CREATE TABLE [mat].[MaterialGroup] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_mat_MaterialGroup] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CategoryId] bigint NOT NULL,
    [GroupCode] nvarchar(50) NOT NULL,
    [GroupName] nvarchar(255) NOT NULL,
    [EnglishName] nvarchar(255) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_mat_MaterialGroup_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_mat_MaterialGroup_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'mat.Brand', N'U') IS NULL
CREATE TABLE [mat].[Brand] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_mat_Brand] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [BrandName] nvarchar(150) NOT NULL,
    [ManufacturerId] bigint NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_mat_Brand_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_mat_Brand_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'mat.Manufacturer', N'U') IS NULL
CREATE TABLE [mat].[Manufacturer] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_mat_Manufacturer] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [ManufacturerName] nvarchar(150) NOT NULL,
    [CountryId] bigint NULL,
    [PartnerId] bigint NULL,
    [Website] nvarchar(255) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_mat_Manufacturer_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_mat_Manufacturer_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'mat.Material', N'U') IS NULL
CREATE TABLE [mat].[Material] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_mat_Material] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [MaterialCode] nvarchar(50) NOT NULL,
    [MaterialName] nvarchar(255) NOT NULL,
    [EnglishName] nvarchar(255) NULL,
    [CategoryId] bigint NOT NULL,
    [GroupId] bigint NULL,
    [Specification] nvarchar(1000) NULL,
    [BrandId] bigint NULL,
    [ManufacturerId] bigint NULL,
    [OriginCountryId] bigint NULL,
    [BaseUomId] bigint NOT NULL,
    [StandardDescription] nvarchar(2000) NULL,
    [TechnicalSpecification] nvarchar(max) NULL,
    [IsStockItem] bit NOT NULL CONSTRAINT [DF_mat_Material_IsStockItem] DEFAULT (1),
    [TrackLot] bit NOT NULL CONSTRAINT [DF_mat_Material_TrackLot] DEFAULT (0),
    [TrackSerial] bit NOT NULL CONSTRAINT [DF_mat_Material_TrackSerial] DEFAULT (0),
    [NormalizedKey] nvarchar(450) NOT NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_mat_Material_Status] DEFAULT ('DRAFT'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_mat_Material_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_mat_Material_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_mat_Material_Status] CHECK ([Status] IN (N'DRAFT', N'ACTIVE', N'INACTIVE'))
);
GO
IF OBJECT_ID(N'mat.ClassificationSystem', N'U') IS NULL
CREATE TABLE [mat].[ClassificationSystem] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_mat_ClassificationSystem] PRIMARY KEY CLUSTERED,
    [SystemCode] nvarchar(50) NOT NULL,
    [SystemName] nvarchar(255) NOT NULL,
    [Edition] nvarchar(50) NULL,
    [Publisher] nvarchar(255) NULL
);
GO
IF OBJECT_ID(N'mat.MaterialCode', N'U') IS NULL
CREATE TABLE [mat].[MaterialCode] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_mat_MaterialCode] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [MaterialId] bigint NOT NULL,
    [CodeType] nvarchar(30) NOT NULL,
    [Code] nvarchar(100) NOT NULL,
    [CompanyId] bigint NULL,
    [PartnerId] bigint NULL,
    [ManufacturerId] bigint NULL,
    [ClassificationSystemId] bigint NULL,
    [IsVerified] bit NOT NULL CONSTRAINT [DF_mat_MaterialCode_IsVerified] DEFAULT (0),
    [VerifiedBy] bigint NULL,
    [VerifiedAt] datetime2(3) NULL,
    [Note] nvarchar(500) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_mat_MaterialCode_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_mat_MaterialCode_CodeType] CHECK ([CodeType] IN (N'COMPANY', N'MANUFACTURER', N'SUPPLIER', N'INTERNATIONAL')),
    CONSTRAINT [CK_mat_MaterialCode_1] CHECK (CodeType <> 'COMPANY' OR CompanyId IS NOT NULL),
    CONSTRAINT [CK_mat_MaterialCode_2] CHECK (CodeType <> 'SUPPLIER' OR PartnerId IS NOT NULL),
    CONSTRAINT [CK_mat_MaterialCode_3] CHECK (CodeType <> 'MANUFACTURER' OR ManufacturerId IS NOT NULL),
    CONSTRAINT [CK_mat_MaterialCode_4] CHECK (CodeType <> 'INTERNATIONAL' OR ClassificationSystemId IS NOT NULL),
    CONSTRAINT [CK_mat_MaterialCode_5] CHECK (IsVerified = 0 OR VerifiedBy IS NOT NULL)
);
GO
IF OBJECT_ID(N'mat.Certificate', N'U') IS NULL
CREATE TABLE [mat].[Certificate] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_mat_Certificate] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [MaterialId] bigint NOT NULL,
    [CertType] nvarchar(30) NOT NULL,
    [CertNo] nvarchar(100) NULL,
    [IssuedBy] nvarchar(255) NULL,
    [IssueDate] date NULL,
    [ExpiryDate] date NULL,
    [DocumentId] bigint NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_mat_Certificate_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_mat_Certificate_CertType] CHECK ([CertType] IN (N'CO', N'CQ', N'TEST_REPORT', N'DATASHEET', N'ISO', N'OTHER'))
);
GO
IF OBJECT_ID(N'mat.PriceHistory', N'U') IS NULL
CREATE TABLE [mat].[PriceHistory] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_mat_PriceHistory] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [MaterialId] bigint NOT NULL,
    [PartnerId] bigint NULL,
    [UomId] bigint NOT NULL,
    [UnitPrice] decimal(19,4) NOT NULL,
    [CurrencyId] bigint NOT NULL,
    [PriceDate] date NOT NULL,
    [SourceType] nvarchar(30) NOT NULL,
    [QuotationLineId] bigint NULL,
    [PoLineId] bigint NULL,
    [ProjectId] bigint NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_mat_PriceHistory_CreatedAt] DEFAULT (sysutcdatetime()),
    CONSTRAINT [CK_mat_PriceHistory_SourceType] CHECK ([SourceType] IN (N'QUOTATION', N'PURCHASE_ORDER', N'MANUAL', N'MARKET')),
    CONSTRAINT [CK_mat_PriceHistory_1] CHECK (UnitPrice >= 0)
);
GO
IF OBJECT_ID(N'sup.VendorRegistration', N'U') IS NULL
CREATE TABLE [sup].[VendorRegistration] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_sup_VendorRegistration] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [RegistrationNo] nvarchar(50) NOT NULL,
    [CompanyName] nvarchar(255) NOT NULL,
    [TaxCode] nvarchar(20) NOT NULL,
    [Email] nvarchar(255) NOT NULL,
    [Phone] nvarchar(30) NULL,
    [Address] nvarchar(500) NULL,
    [VendorType] nvarchar(30) NOT NULL,
    [Description] nvarchar(max) NULL,
    [ReviewedBy] bigint NULL,
    [ReviewedAt] datetime2(3) NULL,
    [PartnerId] bigint NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_sup_VendorRegistration_Status] DEFAULT ('SUBMITTED'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_sup_VendorRegistration_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_sup_VendorRegistration_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_sup_VendorRegistration_VendorType] CHECK ([VendorType] IN (N'SUPPLIER', N'SUBCONTRACTOR', N'BOTH')),
    CONSTRAINT [CK_sup_VendorRegistration_Status] CHECK ([Status] IN (N'SUBMITTED', N'APPROVED', N'REJECTED'))
);
GO
IF OBJECT_ID(N'sup.VendorProfile', N'U') IS NULL
CREATE TABLE [sup].[VendorProfile] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_sup_VendorProfile] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [PartnerId] bigint NOT NULL,
    [EstablishedYear] smallint NULL,
    [CharterCapital] decimal(19,4) NULL,
    [EmployeeCount] int NULL,
    [SupplyCapacity] nvarchar(max) NULL,
    [ServiceAreas] nvarchar(1000) NULL,
    [Certifications] nvarchar(2000) NULL,
    [ApprovalStatus] nvarchar(30) NOT NULL CONSTRAINT [DF_sup_VendorProfile_ApprovalStatus] DEFAULT ('PENDING'),
    [ApprovedBy] bigint NULL,
    [ApprovedAt] datetime2(3) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_sup_VendorProfile_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_sup_VendorProfile_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_sup_VendorProfile_ApprovalStatus] CHECK ([ApprovalStatus] IN (N'PENDING', N'APPROVED', N'REJECTED', N'SUSPENDED'))
);
GO
IF OBJECT_ID(N'sup.VendorLegalDocument', N'U') IS NULL
CREATE TABLE [sup].[VendorLegalDocument] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_sup_VendorLegalDocument] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [PartnerId] bigint NOT NULL,
    [DocType] nvarchar(30) NOT NULL,
    [DocNo] nvarchar(100) NULL,
    [IssueDate] date NULL,
    [ExpiryDate] date NULL,
    [DocumentId] bigint NULL,
    [VerifiedBy] bigint NULL,
    [VerifiedAt] datetime2(3) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_sup_VendorLegalDocument_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_sup_VendorLegalDocument_DocType] CHECK ([DocType] IN (N'BUSINESS_LICENSE', N'TAX_REGISTRATION', N'ISO', N'PERMIT', N'FINANCIAL_STATEMENT', N'INSURANCE', N'OTHER'))
);
GO
IF OBJECT_ID(N'sup.VendorMaterial', N'U') IS NULL
CREATE TABLE [sup].[VendorMaterial] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_sup_VendorMaterial] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [PartnerId] bigint NOT NULL,
    [MaterialId] bigint NOT NULL,
    [VendorMaterialCode] nvarchar(100) NULL,
    [LeadTimeDays] int NULL,
    [MinOrderQty] decimal(19,6) NULL,
    [IsActive] bit NOT NULL CONSTRAINT [DF_sup_VendorMaterial_IsActive] DEFAULT (1),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_sup_VendorMaterial_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'sup.VendorTrade', N'U') IS NULL
CREATE TABLE [sup].[VendorTrade] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_sup_VendorTrade] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [PartnerId] bigint NOT NULL,
    [TradeId] bigint NOT NULL,
    [ExperienceYears] int NULL,
    [MaxContractValue] decimal(19,4) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_sup_VendorTrade_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'sub.WorkPackage', N'U') IS NULL
CREATE TABLE [sub].[WorkPackage] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_sub_WorkPackage] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [PackageCode] nvarchar(50) NOT NULL,
    [PackageName] nvarchar(255) NOT NULL,
    [TradeId] bigint NULL,
    [ScopeOfWork] nvarchar(max) NULL,
    [BudgetAmount] decimal(19,4) NOT NULL CONSTRAINT [DF_sub_WorkPackage_BudgetAmount] DEFAULT (0),
    [PlannedStart] date NULL,
    [PlannedEnd] date NULL,
    [ContractId] bigint NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_sub_WorkPackage_Status] DEFAULT ('DRAFT'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_sub_WorkPackage_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_sub_WorkPackage_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_sub_WorkPackage_Status] CHECK ([Status] IN (N'DRAFT', N'BIDDING', N'AWARDED', N'CONTRACTED', N'CANCELLED'))
);
GO
IF OBJECT_ID(N'sub.WorkPackageItem', N'U') IS NULL
CREATE TABLE [sub].[WorkPackageItem] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_sub_WorkPackageItem] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [WorkPackageId] bigint NOT NULL,
    [BoqItemId] bigint NOT NULL,
    [Quantity] decimal(19,6) NOT NULL,
    [Note] nvarchar(500) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_sub_WorkPackageItem_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_sub_WorkPackageItem_1] CHECK (Quantity > 0)
);
GO
IF OBJECT_ID(N'sub.Violation', N'U') IS NULL
CREATE TABLE [sub].[Violation] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_sub_Violation] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [ContractId] bigint NOT NULL,
    [PartnerId] bigint NOT NULL,
    [ViolationDate] date NOT NULL,
    [ViolationType] nvarchar(30) NOT NULL,
    [Description] nvarchar(max) NOT NULL,
    [PenaltyAmount] decimal(19,4) NOT NULL CONSTRAINT [DF_sub_Violation_PenaltyAmount] DEFAULT (0),
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_sub_Violation_Status] DEFAULT ('OPEN'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_sub_Violation_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_sub_Violation_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_sub_Violation_ViolationType] CHECK ([ViolationType] IN (N'SCHEDULE', N'QUALITY', N'SAFETY', N'CONTRACT', N'OTHER')),
    CONSTRAINT [CK_sub_Violation_Status] CHECK ([Status] IN (N'OPEN', N'RESOLVED', N'WAIVED'))
);
GO
IF OBJECT_ID(N'sub.WarrantyClaim', N'U') IS NULL
CREATE TABLE [sub].[WarrantyClaim] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_sub_WarrantyClaim] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [ContractId] bigint NOT NULL,
    [ClaimDate] date NOT NULL,
    [Description] nvarchar(max) NOT NULL,
    [DueDate] date NULL,
    [ResolvedAt] datetime2(3) NULL,
    [CostAmount] decimal(19,4) NOT NULL CONSTRAINT [DF_sub_WarrantyClaim_CostAmount] DEFAULT (0),
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_sub_WarrantyClaim_Status] DEFAULT ('OPEN'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_sub_WarrantyClaim_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_sub_WarrantyClaim_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_sub_WarrantyClaim_Status] CHECK ([Status] IN (N'OPEN', N'IN_PROGRESS', N'RESOLVED', N'REJECTED'))
);
GO
IF OBJECT_ID(N'pur.PurchasePlan', N'U') IS NULL
CREATE TABLE [pur].[PurchasePlan] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_pur_PurchasePlan] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [PlanNo] nvarchar(50) NOT NULL,
    [ProjectId] bigint NOT NULL,
    [PeriodFrom] date NOT NULL,
    [PeriodTo] date NOT NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_pur_PurchasePlan_Status] DEFAULT ('DRAFT'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_pur_PurchasePlan_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_pur_PurchasePlan_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_pur_PurchasePlan_Status] CHECK ([Status] IN (N'DRAFT', N'APPROVED', N'CLOSED'))
);
GO
IF OBJECT_ID(N'pur.PurchasePlanLine', N'U') IS NULL
CREATE TABLE [pur].[PurchasePlanLine] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_pur_PurchasePlanLine] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [PlanId] bigint NOT NULL,
    [MaterialId] bigint NOT NULL,
    [UomId] bigint NOT NULL,
    [Quantity] decimal(19,6) NOT NULL,
    [PlannedDate] date NULL,
    [BoqItemId] bigint NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_pur_PurchasePlanLine_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_pur_PurchasePlanLine_1] CHECK (Quantity > 0)
);
GO
IF OBJECT_ID(N'pur.PurchaseRequest', N'U') IS NULL
CREATE TABLE [pur].[PurchaseRequest] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_pur_PurchaseRequest] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [PrNo] nvarchar(50) NOT NULL,
    [ProjectId] bigint NOT NULL,
    [RequestDate] date NOT NULL,
    [RequiredDate] date NULL,
    [RequestedBy] bigint NOT NULL,
    [DepartmentId] bigint NULL,
    [Purpose] nvarchar(1000) NULL,
    [EstimatedAmount] decimal(19,4) NOT NULL CONSTRAINT [DF_pur_PurchaseRequest_EstimatedAmount] DEFAULT (0),
    [WorkflowInstanceId] bigint NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_pur_PurchaseRequest_Status] DEFAULT ('DRAFT'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_pur_PurchaseRequest_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_pur_PurchaseRequest_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_pur_PurchaseRequest_Status] CHECK ([Status] IN (N'DRAFT', N'PENDING_APPROVAL', N'APPROVED', N'REJECTED', N'PARTIALLY_ORDERED', N'ORDERED', N'CANCELLED', N'CLOSED'))
);
GO
IF OBJECT_ID(N'pur.PurchaseRequestLine', N'U') IS NULL
CREATE TABLE [pur].[PurchaseRequestLine] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_pur_PurchaseRequestLine] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [PrId] bigint NOT NULL,
    [LineNo] int NOT NULL,
    [MaterialId] bigint NOT NULL,
    [Description] nvarchar(1000) NULL,
    [UomId] bigint NOT NULL,
    [Quantity] decimal(19,6) NOT NULL,
    [EstimatedUnitPrice] decimal(19,4) NOT NULL CONSTRAINT [DF_pur_PurchaseRequestLine_EstimatedUnitPrice] DEFAULT (0),
    [BoqItemId] bigint NULL,
    [CostCodeId] bigint NULL,
    [RequiredDate] date NULL,
    [OrderedQuantity] decimal(19,6) NOT NULL CONSTRAINT [DF_pur_PurchaseRequestLine_OrderedQuantity] DEFAULT (0),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_pur_PurchaseRequestLine_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_pur_PurchaseRequestLine_1] CHECK (Quantity > 0),
    CONSTRAINT [CK_pur_PurchaseRequestLine_2] CHECK (OrderedQuantity >= 0)
);
GO
IF OBJECT_ID(N'pur.Rfq', N'U') IS NULL
CREATE TABLE [pur].[Rfq] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_pur_Rfq] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [RfqNo] nvarchar(50) NOT NULL,
    [Title] nvarchar(255) NOT NULL,
    [RfqType] nvarchar(30) NOT NULL,
    [ProjectId] bigint NOT NULL,
    [PurchaseRequestId] bigint NULL,
    [WorkPackageId] bigint NULL,
    [RoundNo] int NOT NULL CONSTRAINT [DF_pur_Rfq_RoundNo] DEFAULT (1),
    [PreviousRoundId] bigint NULL,
    [IssueDate] datetime2(3) NULL,
    [DeadlineAt] datetime2(3) NOT NULL,
    [IsSealed] bit NOT NULL CONSTRAINT [DF_pur_Rfq_IsSealed] DEFAULT (1),
    [ClosedAt] datetime2(3) NULL,
    [ClosedBy] bigint NULL,
    [OpenedAt] datetime2(3) NULL,
    [OpenedBy] bigint NULL,
    [CurrencyId] bigint NOT NULL,
    [DeliveryLocation] nvarchar(500) NULL,
    [Terms] nvarchar(max) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_pur_Rfq_Status] DEFAULT ('DRAFT'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_pur_Rfq_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_pur_Rfq_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_pur_Rfq_RfqType] CHECK ([RfqType] IN (N'MATERIAL', N'SUBCONTRACT', N'SERVICE')),
    CONSTRAINT [CK_pur_Rfq_Status] CHECK ([Status] IN (N'DRAFT', N'OPEN', N'CLOSED', N'OPENED', N'AWARDED', N'CANCELLED')),
    CONSTRAINT [CK_pur_Rfq_1] CHECK (RfqType <> 'SUBCONTRACT' OR WorkPackageId IS NOT NULL),
    CONSTRAINT [CK_pur_Rfq_2] CHECK (OpenedAt IS NULL OR ClosedAt IS NOT NULL)
);
GO
IF OBJECT_ID(N'pur.RfqLine', N'U') IS NULL
CREATE TABLE [pur].[RfqLine] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_pur_RfqLine] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [RfqId] bigint NOT NULL,
    [LineNo] int NOT NULL,
    [MaterialId] bigint NULL,
    [BoqItemId] bigint NULL,
    [PrLineId] bigint NULL,
    [Description] nvarchar(1000) NOT NULL,
    [Specification] nvarchar(2000) NULL,
    [UomId] bigint NOT NULL,
    [Quantity] decimal(19,6) NOT NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_pur_RfqLine_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_pur_RfqLine_1] CHECK (Quantity > 0)
);
GO
IF OBJECT_ID(N'pur.RfqInvitation', N'U') IS NULL
CREATE TABLE [pur].[RfqInvitation] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_pur_RfqInvitation] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [RfqId] bigint NOT NULL,
    [PartnerId] bigint NOT NULL,
    [ContactEmail] nvarchar(255) NOT NULL,
    [AccessTokenHash] nvarchar(128) NOT NULL,
    [TokenExpiresAt] datetime2(3) NOT NULL,
    [InvitedAt] datetime2(3) NOT NULL,
    [EmailSentAt] datetime2(3) NULL,
    [FirstViewedAt] datetime2(3) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_pur_RfqInvitation_Status] DEFAULT ('INVITED'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_pur_RfqInvitation_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_pur_RfqInvitation_Status] CHECK ([Status] IN (N'INVITED', N'VIEWED', N'SUBMITTED', N'DECLINED', N'EXPIRED'))
);
GO
IF OBJECT_ID(N'pur.Quotation', N'U') IS NULL
CREATE TABLE [pur].[Quotation] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_pur_Quotation] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [RfqId] bigint NOT NULL,
    [InvitationId] bigint NOT NULL,
    [PartnerId] bigint NOT NULL,
    [RevisionNo] int NOT NULL,
    [IsLatest] bit NOT NULL CONSTRAINT [DF_pur_Quotation_IsLatest] DEFAULT (1),
    [SubmittedAt] datetime2(3) NOT NULL,
    [SubmittedByUserId] bigint NULL,
    [SubmittedByName] nvarchar(150) NOT NULL,
    [SubmittedIp] nvarchar(64) NULL,
    [ValidUntil] date NULL,
    [DeliveryDays] int NULL,
    [PaymentTerms] nvarchar(1000) NULL,
    [WarrantyMonths] int NULL,
    [ShippingCost] decimal(19,4) NOT NULL CONSTRAINT [DF_pur_Quotation_ShippingCost] DEFAULT (0),
    [OtherCost] decimal(19,4) NOT NULL CONSTRAINT [DF_pur_Quotation_OtherCost] DEFAULT (0),
    [DiscountAmount] decimal(19,4) NOT NULL CONSTRAINT [DF_pur_Quotation_DiscountAmount] DEFAULT (0),
    [SubtotalAmount] decimal(19,4) NOT NULL CONSTRAINT [DF_pur_Quotation_SubtotalAmount] DEFAULT (0),
    [VatAmount] decimal(19,4) NOT NULL CONSTRAINT [DF_pur_Quotation_VatAmount] DEFAULT (0),
    [TotalAmount] decimal(19,4) NOT NULL CONSTRAINT [DF_pur_Quotation_TotalAmount] DEFAULT (0),
    [ProposedStartDate] date NULL,
    [ProposedDurationDays] int NULL,
    [Note] nvarchar(max) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_pur_Quotation_Status] DEFAULT ('SUBMITTED'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_pur_Quotation_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_pur_Quotation_Status] CHECK ([Status] IN (N'SUBMITTED', N'SUPERSEDED', N'WITHDRAWN'))
);
GO
IF OBJECT_ID(N'pur.QuotationLine', N'U') IS NULL
CREATE TABLE [pur].[QuotationLine] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_pur_QuotationLine] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [QuotationId] bigint NOT NULL,
    [RfqLineId] bigint NOT NULL,
    [Quantity] decimal(19,6) NOT NULL,
    [UnitPrice] decimal(19,4) NOT NULL,
    [VatRate] decimal(9,4) NOT NULL CONSTRAINT [DF_pur_QuotationLine_VatRate] DEFAULT (0),
    [BrandOffered] nvarchar(150) NULL,
    [Origin] nvarchar(100) NULL,
    [DeliveryDays] int NULL,
    [Note] nvarchar(1000) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_pur_QuotationLine_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    [Amount] AS CAST(Quantity * UnitPrice AS decimal(19,4)) PERSISTED,
    CONSTRAINT [CK_pur_QuotationLine_1] CHECK (UnitPrice >= 0),
    CONSTRAINT [CK_pur_QuotationLine_2] CHECK (Quantity >= 0)
);
GO
IF OBJECT_ID(N'pur.BidEvaluation', N'U') IS NULL
CREATE TABLE [pur].[BidEvaluation] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_pur_BidEvaluation] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [RfqId] bigint NOT NULL,
    [QuotationId] bigint NOT NULL,
    [PartnerId] bigint NOT NULL,
    [PriceScore] decimal(18,4) NOT NULL CONSTRAINT [DF_pur_BidEvaluation_PriceScore] DEFAULT (0),
    [CapabilityScore] decimal(18,4) NOT NULL CONSTRAINT [DF_pur_BidEvaluation_CapabilityScore] DEFAULT (0),
    [ExperienceScore] decimal(18,4) NOT NULL CONSTRAINT [DF_pur_BidEvaluation_ExperienceScore] DEFAULT (0),
    [ScheduleScore] decimal(18,4) NOT NULL CONSTRAINT [DF_pur_BidEvaluation_ScheduleScore] DEFAULT (0),
    [QualityScore] decimal(18,4) NOT NULL CONSTRAINT [DF_pur_BidEvaluation_QualityScore] DEFAULT (0),
    [HistoryScore] decimal(18,4) NOT NULL CONSTRAINT [DF_pur_BidEvaluation_HistoryScore] DEFAULT (0),
    [TotalScore] decimal(18,4) NOT NULL CONSTRAINT [DF_pur_BidEvaluation_TotalScore] DEFAULT (0),
    [Rank] int NULL,
    [EvaluatorUserId] bigint NOT NULL,
    [Note] nvarchar(2000) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_pur_BidEvaluation_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'pur.RfqAward', N'U') IS NULL
CREATE TABLE [pur].[RfqAward] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_pur_RfqAward] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [RfqId] bigint NOT NULL,
    [QuotationId] bigint NOT NULL,
    [PartnerId] bigint NOT NULL,
    [AwardedAmount] decimal(19,4) NOT NULL,
    [Reason] nvarchar(2000) NULL,
    [IsAiSuggested] bit NOT NULL CONSTRAINT [DF_pur_RfqAward_IsAiSuggested] DEFAULT (0),
    [WorkflowInstanceId] bigint NULL,
    [ApprovedAt] datetime2(3) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_pur_RfqAward_Status] DEFAULT ('PROPOSED'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_pur_RfqAward_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_pur_RfqAward_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_pur_RfqAward_Status] CHECK ([Status] IN (N'PROPOSED', N'PENDING_APPROVAL', N'APPROVED', N'REJECTED', N'CANCELLED'))
);
GO
IF OBJECT_ID(N'pur.RfqAwardLine', N'U') IS NULL
CREATE TABLE [pur].[RfqAwardLine] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_pur_RfqAwardLine] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [AwardId] bigint NOT NULL,
    [RfqLineId] bigint NOT NULL,
    [QuotationLineId] bigint NOT NULL,
    [Quantity] decimal(19,6) NOT NULL,
    [UnitPrice] decimal(19,4) NOT NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_pur_RfqAwardLine_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_pur_RfqAwardLine_1] CHECK (Quantity > 0)
);
GO
IF OBJECT_ID(N'pur.PurchaseOrder', N'U') IS NULL
CREATE TABLE [pur].[PurchaseOrder] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_pur_PurchaseOrder] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [PoNo] nvarchar(50) NOT NULL,
    [ProjectId] bigint NOT NULL,
    [SupplierPartnerId] bigint NOT NULL,
    [RfqAwardId] bigint NULL,
    [ContractId] bigint NULL,
    [OrderDate] date NOT NULL,
    [ExpectedDeliveryDate] date NULL,
    [DeliveryWarehouseId] bigint NULL,
    [CurrencyId] bigint NOT NULL,
    [PaymentTerms] nvarchar(1000) NULL,
    [SubtotalAmount] decimal(19,4) NOT NULL CONSTRAINT [DF_pur_PurchaseOrder_SubtotalAmount] DEFAULT (0),
    [VatAmount] decimal(19,4) NOT NULL CONSTRAINT [DF_pur_PurchaseOrder_VatAmount] DEFAULT (0),
    [TotalAmount] decimal(19,4) NOT NULL CONSTRAINT [DF_pur_PurchaseOrder_TotalAmount] DEFAULT (0),
    [WorkflowInstanceId] bigint NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_pur_PurchaseOrder_Status] DEFAULT ('DRAFT'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_pur_PurchaseOrder_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_pur_PurchaseOrder_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_pur_PurchaseOrder_Status] CHECK ([Status] IN (N'DRAFT', N'PENDING_APPROVAL', N'APPROVED', N'SENT', N'PARTIALLY_RECEIVED', N'RECEIVED', N'CLOSED', N'CANCELLED'))
);
GO
IF OBJECT_ID(N'pur.PurchaseOrderLine', N'U') IS NULL
CREATE TABLE [pur].[PurchaseOrderLine] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_pur_PurchaseOrderLine] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [PoId] bigint NOT NULL,
    [LineNo] int NOT NULL,
    [MaterialId] bigint NOT NULL,
    [Description] nvarchar(1000) NULL,
    [UomId] bigint NOT NULL,
    [Quantity] decimal(19,6) NOT NULL,
    [UnitPrice] decimal(19,4) NOT NULL,
    [VatRate] decimal(9,4) NOT NULL CONSTRAINT [DF_pur_PurchaseOrderLine_VatRate] DEFAULT (0),
    [PrLineId] bigint NULL,
    [AwardLineId] bigint NULL,
    [BoqItemId] bigint NULL,
    [CostCodeId] bigint NULL,
    [ReceivedQuantity] decimal(19,6) NOT NULL CONSTRAINT [DF_pur_PurchaseOrderLine_ReceivedQuantity] DEFAULT (0),
    [ReturnedQuantity] decimal(19,6) NOT NULL CONSTRAINT [DF_pur_PurchaseOrderLine_ReturnedQuantity] DEFAULT (0),
    [InvoicedQuantity] decimal(19,6) NOT NULL CONSTRAINT [DF_pur_PurchaseOrderLine_InvoicedQuantity] DEFAULT (0),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_pur_PurchaseOrderLine_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    [Amount] AS CAST(Quantity * UnitPrice AS decimal(19,4)) PERSISTED,
    CONSTRAINT [CK_pur_PurchaseOrderLine_1] CHECK (Quantity > 0),
    CONSTRAINT [CK_pur_PurchaseOrderLine_2] CHECK (UnitPrice >= 0),
    CONSTRAINT [CK_pur_PurchaseOrderLine_3] CHECK (ReceivedQuantity >= 0),
    CONSTRAINT [CK_pur_PurchaseOrderLine_4] CHECK (ReturnedQuantity <= ReceivedQuantity),
    CONSTRAINT [CK_pur_PurchaseOrderLine_5] CHECK (InvoicedQuantity <= ReceivedQuantity - ReturnedQuantity)
);
GO
IF OBJECT_ID(N'pur.Delivery', N'U') IS NULL
CREATE TABLE [pur].[Delivery] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_pur_Delivery] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [PoId] bigint NOT NULL,
    [DeliveryNo] nvarchar(50) NOT NULL,
    [ExpectedDate] date NULL,
    [ActualDate] date NULL,
    [Carrier] nvarchar(150) NULL,
    [VehicleNo] nvarchar(30) NULL,
    [Note] nvarchar(1000) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_pur_Delivery_Status] DEFAULT ('SCHEDULED'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_pur_Delivery_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_pur_Delivery_Status] CHECK ([Status] IN (N'SCHEDULED', N'IN_TRANSIT', N'DELIVERED', N'DELAYED', N'CANCELLED'))
);
GO
IF OBJECT_ID(N'ctr.Contract', N'U') IS NULL
CREATE TABLE [ctr].[Contract] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ctr_Contract] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [ContractNo] nvarchar(50) NOT NULL,
    [ContractName] nvarchar(255) NOT NULL,
    [ContractType] nvarchar(30) NOT NULL,
    [Direction] nvarchar(30) NOT NULL,
    [ProjectId] bigint NOT NULL,
    [PartnerId] bigint NOT NULL,
    [ParentContractId] bigint NULL,
    [SignedDate] date NULL,
    [EffectiveDate] date NULL,
    [ExpiryDate] date NULL,
    [CurrencyId] bigint NOT NULL,
    [OriginalValue] decimal(19,4) NOT NULL CONSTRAINT [DF_ctr_Contract_OriginalValue] DEFAULT (0),
    [ApprovedVariationValue] decimal(19,4) NOT NULL CONSTRAINT [DF_ctr_Contract_ApprovedVariationValue] DEFAULT (0),
    [VatRate] decimal(9,4) NOT NULL CONSTRAINT [DF_ctr_Contract_VatRate] DEFAULT (0),
    [AdvancePercent] decimal(9,4) NOT NULL CONSTRAINT [DF_ctr_Contract_AdvancePercent] DEFAULT (0),
    [RetentionPercent] decimal(9,4) NOT NULL CONSTRAINT [DF_ctr_Contract_RetentionPercent] DEFAULT (0),
    [WarrantyMonths] int NOT NULL CONSTRAINT [DF_ctr_Contract_WarrantyMonths] DEFAULT (0),
    [PricingType] nvarchar(30) NOT NULL CONSTRAINT [DF_ctr_Contract_PricingType] DEFAULT ('UNIT_PRICE'),
    [BoqId] bigint NULL,
    [WorkPackageId] bigint NULL,
    [RfqAwardId] bigint NULL,
    [TenderPackageId] bigint NULL,
    [OwnerUserId] bigint NULL,
    [WorkflowInstanceId] bigint NULL,
    [Note] nvarchar(max) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_ctr_Contract_Status] DEFAULT ('DRAFT'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ctr_Contract_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_ctr_Contract_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    [CurrentValue] AS CAST(OriginalValue + ApprovedVariationValue AS decimal(19,4)) PERSISTED,
    CONSTRAINT [CK_ctr_Contract_ContractType] CHECK ([ContractType] IN (N'INVESTOR', N'MAIN_CONTRACTOR', N'SUBCONTRACT', N'SUPPLY', N'SERVICE', N'EQUIPMENT_RENTAL')),
    CONSTRAINT [CK_ctr_Contract_Direction] CHECK ([Direction] IN (N'REVENUE', N'COST')),
    CONSTRAINT [CK_ctr_Contract_PricingType] CHECK ([PricingType] IN (N'LUMP_SUM', N'UNIT_PRICE', N'COST_PLUS', N'MIXED')),
    CONSTRAINT [CK_ctr_Contract_Status] CHECK ([Status] IN (N'DRAFT', N'PENDING_APPROVAL', N'ACTIVE', N'SUSPENDED', N'COMPLETED', N'LIQUIDATED', N'TERMINATED', N'CANCELLED')),
    CONSTRAINT [CK_ctr_Contract_1] CHECK (OriginalValue >= 0),
    CONSTRAINT [CK_ctr_Contract_2] CHECK (AdvancePercent BETWEEN 0 AND 100),
    CONSTRAINT [CK_ctr_Contract_3] CHECK (RetentionPercent BETWEEN 0 AND 100),
    CONSTRAINT [CK_ctr_Contract_4] CHECK ((Direction = 'REVENUE' AND ContractType IN ('INVESTOR','MAIN_CONTRACTOR')) OR (Direction = 'COST' AND ContractType NOT IN ('INVESTOR')))
);
GO
IF OBJECT_ID(N'ctr.Appendix', N'U') IS NULL
CREATE TABLE [ctr].[Appendix] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ctr_Appendix] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [ContractId] bigint NOT NULL,
    [AppendixNo] nvarchar(50) NOT NULL,
    [AppendixType] nvarchar(30) NOT NULL,
    [SignedDate] date NULL,
    [ValueChange] decimal(19,4) NOT NULL CONSTRAINT [DF_ctr_Appendix_ValueChange] DEFAULT (0),
    [NewExpiryDate] date NULL,
    [Description] nvarchar(max) NULL,
    [WorkflowInstanceId] bigint NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_ctr_Appendix_Status] DEFAULT ('DRAFT'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ctr_Appendix_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_ctr_Appendix_AppendixType] CHECK ([AppendixType] IN (N'VARIATION', N'EXTENSION', N'PRICE_ADJUSTMENT', N'OTHER')),
    CONSTRAINT [CK_ctr_Appendix_Status] CHECK ([Status] IN (N'DRAFT', N'PENDING_APPROVAL', N'APPROVED', N'REJECTED'))
);
GO
IF OBJECT_ID(N'ctr.PaymentTerm', N'U') IS NULL
CREATE TABLE [ctr].[PaymentTerm] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ctr_PaymentTerm] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [ContractId] bigint NOT NULL,
    [TermNo] int NOT NULL,
    [Description] nvarchar(500) NOT NULL,
    [TermType] nvarchar(30) NOT NULL,
    [Percent] decimal(9,4) NULL,
    [Amount] decimal(19,4) NULL,
    [MilestoneId] bigint NULL,
    [DueDays] int NULL,
    [PlannedDate] date NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ctr_PaymentTerm_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_ctr_PaymentTerm_TermType] CHECK ([TermType] IN (N'ADVANCE', N'PROGRESS', N'MILESTONE', N'FINAL', N'RETENTION_RELEASE'))
);
GO
IF OBJECT_ID(N'ctr.Guarantee', N'U') IS NULL
CREATE TABLE [ctr].[Guarantee] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ctr_Guarantee] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [ContractId] bigint NULL,
    [TenderPackageId] bigint NULL,
    [GuaranteeType] nvarchar(30) NOT NULL,
    [IssuingBank] nvarchar(150) NOT NULL,
    [GuaranteeNo] nvarchar(100) NOT NULL,
    [Amount] decimal(19,4) NOT NULL,
    [IssueDate] date NOT NULL,
    [ExpiryDate] date NOT NULL,
    [DocumentId] bigint NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_ctr_Guarantee_Status] DEFAULT ('ACTIVE'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ctr_Guarantee_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_ctr_Guarantee_GuaranteeType] CHECK ([GuaranteeType] IN (N'BID', N'PERFORMANCE', N'ADVANCE', N'WARRANTY')),
    CONSTRAINT [CK_ctr_Guarantee_Status] CHECK ([Status] IN (N'ACTIVE', N'RELEASED', N'EXPIRED', N'CLAIMED')),
    CONSTRAINT [CK_ctr_Guarantee_1] CHECK (ContractId IS NOT NULL OR TenderPackageId IS NOT NULL),
    CONSTRAINT [CK_ctr_Guarantee_2] CHECK (ExpiryDate >= IssueDate)
);
GO
IF OBJECT_ID(N'ctr.ContractLine', N'U') IS NULL
CREATE TABLE [ctr].[ContractLine] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ctr_ContractLine] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [ContractId] bigint NOT NULL,
    [BoqItemId] bigint NOT NULL,
    [ContractQuantity] decimal(19,6) NOT NULL,
    [VariationQuantity] decimal(19,6) NOT NULL CONSTRAINT [DF_ctr_ContractLine_VariationQuantity] DEFAULT (0),
    [UnitPrice] decimal(19,4) NOT NULL,
    [AcceptedQuantity] decimal(19,6) NOT NULL CONSTRAINT [DF_ctr_ContractLine_AcceptedQuantity] DEFAULT (0),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ctr_ContractLine_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_ctr_ContractLine_1] CHECK (ContractQuantity >= 0),
    CONSTRAINT [CK_ctr_ContractLine_2] CHECK (AcceptedQuantity >= 0),
    CONSTRAINT [CK_ctr_ContractLine_3] CHECK (AcceptedQuantity <= ContractQuantity + VariationQuantity)
);
GO
IF OBJECT_ID(N'ctr.Variation', N'U') IS NULL
CREATE TABLE [ctr].[Variation] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ctr_Variation] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [ContractId] bigint NOT NULL,
    [VariationNo] nvarchar(50) NOT NULL,
    [Title] nvarchar(255) NOT NULL,
    [Reason] nvarchar(max) NULL,
    [VariationType] nvarchar(30) NOT NULL,
    [ProposedAmount] decimal(19,4) NOT NULL CONSTRAINT [DF_ctr_Variation_ProposedAmount] DEFAULT (0),
    [ApprovedAmount] decimal(19,4) NULL,
    [TimeImpactDays] int NOT NULL CONSTRAINT [DF_ctr_Variation_TimeImpactDays] DEFAULT (0),
    [AppendixId] bigint NULL,
    [WorkflowInstanceId] bigint NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_ctr_Variation_Status] DEFAULT ('DRAFT'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ctr_Variation_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_ctr_Variation_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_ctr_Variation_VariationType] CHECK ([VariationType] IN (N'ADDITION', N'OMISSION', N'SUBSTITUTION')),
    CONSTRAINT [CK_ctr_Variation_Status] CHECK ([Status] IN (N'DRAFT', N'PENDING_APPROVAL', N'APPROVED', N'REJECTED', N'CANCELLED'))
);
GO
IF OBJECT_ID(N'ctr.VariationLine', N'U') IS NULL
CREATE TABLE [ctr].[VariationLine] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ctr_VariationLine] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [VariationId] bigint NOT NULL,
    [BoqItemId] bigint NULL,
    [Description] nvarchar(1000) NOT NULL,
    [UomId] bigint NULL,
    [Quantity] decimal(19,6) NOT NULL,
    [UnitPrice] decimal(19,4) NOT NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ctr_VariationLine_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    [Amount] AS CAST(Quantity * UnitPrice AS decimal(19,4)) PERSISTED
);
GO
IF OBJECT_ID(N'ctr.Liquidation', N'U') IS NULL
CREATE TABLE [ctr].[Liquidation] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ctr_Liquidation] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [ContractId] bigint NOT NULL,
    [LiquidationDate] date NOT NULL,
    [FinalValue] decimal(19,4) NOT NULL,
    [PaidAmount] decimal(19,4) NOT NULL,
    [RetentionAmount] decimal(19,4) NOT NULL CONSTRAINT [DF_ctr_Liquidation_RetentionAmount] DEFAULT (0),
    [Note] nvarchar(max) NULL,
    [DocumentId] bigint NULL,
    [WorkflowInstanceId] bigint NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_ctr_Liquidation_Status] DEFAULT ('DRAFT'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ctr_Liquidation_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_ctr_Liquidation_Status] CHECK ([Status] IN (N'DRAFT', N'PENDING_APPROVAL', N'APPROVED'))
);
GO
IF OBJECT_ID(N'inv.Warehouse', N'U') IS NULL
CREATE TABLE [inv].[Warehouse] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_inv_Warehouse] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [WarehouseCode] nvarchar(50) NOT NULL,
    [WarehouseName] nvarchar(255) NOT NULL,
    [WarehouseType] nvarchar(30) NOT NULL,
    [ProjectId] bigint NULL,
    [BranchId] bigint NULL,
    [Address] nvarchar(500) NULL,
    [KeeperUserId] bigint NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_inv_Warehouse_Status] DEFAULT ('ACTIVE'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_inv_Warehouse_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_inv_Warehouse_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_inv_Warehouse_WarehouseType] CHECK ([WarehouseType] IN (N'CENTRAL', N'SITE', N'BRANCH')),
    CONSTRAINT [CK_inv_Warehouse_Status] CHECK ([Status] IN (N'ACTIVE', N'CLOSED')),
    CONSTRAINT [CK_inv_Warehouse_1] CHECK (WarehouseType <> 'SITE' OR ProjectId IS NOT NULL)
);
GO
IF OBJECT_ID(N'inv.Lot', N'U') IS NULL
CREATE TABLE [inv].[Lot] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_inv_Lot] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [MaterialId] bigint NOT NULL,
    [LotNo] nvarchar(100) NOT NULL,
    [ManufactureDate] date NULL,
    [ExpiryDate] date NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_inv_Lot_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'inv.Serial', N'U') IS NULL
CREATE TABLE [inv].[Serial] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_inv_Serial] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [MaterialId] bigint NOT NULL,
    [SerialNo] nvarchar(100) NOT NULL,
    [LotId] bigint NULL,
    [WarehouseId] bigint NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_inv_Serial_Status] DEFAULT ('IN_STOCK'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_inv_Serial_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_inv_Serial_Status] CHECK ([Status] IN (N'IN_STOCK', N'ISSUED', N'RETURNED', N'DAMAGED'))
);
GO
IF OBJECT_ID(N'inv.StockDocument', N'U') IS NULL
CREATE TABLE [inv].[StockDocument] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_inv_StockDocument] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [DocNo] nvarchar(50) NOT NULL,
    [DocType] nvarchar(30) NOT NULL,
    [WarehouseId] bigint NOT NULL,
    [CounterWarehouseId] bigint NULL,
    [TransferPairId] bigint NULL,
    [ProjectId] bigint NULL,
    [PoId] bigint NULL,
    [DeliveryId] bigint NULL,
    [PartnerId] bigint NULL,
    [IssuedToUserId] bigint NULL,
    [WbsItemId] bigint NULL,
    [StockCountId] bigint NULL,
    [DocDate] date NOT NULL,
    [FiscalPeriodId] bigint NULL,
    [Reason] nvarchar(1000) NULL,
    [PostedAt] datetime2(3) NULL,
    [PostedBy] bigint NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_inv_StockDocument_Status] DEFAULT ('DRAFT'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_inv_StockDocument_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_inv_StockDocument_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_inv_StockDocument_DocType] CHECK ([DocType] IN (N'RECEIPT', N'ISSUE', N'TRANSFER_OUT', N'TRANSFER_IN', N'ADJUSTMENT', N'RETURN_TO_SUPPLIER', N'RETURN_FROM_SITE', N'DAMAGE')),
    CONSTRAINT [CK_inv_StockDocument_Status] CHECK ([Status] IN (N'DRAFT', N'POSTED', N'CANCELLED')),
    CONSTRAINT [CK_inv_StockDocument_1] CHECK (DocType NOT IN ('TRANSFER_OUT','TRANSFER_IN') OR CounterWarehouseId IS NOT NULL),
    CONSTRAINT [CK_inv_StockDocument_2] CHECK (DocType <> 'RETURN_TO_SUPPLIER' OR PartnerId IS NOT NULL)
);
GO
IF OBJECT_ID(N'inv.StockDocumentLine', N'U') IS NULL
CREATE TABLE [inv].[StockDocumentLine] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_inv_StockDocumentLine] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [DocumentId] bigint NOT NULL,
    [LineNo] int NOT NULL,
    [MaterialId] bigint NOT NULL,
    [LotId] bigint NULL,
    [SerialId] bigint NULL,
    [UomId] bigint NOT NULL,
    [Quantity] decimal(19,6) NOT NULL,
    [BaseQuantity] decimal(19,6) NOT NULL,
    [UnitCost] decimal(19,4) NOT NULL CONSTRAINT [DF_inv_StockDocumentLine_UnitCost] DEFAULT (0),
    [PoLineId] bigint NULL,
    [BoqItemId] bigint NULL,
    [CostCodeId] bigint NULL,
    [QcStatus] nvarchar(30) NOT NULL CONSTRAINT [DF_inv_StockDocumentLine_QcStatus] DEFAULT ('NA'),
    [Note] nvarchar(500) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_inv_StockDocumentLine_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    [Amount] AS CAST(BaseQuantity * UnitCost AS decimal(19,4)) PERSISTED,
    CONSTRAINT [CK_inv_StockDocumentLine_QcStatus] CHECK ([QcStatus] IN (N'NA', N'PENDING', N'PASSED', N'FAILED')),
    CONSTRAINT [CK_inv_StockDocumentLine_1] CHECK (Quantity <> 0),
    CONSTRAINT [CK_inv_StockDocumentLine_2] CHECK (UnitCost >= 0)
);
GO
IF OBJECT_ID(N'inv.StockBalance', N'U') IS NULL
CREATE TABLE [inv].[StockBalance] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_inv_StockBalance] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [WarehouseId] bigint NOT NULL,
    [MaterialId] bigint NOT NULL,
    [LotId] bigint NULL,
    [Quantity] decimal(19,6) NOT NULL CONSTRAINT [DF_inv_StockBalance_Quantity] DEFAULT (0),
    [ReservedQuantity] decimal(19,6) NOT NULL CONSTRAINT [DF_inv_StockBalance_ReservedQuantity] DEFAULT (0),
    [AvgUnitCost] decimal(19,4) NOT NULL CONSTRAINT [DF_inv_StockBalance_AvgUnitCost] DEFAULT (0),
    [TotalValue] decimal(19,4) NOT NULL CONSTRAINT [DF_inv_StockBalance_TotalValue] DEFAULT (0),
    [LastMovementAt] datetime2(3) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_inv_StockBalance_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_inv_StockBalance_1] CHECK (Quantity >= 0),
    CONSTRAINT [CK_inv_StockBalance_2] CHECK (ReservedQuantity >= 0)
);
GO
IF OBJECT_ID(N'inv.StockLedger', N'U') IS NULL
CREATE TABLE [inv].[StockLedger] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_inv_StockLedger] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [WarehouseId] bigint NOT NULL,
    [MaterialId] bigint NOT NULL,
    [LotId] bigint NULL,
    [DocumentLineId] bigint NOT NULL,
    [ProjectId] bigint NULL,
    [MovementDate] date NOT NULL,
    [QtyIn] decimal(19,6) NOT NULL CONSTRAINT [DF_inv_StockLedger_QtyIn] DEFAULT (0),
    [QtyOut] decimal(19,6) NOT NULL CONSTRAINT [DF_inv_StockLedger_QtyOut] DEFAULT (0),
    [UnitCost] decimal(19,4) NOT NULL CONSTRAINT [DF_inv_StockLedger_UnitCost] DEFAULT (0),
    [ValueIn] decimal(19,4) NOT NULL CONSTRAINT [DF_inv_StockLedger_ValueIn] DEFAULT (0),
    [ValueOut] decimal(19,4) NOT NULL CONSTRAINT [DF_inv_StockLedger_ValueOut] DEFAULT (0),
    [BalanceQty] decimal(19,6) NOT NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_inv_StockLedger_CreatedAt] DEFAULT (sysutcdatetime()),
    CONSTRAINT [CK_inv_StockLedger_1] CHECK (QtyIn >= 0),
    CONSTRAINT [CK_inv_StockLedger_2] CHECK (QtyOut >= 0)
);
GO
IF OBJECT_ID(N'inv.StockCount', N'U') IS NULL
CREATE TABLE [inv].[StockCount] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_inv_StockCount] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [CountNo] nvarchar(50) NOT NULL,
    [WarehouseId] bigint NOT NULL,
    [CountDate] date NOT NULL,
    [Note] nvarchar(1000) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_inv_StockCount_Status] DEFAULT ('DRAFT'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_inv_StockCount_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_inv_StockCount_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_inv_StockCount_Status] CHECK ([Status] IN (N'DRAFT', N'COUNTING', N'COMPLETED', N'ADJUSTED'))
);
GO
IF OBJECT_ID(N'inv.StockCountLine', N'U') IS NULL
CREATE TABLE [inv].[StockCountLine] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_inv_StockCountLine] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CountId] bigint NOT NULL,
    [MaterialId] bigint NOT NULL,
    [LotId] bigint NULL,
    [SystemQuantity] decimal(19,6) NOT NULL,
    [CountedQuantity] decimal(19,6) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_inv_StockCountLine_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    [DiffQuantity] AS CAST(ISNULL(CountedQuantity, SystemQuantity) - SystemQuantity AS decimal(19,6)) PERSISTED
);
GO
IF OBJECT_ID(N'inv.MinStockLevel', N'U') IS NULL
CREATE TABLE [inv].[MinStockLevel] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_inv_MinStockLevel] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [WarehouseId] bigint NOT NULL,
    [MaterialId] bigint NOT NULL,
    [MinQuantity] decimal(19,6) NOT NULL,
    [ReorderQuantity] decimal(19,6) NOT NULL CONSTRAINT [DF_inv_MinStockLevel_ReorderQuantity] DEFAULT (0),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_inv_MinStockLevel_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_inv_MinStockLevel_1] CHECK (MinQuantity >= 0)
);
GO
IF OBJECT_ID(N'ops.SiteDiary', N'U') IS NULL
CREATE TABLE [ops].[SiteDiary] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ops_SiteDiary] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [DiaryDate] date NOT NULL,
    [WeatherMorning] nvarchar(50) NULL,
    [WeatherAfternoon] nvarchar(50) NULL,
    [TemperatureC] decimal(18,4) NULL,
    [ManpowerCount] int NOT NULL CONSTRAINT [DF_ops_SiteDiary_ManpowerCount] DEFAULT (0),
    [EquipmentSummary] nvarchar(2000) NULL,
    [WorkSummary] nvarchar(max) NULL,
    [Issues] nvarchar(max) NULL,
    [Instructions] nvarchar(max) NULL,
    [ConfirmedBy] bigint NULL,
    [ConfirmedAt] datetime2(3) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_ops_SiteDiary_Status] DEFAULT ('DRAFT'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ops_SiteDiary_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_ops_SiteDiary_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_ops_SiteDiary_Status] CHECK ([Status] IN (N'DRAFT', N'SUBMITTED', N'CONFIRMED'))
);
GO
IF OBJECT_ID(N'ops.SiteDiaryManpower', N'U') IS NULL
CREATE TABLE [ops].[SiteDiaryManpower] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ops_SiteDiaryManpower] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [DiaryId] bigint NOT NULL,
    [PartnerId] bigint NULL,
    [TradeName] nvarchar(100) NOT NULL,
    [HeadCount] int NOT NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ops_SiteDiaryManpower_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_ops_SiteDiaryManpower_1] CHECK (HeadCount >= 0)
);
GO
IF OBJECT_ID(N'ops.ProgressEntry', N'U') IS NULL
CREATE TABLE [ops].[ProgressEntry] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ops_ProgressEntry] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [WbsItemId] bigint NULL,
    [BoqItemId] bigint NULL,
    [ContractId] bigint NULL,
    [EntryDate] date NOT NULL,
    [Quantity] decimal(19,6) NOT NULL CONSTRAINT [DF_ops_ProgressEntry_Quantity] DEFAULT (0),
    [ProgressPercent] decimal(9,4) NULL,
    [SiteDiaryId] bigint NULL,
    [ReportedBy] bigint NOT NULL,
    [VerifiedBy] bigint NULL,
    [Note] nvarchar(2000) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_ops_ProgressEntry_Status] DEFAULT ('DRAFT'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ops_ProgressEntry_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_ops_ProgressEntry_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_ops_ProgressEntry_Status] CHECK ([Status] IN (N'DRAFT', N'SUBMITTED', N'VERIFIED', N'REJECTED')),
    CONSTRAINT [CK_ops_ProgressEntry_1] CHECK (WbsItemId IS NOT NULL OR BoqItemId IS NOT NULL),
    CONSTRAINT [CK_ops_ProgressEntry_2] CHECK (Quantity >= 0)
);
GO
IF OBJECT_ID(N'ops.QualityInspection', N'U') IS NULL
CREATE TABLE [ops].[QualityInspection] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ops_QualityInspection] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [InspectionNo] nvarchar(50) NOT NULL,
    [InspectionType] nvarchar(30) NOT NULL,
    [WbsItemId] bigint NULL,
    [StockDocumentId] bigint NULL,
    [InspectionDate] date NOT NULL,
    [InspectorUserId] bigint NOT NULL,
    [Findings] nvarchar(max) NULL,
    [Result] nvarchar(30) NOT NULL CONSTRAINT [DF_ops_QualityInspection_Result] DEFAULT ('PENDING'),
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_ops_QualityInspection_Status] DEFAULT ('DRAFT'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ops_QualityInspection_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_ops_QualityInspection_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_ops_QualityInspection_InspectionType] CHECK ([InspectionType] IN (N'MATERIAL_INCOMING', N'WORK', N'HOLD_POINT', N'FINAL')),
    CONSTRAINT [CK_ops_QualityInspection_Result] CHECK ([Result] IN (N'PENDING', N'PASS', N'FAIL', N'CONDITIONAL')),
    CONSTRAINT [CK_ops_QualityInspection_Status] CHECK ([Status] IN (N'DRAFT', N'DONE'))
);
GO
IF OBJECT_ID(N'ops.NonConformance', N'U') IS NULL
CREATE TABLE [ops].[NonConformance] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ops_NonConformance] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [InspectionId] bigint NULL,
    [NcrNo] nvarchar(50) NOT NULL,
    [Description] nvarchar(max) NOT NULL,
    [Severity] nvarchar(30) NOT NULL,
    [ResponsiblePartnerId] bigint NULL,
    [DueDate] date NULL,
    [ClosedAt] datetime2(3) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_ops_NonConformance_Status] DEFAULT ('OPEN'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ops_NonConformance_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_ops_NonConformance_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_ops_NonConformance_Severity] CHECK ([Severity] IN (N'MINOR', N'MAJOR', N'CRITICAL')),
    CONSTRAINT [CK_ops_NonConformance_Status] CHECK ([Status] IN (N'OPEN', N'IN_PROGRESS', N'CLOSED'))
);
GO
IF OBJECT_ID(N'ops.SafetyRecord', N'U') IS NULL
CREATE TABLE [ops].[SafetyRecord] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ops_SafetyRecord] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [RecordType] nvarchar(30) NOT NULL,
    [RecordDate] date NOT NULL,
    [Description] nvarchar(max) NOT NULL,
    [Severity] nvarchar(30) NULL,
    [ResponsiblePartnerId] bigint NULL,
    [CorrectiveAction] nvarchar(max) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_ops_SafetyRecord_Status] DEFAULT ('OPEN'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ops_SafetyRecord_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_ops_SafetyRecord_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_ops_SafetyRecord_RecordType] CHECK ([RecordType] IN (N'INSPECTION', N'TOOLBOX_TALK', N'VIOLATION', N'TRAINING', N'PERMIT')),
    CONSTRAINT [CK_ops_SafetyRecord_Severity] CHECK ([Severity] IN (N'LOW', N'MEDIUM', N'HIGH')),
    CONSTRAINT [CK_ops_SafetyRecord_Status] CHECK ([Status] IN (N'OPEN', N'CLOSED'))
);
GO
IF OBJECT_ID(N'ops.Incident', N'U') IS NULL
CREATE TABLE [ops].[Incident] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ops_Incident] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [IncidentNo] nvarchar(50) NOT NULL,
    [IncidentAt] datetime2(3) NOT NULL,
    [IncidentType] nvarchar(30) NOT NULL,
    [Severity] nvarchar(30) NOT NULL,
    [Location] nvarchar(255) NULL,
    [Description] nvarchar(max) NOT NULL,
    [InjuredCount] int NOT NULL CONSTRAINT [DF_ops_Incident_InjuredCount] DEFAULT (0),
    [RootCause] nvarchar(max) NULL,
    [CorrectiveAction] nvarchar(max) NULL,
    [ReportedBy] bigint NOT NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_ops_Incident_Status] DEFAULT ('REPORTED'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ops_Incident_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_ops_Incident_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_ops_Incident_IncidentType] CHECK ([IncidentType] IN (N'ACCIDENT', N'NEAR_MISS', N'DAMAGE', N'ENVIRONMENT', N'QUALITY', N'OTHER')),
    CONSTRAINT [CK_ops_Incident_Severity] CHECK ([Severity] IN (N'LOW', N'MEDIUM', N'HIGH', N'CRITICAL')),
    CONSTRAINT [CK_ops_Incident_Status] CHECK ([Status] IN (N'REPORTED', N'INVESTIGATING', N'RESOLVED', N'CLOSED'))
);
GO
IF OBJECT_ID(N'ops.SitePhoto', N'U') IS NULL
CREATE TABLE [ops].[SitePhoto] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ops_SitePhoto] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [DocumentId] bigint NOT NULL,
    [TakenAt] datetime2(3) NULL,
    [Latitude] decimal(9,6) NULL,
    [Longitude] decimal(9,6) NULL,
    [Caption] nvarchar(500) NULL,
    [WbsItemId] bigint NULL,
    [SiteDiaryId] bigint NULL,
    [IncidentId] bigint NULL,
    [CreatedBy] bigint NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ops_SitePhoto_CreatedAt] DEFAULT (sysutcdatetime())
);
GO
IF OBJECT_ID(N'acp.Acceptance', N'U') IS NULL
CREATE TABLE [acp].[Acceptance] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_acp_Acceptance] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [AcceptanceNo] nvarchar(50) NOT NULL,
    [AcceptanceType] nvarchar(30) NOT NULL,
    [ProjectId] bigint NOT NULL,
    [ContractId] bigint NULL,
    [PartnerId] bigint NULL,
    [MilestoneId] bigint NULL,
    [WbsItemId] bigint NULL,
    [InspectionId] bigint NULL,
    [PeriodFrom] date NULL,
    [PeriodTo] date NULL,
    [AcceptanceDate] date NOT NULL,
    [IsInternal] bit NOT NULL CONSTRAINT [DF_acp_Acceptance_IsInternal] DEFAULT (0),
    [TotalAmount] decimal(19,4) NOT NULL CONSTRAINT [DF_acp_Acceptance_TotalAmount] DEFAULT (0),
    [WorkflowInstanceId] bigint NULL,
    [ApprovedAt] datetime2(3) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_acp_Acceptance_Status] DEFAULT ('DRAFT'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_acp_Acceptance_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_acp_Acceptance_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_acp_Acceptance_AcceptanceType] CHECK ([AcceptanceType] IN (N'WORK', N'STAGE', N'MATERIAL_INCOMING', N'SUBCONTRACTOR', N'INVESTOR')),
    CONSTRAINT [CK_acp_Acceptance_Status] CHECK ([Status] IN (N'DRAFT', N'PENDING_APPROVAL', N'APPROVED', N'REJECTED', N'CANCELLED')),
    CONSTRAINT [CK_acp_Acceptance_1] CHECK (AcceptanceType NOT IN ('SUBCONTRACTOR','INVESTOR') OR ContractId IS NOT NULL)
);
GO
IF OBJECT_ID(N'acp.AcceptanceLine', N'U') IS NULL
CREATE TABLE [acp].[AcceptanceLine] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_acp_AcceptanceLine] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [AcceptanceId] bigint NOT NULL,
    [BoqItemId] bigint NOT NULL,
    [ContractLineId] bigint NULL,
    [ContractQuantity] decimal(19,6) NOT NULL CONSTRAINT [DF_acp_AcceptanceLine_ContractQuantity] DEFAULT (0),
    [PreviousQuantity] decimal(19,6) NOT NULL CONSTRAINT [DF_acp_AcceptanceLine_PreviousQuantity] DEFAULT (0),
    [CurrentQuantity] decimal(19,6) NOT NULL,
    [UnitPrice] decimal(19,4) NOT NULL CONSTRAINT [DF_acp_AcceptanceLine_UnitPrice] DEFAULT (0),
    [VariationLineId] bigint NULL,
    [Note] nvarchar(500) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_acp_AcceptanceLine_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    [CumulativeQuantity] AS CAST(PreviousQuantity + CurrentQuantity AS decimal(19,6)) PERSISTED,
    [Amount] AS CAST(CurrentQuantity * UnitPrice AS decimal(19,4)) PERSISTED,
    CONSTRAINT [CK_acp_AcceptanceLine_1] CHECK (CurrentQuantity > 0)
);
GO
IF OBJECT_ID(N'acp.PaymentClaim', N'U') IS NULL
CREATE TABLE [acp].[PaymentClaim] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_acp_PaymentClaim] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [ClaimNo] nvarchar(50) NOT NULL,
    [ContractId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [Direction] nvarchar(30) NOT NULL,
    [PeriodNo] int NOT NULL,
    [ClaimDate] date NOT NULL,
    [GrossAmount] decimal(19,4) NOT NULL CONSTRAINT [DF_acp_PaymentClaim_GrossAmount] DEFAULT (0),
    [AdvanceRecovery] decimal(19,4) NOT NULL CONSTRAINT [DF_acp_PaymentClaim_AdvanceRecovery] DEFAULT (0),
    [RetentionAmount] decimal(19,4) NOT NULL CONSTRAINT [DF_acp_PaymentClaim_RetentionAmount] DEFAULT (0),
    [Deductions] decimal(19,4) NOT NULL CONSTRAINT [DF_acp_PaymentClaim_Deductions] DEFAULT (0),
    [VatAmount] decimal(19,4) NOT NULL CONSTRAINT [DF_acp_PaymentClaim_VatAmount] DEFAULT (0),
    [CertifiedAmount] decimal(19,4) NULL,
    [CertifiedDate] date NULL,
    [WorkflowInstanceId] bigint NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_acp_PaymentClaim_Status] DEFAULT ('DRAFT'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_acp_PaymentClaim_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_acp_PaymentClaim_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    [NetAmount] AS CAST(GrossAmount - AdvanceRecovery - RetentionAmount - Deductions + VatAmount AS decimal(19,4)) PERSISTED,
    CONSTRAINT [CK_acp_PaymentClaim_Direction] CHECK ([Direction] IN (N'RECEIVABLE', N'PAYABLE')),
    CONSTRAINT [CK_acp_PaymentClaim_Status] CHECK ([Status] IN (N'DRAFT', N'PENDING_APPROVAL', N'SUBMITTED', N'CERTIFIED', N'REJECTED', N'CANCELLED'))
);
GO
IF OBJECT_ID(N'acp.PaymentClaimAcceptance', N'U') IS NULL
CREATE TABLE [acp].[PaymentClaimAcceptance] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_acp_PaymentClaimAcceptance] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [ClaimId] bigint NOT NULL,
    [AcceptanceId] bigint NOT NULL,
    [Amount] decimal(19,4) NOT NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_acp_PaymentClaimAcceptance_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'acp.FinalSettlement', N'U') IS NULL
CREATE TABLE [acp].[FinalSettlement] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_acp_FinalSettlement] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [ContractId] bigint NOT NULL,
    [SettlementDate] date NOT NULL,
    [ContractValue] decimal(19,4) NOT NULL,
    [VariationValue] decimal(19,4) NOT NULL,
    [AcceptedValue] decimal(19,4) NOT NULL,
    [PaidValue] decimal(19,4) NOT NULL,
    [RetentionValue] decimal(19,4) NOT NULL,
    [FinalValue] decimal(19,4) NOT NULL,
    [WorkflowInstanceId] bigint NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_acp_FinalSettlement_Status] DEFAULT ('DRAFT'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_acp_FinalSettlement_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_acp_FinalSettlement_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_acp_FinalSettlement_Status] CHECK ([Status] IN (N'DRAFT', N'PENDING_APPROVAL', N'APPROVED'))
);
GO
IF OBJECT_ID(N'eqp.Equipment', N'U') IS NULL
CREATE TABLE [eqp].[Equipment] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_eqp_Equipment] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [EquipmentCode] nvarchar(50) NOT NULL,
    [EquipmentName] nvarchar(255) NOT NULL,
    [EquipmentType] nvarchar(30) NOT NULL,
    [CategoryId] bigint NULL,
    [Model] nvarchar(100) NULL,
    [SerialNo] nvarchar(100) NULL,
    [PlateNo] nvarchar(30) NULL,
    [OwnershipType] nvarchar(30) NOT NULL,
    [OwnerPartnerId] bigint NULL,
    [PurchaseDate] date NULL,
    [PurchaseCost] decimal(19,4) NOT NULL CONSTRAINT [DF_eqp_Equipment_PurchaseCost] DEFAULT (0),
    [UsefulLifeMonths] int NULL,
    [ResidualValue] decimal(19,4) NOT NULL CONSTRAINT [DF_eqp_Equipment_ResidualValue] DEFAULT (0),
    [CurrentProjectId] bigint NULL,
    [Condition] nvarchar(30) NOT NULL CONSTRAINT [DF_eqp_Equipment_Condition] DEFAULT ('AVAILABLE'),
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_eqp_Equipment_Status] DEFAULT ('ACTIVE'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_eqp_Equipment_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_eqp_Equipment_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_eqp_Equipment_EquipmentType] CHECK ([EquipmentType] IN (N'MACHINE', N'VEHICLE', N'TOOL', N'OTHER')),
    CONSTRAINT [CK_eqp_Equipment_OwnershipType] CHECK ([OwnershipType] IN (N'OWNED', N'RENTED', N'LEASED')),
    CONSTRAINT [CK_eqp_Equipment_Condition] CHECK ([Condition] IN (N'AVAILABLE', N'IN_USE', N'MAINTENANCE', N'BROKEN', N'DISPOSED')),
    CONSTRAINT [CK_eqp_Equipment_Status] CHECK ([Status] IN (N'ACTIVE', N'DISPOSED')),
    CONSTRAINT [CK_eqp_Equipment_1] CHECK (OwnershipType = 'OWNED' OR OwnerPartnerId IS NOT NULL)
);
GO
IF OBJECT_ID(N'eqp.Assignment', N'U') IS NULL
CREATE TABLE [eqp].[Assignment] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_eqp_Assignment] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [EquipmentId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [FromDate] date NOT NULL,
    [ToDate] date NULL,
    [DailyRate] decimal(19,4) NOT NULL CONSTRAINT [DF_eqp_Assignment_DailyRate] DEFAULT (0),
    [ResponsibleUserId] bigint NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_eqp_Assignment_Status] DEFAULT ('PLANNED'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_eqp_Assignment_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_eqp_Assignment_Status] CHECK ([Status] IN (N'PLANNED', N'ACTIVE', N'RETURNED')),
    CONSTRAINT [CK_eqp_Assignment_1] CHECK (ToDate IS NULL OR ToDate >= FromDate)
);
GO
IF OBJECT_ID(N'eqp.Maintenance', N'U') IS NULL
CREATE TABLE [eqp].[Maintenance] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_eqp_Maintenance] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [EquipmentId] bigint NOT NULL,
    [MaintenanceType] nvarchar(30) NOT NULL,
    [PlannedDate] date NULL,
    [PerformedDate] date NULL,
    [VendorPartnerId] bigint NULL,
    [ProjectId] bigint NULL,
    [Cost] decimal(19,4) NOT NULL CONSTRAINT [DF_eqp_Maintenance_Cost] DEFAULT (0),
    [MeterReading] decimal(18,4) NULL,
    [Description] nvarchar(2000) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_eqp_Maintenance_Status] DEFAULT ('PLANNED'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_eqp_Maintenance_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_eqp_Maintenance_MaintenanceType] CHECK ([MaintenanceType] IN (N'PREVENTIVE', N'REPAIR', N'INSPECTION')),
    CONSTRAINT [CK_eqp_Maintenance_Status] CHECK ([Status] IN (N'PLANNED', N'DONE', N'CANCELLED'))
);
GO
IF OBJECT_ID(N'eqp.UsageLog', N'U') IS NULL
CREATE TABLE [eqp].[UsageLog] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_eqp_UsageLog] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [EquipmentId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [UsageDate] date NOT NULL,
    [Hours] decimal(18,4) NOT NULL CONSTRAINT [DF_eqp_UsageLog_Hours] DEFAULT (0),
    [FuelLiters] decimal(18,4) NOT NULL CONSTRAINT [DF_eqp_UsageLog_FuelLiters] DEFAULT (0),
    [OperatorName] nvarchar(150) NULL,
    [Note] nvarchar(500) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_eqp_UsageLog_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'eqp.Depreciation', N'U') IS NULL
CREATE TABLE [eqp].[Depreciation] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_eqp_Depreciation] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [EquipmentId] bigint NOT NULL,
    [FiscalPeriodId] bigint NOT NULL,
    [Amount] decimal(19,4) NOT NULL,
    [AccumulatedAmount] decimal(19,4) NOT NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_eqp_Depreciation_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'eqp.OperatingCost', N'U') IS NULL
CREATE TABLE [eqp].[OperatingCost] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_eqp_OperatingCost] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [EquipmentId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [CostDate] date NOT NULL,
    [CostType] nvarchar(30) NOT NULL,
    [Amount] decimal(19,4) NOT NULL,
    [Description] nvarchar(500) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_eqp_OperatingCost_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_eqp_OperatingCost_CostType] CHECK ([CostType] IN (N'FUEL', N'RENTAL', N'REPAIR', N'OPERATOR', N'TRANSPORT', N'OTHER')),
    CONSTRAINT [CK_eqp_OperatingCost_1] CHECK (Amount >= 0)
);
GO
IF OBJECT_ID(N'fin.Budget', N'U') IS NULL
CREATE TABLE [fin].[Budget] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_fin_Budget] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [BudgetNo] nvarchar(50) NOT NULL,
    [VersionNo] int NOT NULL CONSTRAINT [DF_fin_Budget_VersionNo] DEFAULT (1),
    [BudgetType] nvarchar(30) NOT NULL,
    [EstimateId] bigint NULL,
    [TotalAmount] decimal(19,4) NOT NULL CONSTRAINT [DF_fin_Budget_TotalAmount] DEFAULT (0),
    [IsCurrent] bit NOT NULL CONSTRAINT [DF_fin_Budget_IsCurrent] DEFAULT (0),
    [WorkflowInstanceId] bigint NULL,
    [ApprovedAt] datetime2(3) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_fin_Budget_Status] DEFAULT ('DRAFT'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_fin_Budget_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_fin_Budget_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_fin_Budget_BudgetType] CHECK ([BudgetType] IN (N'ORIGINAL', N'REVISED')),
    CONSTRAINT [CK_fin_Budget_Status] CHECK ([Status] IN (N'DRAFT', N'PENDING_APPROVAL', N'APPROVED', N'REJECTED', N'SUPERSEDED'))
);
GO
IF OBJECT_ID(N'fin.BudgetLine', N'U') IS NULL
CREATE TABLE [fin].[BudgetLine] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_fin_BudgetLine] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [BudgetId] bigint NOT NULL,
    [CostCodeId] bigint NOT NULL,
    [WbsItemId] bigint NULL,
    [Description] nvarchar(500) NULL,
    [Amount] decimal(19,4) NOT NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_fin_BudgetLine_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_fin_BudgetLine_1] CHECK (Amount >= 0)
);
GO
IF OBJECT_ID(N'fin.ApInvoice', N'U') IS NULL
CREATE TABLE [fin].[ApInvoice] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_fin_ApInvoice] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [InvoiceNo] nvarchar(50) NOT NULL,
    [InvoiceSeries] nvarchar(20) NULL,
    [InvoiceDate] date NOT NULL,
    [PartnerId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [ContractId] bigint NULL,
    [PoId] bigint NULL,
    [PaymentClaimId] bigint NULL,
    [SubtotalAmount] decimal(19,4) NOT NULL,
    [VatAmount] decimal(19,4) NOT NULL CONSTRAINT [DF_fin_ApInvoice_VatAmount] DEFAULT (0),
    [DueDate] date NULL,
    [FiscalPeriodId] bigint NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_fin_ApInvoice_Status] DEFAULT ('DRAFT'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_fin_ApInvoice_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_fin_ApInvoice_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    [TotalAmount] AS CAST(SubtotalAmount + VatAmount AS decimal(19,4)) PERSISTED,
    CONSTRAINT [CK_fin_ApInvoice_Status] CHECK ([Status] IN (N'DRAFT', N'POSTED', N'CANCELLED'))
);
GO
IF OBJECT_ID(N'fin.ArInvoice', N'U') IS NULL
CREATE TABLE [fin].[ArInvoice] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_fin_ArInvoice] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [InvoiceNo] nvarchar(50) NOT NULL,
    [InvoiceSeries] nvarchar(20) NULL,
    [InvoiceDate] date NOT NULL,
    [PartnerId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [ContractId] bigint NULL,
    [PaymentClaimId] bigint NULL,
    [SubtotalAmount] decimal(19,4) NOT NULL,
    [VatAmount] decimal(19,4) NOT NULL CONSTRAINT [DF_fin_ArInvoice_VatAmount] DEFAULT (0),
    [DueDate] date NULL,
    [FiscalPeriodId] bigint NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_fin_ArInvoice_Status] DEFAULT ('DRAFT'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_fin_ArInvoice_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_fin_ArInvoice_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    [TotalAmount] AS CAST(SubtotalAmount + VatAmount AS decimal(19,4)) PERSISTED,
    CONSTRAINT [CK_fin_ArInvoice_Status] CHECK ([Status] IN (N'DRAFT', N'POSTED', N'CANCELLED'))
);
GO
IF OBJECT_ID(N'fin.Payable', N'U') IS NULL
CREATE TABLE [fin].[Payable] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_fin_Payable] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [PayableNo] nvarchar(50) NOT NULL,
    [PartnerId] bigint NOT NULL,
    [ProjectId] bigint NULL,
    [ContractId] bigint NULL,
    [SourceType] nvarchar(30) NOT NULL,
    [ApInvoiceId] bigint NULL,
    [PaymentClaimId] bigint NULL,
    [PaymentTermId] bigint NULL,
    [Description] nvarchar(1000) NOT NULL,
    [Amount] decimal(19,4) NOT NULL,
    [ScheduledAmount] decimal(19,4) NOT NULL CONSTRAINT [DF_fin_Payable_ScheduledAmount] DEFAULT (0),
    [PaidAmount] decimal(19,4) NOT NULL CONSTRAINT [DF_fin_Payable_PaidAmount] DEFAULT (0),
    [DueDate] date NOT NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_fin_Payable_Status] DEFAULT ('OPEN'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_fin_Payable_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_fin_Payable_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    [OpenAmount] AS CAST(Amount - PaidAmount AS decimal(19,4)) PERSISTED,
    CONSTRAINT [CK_fin_Payable_SourceType] CHECK ([SourceType] IN (N'AP_INVOICE', N'PAYMENT_CLAIM', N'ADVANCE', N'RETENTION_RELEASE', N'EXPENSE', N'OTHER')),
    CONSTRAINT [CK_fin_Payable_Status] CHECK ([Status] IN (N'OPEN', N'PARTIALLY_PAID', N'PAID', N'CANCELLED')),
    CONSTRAINT [CK_fin_Payable_1] CHECK (Amount > 0),
    CONSTRAINT [CK_fin_Payable_2] CHECK (PaidAmount >= 0),
    CONSTRAINT [CK_fin_Payable_3] CHECK (ScheduledAmount >= 0),
    CONSTRAINT [CK_fin_Payable_4] CHECK (PaidAmount + ScheduledAmount <= Amount),
    CONSTRAINT [CK_fin_Payable_5] CHECK (SourceType <> 'AP_INVOICE' OR ApInvoiceId IS NOT NULL),
    CONSTRAINT [CK_fin_Payable_6] CHECK (SourceType <> 'PAYMENT_CLAIM' OR PaymentClaimId IS NOT NULL)
);
GO
IF OBJECT_ID(N'fin.Receivable', N'U') IS NULL
CREATE TABLE [fin].[Receivable] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_fin_Receivable] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [ReceivableNo] nvarchar(50) NOT NULL,
    [PartnerId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [ContractId] bigint NULL,
    [SourceType] nvarchar(30) NOT NULL,
    [ArInvoiceId] bigint NULL,
    [PaymentClaimId] bigint NULL,
    [Description] nvarchar(1000) NOT NULL,
    [Amount] decimal(19,4) NOT NULL,
    [ReceivedAmount] decimal(19,4) NOT NULL CONSTRAINT [DF_fin_Receivable_ReceivedAmount] DEFAULT (0),
    [DueDate] date NOT NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_fin_Receivable_Status] DEFAULT ('OPEN'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_fin_Receivable_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_fin_Receivable_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    [OpenAmount] AS CAST(Amount - ReceivedAmount AS decimal(19,4)) PERSISTED,
    CONSTRAINT [CK_fin_Receivable_SourceType] CHECK ([SourceType] IN (N'AR_INVOICE', N'PAYMENT_CLAIM', N'ADVANCE', N'OTHER')),
    CONSTRAINT [CK_fin_Receivable_Status] CHECK ([Status] IN (N'OPEN', N'PARTIALLY_RECEIVED', N'RECEIVED', N'CANCELLED')),
    CONSTRAINT [CK_fin_Receivable_1] CHECK (Amount > 0),
    CONSTRAINT [CK_fin_Receivable_2] CHECK (ReceivedAmount BETWEEN 0 AND Amount)
);
GO
IF OBJECT_ID(N'fin.ProjectLedger', N'U') IS NULL
CREATE TABLE [fin].[ProjectLedger] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_fin_ProjectLedger] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [Category] nvarchar(30) NOT NULL,
    [Stage] nvarchar(30) NOT NULL,
    [CostCodeId] bigint NULL,
    [WbsItemId] bigint NULL,
    [PartnerId] bigint NULL,
    [EntryDate] date NOT NULL,
    [Amount] decimal(19,4) NOT NULL,
    [SourceType] nvarchar(50) NOT NULL,
    [SourceId] bigint NOT NULL,
    [SourceLineId] bigint NOT NULL CONSTRAINT [DF_fin_ProjectLedger_SourceLineId] DEFAULT (0),
    [FiscalPeriodId] bigint NULL,
    [ReversalOfId] bigint NULL,
    [Description] nvarchar(500) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_fin_ProjectLedger_CreatedAt] DEFAULT (sysutcdatetime()),
    CONSTRAINT [CK_fin_ProjectLedger_Category] CHECK ([Category] IN (N'COST', N'REVENUE')),
    CONSTRAINT [CK_fin_ProjectLedger_Stage] CHECK ([Stage] IN (N'COMMITTED', N'INCURRED', N'SETTLED'))
);
GO
IF OBJECT_ID(N'fin.CostForecast', N'U') IS NULL
CREATE TABLE [fin].[CostForecast] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_fin_CostForecast] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [CostCodeId] bigint NOT NULL,
    [ForecastDate] date NOT NULL,
    [EstimateToComplete] decimal(19,4) NOT NULL,
    [Note] nvarchar(1000) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_fin_CostForecast_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'fin.LaborCostImport', N'U') IS NULL
CREATE TABLE [fin].[LaborCostImport] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_fin_LaborCostImport] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [ProjectId] bigint NOT NULL,
    [FiscalPeriodId] bigint NOT NULL,
    [HrOnlineBatchRef] nvarchar(100) NOT NULL,
    [EmployeeCount] int NOT NULL,
    [Amount] decimal(19,4) NOT NULL,
    [ImportedAt] datetime2(3) NOT NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_fin_LaborCostImport_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'pay.BankAccount', N'U') IS NULL
CREATE TABLE [pay].[BankAccount] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_pay_BankAccount] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [AccountCode] nvarchar(50) NOT NULL,
    [BankName] nvarchar(150) NOT NULL,
    [BankBranch] nvarchar(150) NULL,
    [AccountNo] nvarchar(50) NOT NULL,
    [AccountName] nvarchar(150) NOT NULL,
    [CurrencyId] bigint NOT NULL,
    [OpeningBalance] decimal(19,4) NOT NULL CONSTRAINT [DF_pay_BankAccount_OpeningBalance] DEFAULT (0),
    [OpeningDate] date NOT NULL,
    [MinimumBalance] decimal(19,4) NOT NULL CONSTRAINT [DF_pay_BankAccount_MinimumBalance] DEFAULT (0),
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_pay_BankAccount_Status] DEFAULT ('ACTIVE'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_pay_BankAccount_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_pay_BankAccount_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_pay_BankAccount_Status] CHECK ([Status] IN (N'ACTIVE', N'CLOSED'))
);
GO
IF OBJECT_ID(N'pay.BankTransaction', N'U') IS NULL
CREATE TABLE [pay].[BankTransaction] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_pay_BankTransaction] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [BankAccountId] bigint NOT NULL,
    [TxnDate] date NOT NULL,
    [Direction] nvarchar(30) NOT NULL,
    [Amount] decimal(19,4) NOT NULL,
    [Description] nvarchar(1000) NULL,
    [CounterpartyName] nvarchar(255) NULL,
    [Reference] nvarchar(100) NULL,
    [ExternalRef] nvarchar(100) NULL,
    [Source] nvarchar(30) NOT NULL CONSTRAINT [DF_pay_BankTransaction_Source] DEFAULT ('MANUAL'),
    [PaymentVoucherId] bigint NULL,
    [ReceivableId] bigint NULL,
    [IsReconciled] bit NOT NULL CONSTRAINT [DF_pay_BankTransaction_IsReconciled] DEFAULT (0),
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_pay_BankTransaction_Status] DEFAULT ('POSTED'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_pay_BankTransaction_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_pay_BankTransaction_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_pay_BankTransaction_Direction] CHECK ([Direction] IN (N'IN', N'OUT')),
    CONSTRAINT [CK_pay_BankTransaction_Source] CHECK ([Source] IN (N'MANUAL', N'STATEMENT_IMPORT', N'BANK_API')),
    CONSTRAINT [CK_pay_BankTransaction_Status] CHECK ([Status] IN (N'POSTED', N'VOID')),
    CONSTRAINT [CK_pay_BankTransaction_1] CHECK (Amount > 0)
);
GO
IF OBJECT_ID(N'pay.PaymentPlan', N'U') IS NULL
CREATE TABLE [pay].[PaymentPlan] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_pay_PaymentPlan] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [PlanNo] nvarchar(50) NOT NULL,
    [WeekYear] smallint NOT NULL,
    [WeekNo] smallint NOT NULL,
    [WeekStart] date NOT NULL,
    [WeekEnd] date NOT NULL,
    [TotalProposed] decimal(19,4) NOT NULL CONSTRAINT [DF_pay_PaymentPlan_TotalProposed] DEFAULT (0),
    [TotalApproved] decimal(19,4) NOT NULL CONSTRAINT [DF_pay_PaymentPlan_TotalApproved] DEFAULT (0),
    [Note] nvarchar(2000) NULL,
    [WorkflowInstanceId] bigint NULL,
    [ApprovedAt] datetime2(3) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_pay_PaymentPlan_Status] DEFAULT ('DRAFT'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_pay_PaymentPlan_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_pay_PaymentPlan_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_pay_PaymentPlan_Status] CHECK ([Status] IN (N'DRAFT', N'PENDING_APPROVAL', N'APPROVED', N'REJECTED', N'EXECUTING', N'CLOSED', N'CANCELLED')),
    CONSTRAINT [CK_pay_PaymentPlan_1] CHECK (WeekNo BETWEEN 1 AND 53),
    CONSTRAINT [CK_pay_PaymentPlan_2] CHECK (WeekEnd >= WeekStart)
);
GO
IF OBJECT_ID(N'pay.PaymentPlanLine', N'U') IS NULL
CREATE TABLE [pay].[PaymentPlanLine] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_pay_PaymentPlanLine] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [PlanId] bigint NOT NULL,
    [LineNo] int NOT NULL,
    [PayableId] bigint NOT NULL,
    [PartnerId] bigint NOT NULL,
    [ProjectId] bigint NULL,
    [ContractId] bigint NULL,
    [Description] nvarchar(1000) NOT NULL,
    [OpenAmountSnapshot] decimal(19,4) NOT NULL,
    [ProposedAmount] decimal(19,4) NOT NULL,
    [ApprovedAmount] decimal(19,4) NULL,
    [DueDate] date NOT NULL,
    [Priority] nvarchar(30) NOT NULL CONSTRAINT [DF_pay_PaymentPlanLine_Priority] DEFAULT ('NORMAL'),
    [SourceBankAccountId] bigint NULL,
    [ProposedBy] bigint NOT NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_pay_PaymentPlanLine_Status] DEFAULT ('PROPOSED'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_pay_PaymentPlanLine_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_pay_PaymentPlanLine_Priority] CHECK ([Priority] IN (N'CRITICAL', N'HIGH', N'NORMAL', N'LOW')),
    CONSTRAINT [CK_pay_PaymentPlanLine_Status] CHECK ([Status] IN (N'PROPOSED', N'APPROVED', N'REJECTED', N'DEFERRED', N'PAID', N'CANCELLED')),
    CONSTRAINT [CK_pay_PaymentPlanLine_1] CHECK (ProposedAmount > 0),
    CONSTRAINT [CK_pay_PaymentPlanLine_2] CHECK (ApprovedAmount IS NULL OR (ApprovedAmount >= 0 AND ApprovedAmount <= ProposedAmount))
);
GO
IF OBJECT_ID(N'pay.PaymentOrder', N'U') IS NULL
CREATE TABLE [pay].[PaymentOrder] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_pay_PaymentOrder] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [OrderNo] nvarchar(50) NOT NULL,
    [PlanLineId] bigint NOT NULL,
    [PayableId] bigint NOT NULL,
    [PartnerId] bigint NOT NULL,
    [PartnerBankAccountId] bigint NULL,
    [BankAccountId] bigint NOT NULL,
    [Amount] decimal(19,4) NOT NULL,
    [BankReference] nvarchar(100) NULL,
    [SentAt] datetime2(3) NULL,
    [ConfirmedAt] datetime2(3) NULL,
    [ConfirmedBy] bigint NULL,
    [FailureReason] nvarchar(1000) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_pay_PaymentOrder_Status] DEFAULT ('CREATED'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_pay_PaymentOrder_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_pay_PaymentOrder_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_pay_PaymentOrder_Status] CHECK ([Status] IN (N'CREATED', N'SENT_TO_BANK', N'CONFIRMED', N'FAILED', N'CANCELLED')),
    CONSTRAINT [CK_pay_PaymentOrder_1] CHECK (Amount > 0)
);
GO
IF OBJECT_ID(N'pay.PaymentVoucher', N'U') IS NULL
CREATE TABLE [pay].[PaymentVoucher] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_pay_PaymentVoucher] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NOT NULL,
    [VoucherNo] nvarchar(50) NOT NULL,
    [PaymentOrderId] bigint NOT NULL,
    [VoucherDate] date NOT NULL,
    [Amount] decimal(19,4) NOT NULL,
    [FiscalPeriodId] bigint NULL,
    [Description] nvarchar(1000) NULL,
    [PostedAt] datetime2(3) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_pay_PaymentVoucher_Status] DEFAULT ('DRAFT'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_pay_PaymentVoucher_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_pay_PaymentVoucher_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_pay_PaymentVoucher_Status] CHECK ([Status] IN (N'DRAFT', N'POSTED', N'CANCELLED')),
    CONSTRAINT [CK_pay_PaymentVoucher_1] CHECK (Amount > 0)
);
GO
IF OBJECT_ID(N'rpt.DataSource', N'U') IS NULL
CREATE TABLE [rpt].[DataSource] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_rpt_DataSource] PRIMARY KEY CLUSTERED,
    [SourceCode] nvarchar(50) NOT NULL,
    [DisplayName] nvarchar(255) NOT NULL,
    [ViewName] nvarchar(128) NOT NULL,
    [ModuleCode] nvarchar(50) NOT NULL,
    [RequiredPermission] nvarchar(150) NOT NULL,
    [TenantColumn] nvarchar(128) NOT NULL CONSTRAINT [DF_rpt_DataSource_TenantColumn] DEFAULT ('TenantId'),
    [CompanyColumn] nvarchar(128) NULL,
    [ProjectColumn] nvarchar(128) NULL,
    [MaxRows] int NOT NULL CONSTRAINT [DF_rpt_DataSource_MaxRows] DEFAULT (10000),
    [IsActive] bit NOT NULL CONSTRAINT [DF_rpt_DataSource_IsActive] DEFAULT (1),
    CONSTRAINT [CK_rpt_DataSource_1] CHECK (ViewName LIKE 'rpt.vw[_]%')
);
GO
IF OBJECT_ID(N'rpt.DataSourceField', N'U') IS NULL
CREATE TABLE [rpt].[DataSourceField] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_rpt_DataSourceField] PRIMARY KEY CLUSTERED,
    [DataSourceId] bigint NOT NULL,
    [FieldCode] nvarchar(50) NOT NULL,
    [ColumnName] nvarchar(128) NOT NULL,
    [DisplayName] nvarchar(255) NOT NULL,
    [DataType] nvarchar(30) NOT NULL,
    [IsFilterable] bit NOT NULL CONSTRAINT [DF_rpt_DataSourceField_IsFilterable] DEFAULT (1),
    [IsGroupable] bit NOT NULL CONSTRAINT [DF_rpt_DataSourceField_IsGroupable] DEFAULT (1),
    [AllowedAggregates] nvarchar(100) NOT NULL CONSTRAINT [DF_rpt_DataSourceField_AllowedAggregates] DEFAULT (''),
    [SortOrder] int NOT NULL CONSTRAINT [DF_rpt_DataSourceField_SortOrder] DEFAULT (0),
    CONSTRAINT [CK_rpt_DataSourceField_DataType] CHECK ([DataType] IN (N'STRING', N'NUMBER', N'MONEY', N'DATE', N'DATETIME', N'BOOL'))
);
GO
IF OBJECT_ID(N'rpt.DataSourceJoin', N'U') IS NULL
CREATE TABLE [rpt].[DataSourceJoin] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_rpt_DataSourceJoin] PRIMARY KEY CLUSTERED,
    [LeftSourceId] bigint NOT NULL,
    [RightSourceId] bigint NOT NULL,
    [LeftFieldId] bigint NOT NULL,
    [RightFieldId] bigint NOT NULL,
    [JoinType] nvarchar(30) NOT NULL CONSTRAINT [DF_rpt_DataSourceJoin_JoinType] DEFAULT ('LEFT'),
    CONSTRAINT [CK_rpt_DataSourceJoin_JoinType] CHECK ([JoinType] IN (N'INNER', N'LEFT'))
);
GO
IF OBJECT_ID(N'rpt.Dashboard', N'U') IS NULL
CREATE TABLE [rpt].[Dashboard] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_rpt_Dashboard] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [DashboardName] nvarchar(255) NOT NULL,
    [Description] nvarchar(1000) NULL,
    [OwnerUserId] bigint NOT NULL,
    [IsShared] bit NOT NULL CONSTRAINT [DF_rpt_Dashboard_IsShared] DEFAULT (0),
    [IsDefault] bit NOT NULL CONSTRAINT [DF_rpt_Dashboard_IsDefault] DEFAULT (0),
    [LayoutJson] nvarchar(max) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_rpt_Dashboard_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_rpt_Dashboard_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'rpt.Widget', N'U') IS NULL
CREATE TABLE [rpt].[Widget] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_rpt_Widget] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [DashboardId] bigint NOT NULL,
    [Title] nvarchar(255) NOT NULL,
    [WidgetType] nvarchar(30) NOT NULL,
    [DataSourceId] bigint NOT NULL,
    [QueryJson] nvarchar(max) NOT NULL,
    [VisualJson] nvarchar(max) NULL,
    [PosX] int NOT NULL CONSTRAINT [DF_rpt_Widget_PosX] DEFAULT (0),
    [PosY] int NOT NULL CONSTRAINT [DF_rpt_Widget_PosY] DEFAULT (0),
    [Width] int NOT NULL CONSTRAINT [DF_rpt_Widget_Width] DEFAULT (4),
    [Height] int NOT NULL CONSTRAINT [DF_rpt_Widget_Height] DEFAULT (3),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_rpt_Widget_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_rpt_Widget_WidgetType] CHECK ([WidgetType] IN (N'KPI', N'BAR', N'LINE', N'PIE', N'DONUT', N'AREA', N'TABLE', N'PIVOT', N'GAUGE', N'PROGRESS', N'FUNNEL', N'TIMELINE'))
);
GO
IF OBJECT_ID(N'rpt.Report', N'U') IS NULL
CREATE TABLE [rpt].[Report] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_rpt_Report] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [ReportName] nvarchar(255) NOT NULL,
    [Description] nvarchar(1000) NULL,
    [DataSourceId] bigint NOT NULL,
    [QueryJson] nvarchar(max) NOT NULL,
    [OwnerUserId] bigint NOT NULL,
    [IsShared] bit NOT NULL CONSTRAINT [DF_rpt_Report_IsShared] DEFAULT (0),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_rpt_Report_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_rpt_Report_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'rpt.Share', N'U') IS NULL
CREATE TABLE [rpt].[Share] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_rpt_Share] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [DashboardId] bigint NULL,
    [ReportId] bigint NULL,
    [UserId] bigint NULL,
    [RoleId] bigint NULL,
    [CanEdit] bit NOT NULL CONSTRAINT [DF_rpt_Share_CanEdit] DEFAULT (0),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_rpt_Share_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_rpt_Share_1] CHECK ((DashboardId IS NULL AND ReportId IS NOT NULL) OR (DashboardId IS NOT NULL AND ReportId IS NULL)),
    CONSTRAINT [CK_rpt_Share_2] CHECK (UserId IS NOT NULL OR RoleId IS NOT NULL)
);
GO
IF OBJECT_ID(N'ai.Provider', N'U') IS NULL
CREATE TABLE [ai].[Provider] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ai_Provider] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [ProviderCode] nvarchar(30) NOT NULL,
    [DisplayName] nvarchar(255) NOT NULL,
    [BaseUrl] nvarchar(500) NULL,
    [ApiKeyEncrypted] nvarchar(2000) NOT NULL,
    [DefaultModel] nvarchar(100) NOT NULL,
    [IsActive] bit NOT NULL CONSTRAINT [DF_ai_Provider_IsActive] DEFAULT (1),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ai_Provider_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_ai_Provider_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_ai_Provider_ProviderCode] CHECK ([ProviderCode] IN (N'OPENAI', N'ANTHROPIC', N'AZURE_OPENAI', N'COMPATIBLE'))
);
GO
IF OBJECT_ID(N'ai.UsageBudget', N'U') IS NULL
CREATE TABLE [ai].[UsageBudget] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ai_UsageBudget] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [CompanyId] bigint NULL,
    [PeriodMonth] nvarchar(7) NOT NULL,
    [TokenLimit] bigint NULL,
    [CostLimit] decimal(19,4) NULL,
    [UsedTokens] bigint NOT NULL CONSTRAINT [DF_ai_UsageBudget_UsedTokens] DEFAULT (0),
    [UsedCost] decimal(19,4) NOT NULL CONSTRAINT [DF_ai_UsageBudget_UsedCost] DEFAULT (0),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ai_UsageBudget_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [RowVersion] rowversion NOT NULL
);
GO
IF OBJECT_ID(N'ai.Conversation', N'U') IS NULL
CREATE TABLE [ai].[Conversation] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ai_Conversation] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [UserId] bigint NOT NULL,
    [AgentType] nvarchar(30) NOT NULL,
    [Title] nvarchar(255) NULL,
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ai_Conversation_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_ai_Conversation_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_ai_Conversation_AgentType] CHECK ([AgentType] IN (N'ASSISTANT', N'PROJECT', N'PROCUREMENT', N'FINANCE', N'DOCUMENT'))
);
GO
IF OBJECT_ID(N'ai.Message', N'U') IS NULL
CREATE TABLE [ai].[Message] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ai_Message] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [ConversationId] bigint NOT NULL,
    [Role] nvarchar(30) NOT NULL,
    [Content] nvarchar(max) NOT NULL,
    [ToolCallsJson] nvarchar(max) NULL,
    [TokensIn] int NOT NULL CONSTRAINT [DF_ai_Message_TokensIn] DEFAULT (0),
    [TokensOut] int NOT NULL CONSTRAINT [DF_ai_Message_TokensOut] DEFAULT (0),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ai_Message_CreatedAt] DEFAULT (sysutcdatetime()),
    CONSTRAINT [CK_ai_Message_Role] CHECK ([Role] IN (N'USER', N'ASSISTANT', N'TOOL', N'SYSTEM'))
);
GO
IF OBJECT_ID(N'ai.UsageLog', N'U') IS NULL
CREATE TABLE [ai].[UsageLog] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ai_UsageLog] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [ProviderId] bigint NOT NULL,
    [UserId] bigint NULL,
    [Model] nvarchar(100) NOT NULL,
    [Feature] nvarchar(50) NOT NULL,
    [TokensIn] int NOT NULL,
    [TokensOut] int NOT NULL,
    [Cost] decimal(19,4) NOT NULL CONSTRAINT [DF_ai_UsageLog_Cost] DEFAULT (0),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ai_UsageLog_CreatedAt] DEFAULT (sysutcdatetime())
);
GO
IF OBJECT_ID(N'ai.ActionProposal', N'U') IS NULL
CREATE TABLE [ai].[ActionProposal] (
    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ai_ActionProposal] PRIMARY KEY CLUSTERED,
    [TenantId] bigint NOT NULL,
    [ConversationId] bigint NULL,
    [ActionType] nvarchar(100) NOT NULL,
    [TargetEntity] nvarchar(100) NOT NULL,
    [TargetId] bigint NULL,
    [PayloadJson] nvarchar(max) NOT NULL,
    [Rationale] nvarchar(max) NULL,
    [RequiredPermission] nvarchar(150) NOT NULL,
    [ConfirmedBy] bigint NULL,
    [ConfirmedAt] datetime2(3) NULL,
    [Status] nvarchar(30) NOT NULL CONSTRAINT [DF_ai_ActionProposal_Status] DEFAULT ('PROPOSED'),
    [CreatedAt] datetime2(3) NOT NULL CONSTRAINT [DF_ai_ActionProposal_CreatedAt] DEFAULT (sysutcdatetime()),
    [CreatedBy] bigint NULL,
    [UpdatedAt] datetime2(3) NULL,
    [UpdatedBy] bigint NULL,
    [IsDeleted] bit NOT NULL CONSTRAINT [DF_ai_ActionProposal_IsDeleted] DEFAULT (0),
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [CK_ai_ActionProposal_Status] CHECK ([Status] IN (N'PROPOSED', N'CONFIRMED', N'REJECTED', N'EXECUTED', N'EXPIRED')),
    CONSTRAINT [CK_ai_ActionProposal_1] CHECK (Status NOT IN ('CONFIRMED','EXECUTED') OR ConfirmedBy IS NOT NULL)
);
GO
