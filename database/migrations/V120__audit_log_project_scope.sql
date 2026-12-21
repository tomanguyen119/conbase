-- V120: nhật ký kiểm toán (core.AuditLog) theo phạm vi dữ liệu (H-05 / A B-03).
--   core.AuditLog.ProjectId (bigint NULL): dự án của bản ghi kiểm toán, ghi lúc tạo (AuditService) khi biết được – thực thể là prj.Project,
--   hoặc dữ liệu trước/sau có trường ProjectId. NULL = bản ghi cấp công ty (CompanyId) hoặc cấp tenant (CompanyId NULL).
--   Danh sách nhật ký lọc theo phạm vi quyền core.audit.view của người xem (công ty / chi nhánh / dự án / dự án được phân công);
--   bản ghi cấp tenant chỉ người có phạm vi TENANT hoặc quản trị tenant xem được.
--   Không khóa ngoại tới prj.Project (bảng nhật ký chỉ ghi thêm; truy vấn đọc luôn nối theo TenantId).
-- Điền ngược (rẻ, xác định chắc chắn): các bản ghi có EntityName = prj.Project → ProjectId = EntityId (chỉ khi dự án cùng tenant còn tồn tại).
-- Các bản ghi cũ khác giữ ProjectId NULL (cấp công ty theo CompanyId đã có).
-- Rollback: database/rollback/V120__audit_log_project_scope.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'core.AuditLog', N'ProjectId') IS NULL
    ALTER TABLE core.AuditLog ADD ProjectId bigint NULL;
GO
UPDATE a SET ProjectId = a.EntityId
FROM core.AuditLog a
JOIN prj.Project p ON p.Id = a.EntityId AND p.TenantId = a.TenantId
WHERE a.EntityName = N'prj.Project' AND a.ProjectId IS NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_AuditLog_Project' AND object_id = OBJECT_ID(N'core.AuditLog'))
    CREATE NONCLUSTERED INDEX IX_core_AuditLog_Project ON core.AuditLog (TenantId, ProjectId) WHERE ProjectId IS NOT NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_core_AuditLog_Company' AND object_id = OBJECT_ID(N'core.AuditLog'))
    CREATE NONCLUSTERED INDEX IX_core_AuditLog_Company ON core.AuditLog (TenantId, CompanyId, Id);
GO
