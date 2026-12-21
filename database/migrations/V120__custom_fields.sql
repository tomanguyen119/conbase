-- V120 (Đợt 7 – D7-01): trường tùy biến theo tenant (thiết kế 07 §2).
--  * core.CustomFieldDefinition: định nghĩa trường cho một loại chứng từ trong danh sách trắng (PROJECT, CONTRACT, PARTNER, PURCHASE_ORDER, ACCEPTANCE).
--    DataType TEXT / NUMBER / DATE / BOOL / LOOKUP; LOOKUP trỏ một loại danh mục (core.LookupType). RequiredSince: thời điểm bật "bắt buộc" – chứng
--    từ cũ không bị khóa (kiểm bắt buộc chỉ khi ghi giá trị trường tùy biến của chứng từ, ở CustomFieldService). Định nghĩa đã có giá trị không xóa
--    được, chỉ ngừng dùng (IsActive = 0).
--  * core.CustomFieldValue: một dòng = giá trị của một trường cho một chứng từ (EntityId), lưu theo kiểu trong cột có kiểu (ValueText, ValueNumber
--    decimal(19,4), ValueDate, ValueBool, ValueLookupId) – không lưu chuỗi JSON, không phân tích chuỗi trong SQL. CHECK: tối đa một cột giá trị có dữ liệu.
--  * Chỉ mục cho mọi khóa ngoại (SchemaGuardTests).
-- SQL Server 2014. Rollback: database/rollback/V120__custom_fields.down.sql (từ chối khi đã có định nghĩa trường).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'core.CustomFieldDefinition', N'U') IS NULL
CREATE TABLE core.CustomFieldDefinition (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_core_CustomFieldDefinition PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_core_CustomFieldDefinition_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    EntityType nvarchar(30) NOT NULL,
    FieldCode nvarchar(50) NOT NULL,
    Label nvarchar(200) NOT NULL,
    DataType nvarchar(10) NOT NULL,
    IsRequired bit NOT NULL CONSTRAINT DF_core_CustomFieldDefinition_IsRequired DEFAULT (0),
    RequiredSince datetime2(3) NULL,
    LookupTypeId bigint NULL CONSTRAINT FK_core_CustomFieldDefinition_LookupTypeId FOREIGN KEY REFERENCES core.LookupType (Id),
    MaxLength int NULL,
    SortOrder int NOT NULL CONSTRAINT DF_core_CustomFieldDefinition_SortOrder DEFAULT (0),
    IsActive bit NOT NULL CONSTRAINT DF_core_CustomFieldDefinition_IsActive DEFAULT (1),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_core_CustomFieldDefinition_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_core_CustomFieldDefinition_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_core_CustomFieldDefinition_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_core_CustomFieldDefinition_EntityType CHECK (EntityType IN (N'PROJECT', N'CONTRACT', N'PARTNER', N'PURCHASE_ORDER', N'ACCEPTANCE')),
    CONSTRAINT CK_core_CustomFieldDefinition_DataType CHECK (DataType IN (N'TEXT', N'NUMBER', N'DATE', N'BOOL', N'LOOKUP')),
    CONSTRAINT CK_core_CustomFieldDefinition_Lookup CHECK ((DataType = N'LOOKUP' AND LookupTypeId IS NOT NULL) OR (DataType <> N'LOOKUP' AND LookupTypeId IS NULL)),
    CONSTRAINT CK_core_CustomFieldDefinition_MaxLength CHECK (MaxLength IS NULL OR (DataType = N'TEXT' AND MaxLength BETWEEN 1 AND 1000)),
    CONSTRAINT CK_core_CustomFieldDefinition_Required CHECK (IsRequired = 0 OR RequiredSince IS NOT NULL)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_core_CustomFieldDefinition_Code' AND object_id = OBJECT_ID(N'core.CustomFieldDefinition'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_core_CustomFieldDefinition_Code ON core.CustomFieldDefinition (TenantId, EntityType, FieldCode);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_CustomFieldDefinition_LookupTypeId' AND object_id = OBJECT_ID(N'core.CustomFieldDefinition'))
    CREATE NONCLUSTERED INDEX IX_core_CustomFieldDefinition_LookupTypeId ON core.CustomFieldDefinition (LookupTypeId) WHERE LookupTypeId IS NOT NULL;
GO
IF OBJECT_ID(N'core.CustomFieldValue', N'U') IS NULL
CREATE TABLE core.CustomFieldValue (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_core_CustomFieldValue PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL CONSTRAINT FK_core_CustomFieldValue_TenantId FOREIGN KEY REFERENCES core.Tenant (Id),
    DefinitionId bigint NOT NULL CONSTRAINT FK_core_CustomFieldValue_DefinitionId FOREIGN KEY REFERENCES core.CustomFieldDefinition (Id),
    EntityId bigint NOT NULL,
    ValueText nvarchar(1000) NULL,
    ValueNumber decimal(19,4) NULL,
    ValueDate date NULL,
    ValueBool bit NULL,
    ValueLookupId bigint NULL CONSTRAINT FK_core_CustomFieldValue_ValueLookupId FOREIGN KEY REFERENCES core.LookupValue (Id),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_core_CustomFieldValue_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL CONSTRAINT FK_core_CustomFieldValue_CreatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL CONSTRAINT FK_core_CustomFieldValue_UpdatedBy FOREIGN KEY REFERENCES core.AppUser (Id),
    CONSTRAINT CK_core_CustomFieldValue_OneValue CHECK (
        CASE WHEN ValueText IS NULL THEN 0 ELSE 1 END + CASE WHEN ValueNumber IS NULL THEN 0 ELSE 1 END + CASE WHEN ValueDate IS NULL THEN 0 ELSE 1 END
        + CASE WHEN ValueBool IS NULL THEN 0 ELSE 1 END + CASE WHEN ValueLookupId IS NULL THEN 0 ELSE 1 END <= 1)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_core_CustomFieldValue_Entity' AND object_id = OBJECT_ID(N'core.CustomFieldValue'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_core_CustomFieldValue_Entity ON core.CustomFieldValue (DefinitionId, EntityId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_CustomFieldValue_TenantEntity' AND object_id = OBJECT_ID(N'core.CustomFieldValue'))
    CREATE NONCLUSTERED INDEX IX_core_CustomFieldValue_TenantEntity ON core.CustomFieldValue (TenantId, EntityId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_CustomFieldValue_ValueLookupId' AND object_id = OBJECT_ID(N'core.CustomFieldValue'))
    CREATE NONCLUSTERED INDEX IX_core_CustomFieldValue_ValueLookupId ON core.CustomFieldValue (ValueLookupId) WHERE ValueLookupId IS NOT NULL;
GO
