-- V107: khóa chống gửi trùng (idempotency key) cho POST tạo chứng từ tài chính (M-18).
--   * core.IdempotencyKey: mỗi (TenantId, Scope, IdemKey) một dòng – chỉ mục duy nhất UX_core_IdempotencyKey. Scope = loại chứng từ
--     (CASH_VOUCHER, PAYMENT_ORDER, EXPENSE_REQUEST… – dùng chung cho chứng từ khác sau này), RequestHash = SHA-256 của nội dung yêu cầu
--     (cùng khóa mà khác nội dung bị từ chối), ResultId = Id chứng từ đã tạo (ghi trong cùng giao dịch tạo chứng từ).
--   * Ứng dụng ghi khóa là câu lệnh ĐẦU TIÊN của giao dịch tạo chứng từ; yêu cầu thứ hai cùng khóa chờ giao dịch đầu kết thúc rồi nhận lại
--     chứng từ đã tạo (không tạo phiếu thứ hai).
-- Chỉ thêm bảng mới, không sửa dữ liệu cũ. Chạy được trên SQL Server 2014.
-- Rollback: database/rollback/V107__idempotency_key.down.sql
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'core.IdempotencyKey', N'U') IS NULL
CREATE TABLE core.IdempotencyKey (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_core_IdempotencyKey PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    CompanyId bigint NOT NULL,
    Scope nvarchar(50) NOT NULL,
    IdemKey nvarchar(100) NOT NULL,
    RequestHash nvarchar(64) NOT NULL,
    ResultId bigint NULL,
    CreatedBy bigint NOT NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_core_IdempotencyKey_CreatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT FK_core_IdempotencyKey_TenantId FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_core_IdempotencyKey_CompanyId FOREIGN KEY (CompanyId) REFERENCES core.Company (Id),
    CONSTRAINT FK_core_IdempotencyKey_CreatedBy FOREIGN KEY (CreatedBy) REFERENCES core.AppUser (Id)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_core_IdempotencyKey' AND object_id = OBJECT_ID(N'core.IdempotencyKey'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_core_IdempotencyKey ON core.IdempotencyKey (TenantId, Scope, IdemKey) INCLUDE (CompanyId, CreatedBy, RequestHash, ResultId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_IdempotencyKey_CompanyId' AND object_id = OBJECT_ID(N'core.IdempotencyKey'))
    CREATE NONCLUSTERED INDEX IX_core_IdempotencyKey_CompanyId ON core.IdempotencyKey (CompanyId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_IdempotencyKey_CreatedBy' AND object_id = OBJECT_ID(N'core.IdempotencyKey'))
    CREATE NONCLUSTERED INDEX IX_core_IdempotencyKey_CreatedBy ON core.IdempotencyKey (CreatedBy);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_IdempotencyKey_CreatedAt' AND object_id = OBJECT_ID(N'core.IdempotencyKey'))
    CREATE NONCLUSTERED INDEX IX_core_IdempotencyKey_CreatedAt ON core.IdempotencyKey (CreatedAt);
GO
