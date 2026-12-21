-- V113 (Đợt 2 – W2-05, D2-1): chính sách chất lượng → nghiệm thu theo dự án.
--   fin.ProjectCostPolicy.AcceptanceQualityRule – OFF | WARN (mặc định) | BLOCK.
--     Khi lập / sửa / trình (và duyệt, với BLOCK) biên bản nghiệm thu: hạng mục WBS của biên bản (WBS đầu phiếu và WBS của các hạng mục BOQ
--     trong biên bản, gồm cả WBS con) còn NCR mở (ops.NonConformance OPEN / IN_PROGRESS) hoặc phiếu kiểm tra thi công không đạt (FAIL) chưa xử lý
--     → WARN: trả danh sách cảnh báo trong biên bản; BLOCK: chặn (ACCEPTANCE_QUALITY_OPEN_ISSUES); OFF: không kiểm.
--   Lưu cùng bảng chính sách dự án đã có (fin.ProjectCostPolicy, cùng chỗ AcceptanceOverSiteRule của V102) – không tạo bảng mới.
-- Không đổi dữ liệu cũ: mọi dự án nhận WARN (chỉ cảnh báo, không chặn nghiệp vụ đang chạy).
-- Tương thích SQL Server 2014. Rollback: database/rollback/V113__acceptance_quality_policy.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'fin.ProjectCostPolicy', N'AcceptanceQualityRule') IS NULL
    ALTER TABLE fin.ProjectCostPolicy ADD AcceptanceQualityRule nvarchar(10) NOT NULL
        CONSTRAINT DF_fin_ProjectCostPolicy_AcceptanceQualityRule DEFAULT (N'WARN');
GO
IF OBJECT_ID(N'fin.CK_fin_ProjectCostPolicy_AcceptanceQualityRule', N'C') IS NULL
    ALTER TABLE fin.ProjectCostPolicy ADD CONSTRAINT CK_fin_ProjectCostPolicy_AcceptanceQualityRule
        CHECK (AcceptanceQualityRule IN (N'OFF', N'WARN', N'BLOCK'));
GO
