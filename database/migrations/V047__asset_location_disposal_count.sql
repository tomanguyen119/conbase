-- Assets (tài sản / thiết bị):
-- 1) Where an asset is: eqp.Equipment.CurrentWarehouseId – the warehouse holding an asset that is not assigned to a project (NULL while assigned
--    or when the location is not recorded). eqp.Transfer keeps every warehouse move (receipt into a warehouse, warehouse → warehouse,
--    return from a project into a warehouse); project assignments stay in eqp.Assignment.
-- 2) Purchase / rental contract: eqp.Equipment.ContractId – the supply contract the asset was bought under (owned) or the equipment rental
--    contract (rented / leased).
-- 3) Disposal with recovery value (biên bản thanh lý TSCĐ, mẫu 02-TSCĐ): eqp.Disposal – one per disposed asset: method, buyer, proceeds
--    (giá trị thu hồi), disposal cost, and a snapshot of cost / accumulated depreciation / book value at the disposal date.
-- 4) Asset count (biên bản kiểm kê TSCĐ, mẫu 05-TSCĐ): eqp.AssetCount + eqp.AssetCountLine – the expected list is frozen when the count is
--    created; each line records found / missing / found elsewhere and the condition seen. Completing a count changes no asset.
-- Existing rows are not modified (new columns are NULL). Rollback: database/rollback/V047__asset_location_disposal_count.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'eqp.Equipment', N'CurrentWarehouseId') IS NULL
    ALTER TABLE eqp.Equipment ADD CurrentWarehouseId bigint NULL CONSTRAINT FK_eqp_Equipment_CurrentWarehouseId FOREIGN KEY REFERENCES inv.Warehouse (Id);
IF COL_LENGTH(N'eqp.Equipment', N'ContractId') IS NULL
    ALTER TABLE eqp.Equipment ADD ContractId bigint NULL CONSTRAINT FK_eqp_Equipment_ContractId FOREIGN KEY REFERENCES ctr.Contract (Id);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_Equipment_CurrentWarehouseId' AND object_id = OBJECT_ID(N'eqp.Equipment'))
    CREATE NONCLUSTERED INDEX IX_eqp_Equipment_CurrentWarehouseId ON eqp.Equipment (CurrentWarehouseId) WHERE CurrentWarehouseId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_Equipment_ContractId' AND object_id = OBJECT_ID(N'eqp.Equipment'))
    CREATE NONCLUSTERED INDEX IX_eqp_Equipment_ContractId ON eqp.Equipment (ContractId) WHERE ContractId IS NOT NULL;
GO
IF OBJECT_ID(N'eqp.Transfer', N'U') IS NULL
CREATE TABLE eqp.Transfer (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_eqp_Transfer PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    EquipmentId bigint NOT NULL,
    TransferType nvarchar(20) NOT NULL,
    FromWarehouseId bigint NULL,
    ToWarehouseId bigint NOT NULL,
    FromProjectId bigint NULL,
    TransferDate date NOT NULL,
    Note nvarchar(500) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_eqp_Transfer_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL,
    CONSTRAINT CK_eqp_Transfer_Type CHECK (TransferType IN (N'RECEIVE', N'TRANSFER', N'RETURN')),
    CONSTRAINT CK_eqp_Transfer_Move CHECK (FromWarehouseId IS NULL OR FromWarehouseId <> ToWarehouseId),
    CONSTRAINT FK_eqp_Transfer_TenantId FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_eqp_Transfer_EquipmentId FOREIGN KEY (EquipmentId) REFERENCES eqp.Equipment (Id),
    CONSTRAINT FK_eqp_Transfer_FromWarehouseId FOREIGN KEY (FromWarehouseId) REFERENCES inv.Warehouse (Id),
    CONSTRAINT FK_eqp_Transfer_ToWarehouseId FOREIGN KEY (ToWarehouseId) REFERENCES inv.Warehouse (Id),
    CONSTRAINT FK_eqp_Transfer_FromProjectId FOREIGN KEY (FromProjectId) REFERENCES prj.Project (Id),
    CONSTRAINT FK_eqp_Transfer_CreatedBy FOREIGN KEY (CreatedBy) REFERENCES core.AppUser (Id)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_Transfer_EquipmentId' AND object_id = OBJECT_ID(N'eqp.Transfer'))
    CREATE NONCLUSTERED INDEX IX_eqp_Transfer_EquipmentId ON eqp.Transfer (EquipmentId, TransferDate DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_Transfer_TenantId' AND object_id = OBJECT_ID(N'eqp.Transfer'))
    CREATE NONCLUSTERED INDEX IX_eqp_Transfer_TenantId ON eqp.Transfer (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_Transfer_FromWarehouseId' AND object_id = OBJECT_ID(N'eqp.Transfer'))
    CREATE NONCLUSTERED INDEX IX_eqp_Transfer_FromWarehouseId ON eqp.Transfer (FromWarehouseId) WHERE FromWarehouseId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_Transfer_ToWarehouseId' AND object_id = OBJECT_ID(N'eqp.Transfer'))
    CREATE NONCLUSTERED INDEX IX_eqp_Transfer_ToWarehouseId ON eqp.Transfer (ToWarehouseId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_Transfer_FromProjectId' AND object_id = OBJECT_ID(N'eqp.Transfer'))
    CREATE NONCLUSTERED INDEX IX_eqp_Transfer_FromProjectId ON eqp.Transfer (FromProjectId) WHERE FromProjectId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_Transfer_CreatedBy' AND object_id = OBJECT_ID(N'eqp.Transfer'))
    CREATE NONCLUSTERED INDEX IX_eqp_Transfer_CreatedBy ON eqp.Transfer (CreatedBy) WHERE CreatedBy IS NOT NULL;
GO
IF OBJECT_ID(N'eqp.Disposal', N'U') IS NULL
CREATE TABLE eqp.Disposal (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_eqp_Disposal PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    CompanyId bigint NOT NULL,
    EquipmentId bigint NOT NULL,
    DisposalNo nvarchar(50) NOT NULL,
    DisposalDate date NOT NULL,
    Method nvarchar(20) NOT NULL,
    BuyerPartnerId bigint NULL,
    Proceeds decimal(19,4) NOT NULL CONSTRAINT DF_eqp_Disposal_Proceeds DEFAULT (0),
    DisposalCost decimal(19,4) NOT NULL CONSTRAINT DF_eqp_Disposal_DisposalCost DEFAULT (0),
    OriginalCost decimal(19,4) NOT NULL,
    AccumulatedDepreciation decimal(19,4) NOT NULL,
    BookValue decimal(19,4) NOT NULL,
    GainLoss AS (Proceeds - DisposalCost - BookValue) PERSISTED,
    Reason nvarchar(1000) NOT NULL,
    Members nvarchar(1000) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_eqp_Disposal_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL,
    CONSTRAINT CK_eqp_Disposal_Method CHECK (Method IN (N'SALE', N'SCRAP', N'TRANSFER', N'LOSS', N'RETURN_OWNER')),
    CONSTRAINT CK_eqp_Disposal_Amounts CHECK (Proceeds >= 0 AND DisposalCost >= 0 AND OriginalCost >= 0 AND AccumulatedDepreciation >= 0 AND BookValue >= 0),
    CONSTRAINT FK_eqp_Disposal_TenantId FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_eqp_Disposal_CompanyId FOREIGN KEY (CompanyId) REFERENCES core.Company (Id),
    CONSTRAINT FK_eqp_Disposal_EquipmentId FOREIGN KEY (EquipmentId) REFERENCES eqp.Equipment (Id),
    CONSTRAINT FK_eqp_Disposal_BuyerPartnerId FOREIGN KEY (BuyerPartnerId) REFERENCES core.Partner (Id),
    CONSTRAINT FK_eqp_Disposal_CreatedBy FOREIGN KEY (CreatedBy) REFERENCES core.AppUser (Id)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_eqp_Disposal_EquipmentId' AND object_id = OBJECT_ID(N'eqp.Disposal'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_eqp_Disposal_EquipmentId ON eqp.Disposal (EquipmentId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_eqp_Disposal_No' AND object_id = OBJECT_ID(N'eqp.Disposal'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_eqp_Disposal_No ON eqp.Disposal (CompanyId, DisposalNo);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_Disposal_TenantId' AND object_id = OBJECT_ID(N'eqp.Disposal'))
    CREATE NONCLUSTERED INDEX IX_eqp_Disposal_TenantId ON eqp.Disposal (TenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_Disposal_BuyerPartnerId' AND object_id = OBJECT_ID(N'eqp.Disposal'))
    CREATE NONCLUSTERED INDEX IX_eqp_Disposal_BuyerPartnerId ON eqp.Disposal (BuyerPartnerId) WHERE BuyerPartnerId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_Disposal_CreatedBy' AND object_id = OBJECT_ID(N'eqp.Disposal'))
    CREATE NONCLUSTERED INDEX IX_eqp_Disposal_CreatedBy ON eqp.Disposal (CreatedBy) WHERE CreatedBy IS NOT NULL;
GO
IF OBJECT_ID(N'eqp.AssetCount', N'U') IS NULL
CREATE TABLE eqp.AssetCount (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_eqp_AssetCount PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    CompanyId bigint NOT NULL,
    CountNo nvarchar(50) NOT NULL,
    CountDate date NOT NULL,
    WarehouseId bigint NULL,
    ProjectId bigint NULL,
    Members nvarchar(1000) NULL,
    Note nvarchar(2000) NULL,
    Conclusion nvarchar(2000) NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT DF_eqp_AssetCount_Status DEFAULT (N'DRAFT'),
    CompletedAt datetime2(3) NULL,
    CompletedBy bigint NULL,
    CancelReason nvarchar(1000) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_eqp_AssetCount_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy bigint NULL,
    UpdatedAt datetime2(3) NULL,
    UpdatedBy bigint NULL,
    RowVersion rowversion NOT NULL,
    CONSTRAINT CK_eqp_AssetCount_Status CHECK (Status IN (N'DRAFT', N'COMPLETED', N'CANCELLED')),
    CONSTRAINT CK_eqp_AssetCount_Scope CHECK (WarehouseId IS NULL OR ProjectId IS NULL),
    CONSTRAINT CK_eqp_AssetCount_Done CHECK (Status <> N'COMPLETED' OR CompletedAt IS NOT NULL),
    CONSTRAINT CK_eqp_AssetCount_Cancel CHECK (Status <> N'CANCELLED' OR CancelReason IS NOT NULL),
    CONSTRAINT FK_eqp_AssetCount_TenantId FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_eqp_AssetCount_CompanyId FOREIGN KEY (CompanyId) REFERENCES core.Company (Id),
    CONSTRAINT FK_eqp_AssetCount_WarehouseId FOREIGN KEY (WarehouseId) REFERENCES inv.Warehouse (Id),
    CONSTRAINT FK_eqp_AssetCount_ProjectId FOREIGN KEY (ProjectId) REFERENCES prj.Project (Id),
    CONSTRAINT FK_eqp_AssetCount_CompletedBy FOREIGN KEY (CompletedBy) REFERENCES core.AppUser (Id),
    CONSTRAINT FK_eqp_AssetCount_CreatedBy FOREIGN KEY (CreatedBy) REFERENCES core.AppUser (Id),
    CONSTRAINT FK_eqp_AssetCount_UpdatedBy FOREIGN KEY (UpdatedBy) REFERENCES core.AppUser (Id)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_eqp_AssetCount_No' AND object_id = OBJECT_ID(N'eqp.AssetCount'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_eqp_AssetCount_No ON eqp.AssetCount (CompanyId, CountNo);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_AssetCount_List' AND object_id = OBJECT_ID(N'eqp.AssetCount'))
    CREATE NONCLUSTERED INDEX IX_eqp_AssetCount_List ON eqp.AssetCount (TenantId, CompanyId, CountDate DESC) INCLUDE (Status);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_AssetCount_WarehouseId' AND object_id = OBJECT_ID(N'eqp.AssetCount'))
    CREATE NONCLUSTERED INDEX IX_eqp_AssetCount_WarehouseId ON eqp.AssetCount (WarehouseId) WHERE WarehouseId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_AssetCount_ProjectId' AND object_id = OBJECT_ID(N'eqp.AssetCount'))
    CREATE NONCLUSTERED INDEX IX_eqp_AssetCount_ProjectId ON eqp.AssetCount (ProjectId) WHERE ProjectId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_AssetCount_CompanyId' AND object_id = OBJECT_ID(N'eqp.AssetCount'))
    CREATE NONCLUSTERED INDEX IX_eqp_AssetCount_CompanyId ON eqp.AssetCount (CompanyId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_AssetCount_CompletedBy' AND object_id = OBJECT_ID(N'eqp.AssetCount'))
    CREATE NONCLUSTERED INDEX IX_eqp_AssetCount_CompletedBy ON eqp.AssetCount (CompletedBy) WHERE CompletedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_AssetCount_CreatedBy' AND object_id = OBJECT_ID(N'eqp.AssetCount'))
    CREATE NONCLUSTERED INDEX IX_eqp_AssetCount_CreatedBy ON eqp.AssetCount (CreatedBy) WHERE CreatedBy IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_AssetCount_UpdatedBy' AND object_id = OBJECT_ID(N'eqp.AssetCount'))
    CREATE NONCLUSTERED INDEX IX_eqp_AssetCount_UpdatedBy ON eqp.AssetCount (UpdatedBy) WHERE UpdatedBy IS NOT NULL;
GO
IF OBJECT_ID(N'eqp.AssetCountLine', N'U') IS NULL
CREATE TABLE eqp.AssetCountLine (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_eqp_AssetCountLine PRIMARY KEY CLUSTERED,
    CountId bigint NOT NULL,
    EquipmentId bigint NOT NULL,
    ExpectedWarehouseId bigint NULL,
    ExpectedProjectId bigint NULL,
    ExpectedCondition nvarchar(30) NOT NULL,
    Result nvarchar(20) NULL,
    ActualCondition nvarchar(30) NULL,
    Note nvarchar(500) NULL,
    CheckedAt datetime2(3) NULL,
    CheckedBy bigint NULL,
    CONSTRAINT CK_eqp_AssetCountLine_Result CHECK (Result IS NULL OR Result IN (N'FOUND', N'MISSING', N'ELSEWHERE')),
    CONSTRAINT CK_eqp_AssetCountLine_Condition CHECK (ActualCondition IS NULL OR ActualCondition IN (N'AVAILABLE', N'IN_USE', N'MAINTENANCE', N'BROKEN')),
    CONSTRAINT FK_eqp_AssetCountLine_CountId FOREIGN KEY (CountId) REFERENCES eqp.AssetCount (Id),
    CONSTRAINT FK_eqp_AssetCountLine_EquipmentId FOREIGN KEY (EquipmentId) REFERENCES eqp.Equipment (Id),
    CONSTRAINT FK_eqp_AssetCountLine_ExpectedWarehouseId FOREIGN KEY (ExpectedWarehouseId) REFERENCES inv.Warehouse (Id),
    CONSTRAINT FK_eqp_AssetCountLine_ExpectedProjectId FOREIGN KEY (ExpectedProjectId) REFERENCES prj.Project (Id),
    CONSTRAINT FK_eqp_AssetCountLine_CheckedBy FOREIGN KEY (CheckedBy) REFERENCES core.AppUser (Id)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_eqp_AssetCountLine_Equipment' AND object_id = OBJECT_ID(N'eqp.AssetCountLine'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_eqp_AssetCountLine_Equipment ON eqp.AssetCountLine (CountId, EquipmentId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_AssetCountLine_EquipmentId' AND object_id = OBJECT_ID(N'eqp.AssetCountLine'))
    CREATE NONCLUSTERED INDEX IX_eqp_AssetCountLine_EquipmentId ON eqp.AssetCountLine (EquipmentId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_AssetCountLine_ExpectedWarehouseId' AND object_id = OBJECT_ID(N'eqp.AssetCountLine'))
    CREATE NONCLUSTERED INDEX IX_eqp_AssetCountLine_ExpectedWarehouseId ON eqp.AssetCountLine (ExpectedWarehouseId) WHERE ExpectedWarehouseId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_AssetCountLine_ExpectedProjectId' AND object_id = OBJECT_ID(N'eqp.AssetCountLine'))
    CREATE NONCLUSTERED INDEX IX_eqp_AssetCountLine_ExpectedProjectId ON eqp.AssetCountLine (ExpectedProjectId) WHERE ExpectedProjectId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_eqp_AssetCountLine_CheckedBy' AND object_id = OBJECT_ID(N'eqp.AssetCountLine'))
    CREATE NONCLUSTERED INDEX IX_eqp_AssetCountLine_CheckedBy ON eqp.AssetCountLine (CheckedBy) WHERE CheckedBy IS NOT NULL;
GO
