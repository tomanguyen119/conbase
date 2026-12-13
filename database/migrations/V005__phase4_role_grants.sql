-- Phase 4 widened three existing system role templates with permissions whose codes already existed in earlier
-- releases (so Bootstrapper.SyncPermissionsAsync, which only grants newly registered codes, would not add them):
--   PROJECT_MANAGER : eqp.equipment.view
--   ACCOUNTANT      : inv.stock.view, eqp.equipment.view
--   SITE_ENGINEER   : eqp.equipment.view
-- Applied once per database (dbo.SchemaVersion); a grant an administrator removes later is not re-added.
-- On a fresh database the permission rows do not exist yet, the join is empty and roles are created from the templates.
INSERT core.RolePermission (TenantId, RoleId, PermissionId, CreatedBy)
SELECT r.TenantId, r.Id, p.Id, NULL
FROM core.Role r
JOIN (VALUES (N'PROJECT_MANAGER', N'eqp.equipment.view'),
             (N'ACCOUNTANT', N'inv.stock.view'),
             (N'ACCOUNTANT', N'eqp.equipment.view'),
             (N'SITE_ENGINEER', N'eqp.equipment.view')) AS g(RoleCode, PermissionCode) ON g.RoleCode = r.RoleCode
JOIN core.Permission p ON p.PermissionCode = g.PermissionCode
WHERE r.IsSystem = 1 AND r.IsDeleted = 0
  AND NOT EXISTS (SELECT 1 FROM core.RolePermission x WHERE x.RoleId = r.Id AND x.PermissionId = p.Id);
GO
