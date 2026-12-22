-- V128 (22/12/2026, chủ sản phẩm duyệt): vai trò mẫu "Tài chính kế toán" (ACCOUNTANT) được quản lý thiết bị / tài sản (eqp.equipment.manage):
--   lập khấu hao theo kỳ, thanh lý, kiểm kê, điều chuyển, bảo dưỡng – trước đây kế toán chỉ có eqp.equipment.view nên không chạy được khấu hao.
--   Vai trò mẫu trong mã (RoleTemplates) đã thêm quyền này cho tenant MỚI; script này cấp cho vai trò ACCOUNTANT hệ thống (IsSystem = 1)
--   của các tenant ĐANG CHẠY. Chỉ thêm dòng còn thiếu, không đụng vai trò do quản trị viên tự tạo, không xóa / sửa quyền khác.
-- Ghi dữ liệu phân quyền (core.RolePermission). SQL Server 2014. Rollback: database/rollback/V128__accountant_equipment_manage.down.sql.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
INSERT core.RolePermission (TenantId, RoleId, PermissionId, CreatedBy)
SELECT r.TenantId, r.Id, p.Id,
       (SELECT TOP 1 u.Id FROM core.AppUser u WHERE u.TenantId = r.TenantId AND u.IsTenantAdmin = 1 ORDER BY u.Id)
FROM core.Role r
JOIN core.Permission p ON p.PermissionCode = N'eqp.equipment.manage'
WHERE r.RoleCode = N'ACCOUNTANT' AND r.IsSystem = 1 AND r.IsDeleted = 0
  AND NOT EXISTS (SELECT 1 FROM core.RolePermission x WHERE x.RoleId = r.Id AND x.PermissionId = p.Id);
GO
