-- V117 (BAD-019 / BAD-P02): NCR có hạng mục WBS tùy chọn.
--   ops.NonConformance.WbsItemId: hạng mục WBS của NCR (cùng dự án, đang dùng – kiểm ở ConstructionService); NCR lập từ phiếu kiểm tra mặc định lấy WBS
--     của phiếu. Quy tắc chất lượng → nghiệm thu (V112) xét NCR mở theo ISNULL(NCR.WbsItemId, WBS của phiếu kiểm tra) – NCR cũ (NULL) giữ cách tính cũ.
--   Không điền ngược dữ liệu cũ (NCR cũ vẫn được tính qua phiếu kiểm tra).
--   Chỉ mục IX_ops_NonConformance_WbsItemId cho khóa ngoại (SchemaGuardTests: mọi cột FK có chỉ mục).
-- SQL Server 2014. Rollback: database/rollback/V117__ncr_wbs.down.sql (từ chối khi có NCR mang WBS do người dùng chọn).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'ops.NonConformance', N'WbsItemId') IS NULL
    ALTER TABLE ops.NonConformance ADD WbsItemId bigint NULL CONSTRAINT FK_ops_NonConformance_WbsItemId FOREIGN KEY REFERENCES prj.WbsItem (Id);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ops_NonConformance_WbsItemId' AND object_id = OBJECT_ID(N'ops.NonConformance'))
    CREATE NONCLUSTERED INDEX IX_ops_NonConformance_WbsItemId ON ops.NonConformance (WbsItemId) WHERE WbsItemId IS NOT NULL;
GO
