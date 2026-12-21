-- V114 (Đợt 4 – D4-01): tổng mức đầu tư theo mẫu tổng hợp kinh phí, hao hụt vật liệu.
--  * est.CalcTemplateVariable: biến đầu vào do doanh nghiệp khai báo cho một mẫu tổng hợp kinh phí (ngoài T, VL, NC, M, K): chi phí thiết bị, quản lý
--    dự án, tư vấn, chi phí khác (số tiền), chỉ số giá (trượt giá), hệ số / tỷ lệ. Giá trị nhập khi lập dự toán; hệ thống không ghi giá trị nào.
--    Cấu trúc tổng mức đầu tư (xây dựng + thiết bị + QLDA + tư vấn + khác + dự phòng khối lượng + dự phòng trượt giá) là các khoản của mẫu dùng các
--    biến này – không có bảng song song.
--  * est.NormComponent.WastagePct: tỷ lệ hao hụt (%) của vật liệu trong định mức do doanh nghiệp khai báo (NULL = không có hao hụt riêng).
--  * est.BoqItemResource.WastagePct: tỷ lệ hao hụt dùng trong phân tích đơn giá của dòng BOQ (lấy từ định mức, sửa phải ghi lý do).
--  * est.EstimateResource.WastagePct / WastageQuantity: ảnh chụp tài nguyên của dự toán – Quantity đã gồm hao hụt, WastageQuantity là phần hao hụt.
-- Dữ liệu cũ: mọi cột mới NULL, không mẫu nào có biến – dự toán / phân tích cũ tính đúng như trước.
-- Rollback: database/rollback/V114__estimate_investment_wastage.down.sql (từ chối khi đã có biến mẫu hoặc tỷ lệ hao hụt).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'est.CalcTemplateVariable', N'U') IS NULL
CREATE TABLE est.CalcTemplateVariable (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_est_CalcTemplateVariable PRIMARY KEY CLUSTERED,
    TemplateId bigint NOT NULL CONSTRAINT FK_est_CalcTemplateVariable_TemplateId FOREIGN KEY REFERENCES est.CalcTemplate (Id),
    SortOrder int NOT NULL,
    VariableCode nvarchar(20) NOT NULL,
    VariableName nvarchar(300) NOT NULL,
    ValueKind nvarchar(10) NOT NULL,
    IsRequired bit NOT NULL CONSTRAINT DF_est_CalcTemplateVariable_IsRequired DEFAULT (1),
    Note nvarchar(500) NULL,
    CONSTRAINT CK_est_CalcTemplateVariable_Kind CHECK (ValueKind IN (N'AMOUNT', N'INDEX', N'PERCENT', N'NUMBER')),
    CONSTRAINT CK_est_CalcTemplateVariable_Index CHECK (ValueKind <> N'INDEX' OR IsRequired = 1)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_est_CalcTemplateVariable_Code' AND object_id = OBJECT_ID(N'est.CalcTemplateVariable'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_est_CalcTemplateVariable_Code ON est.CalcTemplateVariable (TemplateId, VariableCode);
GO

IF COL_LENGTH(N'est.NormComponent', N'WastagePct') IS NULL
    ALTER TABLE est.NormComponent ADD WastagePct decimal(9,4) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_est_NormComponent_Wastage' AND parent_object_id = OBJECT_ID(N'est.NormComponent'))
    ALTER TABLE est.NormComponent ADD CONSTRAINT CK_est_NormComponent_Wastage
        CHECK (WastagePct IS NULL OR (WastagePct >= 0 AND WastagePct <= 100 AND ComponentType = N'MATERIAL'));
GO

IF COL_LENGTH(N'est.BoqItemResource', N'WastagePct') IS NULL
    ALTER TABLE est.BoqItemResource ADD WastagePct decimal(9,4) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_est_BoqItemResource_Wastage' AND parent_object_id = OBJECT_ID(N'est.BoqItemResource'))
    ALTER TABLE est.BoqItemResource ADD CONSTRAINT CK_est_BoqItemResource_Wastage
        CHECK (WastagePct IS NULL OR (WastagePct >= 0 AND WastagePct <= 100 AND ComponentType = N'MATERIAL'));
GO

IF COL_LENGTH(N'est.EstimateResource', N'WastagePct') IS NULL
    ALTER TABLE est.EstimateResource ADD WastagePct decimal(9,4) NULL;
IF COL_LENGTH(N'est.EstimateResource', N'WastageQuantity') IS NULL
    ALTER TABLE est.EstimateResource ADD WastageQuantity decimal(28,6) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_est_EstimateResource_Wastage' AND parent_object_id = OBJECT_ID(N'est.EstimateResource'))
    ALTER TABLE est.EstimateResource ADD CONSTRAINT CK_est_EstimateResource_Wastage
        CHECK ((WastagePct IS NULL AND WastageQuantity IS NULL)
            OR (WastagePct >= 0 AND WastagePct <= 100 AND WastageQuantity >= 0 AND WastageQuantity <= Quantity));
GO
