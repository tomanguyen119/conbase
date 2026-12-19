# CONBASE – Danh mục bảng cơ sở dữ liệu

> Tự sinh từ `database/model/conbase.model.mjs`. Không sửa tay.

**Tổng quan:** 20 schema · 162 bảng · 931 khóa ngoại · 677 unique/index · 239 ràng buộc CHECK

Quy ước cột chuẩn theo loại bảng:

| Loại | Cột chuẩn tự thêm |
|---|---|
| biz | Id, TenantId, CompanyId, CreatedAt, CreatedBy, UpdatedAt, UpdatedBy, IsDeleted, RowVersion |
| ten | Id, TenantId, CreatedAt, CreatedBy, UpdatedAt, UpdatedBy, IsDeleted, RowVersion |
| line | Id, TenantId, CreatedAt, CreatedBy, UpdatedAt, UpdatedBy, RowVersion (dòng chi tiết – theo vòng đời chứng từ cha) |
| log | Id, TenantId, CreatedAt (chỉ thêm, không sửa) |
| sys | Id (danh mục toàn hệ thống) |

## Mục lục

| Module | Schema | Giai đoạn | Số bảng |
|---|---|---|---|
| M01 – Quản trị hệ thống & Master Data dùng chung | `core` | 1 | 31 |
| M17 – Workflow & Phê duyệt | `wf` | 1 | 6 |
| M16 – Quản lý tài liệu | `doc` | 1 | 5 |
| M02 – CRM & Cơ hội kinh doanh | `crm` | 2 | 3 |
| M06 – Quản lý dự án (trung tâm liên kết dữ liệu) | `prj` | 2 | 8 |
| M03b – BOQ, Dự toán & Mã chi phí (dùng chung) | `est` | 2 | 5 |
| M03 – Quản lý đấu thầu (dự thầu với chủ đầu tư) | `tnd` | 2 | 4 |
| M08 – Danh mục vật tư chuẩn hóa | `mat` | 3 | 11 |
| M04 – Cổng nhà cung cấp & hồ sơ nhà cung ứng | `sup` | 3 | 5 |
| M05 – Quản lý thầu phụ | `sub` | 3 | 4 |
| M09 – Mua hàng & Phiên báo giá (dùng chung NCC và thầu phụ) | `pur` | 3 | 15 |
| M07 – Quản lý hợp đồng (thu & chi) | `ctr` | 2 | 8 |
| M10 – Quản lý kho | `inv` | 3 | 10 |
| M11 – Quản lý thi công | `ops` | 4 | 8 |
| M12 – Nghiệm thu, khối lượng & hồ sơ thanh toán | `acp` | 4 | 5 |
| M15 – Thiết bị & tài sản | `eqp` | 4 | 6 |
| M13 – Tài chính & chi phí dự án | `fin` | 5 | 9 |
| M14 – Kế hoạch thanh toán tuần & ngân hàng | `pay` | 5 | 6 |
| M18 – Dynamic Dashboard & Report Builder | `rpt` | 6 | 7 |
| AI – AI Gateway & Agents | `ai` | 6 | 6 |

## M01 – Quản trị hệ thống & Master Data dùng chung (`core`, giai đoạn 1)

### `core.Tenant` <sub>sys</sub>
Doanh nghiệp thuê bao (tenant) – gốc cô lập dữ liệu

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantCode | nvarchar(50) |  |  |  |
| TenantName | nvarchar(255) |  |  |  |
| TaxCode | nvarchar(20) | ✓ |  |  |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · SUSPENDED · CLOSED |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

**Unique:** (TenantCode)

### `core.TenantHost` <sub>sys</sub>
(V083) Đường link đăng nhập của doanh nghiệp: mỗi doanh nghiệp đăng nhập trên tên miền riêng, màn hình đăng nhập **không hỏi mã doanh nghiệp** – API lấy tenant từ tên miền của yêu cầu. Một doanh nghiệp có thể có nhiều link; một link chỉ thuộc một doanh nghiệp.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| HostName | nvarchar(253) `Latin1_General_100_BIN2` |  |  | chữ thường, không cổng, không dấu chấm đầu/cuối, chỉ `a-z 0-9 . -` (CHECK) |
| IsActive | bit |  | 1 | 0 = tạm ngừng link (đăng nhập trên link báo *chưa được gán*) |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

**Unique:** (HostName) · **Index:** (TenantId). Migration không thêm dòng nào: gán link ở production là bước vận hành (`13-deployment-guide.md` §7). Rollback: `database/rollback/V083__tenant_host.down.sql` (mất các dòng gán link; ứng dụng trước V083 lại hỏi mã doanh nghiệp).

### `core.Currency` <sub>sys</sub>
Tiền tệ (ISO 4217)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| CurrencyCode | nvarchar(3) |  |  |  |
| CurrencyName | nvarchar(100) |  |  |  |
| DecimalPlaces | smallint |  | 0 |  |

**Unique:** (CurrencyCode)

### `core.Country` <sub>sys</sub>
Quốc gia (ISO 3166-1 alpha-2)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| CountryCode | nvarchar(2) |  |  |  |
| CountryName | nvarchar(100) |  |  |  |

**Unique:** (CountryCode)

### `core.Company` <sub>ten</sub>
Công ty / công ty thành viên (pháp nhân)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyCode | nvarchar(50) |  |  |  |
| CompanyName | nvarchar(255) |  |  |  |
| ShortName | nvarchar(100) | ✓ |  |  |
| TaxCode | nvarchar(20) | ✓ |  |  |
| Address | nvarchar(500) | ✓ |  |  |
| Phone | nvarchar(30) | ✓ |  |  |
| Email | nvarchar(255) | ✓ |  |  |
| ParentCompanyId | bigint | ✓ |  | → `core.Company` |
| BaseCurrencyId | bigint |  |  | → `core.Currency` |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · INACTIVE |

**Unique:** (TenantId, CompanyCode)

### `core.Branch` <sub>biz</sub>
Chi nhánh

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| BranchCode | nvarchar(50) |  |  |  |
| BranchName | nvarchar(255) |  |  |  |
| Address | nvarchar(500) | ✓ |  |  |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · INACTIVE |

**Unique:** (CompanyId, BranchCode)

### `core.Department` <sub>biz</sub>
Phòng ban (đồng bộ mã với HrOnline nếu có)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| DepartmentCode | nvarchar(50) |  |  |  |
| DepartmentName | nvarchar(255) |  |  |  |
| ParentDepartmentId | bigint | ✓ |  | → `core.Department` |
| BranchId | bigint | ✓ |  | → `core.Branch` |
| HeadUserId | bigint | ✓ |  | → `core.AppUser` |
| HrOnlineRef | nvarchar(100) | ✓ |  |  |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · INACTIVE |

**Unique:** (CompanyId, DepartmentCode)

### `core.Partner` <sub>ten</sub>
Đối tác hợp nhất: khách hàng, chủ đầu tư, NCC, thầu phụ, đối tác (một bản ghi – nhiều vai trò)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| PartnerCode | nvarchar(50) |  |  |  |
| PartnerName | nvarchar(255) |  |  |  |
| ShortName | nvarchar(100) | ✓ |  |  |
| PartnerType | nvarchar(30) |  | 'ORGANIZATION' | ORGANIZATION · INDIVIDUAL |
| TaxCode | nvarchar(20) | ✓ |  |  |
| Address | nvarchar(500) | ✓ |  |  |
| CountryId | bigint | ✓ |  | → `core.Country` |
| Phone | nvarchar(30) | ✓ |  |  |
| Email | nvarchar(255) | ✓ |  |  |
| Website | nvarchar(255) | ✓ |  |  |
| LegalRepresentative | nvarchar(150) | ✓ |  |  |
| IsCustomer | bit |  | 0 |  |
| IsInvestor | bit |  | 0 |  |
| IsSupplier | bit |  | 0 |  |
| IsSubcontractor | bit |  | 0 |  |
| IsCompetitor | bit |  | 0 |  |
| SourceId | bigint | ✓ |  | → `core.LookupValue` |
| Note | nvarchar(max) | ✓ |  |  |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · INACTIVE · BLACKLISTED |

**Unique:** (TenantId, PartnerCode); (TenantId, TaxCode) WHERE IsDeleted = 0 AND TaxCode IS NOT NULL

### `core.PartnerContact` <sub>line</sub>
Người liên hệ của đối tác

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| PartnerId | bigint |  |  | → `core.Partner` |
| FullName | nvarchar(150) |  |  |  |
| Position | nvarchar(100) | ✓ |  |  |
| Phone | nvarchar(30) | ✓ |  |  |
| Email | nvarchar(255) | ✓ |  |  |
| IsPrimary | bit |  | 0 |  |
| IsActive | bit |  | 1 |  |

### `core.PartnerBankAccount` <sub>line</sub>
Tài khoản ngân hàng thụ hưởng của đối tác

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| PartnerId | bigint |  |  | → `core.Partner` |
| BankName | nvarchar(150) |  |  |  |
| BankBranch | nvarchar(150) | ✓ |  |  |
| AccountNo | nvarchar(50) |  |  |  |
| AccountName | nvarchar(150) |  |  |  |
| IsDefault | bit |  | 0 |  |
| IsActive | bit |  | 1 |  |

**Unique:** (PartnerId, BankName, AccountNo)

### `core.PartnerEvaluation` <sub>biz</sub>
Đánh giá NCC / thầu phụ theo dự án, hợp đồng

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| PartnerId | bigint |  |  | → `core.Partner` |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| ContractId | bigint | ✓ |  | → `ctr.Contract` |
| EvaluationDate | date |  |  |  |
| QualityScore | decimal(18,4) | ✓ |  |  |
| ScheduleScore | decimal(18,4) | ✓ |  |  |
| FinancialScore | decimal(18,4) | ✓ |  |  |
| SafetyScore | decimal(18,4) | ✓ |  |  |
| ServiceScore | decimal(18,4) | ✓ |  |  |
| OverallScore | decimal(18,4) | ✓ |  |  |
| Comment | nvarchar(max) | ✓ |  |  |
| EvaluatorUserId | bigint |  |  | → `core.AppUser` |

**Check:** `OverallScore IS NULL OR OverallScore BETWEEN 0 AND 100`

### `core.AppUser` <sub>ten</sub>
Người dùng (nội bộ, NCC, thầu phụ)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| UserName | nvarchar(100) |  |  |  |
| Email | nvarchar(255) |  |  |  |
| NormalizedEmail | nvarchar(255) |  |  |  |
| PasswordHash | nvarchar(500) |  |  |  |
| FullName | nvarchar(150) |  |  |  |
| Phone | nvarchar(30) | ✓ |  |  |
| UserType | nvarchar(30) |  | 'INTERNAL' | INTERNAL · SUPPLIER · SUBCONTRACTOR · SYSTEM |
| PartnerId | bigint | ✓ |  | → `core.Partner` |
| DefaultCompanyId | bigint | ✓ |  | → `core.Company` |
| DepartmentId | bigint | ✓ |  | → `core.Department` |
| HrOnlineEmployeeRef | nvarchar(100) | ✓ |  |  |
| IsTenantAdmin | bit |  | 0 |  |
| IsLocked | bit |  | 0 |  |
| FailedLoginCount | int |  | 0 |  |
| LockoutEndAt | datetime2(3) | ✓ |  |  |
| LastLoginAt | datetime2(3) | ✓ |  |  |
| MustChangePassword | bit |  | 0 |  |
| SecurityStamp | uniqueidentifier |  | newid() |  |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · INACTIVE |

**Unique:** (TenantId, UserName); (TenantId, NormalizedEmail)

**Check:** `UserType = 'INTERNAL' OR UserType = 'SYSTEM' OR PartnerId IS NOT NULL`

### `core.UserCompany` <sub>line</sub>
Công ty mà người dùng được truy cập

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| UserId | bigint |  |  | → `core.AppUser` |
| CompanyId | bigint |  |  | → `core.Company` |
| IsDefault | bit |  | 0 |  |

**Unique:** (UserId, CompanyId)

### `core.Role` <sub>ten</sub>
Vai trò

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| RoleCode | nvarchar(50) |  |  |  |
| RoleName | nvarchar(255) |  |  |  |
| Description | nvarchar(500) | ✓ |  |  |
| IsSystem | bit |  | 0 |  |

**Unique:** (TenantId, RoleCode)

### `core.Permission` <sub>sys</sub>
Danh mục quyền (Module.Feature.Action) – toàn hệ thống

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| PermissionCode | nvarchar(150) |  |  |  |
| ModuleCode | nvarchar(50) |  |  |  |
| FeatureCode | nvarchar(50) |  |  |  |
| ActionCode | nvarchar(50) |  |  |  |
| Description | nvarchar(500) | ✓ |  |  |

**Unique:** (PermissionCode)

### `core.RolePermission` <sub>line</sub>
Quyền gán cho vai trò

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| RoleId | bigint |  |  | → `core.Role` |
| PermissionId | bigint |  |  | → `core.Permission` |

**Unique:** (RoleId, PermissionId)

### `core.UserGroup` <sub>ten</sub>
Nhóm người dùng

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| GroupCode | nvarchar(50) |  |  |  |
| GroupName | nvarchar(255) |  |  |  |
| Description | nvarchar(500) | ✓ |  |  |

**Unique:** (TenantId, GroupCode)

### `core.UserGroupMember` <sub>line</sub>
Thành viên nhóm

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| GroupId | bigint |  |  | → `core.UserGroup` |
| UserId | bigint |  |  | → `core.AppUser` |

**Unique:** (GroupId, UserId)

### `core.RoleAssignment` <sub>ten</sub>
Gán vai trò cho người dùng/nhóm kèm PHẠM VI DỮ LIỆU

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| UserId | bigint | ✓ |  | → `core.AppUser` |
| GroupId | bigint | ✓ |  | → `core.UserGroup` |
| RoleId | bigint |  |  | → `core.Role` |
| ScopeType | nvarchar(30) |  |  | TENANT · COMPANY · BRANCH · DEPARTMENT · PROJECT · ASSIGNED_PROJECTS · OWN |
| CompanyId | bigint | ✓ |  | → `core.Company` |
| BranchId | bigint | ✓ |  | → `core.Branch` |
| DepartmentId | bigint | ✓ |  | → `core.Department` |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| ValidFrom | date | ✓ |  |  |
| ValidTo | date | ✓ |  |  |

**Check:** `(UserId IS NOT NULL AND GroupId IS NULL) OR (UserId IS NULL AND GroupId IS NOT NULL)`; `ScopeType <> 'COMPANY' OR CompanyId IS NOT NULL`; `ScopeType <> 'BRANCH' OR BranchId IS NOT NULL`; `ScopeType <> 'DEPARTMENT' OR DepartmentId IS NOT NULL`; `ScopeType <> 'PROJECT' OR ProjectId IS NOT NULL`

### `core.RefreshToken` <sub>log</sub>
Refresh token (lưu hash, xoay vòng theo FamilyId, phát hiện tái sử dụng)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| UserId | bigint |  |  | → `core.AppUser` |
| TokenHash | nvarchar(128) |  |  |  |
| FamilyId | uniqueidentifier |  |  |  |
| ExpiresAt | datetime2(3) |  |  |  |
| CreatedByIp | nvarchar(64) | ✓ |  |  |
| RevokedAt | datetime2(3) | ✓ |  |  |
| RevokedReason | nvarchar(100) | ✓ |  |  |
| ReplacedByTokenId | bigint | ✓ |  | → `core.RefreshToken` |

**Unique:** (TokenHash)

### `core.LoginLog` <sub>log</sub>
Nhật ký đăng nhập

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| UserId | bigint | ✓ |  | → `core.AppUser` |
| UserName | nvarchar(255) |  |  |  |
| IsSuccess | bit |  |  |  |
| FailureReason | nvarchar(100) | ✓ |  |  |
| IpAddress | nvarchar(64) | ✓ |  |  |
| UserAgent | nvarchar(500) | ✓ |  |  |

### `core.AuditLog` <sub>log</sub>
Nhật ký thao tác + dữ liệu trước/sau thay đổi

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint | ✓ |  |  |
| UserId | bigint | ✓ |  | → `core.AppUser` |
| Action | nvarchar(50) |  |  |  |
| EntityName | nvarchar(100) |  |  |  |
| EntityId | bigint | ✓ |  |  |
| BeforeJson | nvarchar(max) | ✓ |  |  |
| AfterJson | nvarchar(max) | ✓ |  |  |
| IpAddress | nvarchar(64) | ✓ |  |  |
| CorrelationId | nvarchar(64) | ✓ |  |  |

### `core.LookupType` <sub>sys</sub>
Loại danh mục hệ thống

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TypeCode | nvarchar(50) |  |  |  |
| TypeName | nvarchar(255) |  |  |  |
| IsSystem | bit |  | 1 |  |

**Unique:** (TypeCode)

### `core.LookupValue` <sub>sys</sub>
Giá trị danh mục (TenantId NULL = dùng chung)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint | ✓ |  | → `core.Tenant` |
| LookupTypeId | bigint |  |  | → `core.LookupType` |
| ValueCode | nvarchar(50) |  |  |  |
| ValueName | nvarchar(255) |  |  |  |
| SortOrder | int |  | 0 |  |
| IsActive | bit |  | 1 |  |

**Unique:** (TenantId, LookupTypeId, ValueCode)

### `core.Setting` <sub>ten</sub>
Cấu hình nghiệp vụ theo tenant/công ty

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint | ✓ |  | → `core.Company` |
| SettingKey | nvarchar(150) |  |  |  |
| SettingValue | nvarchar(max) | ✓ |  |  |

**Unique:** (TenantId, CompanyId, SettingKey)

### `core.NumberSequence` <sub>line</sub>
Bộ đánh số chứng từ (khóa UPDLOCK khi cấp số)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| SequenceCode | nvarchar(50) |  |  |  |
| PeriodKey | nvarchar(10) |  | '' |  |
| Prefix | nvarchar(20) |  |  |  |
| Padding | smallint |  | 5 |  |
| CurrentValue | bigint |  | 0 |  |

**Unique:** (CompanyId, SequenceCode, PeriodKey)

### `core.FiscalPeriod` <sub>biz</sub>
Kỳ kế toán – khóa sổ/đóng kỳ dữ liệu đã chốt

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| PeriodCode | nvarchar(10) |  |  |  |
| StartDate | date |  |  |  |
| EndDate | date |  |  |  |
| IsClosed | bit |  | 0 |  |
| ClosedAt | datetime2(3) | ✓ |  |  |
| ClosedBy | bigint | ✓ |  | → `core.AppUser` |

**Unique:** (CompanyId, PeriodCode)

**Check:** `EndDate >= StartDate`

### `core.Notification` <sub>log</sub>
Thông báo trong ứng dụng

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| UserId | bigint |  |  | → `core.AppUser` |
| Category | nvarchar(50) |  |  |  |
| Title | nvarchar(255) |  |  |  |
| Body | nvarchar(2000) | ✓ |  |  |
| EntityName | nvarchar(100) | ✓ |  |  |
| EntityId | bigint | ✓ |  |  |
| IsRead | bit |  | 0 |  |
| ReadAt | datetime2(3) | ✓ |  |  |

### `core.UserPreference` <sub>ten</sub>
Tùy chọn cá nhân của người dùng (V030). Hiện chỉ có khóa `nav.layout` – menu do người dùng tự sắp xếp. Chỉ chứa mã nhóm, tên nhóm và đường dẫn chức năng; không chứa dữ liệu nhạy cảm.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| UserId | bigint |  |  | → `core.AppUser` |
| PrefKey | nvarchar(50) |  |  | UNIQUE (TenantId, UserId, PrefKey) |
| PrefValue | nvarchar(max) |  |  | CHECK ISJSON và ≤ 32.000 ký tự (API giới hạn 16 KB và kiểm tra cấu trúc) |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| RowVersion | rowversion |  |  |  |

Rollback: `database/rollback/V030__user_preferences.down.sql` (xóa bảng – menu mọi người về mặc định).

### `prj.Project.InvestorContractId` (V031)
Cột mới của `prj.Project`: `bigint NULL` → `ctr.Contract` (FK, chỉ mục lọc `IX_prj_Project_InvestorContractId`). HĐ doanh thu được chọn làm **HĐ chủ đầu tư của dự án**; khi có, `ContractValue` của dự án = `CurrentValue` của HĐ (cập nhật khi sửa HĐ nháp, duyệt phát sinh). Mọi dự án sẵn có để NULL – script không đổi dữ liệu.
Rollback: `database/rollback/V031__project_investor_contract.down.sql` (bỏ cột liên kết; giá trị đã chép vào `ContractValue` giữ nguyên).

### Kế hoạch mua hàng, hợp đồng nguyên tắc (V032)
- `pur.PurchasePlan` thêm `Title`, `Note`, `IssuedAt`, `IssuedBy` (FK `core.AppUser`); trạng thái `DRAFT` / `APPROVED` (đã ban hành) / `CLOSED` / `CANCELLED`.
- `pur.PurchasePlanLine` thêm `LineNo`, `PrLineId` (FK dòng phiếu yêu cầu), `BuyerUserId` (người mua được giao), `Method` (`RFQ` / `FRAMEWORK` / `DIRECT`), `ContractId` (HĐ nguyên tắc), `Note`. Một dòng phiếu yêu cầu chỉ nằm trong một kế hoạch đang mở (kiểm tra ở máy chủ, khóa phiếu khi lưu). Tiến độ dòng (chưa mua / đang mua / đã đặt hàng) **tính từ dữ liệu**, không lưu.
- Bảng mới `pur.BuyerRule` (TenantId, CompanyId, CategoryId → `mat.Category`, BuyerUserId; UNIQUE (CompanyId, CategoryId)): người mua mặc định theo nhóm vật tư.
- `ctr.Contract` thêm `IsFramework bit NOT NULL DEFAULT 0`, `FrameworkCeiling decimal(19,4) NULL`; CHECK: HĐ nguyên tắc chỉ là `SUPPLY` với `OriginalValue = 0` (không ghi sổ cam kết – chi phí ghi theo từng đơn hàng, tránh tính hai lần).
- Bảng mới `ctr.ContractPriceItem` (ContractId, LineNo, MaterialId, UomId, UnitPrice ≥ 0, VatRate 0–100, MaxQuantity > 0 hoặc NULL, Note; UNIQUE (ContractId, MaterialId)): bảng giá của HĐ nguyên tắc.
- Cột có sẵn từ V003 nay được dùng: `pur.PurchaseOrder.ContractId` (đơn theo HĐ nguyên tắc: giá/VAT lấy từ bảng giá, kiểm soát KL tối đa và hạn mức lũy kế), `pur.PurchaseOrder.DeliveryWarehouseId` (kho nhận; thủ kho được thông báo).
- Mọi cột khóa ngoại mới đều có chỉ mục. Không đổi dữ liệu hiện có.

Rollback: `database/rollback/V032__procurement_plan_framework.down.sql` (xóa 2 bảng mới và các cột mới; kế hoạch `CANCELLED` chuyển `CLOSED`; đơn hàng giữ `ContractId`/`DeliveryWarehouseId`). HĐ nguyên tắc trở thành HĐ cung cấp giá trị 0 – rà soát trước khi chạy, sao lưu trước.

### Biên bản sai lệch giao nhận, đề nghị thanh toán NCC (V033)
- Bảng mới `inv.ReceiptDiscrepancy` (TenantId, CompanyId, DiscrepancyNo, PoId → `pur.PurchaseOrder`, StockDocumentId → phiếu nhập (tùy chọn), ProjectId, PartnerId → `core.Partner`, WarehouseId, RecordDate, DeliveryNoteNo, SupplierRepName, Note, Status `DRAFT` / `CONFIRMED` / `RESOLVED` / `CANCELLED`, ConfirmedAt/By, ResolvedAt/By, ResolutionNote, CancelReason, RowVersion).
- Bảng mới `inv.ReceiptDiscrepancyLine` (DiscrepancyId, LineNo, PoLineId, MaterialId, IssueType `SHORT` / `OVER` / `DEFECT` / `WRONG_ITEM`, OrderedQuantity, DeliveredQuantity, ActualQuantity, AcceptedQuantity, IssueQuantity > 0, UnitPrice (chép từ đơn), Resolution `RETURN` / `REDELIVER` / `DISCOUNT` / `ACCEPT`, DiscountAmount ≥ 0 – CHECK: chỉ > 0 khi `DISCOUNT`).
- Bảng mới `fin.SupplierPaymentRequest` (RequestNo, RequestType `ADVANCE` / `PAYMENT` / `SETTLEMENT`, PoId, ProjectId, PartnerId, ContractId, RequestDate, DueDate, Description, GrossAmount, AdvanceRecovery, **NetAmount** = Gross − Recovery (cột tính toán, lưu), số liệu chốt khi quyết toán: OrderedValue / ReceivedValue / DiscountValue / InvoicedValue / AdvancePaid / PaidValue; Status `DRAFT` / `PENDING_APPROVAL` / `APPROVED` / `REJECTED` / `CANCELLED`; WorkflowInstanceId, PayableId (khoản phải trả tạm ứng), ApprovedAt, CancelReason, RowVersion).
- Bảng mới `fin.SupplierPaymentRequestItem` (RequestId, PayableId → `fin.Payable`, Amount, Recovery): hóa đơn trong đề nghị và phần tạm ứng thu hồi bù trừ vào từng hóa đơn.
- `fin.Payable` thêm `SupplierPaymentRequestId` (FK, NULL): khoản phải trả `ADVANCE` sinh ra khi duyệt đề nghị tạm ứng.
- Mọi cột khóa ngoại mới đều có chỉ mục. Không đổi dữ liệu hiện có. Đơn hàng được quyết toán chuyển `CLOSED` (trạng thái đã có sẵn).

Rollback: `database/rollback/V033__receipt_discrepancy_supplier_payment.down.sql` (bỏ cột `fin.Payable.SupplierPaymentRequestId` cùng FK, chỉ mục; xóa 4 bảng mới). Khoản phải trả tạm ứng, phần thu hồi đã bù trừ và đơn hàng `CLOSED` được giữ nguyên – chỉ mất liên kết về đề nghị. Sao lưu trước, chạy bằng tài khoản migration, rồi xóa dòng V033 trong `dbo.SchemaVersion`.

### Phụ lục điều chỉnh giá HĐ nguyên tắc, đợt giao hàng (V034)
- `ctr.Appendix` (đã có) dùng loại `PRICE_ADJUSTMENT` cho phụ lục giá; thêm cột `EffectiveDate` (ngày áp dụng giá mới), `NewCeiling` (hạn mức mới, NULL hoặc > 0), `CancelReason`, `ApprovedAt`; trạng thái thêm `CANCELLED`. Phụ lục phát sinh (VARIATION) không đổi.
- Bảng mới `ctr.AppendixPriceItem` (AppendixId, LineNo, MaterialId, UomId, OldUnitPrice / OldVatRate (giá đang áp dụng lúc lập, NULL = vật tư mới bổ sung), UnitPrice ≥ 0, VatRate 0–100, MaxQuantity NULL hoặc > 0, Note); duy nhất (AppendixId, MaterialId).
- Hàm `ctr.fn_FrameworkPrices(@contractId, @onDate)` (inline): bảng giá **đang áp dụng tại một ngày** – theo từng vật tư, phụ lục giá đã duyệt mới nhất có ngày áp dụng ≤ ngày đó thắng, không có thì lấy bảng giá ký. Đơn hàng lấy giá theo **ngày đặt hàng**; bảng giá đã ký không bao giờ bị sửa.
- `pur.Delivery` (đã có, trước đây chưa dùng) thêm `OriginalDate` (ngày hẹn ban đầu – dùng tính giao đúng hạn), `DelayReason`, `CancelReason`, `DispatchedAt` / `DispatchedBy` (→ `core.AppUser`), `StockDocumentId` (→ `inv.StockDocument`, phiếu nhập đã ghi sổ đóng đợt); chỉ mục (TenantId, Status, ExpectedDate).
- Bảng mới `pur.DeliveryLine` (DeliveryId, PoLineId → `pur.PurchaseOrderLine`, PlannedQuantity > 0, Note); duy nhất (DeliveryId, PoLineId). `inv.StockDocument.DeliveryId` (đã có) nay được dùng: phiếu nhập lập theo đợt.
- Mọi cột khóa ngoại mới đều có chỉ mục. Không đổi dữ liệu hiện có.

Rollback: `database/rollback/V034__price_appendix_deliveries.down.sql` (xóa hàm, 2 bảng mới, các cột mới; phụ lục `CANCELLED` chuyển `REJECTED`). Sau rollback đơn hàng lấy lại giá ký gốc khi lưu; giá các đơn đã duyệt không đổi. Sao lưu trước, chạy bằng tài khoản migration, rồi xóa dòng V034 trong `dbo.SchemaVersion`.

### Dòng hóa đơn mua vào và ghép với dòng đơn hàng (V035)
- Bảng mới `fin.ApInvoiceLine` (ApInvoiceId → `fin.ApInvoice`, LineNo, Description ≤ 500, UomText ≤ 30 (đơn vị **như in trên hóa đơn**, chữ tự do), Quantity NULL hoặc > 0, UnitPrice NULL hoặc ≥ 0, VatRate NULL hoặc 0–100, Amount ≠ 0 (âm = dòng chiết khấu), VatAmount); duy nhất (ApInvoiceId, LineNo). Dòng **không gắn vật tư**: hóa đơn thường ghi tên, đơn vị, cách gộp khác bên mua. Không bắt buộc – hóa đơn chỉ có tổng tiền vẫn hợp lệ; khi có dòng thì tổng thành tiền khớp tiền hàng (±1 đồng) và tổng VAT khớp VAT (±1 đồng mỗi dòng do làm tròn).
- Bảng mới `fin.ApInvoiceLineMatch` (InvoiceLineId → `fin.ApInvoiceLine`, PoLineId → `pur.PurchaseOrderLine`, Quantity > 0 **theo đơn vị của dòng đơn hàng** (người dùng quy đổi), Amount > 0); duy nhất (InvoiceLineId, PoLineId); chỉ mục PoLineId (gồm Quantity, Amount). Ghép nhiều – nhiều; không đổi tiền, làm được sau khi ghi sổ.
- Không sửa bảng / dữ liệu hiện có. Cột cũ `pur.PurchaseOrderLine.InvoicedQuantity` vẫn không dùng.

Rollback: `database/rollback/V035__ap_invoice_lines.down.sql` (xóa 2 bảng mới). Hóa đơn, công nợ, bút toán giữ nguyên – chỉ mất chi tiết dòng và phần ghép. Sao lưu trước, chạy bằng tài khoản migration, rồi xóa dòng V035 trong `dbo.SchemaVersion`.

### Số dư sao kê (V043)
- `pay.BankStatement` thêm 3 cột cho phép NULL: `OpeningBalance` (số dư ngân hàng trước giao dịch đầu tiên của tệp), `ClosingBalance` và `BalanceDate` (số dư sau giao dịch cuối cùng và ngày của giao dịch đó). Chỉ lưu khi tệp có cột số dư và số dư khớp từng dòng (số dư = số dư dòng trước ± số tiền, theo thứ tự trong tệp, cũ trước hoặc mới trước). `CK_pay_BankStatement_Balance`: ba cột cùng có hoặc cùng trống. Sao kê nhập trước V043 để trống – không đoán.
- Không bảng mới (vẫn 289 bảng); sổ quỹ / sổ tiền gửi (`GET /api/bank-accounts/{id}/book`) đọc từ `pay.BankTransaction` hiện có, không cần cột mới.

Rollback: `database/rollback/V043__statement_balance.down.sql` – bỏ ràng buộc và 3 cột; sao kê, dòng sao kê, ghép giữ nguyên (chỉ mất phần đối chiếu số dư cuối kỳ). Sao lưu trước, chạy bằng tài khoản migration, xóa dòng V043 trong `dbo.SchemaVersion`, quay lại bản ứng dụng trước V043. Đã thử lên – xuống – lên – chạy lại trên bản sao cơ sở dữ liệu (số sao kê, dòng sao kê không đổi; ràng buộc chặn dữ liệu nửa vời).

### Chứng từ hồ sơ thanh toán (V045)
- `acp.PaymentClaimDocument` – danh mục chứng từ của một hồ sơ thanh toán: `ClaimId`, `SortOrder`, `DocType` (REQUEST_LETTER, ACCEPTANCE, VALUE_STATEMENT, VARIATION, INVOICE, ADVANCE_GUARANTEE, PERFORMANCE_GUARANTEE, QUALITY, CUSTOM), `Title` (duy nhất trong hồ sơ), `IsRequired`, `IsReceived` + `ReceivedAt` / `ReceivedBy` (ràng buộc `CK_acp_PaymentClaimDocument_Received`: đã nhận ⇔ có thời điểm nhận), `DocumentId` (tài liệu đã lưu `doc.Document`, tùy chọn), `Note`, `RowVersion`. Lập hồ sơ thì tạo danh mục theo mẫu của chiều thu / chi (7 chứng từ; biên bản nghiệm thu bắt buộc). Biên bản nghiệm thu và hóa đơn GTGT được coi là *đã có* khi hồ sơ có biên bản / có hóa đơn đã ghi sổ gắn hồ sơ (tính khi đọc, không lưu).
- Đối chiếu hợp đồng – nghiệm thu – hồ sơ – hóa đơn không thêm bảng: đọc từ `ctr.Contract`, `acp.Acceptance`, `acp.PaymentClaim`, `fin.ArInvoice` / `fin.ApInvoice`, `fin.Receivable` / `fin.Payable`.
- 1 bảng mới (293 bảng); mọi khóa ngoại có chỉ mục.

Rollback: `database/rollback/V045__claim_documents.down.sql` – xóa bảng. Hồ sơ thanh toán, hóa đơn, công nợ giữ nguyên; chỉ mất danh mục chứng từ và đánh dấu đã nhận (tài liệu đã tải lên vẫn còn ở mục Tài liệu). Nếu sau đó nâng lại V045, hồ sơ cũ hiện nút *Tạo danh mục chứng từ*. Sao lưu trước, chạy bằng tài khoản migration, xóa dòng V045 trong `dbo.SchemaVersion`, quay lại bản ứng dụng trước V045. Đã thử xuống – lên – chạy lại trên bản sao cơ sở dữ liệu (số hồ sơ thanh toán và số bút toán sổ cái không đổi).

### Hóa đơn bán ra: nhiều dòng, điều chỉnh / thay thế (V048)
- `fin.ArInvoice` thêm `InvoiceKind` (`ORIGINAL` mặc định, `ADJUSTMENT` hóa đơn điều chỉnh, `REPLACEMENT` hóa đơn thay thế – CHECK `CK_fin_ArInvoice_Kind`: hóa đơn gốc không có, hóa đơn điều chỉnh / thay thế bắt buộc có `OriginalInvoiceId`), `OriginalInvoiceId` (FK tự tham chiếu + chỉ mục lọc), `AdjustmentReason`, `AgreementRef` (văn bản thỏa thuận với người mua). Trạng thái thêm `REPLACED` (đã bị thay thế). `CK_fin_ArInvoice_Amounts` thay mới: hóa đơn điều chỉnh mang số có dấu (giảm là số âm, không được cả hai bằng 0); hóa đơn khác giữ quy tắc V038 (tiền hàng > 0, 0 ≤ thuế ≤ tiền hàng). Chỉ mục duy nhất lọc `UX_fin_ArInvoice_Replacement`: mỗi hóa đơn có tối đa một hóa đơn thay thế chưa hủy.
- `fin.ArInvoiceLine` – dòng hàng: `InvoiceId`, `LineNumber` (duy nhất trong hóa đơn), `Description`, `UomName`, `Quantity`, `UnitPrice`, `Amount` (có dấu ở hóa đơn điều chỉnh; dòng chiết khấu âm được phép ở hóa đơn khác), `VatRateCode` ∈ `0`, `5`, `8`, `10`, `KCT`, `KKKNT`, `KHAC` (CHECK; `0` / `KCT` / `KKKNT` bắt buộc thuế = 0), `VatAmount`. Tiền hàng / thuế ở đầu hóa đơn = tổng các dòng (máy chủ tính), nên mọi truy vấn cũ giữ nguyên.
- Dữ liệu cũ: mỗi hóa đơn hiện có được tạo một dòng (tiền hàng, thuế như đầu hóa đơn; thuế suất suy ra 10 / 8 / 5 % nếu khớp, 0 nếu không thuế, ngược lại `KHAC`). Không đổi số tiền, trạng thái hay công nợ nào. Bảng kê thuế GTGT đầu ra đọc từ hai bảng này, không thêm bảng.
- 1 bảng mới (299 bảng nghiệp vụ, không tính `dbo`); mọi khóa ngoại có chỉ mục.

Rollback: `database/rollback/V048__ar_invoice_lines_adjust_replace.down.sql` – **từ chối chạy** (RAISERROR, không đổi gì) khi đã có hóa đơn điều chỉnh / thay thế hoặc hóa đơn *đã bị thay thế* (số âm và trạng thái REPLACED không hợp lệ với ràng buộc V038): cần xử lý các hóa đơn đó theo kế hoạch được duyệt, hoặc khôi phục bản sao lưu trước V048. Khi chạy được: xóa bảng dòng, các cột, chỉ mục, khóa ngoại và trả lại hai ràng buộc V038; hóa đơn gốc, số tiền, công nợ, sổ cái giữ nguyên, chỉ mất chi tiết dòng hàng. Sao lưu trước, chạy bằng tài khoản migration, xóa dòng V048 trong `dbo.SchemaVersion`, quay lại bản ứng dụng trước V048. Đã thử trên bản sao cơ sở dữ liệu: rollback từ chối khi có hóa đơn điều chỉnh (dữ liệu không đổi); sau khi bỏ dữ liệu thử thì xuống – lên – chạy lại thành công (số hóa đơn, tổng tiền, số công nợ không đổi; chạy lại không tạo dòng trùng).

### Bảo lãnh dự thầu gắn gói thầu, định dạng sao kê, kết nối API ngân hàng (V049)
- `ctr.Guarantee`: bảo lãnh dự thầu (`GuaranteeType = BID`) ghi trên gói thầu (`TenderPackageId`, `ContractId` NULL). CHECK `CK_ctr_Guarantee_TenderBid` (không có hợp đồng thì chỉ được là bảo lãnh dự thầu) và `CK_ctr_Guarantee_OneOwner` (không vừa hợp đồng vừa gói thầu). Bảo lãnh hợp đồng giữ nguyên.
- `pay.BankStatement.Format` nvarchar(10) NOT NULL, mặc định `XLSX`, CHECK ∈ `XLSX`, `XLS`, `CSV`, `MT940`, `API`; dữ liệu cũ: tệp `.csv` → `CSV`, còn lại `XLSX`.
- `pay.BankConnection` – mỗi tài khoản ngân hàng tối đa một kết nối (UNIQUE `BankAccountId`): `ProviderCode`, `BaseUrl`, `ClientId`, `SecretEncrypted` (mã hóa AES-GCM bằng khóa của máy chủ như kết nối HrOnline; không bao giờ trả về), `SyncIntervalMinutes` (NULL = chỉ lấy khi bấm; 60–10.080), `LookbackDays` (0–31, mặc định 3), `IsActive` (mặc định tắt), `LastSyncAt` / `LastSyncStatus` (`OK` / `NO_NEW` / `FAILED`) / `LastSyncMessage`, người / giờ tạo – sửa, `RowVersion`. Chỉ mục lọc cho các kết nối đến hạn.
- `pay.BankConnectionRun` – mỗi lần lấy: `TriggerKind` (`MANUAL` / `SCHEDULE`), thời gian bắt đầu / kết thúc, `Status` (`RUNNING` / `OK` / `NO_NEW` / `FAILED`), kỳ lấy, số dòng mới / trùng / tự ghép, `StatementId` (FK sao kê tạo ra; xóa sao kê thì để NULL), `Message` (không chứa khóa bí mật hay nội dung phản hồi), `CreatedBy` (NULL với tác vụ hệ thống).
- 2 bảng mới (301 bảng nghiệp vụ, không tính `dbo`); mọi khóa ngoại có chỉ mục.

Rollback: `database/rollback/V049__bid_bond_statement_formats_bank_connection.down.sql` – **từ chối chạy** (RAISERROR, không đổi gì) khi đã có bảo lãnh dự thầu gắn gói thầu (không có hợp đồng, không hợp lệ với cấu trúc cũ): giải tỏa / xử lý chúng theo kế hoạch được duyệt hoặc khôi phục bản sao lưu trước V049. Khi chạy được: xóa hai bảng kết nối (mất cấu hình và lịch sử lấy sao kê; sao kê đã lấy vẫn còn), cột `Format` (sao kê MT940 / API trở thành sao kê thường) và hai ràng buộc. Sao lưu trước, chạy bằng tài khoản migration, xóa dòng V049 trong `dbo.SchemaVersion`, quay lại bản ứng dụng trước V049. Đã thử trên bản sao cơ sở dữ liệu: rollback từ chối khi có bảo lãnh dự thầu (301 bảng, dữ liệu không đổi); sau khi bỏ dữ liệu thử thì xuống (299 bảng) – lên – chạy lại thành công (số sao kê không đổi, định dạng suy lại theo tên tệp).

### Phân bổ theo tỷ lệ, kiểm kê quỹ ngoại tệ 08b-TT, lịch kiểm kê định kỳ (V050)
- `pay.CashVoucher` thêm `AllocationBasis` nvarchar(20) NULL, CHECK ∈ `MANUAL`, `PERCENT`, `COST`, `REVENUE`, `CONTRACT_VALUE` (cách đã dùng để phân bổ phiếu chi cho dự án; NULL = phiếu cũ / chưa phân bổ), `AllocationFrom` / `AllocationTo` date NULL (kỳ lấy căn cứ với `COST` / `REVENUE`; CHECK từ ≤ đến).
- `pay.CashVoucherAllocation.Ratio` decimal(9,6) NULL (0 < tỷ lệ ≤ 1): tỷ lệ của dòng khi phân bổ theo tỷ lệ; số tiền vẫn là giá trị ghi sổ cái.
- `pay.CashCount` thêm `CurrencyCode` nvarchar(3) NOT NULL mặc định `VND` (biên bản cũ được điền lại theo loại tiền của quỹ) và `ExchangeRate` decimal(18,6) NULL (tỷ giá quy đổi VND, bắt buộc với quỹ ngoại tệ – mẫu 08b-TT; CHECK > 0).
- `pay.CashCountSchedule` – lịch kiểm kê của từng quỹ tiền mặt (UNIQUE `BankAccountId`): `Frequency` (`MONTHLY` / `QUARTERLY` / `YEARLY`), `ResponsibleUserId` (FK `core.User`, NULL = người lập lịch), `IsActive`, `EffectiveFrom`, `LastReminderPeriodEnd` / `LastReminderStage` (`DUE` / `OVERDUE`, chống gửi nhắc trùng), người / giờ tạo – sửa, `RowVersion`.
- 1 bảng mới (302 bảng nghiệp vụ, không tính `dbo`); mọi khóa ngoại có chỉ mục.

Rollback: `database/rollback/V050__allocation_ratio_fx_cash_count_schedule.down.sql` – xóa bảng lịch kiểm kê và các cột mới. **Mất**: cách phân bổ, kỳ căn cứ và tỷ lệ của các dòng phân bổ (số tiền phân bổ và sổ cái giữ nguyên), loại tiền / tỷ giá của biên bản kiểm kê (biên bản quỹ ngoại tệ vẫn còn, số tiền theo nguyên tệ), toàn bộ lịch kiểm kê và trạng thái nhắc. Sao lưu trước, chạy bằng tài khoản migration, xóa dòng V050 trong `dbo.SchemaVersion`, quay lại bản ứng dụng trước V050. Đã thử trên bản sao cơ sở dữ liệu: 302 bảng → xuống 301 bảng → lên 302 bảng (loại tiền của biên bản quỹ ngoại tệ được điền lại đúng) → chạy lại không lỗi.

### Sổ cái kế toán TT99 + định khoản tự động (V053)
Schema mới `gl`; mọi bảng có `TenantId`, `CompanyId` (sổ cái theo công ty), FK có chỉ mục.
- `gl.Account` – hệ thống tài khoản của công ty: `Code` (3–20 ký tự chữ / số, CHECK), `ParentCode` (tài khoản cha suy ra từ tiền tố của mã – CHECK), `Name`, `Nature` (`DEBIT` / `CREDIT` / `BOTH`), `IsActive`, `IsSystem` (tài khoản nạp từ bộ mặc định), `TrackPartner` / `TrackProject`, `Note`, `RowVersion`; tài khoản chi tiết = tài khoản không có tài khoản con. UNIQUE (`CompanyId`, `Code`). Bộ mặc định theo TT99/2025 nạp bằng *Nạp hệ thống tài khoản* (không nạp khi migrate).
- `gl.AccountRole` – vai trò định khoản → tài khoản (`RoleCode` như `AR`, `AP`, `BANK`, `CASH`, `REVENUE`, `VAT_OUT`, `VAT_IN`, `WIP_MATERIAL`, `PROGRESS_BILLING`… – 37 vai trò định khoản, mỗi vai trò có tài khoản mặc định TT99; V054 thêm 6 vai trò kết chuyển `COGS` 632, `CIT_EXPENSE` 8211, `CIT_PAYABLE` 3334, `PL_RESULT` 911, `RETAINED_CURRENT` 4212, `RETAINED_PRIOR` 4211 – không bắt buộc để bật định khoản tự động, chỉ cần khi kết chuyển; UNIQUE (`CompanyId`, `RoleCode`)). Quy tắc định khoản chỉ dùng vai trò, kế toán trưởng đổi tài khoản thực mà không sửa mã nguồn.
- `gl.Setting` – một dòng mỗi công ty: `Regime` (`TT99` – CHECK), `Enabled`, `StartDate` (ngày bắt đầu ghi sổ), `EnabledAt/By`, `LastRunAt`, `RowVersion`. CHECK: bật thì phải có ngày bắt đầu.
- `gl.PostingRun` – mỗi lần định khoản: `Mode` (`HISTORY` định khoản lại lịch sử / `AUTO` theo lịch / `MANUAL` bấm *Định khoản ngay*), `Status` (`RUNNING` / `DONE` / `FAILED`), `EntryCount`, `IssueCount`, `TotalDebit`, thời gian, người chạy, `Message`.
- `gl.JournalEntry` – bút toán: `EntryNo` (số `BT-yyyy-nnnnn` theo năm của ngày bút toán, dãy `GL_ENTRY` trong `core.NumberSequence`; UNIQUE theo công ty), `EntryDate`, `Kind` (`AUTO` / `REVERSAL` / `OPENING` / `MANUAL` / `CLOSING`), nguồn (`SourceType`, `SourceId`, `SourceKey`, `SourceNo` – CHECK đủ cả ba hoặc không có; bút toán tự động bắt buộc có nguồn), `ReversesId` (bút toán đảo – CHECK; UNIQUE: mỗi bút toán đảo tối đa một lần), `TotalAmount` > 0, `Description`, `RunId`, người / giờ tạo. Chỉ mục UNIQUE có lọc (`CompanyId`, `SourceType`, `SourceId`, `SourceKey`): mỗi chứng từ (và mỗi lần hủy của nó – khóa nguồn riêng) chỉ có một bút toán dù chạy bao nhiêu lần.
- `gl.JournalLine` – dòng bút toán: `[LineNo]`, `AccountId`, `Debit` / `Credit` (CHECK đúng một bên > 0), `PartnerId`, `ProjectId`, `BankAccountId`, `Description`. Máy chủ chỉ ghi bút toán khi tổng Nợ = tổng Có.
- `gl.PostingIssue` – chứng từ chưa định khoản được (thiếu tài khoản cho vai trò, chứng từ ngoại tệ, lệch Nợ/Có…): `Code`, nguồn (UNIQUE theo công ty + nguồn), ngày, thông điệp, lần đầu / lần cuối gặp, `RunId`; lần chạy sau thử lại và xóa vấn đề đã hết.
- 7 bảng mới (312 bảng nghiệp vụ, không tính `dbo`). **Migration không bật sổ cái và không định khoản gì**: dữ liệu chỉ sinh khi người có `fin.gl.setup` xem trước rồi bật cho công ty.

Rollback: `database/rollback/V053__general_ledger.down.sql` – **từ chối chạy** (RAISERROR + `SET NOEXEC ON`, không đổi gì) khi còn bất kỳ bút toán nào (`gl.JournalEntry`): sổ cái là chứng từ kế toán, không tự xóa – quyết định theo kế hoạch được duyệt (tắt sổ cái, xuất sổ, xóa bút toán có kiểm soát) hoặc khôi phục bản sao lưu trước V053. Khi chạy được: xóa 7 bảng theo thứ tự khóa ngoại, xóa schema `gl` nếu trống, xóa dãy số `GL_ENTRY`. Quyền `fin.gl.*` giữ lại trong `iam` (vô hại; bản ứng dụng trước V053 không dùng). Không đụng tới chứng từ nghiệp vụ (sổ cái chỉ đọc chứng từ). Chạy lại script nhiều lần không lỗi. Sao lưu trước, chạy bằng tài khoản migration, xóa dòng V053 trong `dbo.SchemaVersion`, quay lại bản ứng dụng trước V053. Đã thử trên bản sao cơ sở dữ liệu: từ chối khi có 586 bút toán (bảng không đổi); sau khi xóa bút toán trên bản sao: 313 bảng (đếm cả `dbo`) → xuống 306 (schema `gl` và dãy số bị xóa) → lên 313 → chạy lại lên, xuống lại, chạy lại xuống, lên lại – không lỗi.

### Ngoại tệ trên sổ cái (V057)
- `gl.ExchangeRate` – tỷ giá do công ty nhập: `CurrencyId` (FK `core.Currency`), `RateDate`, `Rate` decimal(19,6) (CHECK > 0 và < 10.000.000; năm 2000–2200), `Note`, người / giờ cập nhật. UNIQUE (`CompanyId`, `CurrencyId`, `RateDate`) – nhập lại cùng ngày thay tỷ giá cũ. Chứng từ dùng tỷ giá gần nhất **không quá 31 ngày** trước ngày chứng từ; không có → chứng từ báo *FX_RATE_MISSING* và chờ.
- `gl.JournalLine` thêm `CurrencyId` (FK, NULL = VND) và `FxAmount` decimal(19,4) (số nguyên tệ có dấu: Nợ dương, Có âm) – CHECK cả hai cùng có hoặc cùng không; chỉ mục lọc theo `CurrencyId`. Dòng có nguyên tệ là các dòng tiền / công nợ / vay / ký quỹ của chứng từ ngoại tệ; dòng đánh giá lại cuối kỳ có `FxAmount` = 0.
- `gl.Closing` thêm `FxDiffAmount` decimal(19,4) NOT NULL DEFAULT 0 – chênh lệch tỷ giá thuần của lần kết chuyển (lãi > 0).
- 1 bảng mới (317 bảng nghiệp vụ). Migration không ghi dữ liệu; bút toán cũ giữ nguyên (cột mới NULL).

Rollback: `database/rollback/V057__foreign_currency.down.sql` – xóa chỉ mục / CHECK / FK / cột `CurrencyId`, `FxAmount` của `gl.JournalLine`, cột `FxDiffAmount` của `gl.Closing` và bảng `gl.ExchangeRate`. **Mất dữ liệu**: bảng tỷ giá, số nguyên tệ trên dòng bút toán (số VND giữ nguyên, sổ cái vẫn cân), số chênh lệch ghi trên lần kết chuyển. Sau rollback, ứng dụng trước V057 không định khoản chứng từ ngoại tệ (*FX_NOT_SUPPORTED*) – các bút toán ngoại tệ đã ghi vẫn còn. Sao lưu trước, chạy bằng tài khoản migration, xóa dòng V057 trong `dbo.SchemaVersion`, quay lại bản ứng dụng trước V057. Đã thử trên bản sao cơ sở dữ liệu: 318 bảng (đếm cả `dbo`), chạy lại lên không lỗi; CHECK chặn tỷ giá 0, năm 1999, `FxAmount` không có loại tiền và loại tiền không có `FxAmount`, UNIQUE chặn trùng ngày; xuống 318 → 317 (cột `FxAmount` đã xóa), chạy lại xuống, lên lại 318 – không lỗi.

### Chuyển tiền khác loại tiền (V058)
`pay.CashVoucher.TargetAmount decimal(19,4) NULL`: số tiền nhận trên tài khoản đích khi phiếu chuyển tiền nội bộ (TRANSFER) đi giữa hai tài khoản khác loại tiền (mua / bán ngoại tệ), theo loại tiền của tài khoản đích; giao dịch nhận (`pay.BankTransaction` IN) ghi đúng số này. CHECK `CK_pay_CashVoucher_TargetAmount`: NULL, hoặc > 0 với phiếu TRANSFER có tài khoản đích. Mọi phiếu cũ: NULL (không đổi dữ liệu).
Rollback: `database/rollback/V058__fx_transfer.down.sql` – **từ chối** khi còn phiếu chuyển khác loại tiền đang ghi sổ (phải hủy phiếu trước hoặc giữ V058); xóa CHECK và cột. Sao lưu trước, chạy bằng tài khoản migration, xóa dòng V058 trong `dbo.SchemaVersion`, quay lại bản ứng dụng trước V058. Đã thử trên cơ sở dữ liệu dev: xuống (cột bị xóa) → lên → chạy lại lên, không lỗi.

### Sổ chi phí dự án quy đổi VND cho chứng từ ngoại tệ (V059)
`fin.ProjectLedger` thêm `FxCurrencyId` (FK `core.Currency`), `FxAmount decimal(19,4)`, `FxRate decimal(19,6)` – NULL với bút toán VND. Khi chứng từ nguồn (đơn hàng, hợp đồng, phát sinh, quyết toán, nghiệm thu, hóa đơn mua / bán, phiếu chi / thu theo tài khoản ngoại tệ) có loại tiền khác VND và dự án tính bằng VND: `Amount` = số nguyên tệ × tỷ giá (làm tròn đồng), `FxAmount` = số nguyên tệ, `FxRate` = tỷ giá đã dùng (tỷ giá gần nhất ≤ ngày ghi sổ, không cũ quá 31 ngày, bảng `gl.ExchangeRate`). Bút toán đảo chép tỷ giá gốc và đổi dấu cả `Amount` lẫn `FxAmount` – đảo luôn khớp số đã ghi dù tỷ giá đã đổi. CHECK `CK_fin_ProjectLedger_Fx`: ba cột cùng NULL hoặc cùng có giá trị, `FxRate > 0`. Chỉ mục lọc `IX_fin_ProjectLedger_FxCurrencyId`. Migration không ghi dữ liệu: bút toán ghi trước V059 giữ nguyên (cột mới NULL).
Rollback: `database/rollback/V059__project_ledger_fx.down.sql` – xóa chỉ mục, CHECK, FK và ba cột. Giữ mọi bút toán và số VND; **mất** số nguyên tệ và tỷ giá của bút toán đã quy đổi – ứng dụng trước V059 sẽ so sổ (VND) với đơn hàng / hợp đồng (nguyên tệ) và báo lệch cho chứng từ ngoại tệ. Sao lưu trước, chạy bằng tài khoản migration, xóa dòng V059 trong `dbo.SchemaVersion`, quay lại bản ứng dụng trước V059. Đã thử trên cơ sở dữ liệu dev: lên → xuống (cột bị xóa) → lên → chạy lại (0 migration), không lỗi.

### Hóa đơn thầu phụ gắn hồ sơ thanh toán (V060 – sửa phát hiện A1 của tài liệu 18)
`fin.ApInvoice` thêm `OutsideContract bit NOT NULL DEFAULT 0` (người nhập xác nhận hóa đơn **ngoài** hợp đồng chi phí của đối tác trên dự án) và CHECK `CK_fin_ApInvoice_Source`: `PoId` và `PaymentClaimId` không cùng có giá trị. Cột `PaymentClaimId` / `ContractId` (có từ V002, đã có FK và chỉ mục) nay được dùng: hóa đơn gắn hồ sơ thanh toán **PAYABLE đã xác nhận (CERTIFIED)** cùng công ty, dự án, đối tác; `ContractId` lấy theo hồ sơ (máy chủ gán). Hóa đơn gắn hồ sơ khi ghi sổ **không** tạo công nợ, **không** ghi sổ chi phí dự án, **không** định khoản (chi phí đã ghi ở nghiệm thu, công nợ và VAT đầu vào ở hồ sơ) – chỉ là chứng từ thuế của hồ sơ; tổng tiền hàng / VAT các hóa đơn chưa hủy của một hồ sơ không vượt giá trị trước thuế / VAT của hồ sơ. Migration không ghi dữ liệu: hóa đơn cũ có `OutsideContract = 0` và giữ nguyên công nợ, sổ chi phí, bút toán.
Rollback: `database/rollback/V060__ap_invoice_claim_link.down.sql` – xóa CHECK, ràng buộc mặc định và cột `OutsideContract`. Giữ mọi hóa đơn và liên kết hồ sơ (`PaymentClaimId` là cột cũ); **mất** đánh dấu *ngoài hợp đồng*. Ứng dụng trước V060 coi hóa đơn gắn hồ sơ như hóa đơn thường (không có công nợ riêng – không tự tạo lại). Sao lưu trước, chạy bằng tài khoản migration, xóa dòng V060 trong `dbo.SchemaVersion`, quay lại bản ứng dụng trước V060. Đã thử trên cơ sở dữ liệu dev: lên → xuống → lên → chạy lại (0 migration), không lỗi.

### CBS mở rộng (V061)
`est.CostCode` (dùng chung toàn tenant) thêm: `Description nvarchar(1000) NULL`; `CostBehavior` DIRECT / INDIRECT (mặc định DIRECT); `Variability` FIXED / VARIABLE (mặc định VARIABLE); `DefaultUomId` → `mat.Uom` (chỉ mục lọc `IX_est_CostCode_DefaultUomId`); `AllocationRule` NONE / VALUE / RATIO / QUANTITY / TIME / FACTOR (mặc định NONE – quy tắc phân bổ mặc định, dùng từ bước phân bổ); `IsTimeRelated bit` (chi phí tăng theo thời gian thi công – dùng cho kịch bản trễ tiến độ); `SortOrder int` (thứ tự hiển thị). CHECK cho ba cột mã. Mã cũ nhận giá trị mặc định; migration **không** thêm mã nào – *Nạp CBS mặc định* (11 nhóm VT, NC, MTB, TP, VC, QLCT, ATLD, DN, TVTK, QLDN, KHAC) chỉ chạy khi người dùng bấm, bỏ qua mã đã có, không ghi đè.
Quy tắc ở máy chủ: không chọn chính mã hoặc mã con làm mã cha; ngừng dùng một mã thì ngừng cả nhánh (chứng từ cũ giữ nguyên, chứng từ mới không chọn được); dùng lại cần mã cha đang dùng; xóa (xóa mềm) chỉ khi không còn mã con và **không bảng nào tham chiếu** – danh sách bảng lấy từ `sys.foreign_keys` nên bảng thêm sau tự được kiểm (thông báo nêu nơi dùng, ví dụ *1 dòng ngân sách*); đổi **mã** chỉ khi chưa dùng (tên và thuộc tính sửa được).
Rollback: `database/rollback/V061__cbs.down.sql` – xóa chỉ mục, CHECK, FK, ràng buộc mặc định và 7 cột. Giữ mọi mã (kể cả mã nạp mặc định) và chứng từ; **mất** mô tả, tính chất, đơn vị, quy tắc phân bổ, cờ theo thời gian, thứ tự. Sao lưu trước, chạy bằng tài khoản migration, xóa dòng V061 trong `dbo.SchemaVersion`, quay lại bản ứng dụng trước V061. Đã thử trên dev: lên → xuống → lên → chạy lại (0 migration).

### WBS Builder (V062)
`prj.WbsItem` thêm `NodeType nvarchar(30) NULL` (nhãn tự do: Giai đoạn / Hạng mục / Công việc…), `Status nvarchar(20) NOT NULL DEFAULT 'ACTIVE'` (CHECK ACTIVE / INACTIVE), `Description nvarchar(1000) NULL`. Bốn bảng mới (321 bảng, đếm cả `dbo`):
- `prj.WbsTemplate` – mẫu WBS cấp công ty: `TemplateCode`, `TemplateName`, `Description`, `ItemCount`, `IsDeleted` (xóa mềm), người / giờ tạo, sửa, `RowVersion`; UNIQUE (`CompanyId`, `TemplateCode`) WHERE `IsDeleted = 0`.
- `prj.WbsTemplateItem` – cây của mẫu: `TemplateId`, `ParentItemId` (tự tham chiếu), `WbsCode`, `WbsName`, `NodeType`, `Description`, `Level` (CHECK 1–10), `SortOrder`, `Weight`, `IsMilestone`; UNIQUE (`TemplateId`, `WbsCode`).
- `prj.WbsBaseline` – phiên bản (ảnh chụp) WBS của dự án: `BaselineNo` (UNIQUE theo dự án, cấp trong giao dịch có khóa), `BaselineName`, `Note`, `ItemCount`, `ProgressPercent`, người / giờ tạo. Không sửa, không xóa.
- `prj.WbsBaselineItem` – dòng của phiên bản: chép mã, tên, loại nút, cha, cấp, thứ tự, ngày kế hoạch, trọng số, tiến độ, trạng thái, mốc tại thời điểm chốt. `WbsItemId` / `ParentWbsItemId` là **giá trị**, không có FK – hạng mục bị xóa sau đó vẫn còn trong phiên bản cũ (để so sánh *Đã xóa*). UNIQUE (`BaselineId`, `WbsItemId`).
Mọi khóa ngoại có chỉ mục. Migration không ghi dữ liệu: hạng mục cũ nhận `Status = ACTIVE`.
Quy tắc ở máy chủ: ngừng sử dụng một hạng mục thì ngừng cả nhánh – không báo cáo tiến độ, không thêm hạng mục con, không gắn chứng từ mới (nghiệm thu, phiếu kiểm tra, sự cố hiện trường, hoạt động phát thải); số liệu và chứng từ cũ giữ nguyên; dùng lại cần hạng mục cha đang dùng. Chuyển nhánh: không tạo vòng, tối đa 10 cấp, cha mới đang dùng và chưa có báo cáo tiến độ; cấp được tính lại bằng CTE đệ quy. Xóa chỉ khi không còn con, không có báo cáo tiến độ và **không bảng nào tham chiếu** (đọc từ `sys.foreign_keys`, thông báo nêu nơi dùng). Đã sửa lỗi có sẵn: kiểm tra WBS của sự cố hiện trường dùng cột `IsDeleted` không tồn tại trên `prj.WbsItem`.
Rollback: `database/rollback/V062__wbs_builder.down.sql` – xóa 4 bảng, CHECK, ràng buộc mặc định và 3 cột. Giữ mọi hạng mục WBS, tiến độ, chứng từ; **mất** mẫu WBS, phiên bản WBS, loại nút, mô tả và trạng thái ngừng sử dụng (hạng mục đã ngừng trở lại dùng được). Sao lưu trước, chạy bằng tài khoản migration, xóa dòng V062 trong `dbo.SchemaVersion`, quay lại bản ứng dụng trước V062. Đã thử trên dev: lên → xuống (còn `prj.WbsItem`, `prj.WbsDependency`; 3 cột đã xóa) → lên → chạy lại (0 migration).

### Phân bổ chi phí theo WBS / CBS (V063)
Ba bảng mới (324 bảng, đếm cả `dbo`), một hàm, một chỉ mục:
- `fin.CostAllocation` – một phiên bản phân bổ của một chứng từ chi phí: `TenantId`, `CompanyId`, `ProjectId`, `SourceType` (PO, CONTRACT, VARIATION, STOCK, EQUIPMENT, ACCEPTANCE, LABOR, SETTLEMENT, AP_INVOICE, EXPENSE, CASH_VOUCHER, EQUIPMENT_DEPRECIATION), `SourceId`, `VersionNo` ≥ 1, `Method` (CHECK VALUE / RATIO / QUANTITY / TIME / FACTOR), `Status` (CHECK ACTIVE / SUPERSEDED / CANCELLED, mặc định ACTIVE), `Reason`, `CreatedAt/By`, `ClosedAt/By` (CHECK: ACTIVE ⇔ chưa đóng). UNIQUE (`ProjectId`, `SourceType`, `SourceId`, `VersionNo`); UNIQUE lọc (`ProjectId`, `SourceType`, `SourceId`) WHERE `Status = 'ACTIVE'` – tối đa một phân bổ áp dụng. Không sửa, không xóa: đổi = phiên bản mới (cũ SUPERSEDED), hủy = CANCELLED.
- `fin.CostAllocationLine` – `AllocationId`, `WbsItemId` NULL → `prj.WbsItem`, `CostCodeId` NULL → `est.CostCode` (CHECK ít nhất một), `BasisValue decimal(19,4)` > 0 (giá trị / tỷ lệ / khối lượng / thời gian / hệ số), `SortOrder`, `Note`.
- `fin.ProjectCostPolicy` – một dòng mỗi dự án (UNIQUE `ProjectId`): `MissingWbsRule` (CHECK ALLOW / WARN / BLOCK, mặc định WARN), `UpdatedAt/By`, `RowVersion`. Chưa có dòng = WARN.
- `IX_fin_ProjectLedger_ProjectSource` (`ProjectId`, `SourceType`, `SourceId`) INCLUDE (`Category`, `Stage`, `Amount`, `WbsItemId`, `CostCodeId`).
- Hàm nội tuyến `fin.fn_ProjectCostAllocated(@tenantId, @projectId, @decimals)` – các dòng sổ COST COMMITTED / INCURRED của dự án, mỗi dòng tách theo phân bổ áp dụng: `EntryId`, `Stage`, `SourceType`, `SourceId`, `SourceLineId`, `EntryDate`, `PartnerId`, `WbsItemId`, `CostCodeId`, `Basis` (OWN / DOCUMENT / CONTRACT / NONE), `AllocationId`, `Amount`. Phần chia làm tròn theo `@decimals`, dòng cuối nhận phần dư → tổng theo `EntryId` bằng đúng dòng sổ.
Mọi khóa ngoại có chỉ mục. Migration không ghi dữ liệu. `fin.ProjectLedger.WbsItemId` (đã có) từ V063 được ghi bởi nghiệm thu và phiếu kho có chọn WBS; dòng cũ không sửa.
Rollback: `database/rollback/V063__cost_allocation.down.sql` – xóa hàm, 3 bảng và chỉ mục. Giữ mọi dòng sổ chi phí (kể cả WBS đã ghi), chứng từ và bút toán sổ cái; **mất** mọi phân bổ WBS / CBS và lịch sử phiên bản, chính sách thiếu WBS của dự án (báo cáo theo WBS quay về WBS ghi trên dòng sổ). Sao lưu trước, chạy bằng tài khoản migration, xóa dòng V063 trong `dbo.SchemaVersion`, quay lại bản ứng dụng trước V063. Đã thử trên dev: lên → xuống → lên → chạy lại (0 migration).

### Ngân sách phân kỳ và chính sách vượt ngân sách (V064)
Một bảng mới (325 bảng, đếm cả `dbo`), một cột:
- `fin.BudgetLinePeriod` – phân kỳ theo tháng (tùy chọn) của một dòng ngân sách: `TenantId`, `BudgetLineId` → `fin.BudgetLine`, `PeriodMonth date` (CHECK ngày 1 của tháng), `Amount decimal(19,4)` ≥ 0, `CreatedAt/By`. UNIQUE (`BudgetLineId`, `PeriodMonth`) INCLUDE `Amount`. Máy chủ kiểm tra: tháng 2000–2100, không trùng, tổng ≤ số tiền dòng (phần còn lại là *chưa phân kỳ*), tối đa 120 tháng / dòng. Sửa dòng ngân sách nháp thay cả phân kỳ; bản điều chỉnh (REVISED) chép phân kỳ của bản hiện hành.
- `fin.ProjectCostPolicy.BudgetOverrunRule nvarchar(10)` (CHECK NONE / WARN / BLOCK, mặc định NONE).
- `fin.Budget.EstimateId` (đã có từ V003, chỉ mục đã có) nay được ghi khi lập ngân sách *từ dự toán*.
Mọi khóa ngoại có chỉ mục. Migration không ghi dữ liệu; dự án cũ giữ NONE (không kiểm tra vượt ngân sách như trước).
Rollback: `database/rollback/V064__budget_phasing.down.sql` – xóa bảng phân kỳ, CHECK, ràng buộc mặc định và cột. Giữ mọi ngân sách, dòng ngân sách, `EstimateId`; **mất** phân kỳ theo tháng và chính sách vượt ngân sách. Chạy **sau** rollback V065. Sao lưu trước, chạy bằng tài khoản migration, xóa dòng V064 trong `dbo.SchemaVersion`, quay lại bản ứng dụng trước V064. Đã thử trên dev: lên → xuống → lên → chạy lại (0 migration).

### Dự báo theo WBS và phương pháp EAC (V065)
Không thêm bảng (325 bảng):
- `fin.CostForecast` thêm `WbsItemId` NULL → `prj.WbsItem` (chỉ mục lọc), `Method nvarchar(20)` (MANUAL / REMAINING_QTY, mặc định MANUAL), `RemainingQuantity decimal(19,6)`, `UnitCost decimal(19,4)`; CHECK: MANUAL không có khối lượng / đơn giá, REMAINING_QTY có cả hai ≥ 0. Khóa duy nhất cũ (`ProjectId`, `CostCodeId`, `ForecastDate`) đổi thành `UX_fin_CostForecast_Key` (`ProjectId`, `CostCodeId`, `WbsItemId`, `ForecastDate`) – dự báo cũ (WBS NULL) giữ nguyên ý nghĩa.
- `fin.ProjectCostPolicy.EacMethod nvarchar(20)` (CHECK COMMITTED / BUDGET_REMAINING / CPI, mặc định COMMITTED = cách tính EAC trước V065).
Migration không ghi dữ liệu.
Rollback: `database/rollback/V065__forecast_eac.down.sql` – **từ chối** (THROW 50065) khi còn dự báo theo WBS (khóa cũ không chứa được); cần xóa / gộp các dự báo đó trước (quyết định nghiệp vụ). Nếu không còn: khôi phục khóa cũ, xóa CHECK, ràng buộc mặc định và 5 cột; **mất** phương pháp EAC và cách dự báo (dự báo cũ giữ ETC). Chạy bằng `sqlcmd -b`. Đã thử trên dev: từ chối khi có dự báo WBS → xóa dữ liệu thử → xuống → lên → chạy lại (0 migration).

### Liên kết BOQ thương mại – thi công (V066)
Hai bảng mới (327 bảng, đếm cả `dbo`), một CHECK đổi:
- `CK_est_Boq_BoqType` thêm `CONSTRUCTION` (BOQ thi công; dòng dùng `est.BoqItem.WbsItemId` – cột và chỉ mục đã có từ V003).
- `est.BoqMapping` – phiên bản liên kết của dự án: `TenantId`, `CompanyId`, `ProjectId`, `VersionNo` ≥ 1 (UNIQUE theo dự án), `Status` (DRAFT / PENDING_APPROVAL / APPROVED / SUPERSEDED / CANCELLED), `EffectiveDate`, `Reason`, `WorkflowInstanceId`, `ApprovedAt` (chỉ khi APPROVED / SUPERSEDED), `CreatedAt/By`, `UpdatedAt/By`, `RowVersion`. Chỉ mục lọc duy nhất: một APPROVED / dự án, một DRAFT hoặc PENDING_APPROVAL / dự án.
- `est.BoqMappingLine` – `MappingId`, `CommercialBoqItemId` → `est.BoqItem`, đúng một trong `ConstructionBoqItemId` → `est.BoqItem` / `WbsItemId` → `prj.WbsItem` (CHECK), `Method` RATIO (`Rate` 0–100) / VALUE (`Value` > 0) / QUANTITY (`Quantity` > 0) (CHECK: chỉ trường của phương pháp), `Note`, `SortOrder`.
Mọi khóa ngoại có chỉ mục. Migration không ghi dữ liệu. Dòng BOQ đang được liên kết không xóa được.
Rollback: `database/rollback/V066__boq_mapping.down.sql` – **từ chối** (THROW 50066) khi còn BOQ thi công (CHECK cũ không chứa được; xử lý là quyết định nghiệp vụ). Nếu không còn: xóa 2 bảng, khôi phục CHECK cũ; **mất** mọi phiên bản liên kết. Giữ BOQ, dòng BOQ (kể cả `WbsItemId`), hợp đồng, ngân sách. Sao lưu trước, chạy bằng tài khoản migration, xóa dòng V066 trong `dbo.SchemaVersion`, quay lại bản ứng dụng trước V066. Đã thử trên dev: từ chối khi có BOQ thi công → lên → xuống → lên → chạy lại (0 migration).

### Quyết toán chi phí WBS / dự án + nguồn Report Studio (V067)
Thêm 2 bảng (329 bảng):
- `fin.CostSettlement`: `TenantId`, `CompanyId`, `ProjectId`, `WbsItemId` NULL (NULL = toàn dự án; có giá trị = hạng mục đó và mọi hạng mục con – một giai đoạn là một nút WBS), `SettlementNo` (QTCP-YYYY-00001, duy nhất theo công ty), `AsOfDate`, `Status` DRAFT / PENDING_APPROVAL / APPROVED / REOPEN_PENDING / REOPENED / CANCELLED, `Note`, tổng chốt (`Budget`, `Committed`, `Incurred`, `Settled`, `EstimateAtCompletion`), `WorkflowInstanceId`, `SubmittedAt`, `ApprovedAt`, `ReopenReason`, `ReopenRequestedAt/By`, `ReopenedAt`, cột kiểm toán, `RowVersion`. CHECK trạng thái; APPROVED / REOPEN_PENDING phải có `ApprovedAt`; REOPEN_PENDING / REOPENED phải có lý do. Chỉ mục lọc `UX_..._OpenScope` (`ProjectId`, `WbsItemId`) cho trạng thái chưa kết thúc – mỗi phạm vi tối đa một quyết toán đang mở; chồng lấn cha / con kiểm tra ở máy chủ (`SETTLEMENT_OVERLAP`).
- `fin.CostSettlementLine`: số liệu chốt khi trình (`WbsItemId`, `CostCodeId` NULL = chưa phân bổ / chưa gán mã; `Budget`, `Committed`, `Incurred`, `Settled`, `EstimateToComplete`, `EstimateAtCompletion`, `Variance`, `SortOrder`). Bản nháp không có dòng (tính trực tiếp khi xem).
- View báo cáo (cấp `SELECT` cho `conbase_report_reader`, có `TenantId` / `CompanyId` / `ProjectId`): `rpt.vw_ProjectCostControl` (dự án × WBS × mã chi phí: ngân sách, cam kết, thực hiện, đã trả, ETC dự báo, cờ đã quyết toán), `rpt.vw_ProjectCostMonthly`, `rpt.vw_BoqMapping` (giá trị phân bổ tính trong SQL), `rpt.vw_ProjectProfitability`, `rpt.vw_CostSettlement`. Nguồn `COST_CONTROL`, `COST_MONTHLY`, `COST_SETTLEMENT` (quyền `fin.report.view`), `BOQ_MAPPING` (`est.boq.view`), `PROJECT_PROFIT` (`fin.profit.view`) – 80 trường, nối với `PROJECT`, 12 liên kết chiều.

Rollback: `database/rollback/V067__cost_settlement.down.sql` – **từ chối** (THROW 50067) khi đã có quyết toán, hoặc còn báo cáo / widget / chỉ số / chính sách trường dùng các nguồn mới. Nếu không: xóa đăng ký nguồn, view, 2 bảng. Sổ chi phí, phân bổ, ngân sách, liên kết không bị động tới. Sao lưu trước, chạy bằng tài khoản migration, xóa dòng V067 trong `dbo.SchemaVersion`, quay lại bản ứng dụng trước V067. Đã thử trên dev: từ chối khi có quyết toán → xuống → lên (1 migration) → chạy lại (0 migration).

### Chiều WBS + chỉ số chi phí theo WBS cho Report Studio (V068)
Không thêm bảng (vẫn 329 bảng). Chỉ thêm dữ liệu hệ thống của lớp ngữ nghĩa (`TenantId` NULL, `IsSystem` = 1), dùng `MERGE` nên chạy lại không trùng:
- `rpt.Dimension` **WBS** (*Hạng mục WBS*, loại ATTRIBUTE) + `rpt.DimensionBinding` trên nguồn `WBS_ITEM`, `COST_CONTROL`, `COST_MONTHLY`, `BOQ_MAPPING`, `COST_SETTLEMENT` (khóa `wbsCode`, nhãn `wbsName`).
- `rpt.Measure` + `rpt.MeasureVersion` (13 chỉ số): `WBS_BUDGET`, `WBS_COMMITTED`, `WBS_INCURRED`, `WBS_PAID`, `WBS_FORECAST_ETC`, `WBS_UNCOMMITTED` (nguồn `COST_CONTROL`); `WBS_PLANNED_MONTH`, `WBS_INCURRED_MONTH` (`COST_MONTHLY`); `WBS_SETTLED_COST`, `WBS_SETTLEMENT_COUNT` (`COST_SETTLEMENT`, chỉ quyết toán APPROVED / REOPEN_PENDING); công thức `WBS_COMMITTED_PCT`, `WBS_INCURRED_PCT` (PCT), `WBS_OVER_BUDGET` (cam kết − ngân sách). Quyền và phạm vi dự án theo nguồn (V067). Migration từ chối (THROW 50068) nếu chưa có V067. Tên chỉ số tránh trùng tiêu đề cột Excel phổ biến (ví dụ *Còn lại* vẫn được hiểu là công thức của mẫu, không phải ETC).

Rollback: `database/rollback/V068__cost_wbs_measures.down.sql` – **từ chối** (THROW 50068) khi báo cáo / dashboard / mẫu báo cáo Excel còn hiệu lực (chưa xóa) dùng chiều WBS hoặc một trong 13 chỉ số, hoặc công thức riêng của tenant tham chiếu chúng. Nếu không: xóa 13 chỉ số (theo danh sách cố định – giữ `WBS_OVERDUE_ITEMS` của V019), liên kết chiều và chiều WBS. Mẫu dashboard `COST_WBS` là mã, đi theo bản ứng dụng. Sao lưu trước, chạy bằng tài khoản migration, xóa dòng V068 trong `dbo.SchemaVersion`, quay lại bản ứng dụng trước V068. Đã thử trên dev: từ chối khi có dashboard từ mẫu `COST_WBS` → xóa dashboard → xuống → lên (1 migration) → chạy lại (0 migration).

### Phân loại dài hạn trên B01 (V056)
- `gl.StatementReclass` – phần dài hạn của chỉ tiêu ngắn hạn tại một ngày lập B01-DN: `AsOfDate`, `LineCode` (CHECK chỉ các chỉ tiêu 131, 132, 135, 136, 141, 151, 311, 312, 315, 318, 319, 320, 321), `Amount` (CHECK > 0, đồng nguyên), `Note`, người / giờ cập nhật. UNIQUE (`CompanyId`, `AsOfDate`, `LineCode`); mọi khóa ngoại có chỉ mục. B01 chuyển số này từ chỉ tiêu ngắn hạn sang chỉ tiêu dài hạn tương ứng (131→211, 132→212, 135→215, 136→216, 141→241, 151→261, 311→331, 312→332, 315→333, 318→336, 319→337, 320→338, 321→342). **Chỉ thay đổi cách trình bày, không tạo bút toán, không đổi số dư sổ cái.**
- 1 bảng mới (316 bảng nghiệp vụ, không tính `dbo`). Migration không ghi dữ liệu. V056 không thêm cột / bảng nào khác; hệ thống tài khoản mặc định thêm 6351 *Chi phí lãi vay*, 6358 *Chi phí tài chính khác* (chỉ khi kế toán bấm *Nạp hệ thống tài khoản*; không thêm tài khoản con dưới tài khoản đã có phát sinh hoặc đã gán định khoản).

Rollback: `database/rollback/V056__statement_reclass.down.sql` – xóa `gl.StatementReclass` (mất các số phân loại dài hạn đã nhập; B01 trở lại xếp toàn bộ vào ngắn hạn – in / xuất các B01 cần giữ trước). Không bút toán nào phụ thuộc bảng này. Sao lưu trước, chạy bằng tài khoản migration, xóa dòng V056 trong `dbo.SchemaVersion`, quay lại bản ứng dụng trước V056. Đã thử trên bản sao cơ sở dữ liệu: 317 bảng (đếm cả `dbo`), chạy lại lên không lỗi; CHECK chặn chỉ tiêu ngoài danh sách và số lẻ, chỉ mục chặn trùng chỉ tiêu cùng ngày; xuống 317 → 316, chạy lại xuống, lên lại 317 – không lỗi.

### Tờ khai thuế (V055)
- `gl.TaxReturn` – mỗi tờ khai / bảng tính thuế của một công ty: `FormCode` (`01/GTGT` – tờ khai thuế GTGT; `TNDN_Q` – bảng tính thuế TNDN tạm nộp quý; `03/TNDN` – bảng tính quyết toán TNDN năm), `PeriodKind` (`M` / `Q` / `Y` – CHECK theo loại: GTGT tháng hoặc quý, TNDN quý chỉ theo quý, 03/TNDN chỉ theo năm), `PeriodYear`, `PeriodNo` (CHECK 1–12 / 1–4 / 1), `PeriodFrom` / `PeriodTo` (CHECK đến ≥ từ, năm của từ ngày = `PeriodYear`), `SupplementNo` (0 = lần đầu, 1–99 = bổ sung lần thứ), `Status` (`DRAFT` / `FINAL` / `CANCELLED` – CHECK; `FINAL` bắt buộc `FinalizedAt`, `CANCELLED` bắt buộc `CancelledAt` + `CancelReason`), `TaxRate` (0–50, NULL với 01/GTGT), `PayableAmount` (số phải nộp: [40] / T10 / X6 – ≥ 0), `CarryForwardAmount` (01/GTGT: [43] chuyển kỳ sau; 03/TNDN: số nộp thừa – ≥ 0), `Note`, người / giờ tạo, sửa, chốt, hủy, `RowVersion`. Chỉ mục lọc UNIQUE (`CompanyId`, `FormCode`, `PeriodFrom`, `PeriodTo`, `SupplementNo`) WHERE `Status <> 'CANCELLED'` – mỗi kỳ chỉ một tờ khai lần đầu và một tờ khai cho mỗi lần bổ sung còn hiệu lực; mọi khóa ngoại có chỉ mục.
- `gl.TaxReturnLine` – số của từng chỉ tiêu: `ReturnId`, `Code` (mã chỉ tiêu như `22`, `39a`, `T10`, `C3a`; CHECK chữ số / chữ cái), `Amount`, `IsManual` (kế toán nhập). UNIQUE (`ReturnId`, `Code`). Bản nháp được tính lại theo dữ liệu mỗi lần mở / lưu (dòng chỉ giữ số nhập tay); khi chốt lưu toàn bộ số đã tính và không đổi nữa.
- 2 bảng mới (315 bảng nghiệp vụ, không tính `dbo`). **Migration không ghi dữ liệu**; tờ khai chỉ sinh khi người có `fin.gl.manage` lập. Không đổi bảng nào khác.

Rollback: `database/rollback/V055__tax_returns.down.sql` – **từ chối chạy** (RAISERROR + `SET NOEXEC ON`, không đổi gì) khi còn tờ khai `FINAL`: tờ khai đã chốt là số liệu doanh nghiệp đã kê khai, script không bao giờ xóa – quyết định theo kế hoạch được duyệt (in / xuất CSV các tờ khai đã chốt, hoặc khôi phục bản sao lưu trước V055). Khi chạy được: xóa `gl.TaxReturnLine`, `gl.TaxReturn` (mất bản nháp và tờ khai đã hủy). Chạy lại nhiều lần không lỗi. Sao lưu trước, chạy bằng tài khoản migration, xóa dòng V055 trong `dbo.SchemaVersion`, quay lại bản ứng dụng trước V055. Đã thử trên bản sao cơ sở dữ liệu: lên 314 → 316 bảng (đếm cả `dbo`), chạy lại lên không lỗi; chỉ mục chặn tờ khai trùng kỳ và CHECK chặn `FINAL` thiếu ngày chốt; từ chối xuống khi có 1 tờ khai đã chốt (bảng không đổi); sau khi hủy tờ khai đó trên bản sao: xuống 314 → chạy lại xuống → lên lại 316 – không lỗi.

### Kết chuyển cuối kỳ (V054)
- `gl.Closing` – mỗi lần kết chuyển của một công ty: `PeriodFrom` / `PeriodTo` (CHECK đến ≥ từ), `CogsAmount` (giá vốn kết chuyển), `VatOffsetAmount` (thuế GTGT khấu trừ), `CitAmount` (thuế TNDN ghi sổ) – ba số này ≥ 0 (CHECK); `ProfitBeforeTax`, `NetProfit` (có thể âm), `CarryForward` (chuyển 4212 → 4211; CHECK chỉ khi `PeriodTo` là 31/12), `EntryCount`, `Status` (`POSTED` / `CANCELLED` – CHECK; hủy bắt buộc có `CancelledAt` và `CancelReason`), `Note`, người / giờ tạo, người / giờ hủy, `RowVersion`. Chỉ mục (`CompanyId`, `PeriodTo`) INCLUDE `Status`; mọi khóa ngoại có chỉ mục.
- Bút toán của lần kết chuyển nằm trong `gl.JournalEntry` (`Kind` = `CLOSING`, `SourceType` = `GL_CLOSING`, `SourceId` = `gl.Closing.Id`, `SourceKey` = bước `COGS` / `VAT` / `CIT` / `PL` / `RESULT` / `CARRY`); hủy lần kết chuyển ghi bút toán đảo (`Kind` `REVERSAL`, khóa `X` + bước) cùng ngày – không xóa gì.
- 1 bảng mới (313 bảng nghiệp vụ, không tính `dbo`). **Migration không ghi dữ liệu**: kết chuyển chỉ xảy ra khi người có `fin.gl.manage` xem trước rồi xác nhận. Công ty đã nạp hệ thống tài khoản ở V053 bấm lại *Nạp hệ thống tài khoản TT99* để gán 6 vai trò kết chuyển (không đổi vai trò đã gán).

Rollback: `database/rollback/V054__gl_closing.down.sql` – **từ chối chạy** (RAISERROR + `SET NOEXEC ON`, không đổi gì) khi còn bất kỳ dòng `gl.Closing` nào (kể cả đã hủy) hoặc bút toán nguồn `GL_CLOSING`: bút toán kết chuyển là chứng từ kế toán, script không bao giờ xóa – quyết định theo kế hoạch được duyệt hoặc khôi phục bản sao lưu trước V054. Khi chạy được: xóa `gl.Closing`. Các dòng vai trò kết chuyển trong `gl.AccountRole` giữ lại (cấu hình, bản ứng dụng trước V054 bỏ qua). Chạy lại nhiều lần không lỗi. Sao lưu trước, chạy bằng tài khoản migration, xóa dòng V054 trong `dbo.SchemaVersion`, quay lại bản ứng dụng trước V054. Đã thử trên bản sao cơ sở dữ liệu: từ chối khi có 2 lần kết chuyển / 8 bút toán (bảng không đổi); sau khi xóa trên bản sao: 314 bảng (đếm cả `dbo`) → xuống 313 → lên 314 → chạy lại lên, xuống lại, chạy lại xuống, lên lại – không lỗi.

### Kết nối SePay – webhook + lấy bù (V052)
- `pay.BankStatementLine` thêm `ExternalId` (nvarchar(50), mã giao dịch của cổng – `id` của SePay). Chỉ mục lọc UNIQUE (`BankAccountId`, `ExternalId`) WHERE `ExternalId IS NOT NULL`: một giao dịch SePay chỉ thành một dòng dù webhook gửi lại, gửi tay hay được API lấy bù. Dòng cũ có `ExternalId` NULL.
- `pay.BankStatement.Format` thêm `WEBHOOK`: các dòng một tài khoản nhận qua webhook trong một ngày gom vào một sao kê “SePay webhook dd/MM/yyyy” (`LineCount` tăng theo từng dòng; không có số dư đầu / cuối).
- `pay.BankConnection` thêm `WebhookKeyHash` (varbinary(32) – SHA-256 của khóa webhook; khóa 256 bit ngẫu nhiên do Conbase sinh, **chỉ hiển thị một lần**, không lưu dạng đọc được), `WebhookKeyHint` (4 ký tự cuối), `WebhookKeyCreatedAt`, `LastWebhookAt`. Chỉ mục lọc UNIQUE trên `WebhookKeyHash`; CHECK đủ cả ba cột khóa hoặc không có cột nào.
- `pay.BankWebhookEvent` – mỗi webhook nhận được của một kết nối: `ReceivedAt`, `Status` (`ACCEPTED` / `DUPLICATE` / `REJECTED`), `ExternalId`, `TxnDate`, `Direction`, `Amount`, `Reference`, `StatementLineId` (FK dòng sao kê tạo ra / đã có; NULL khi bị từ chối – CHECK), `Matched`, `Message` (lý do từ chối), `RemoteIp`. **Không lưu nội dung yêu cầu, không lưu khóa.** Webhook có khóa sai không ghi gì (không biết thuộc kết nối nào).
- 1 bảng mới (305 bảng nghiệp vụ, không tính `dbo`); mọi khóa ngoại có chỉ mục. Migration không bật gì: webhook chỉ hoạt động sau khi người dùng tạo khóa cho một kết nối SePay.

Rollback: `database/rollback/V052__sepay_webhook.down.sql` – **từ chối chạy** (RAISERROR, không đổi gì) khi còn sao kê định dạng `WEBHOOK` (bản ứng dụng trước V052 không hiển thị được; sao kê là chứng từ – không tự xóa): quyết định theo kế hoạch được duyệt hoặc khôi phục bản sao lưu trước V052. Khi chạy được: xóa bảng lịch sử webhook, các cột khóa webhook, cột `ExternalId` và giá trị `WEBHOOK`. **Mất**: khóa webhook (phải tạo khóa mới và dán lại vào SePay sau khi chạy lại V052), lịch sử webhook, mã giao dịch SePay của các dòng (dòng vẫn giữ; lần lấy sau dựa vào số tham chiếu ngân hàng để bỏ trùng). Chạy lại script nhiều lần không lỗi. Sao lưu trước, chạy bằng tài khoản migration, xóa dòng V052 trong `dbo.SchemaVersion`, quay lại bản ứng dụng trước V052. Đã thử trên bản sao cơ sở dữ liệu: từ chối khi có 3 sao kê webhook (bảng không đổi); sau khi đổi nhãn trên bản sao: 305 bảng → xuống 304 → lên 305 → chạy lại lên, xuống lại, chạy lại xuống, lên lại – không lỗi.

### Webhook SePay ký HMAC-SHA256 (V082)
- `pay.BankConnection` thêm `WebhookAuth` (nvarchar(10): `APIKEY` / `HMAC`; NULL khi chưa có khóa) và `WebhookSecretEncrypted` (nvarchar(max), Secret Key HMAC **mã hóa** bằng bộ bảo vệ bí mật của ứng dụng – HMAC cần chính khóa để tính lại chữ ký nên không thể chỉ lưu băm; không bao giờ trả về sau lần tạo, không ghi log). Với HMAC, `WebhookKeyHash` là SHA-256 của mã ngẫu nhiên trong URL riêng của kết nối (dùng để tìm kết nối, không phải thông tin xác thực).
- CHECK `CK_pay_BankConnection_WebhookAuth`: không có khóa → cả ba cột NULL; `APIKEY` → có `WebhookKeyHash`, không có secret; `HMAC` → có cả hai. Khóa V052 đang có được gán `APIKEY`.
- Không thêm bảng.

Rollback: `database/rollback/V082__sepay_webhook_hmac.down.sql` – **từ chối** (THROW 50082) khi còn kết nối dùng HMAC (chuyển sang API Key hoặc thu hồi trước); khi chạy được xóa CHECK và hai cột; sau đó `DELETE dbo.SchemaVersion WHERE Version = 82`.

### Khấu hao theo kỳ, thanh lý gắn phiếu thu / chi, xử lý chênh lệch kiểm kê tài sản (V051)
- `eqp.DepreciationRun` – một lần trích khấu hao của công ty cho một kỳ kế toán: `FiscalPeriodId`, `PostToProjects` (có phân bổ vào chi phí dự án), `AssetCount`, `TotalAmount`, `ProjectAmount` (CHECK ≥ 0, phần dự án ≤ tổng), `Status` `POSTED` / `CANCELLED` (CHECK có lý do + giờ hủy), `Note`, người / giờ tạo – hủy, `RowVersion`. Chỉ mục duy nhất có lọc (`CompanyId`, `FiscalPeriodId`) WHERE `POSTED`: mỗi kỳ chỉ một lần trích còn hiệu lực.
- `eqp.Depreciation` (bảng cũ, chưa dùng) thêm `RunId` (FK lần trích): mỗi dòng là khấu hao một tài sản trong lần trích (`Amount`, lũy kế). Chỉ mục duy nhất cũ (`EquipmentId`, `FiscalPeriodId`) thay bằng hai chỉ mục lọc: dòng cũ không có lần trích (`RunId IS NULL`) và (`RunId`, `EquipmentId`).
- `eqp.DepreciationAllocation` – phần khấu hao của tài sản chia cho dự án theo số ngày điều động trong kỳ: `DepreciationId`, `ProjectId`, `Days`, `Amount` (CHECK > 0; UNIQUE theo dòng + dự án). Mỗi dòng là một bút toán chi phí phát sinh (`fin.ProjectLedger`, nguồn `EQUIPMENT_DEPRECIATION`, `SourceId` = lần trích, `SourceLineId` = dòng phân bổ).
- `pay.CashVoucher` thêm `EquipmentDisposalId` (FK `eqp.Disposal`): phiếu thu khác thu tiền thanh lý / phiếu chi khác trả chi phí thanh lý. CHECK chỉ cho thu `ASSET_SALE` hoặc chi `OTHER_OUT`.
- `eqp.AssetCountLine` thêm `ResolvedAction` (`TRANSFER` / `CONDITION` / `DISPOSE` / `NO_ACTION`), `ResolutionNote`, `ResolvedAt`, `ResolvedBy` (FK `core.AppUser`); CHECK: đã xử lý thì phải có giờ xử lý và kết quả kiểm kê.
- 2 bảng mới (304 bảng nghiệp vụ, không tính `dbo`); mọi khóa ngoại có chỉ mục.

Rollback: `database/rollback/V051__depreciation_disposal_cash_count_resolution.down.sql` – **từ chối chạy** (RAISERROR, không đổi gì) khi còn lần trích khấu hao `POSTED` (bút toán dự án của nó sẽ mất nguồn): hủy các lần trích trong ứng dụng trước (bút toán được đảo) hoặc khôi phục bản sao lưu trước V051. Khi chạy được (một giao dịch): xóa hai bảng mới, các dòng khấu hao gắn lần trích, cột `RunId` (khôi phục chỉ mục duy nhất cũ), cột liên kết phiếu thu / chi – thanh lý và các cột xử lý chênh lệch. **Mất**: lịch sử các lần trích (đã hủy), liên kết phiếu ↔ biên bản thanh lý (phiếu vẫn còn), cách đã xử lý từng chênh lệch (thay đổi tài sản đã làm vẫn giữ). Chạy lại script nhiều lần không lỗi. Sao lưu trước, chạy bằng tài khoản migration, xóa dòng V051 trong `dbo.SchemaVersion`, quay lại bản ứng dụng trước V051. Đã thử trên bản sao cơ sở dữ liệu: từ chối khi có lần trích `POSTED` (bảng không đổi); sau khi hủy: 304 bảng → xuống 302 → lên 304 → xuống lại, chạy lại script xuống, lên lại – không lỗi.

### Tài sản: vị trí kho, hợp đồng mua / thuê, thanh lý, kiểm kê (V047)
- `eqp.Equipment` thêm `CurrentWarehouseId` (FK `inv.Warehouse`, kho đang giữ tài sản; NULL khi đang điều động tới dự án, đã thanh lý hoặc chưa nhập kho) và `ContractId` (FK `ctr.Contract`: hợp đồng nhà cung cấp đã mua với tài sản sở hữu, hợp đồng thuê thiết bị cùng bên cho thuê với tài sản thuê). Chỉ mục lọc trên hai cột.
- `eqp.Transfer` – mỗi lần tài sản vào / chuyển kho: `TransferType` (`RECEIVE` nhập kho, `TRANSFER` kho → kho, `RETURN` thu hồi từ dự án về kho), `FromWarehouseId`, `ToWarehouseId`, `FromProjectId`, `TransferDate`, `Note`, người / giờ tạo. CHECK kho đi ≠ kho đến.
- `eqp.Disposal` – biên bản thanh lý (mẫu 02-TSCĐ), tối đa một biên bản mỗi tài sản (UNIQUE `EquipmentId`), số `TLTS-yyyy-#####` duy nhất theo công ty: `DisposalDate`, `Method` (`SALE` / `SCRAP` / `TRANSFER` / `LOSS` / `RETURN_OWNER`), `BuyerPartnerId`, `Proceeds` (giá trị thu hồi), `DisposalCost`, ảnh chụp `OriginalCost` / `AccumulatedDepreciation` / `BookValue` tại ngày thanh lý, cột tính `GainLoss` = thu hồi − chi phí − giá trị còn lại (PERSISTED), `Reason`, `Members`. CHECK các số tiền ≥ 0.
- `eqp.AssetCount` – biên bản kiểm kê (mẫu 05-TSCĐ), số `KKTS-yyyy-#####`: `CountDate`, phạm vi `WarehouseId` **hoặc** `ProjectId` (không cả hai; cả hai NULL = toàn công ty), `Members`, `Note`, `Conclusion`, `Status` `DRAFT` / `COMPLETED` / `CANCELLED` (CHECK có ngày hoàn thành / lý do hủy), `RowVersion`.
- `eqp.AssetCountLine` – danh sách tài sản chốt lúc lập biên bản (UNIQUE `CountId, EquipmentId`): nơi / tình trạng theo sổ (`ExpectedWarehouseId`, `ExpectedProjectId`, `ExpectedCondition`), kết quả `Result` `FOUND` / `MISSING` / `ELSEWHERE`, `ActualCondition`, `Note`, `CheckedAt`, `CheckedBy`.
- Mọi khóa ngoại đều có chỉ mục. Khấu hao không lưu: tính đường thẳng theo tháng tròn khi đọc ((nguyên giá − giá trị thu hồi ước tính) × số tháng / thời gian sử dụng, tối đa bằng nguyên giá − giá trị thu hồi ước tính); chỉ chốt vào `eqp.Disposal` khi thanh lý.

Rollback: `database/rollback/V047__asset_location_disposal_count.down.sql` – xóa 4 bảng, chỉ mục, khóa ngoại và 2 cột. Tài sản, trạng thái (đã thanh lý vẫn là DISPOSED), điều động, nhật ký máy, bảo dưỡng, chi phí vận hành giữ nguyên; mất kho hiện tại và lịch sử chuyển kho, liên kết hợp đồng, chi tiết thanh lý (hình thức, bên mua, giá trị thu hồi, giá trị còn lại) và biên bản kiểm kê. Sao lưu trước, chạy bằng tài khoản migration, xóa dòng V047 trong `dbo.SchemaVersion`, quay lại bản ứng dụng trước V047. Đã thử xuống – lên – chạy lại trên bản sao cơ sở dữ liệu (số tài sản và số tài sản đã thanh lý không đổi; chạy lại không lỗi).

### Biên bản thanh lý hợp đồng, lịch sử kết quả đấu thầu (V046)
- `ctr.Liquidation` thêm 6 cột cho phép NULL: `LiquidationNo` (BBTL-, duy nhất theo tenant – chỉ mục lọc `UX_ctr_Liquidation_No`, cấp ở lần lưu đầu tiên hoặc khi quyết toán được duyệt), `Place` (địa điểm ký), `OwnerRepName` / `OwnerRepTitle` (đại diện công ty), `PartnerRepName` / `PartnerRepTitle` (đại diện đối tác). Số liệu biên bản vẫn lấy từ `acp.FinalSettlement`.
- `tnd.TenderStatusHistory` – mỗi lần gói thầu đổi trạng thái: `TenderPackageId`, `FromStatus` (NULL ở dòng tạo gói), `ToStatus` (CHECK theo 7 trạng thái), `ResultDate`, `BidPrice`, `Note`, `IsBackfill`, `CreatedAt`, `CreatedBy`. Ghi trong cùng câu lệnh với việc đổi trạng thái (tạo gói, trình giá, duyệt giá, nộp thầu, mở thầu, kết quả, hủy). Gói có từ trước V046 được ghi lại 1 dòng *tạo gói* và 1 dòng trạng thái hiện tại (`IsBackfill = 1`).
- 1 bảng mới (294 bảng); mọi khóa ngoại có chỉ mục.

Rollback: `database/rollback/V046__liquidation_tender_history.down.sql` – xóa bảng lịch sử, chỉ mục và 6 cột. Gói thầu, đối thủ, quyết toán, thanh lý (giá trị, trạng thái) giữ nguyên; chỉ mất số biên bản, địa điểm, người đại diện và diễn biến trạng thái (nâng lại V046 chỉ ghi lại được dòng tạo gói và trạng thái hiện tại). Sao lưu trước, chạy bằng tài khoản migration, xóa dòng V046 trong `dbo.SchemaVersion`, quay lại bản ứng dụng trước V046. Đã thử xuống – lên – chạy lại trên bản sao cơ sở dữ liệu (số gói thầu và số thanh lý không đổi; chạy lại không nhân đôi dòng).

### Phân bổ phiếu chi khác cho dự án, kiểm kê quỹ (V044)
- `pay.CashVoucherAllocation` – phần của một phiếu chi khác (phí ngân hàng, trả nợ vay / lãi vay, thuế / phí, lương, chi khác) tính vào dự án: `VoucherId`, `ProjectId`, `CostCodeId` (tùy chọn), `Amount > 0`, `Note`. Tổng ≤ số tiền phiếu (kiểm tra ở ứng dụng); một (dự án, mã chi phí) một dòng. Mỗi dòng ghi sổ cái dự án `fin.ProjectLedger` giai đoạn INCURRED + SETTLED với `SourceType = CASH_VOUCHER`; phân bổ lại / hủy phiếu thì đảo bút toán cũ (sổ cái chỉ thêm, không sửa).
- `pay.CashCount` – biên bản kiểm kê quỹ (mẫu 08a-TT): `CountNo` (KKQ-, duy nhất theo công ty), `BankAccountId` (chỉ quỹ tiền mặt), `CountDate`, `BookBalance` (số dư sổ đến hết ngày kiểm kê, chốt lúc lập), `ActualAmount ≥ 0`, `Difference` (cột tính, lưu = thực tế − sổ), `Members`, `CashierName`, `Reason`, `Conclusion`, `SettlementVoucherId` (phiếu thu / chi khác xử lý chênh lệch; chỉ mục duy nhất có lọc – một phiếu xử lý một biên bản), `Status` RECORDED / CANCELLED, lý do hủy, `RowVersion`.
- `pay.CashCountLine` – bảng kê mệnh giá: `CountId`, `Denomination > 0`, `Quantity ≥ 0`, duy nhất (biên bản, mệnh giá).
- 3 bảng mới (292 bảng); mọi khóa ngoại có chỉ mục.

Rollback: `database/rollback/V044__cash_allocation_count.down.sql` – xóa 3 bảng. Bút toán `CASH_VOUCHER` đã ghi vào sổ cái dự án vẫn còn (sổ cái chỉ thêm); nếu cần bỏ chi phí khỏi dự án thì trước khi rollback *Sửa phân bổ* → bỏ hết dòng trong ứng dụng (đảo bút toán). Phiếu thu / chi đã lập để xử lý chênh lệch vẫn giữ (chỉ mất liên kết với biên bản). Sao lưu trước, chạy bằng tài khoản migration, xóa dòng V044 trong `dbo.SchemaVersion`, quay lại bản ứng dụng trước V044. Đã thử xuống – lên – chạy lại trên bản sao cơ sở dữ liệu (số phiếu thu / chi khác và số bút toán sổ cái không đổi).

### Phiếu thu / chi khác (V042)
- Bảng mới `pay.CashVoucher`: tiền vào / ra không gắn công nợ, số chứng từ riêng (`PTK-năm-số` thu, `PCK-năm-số` chi; duy nhất theo công ty, không dùng lại). Cột: Direction IN / OUT, Category (danh mục cố định trong ứng dụng: thu – INTEREST, LOAN_IN, CAPITAL, DEPOSIT_RETURN, TAX_REFUND, ASSET_SALE, OTHER_IN; chi – BANK_FEE, LOAN_REPAY, TAX, SALARY, DEPOSIT, OTHER_OUT, TRANSFER), BankAccountId, TargetAccountId (chỉ khi TRANSFER – chuyển giữa hai tài khoản / quỹ của công ty, `CK_pay_CashVoucher_Transfer`), VoucherDate, Amount > 0, PartnerId (tùy chọn), PersonName (người nộp / nhận in trên phiếu), Reference, Description, OriginalDocs (kèm theo chứng từ gốc), Status POSTED / CANCELLED, CancelReason / CancelledAt / CancelledBy. Chỉ mục danh sách và chỉ mục cho mọi khóa ngoại.
- `pay.BankTransaction` thêm cột `CashVoucherId` (khóa ngoại, chỉ mục có lọc): giao dịch của phiếu – một giao dịch; chuyển nội bộ hai giao dịch (OUT tài khoản chuyển, IN tài khoản nhận). Giao dịch gắn phiếu không hủy trực tiếp được (`TXN_LINKED`), chỉ hủy qua phiếu.
- Không ghi sổ cái dự án: chi phí dự án vẫn đi qua phiếu yêu cầu thanh toán chi phí / công nợ phải trả.

Rollback: `database/rollback/V042__cash_voucher.down.sql` – bỏ cột `CashVoucherId` và bảng `pay.CashVoucher`; các giao dịch của phiếu giữ nguyên (trở thành giao dịch ghi tay như trước V042, số dư không đổi). Xuất `pay.CashVoucher` trước nếu cần giữ số phiếu. Sao lưu trước, chạy bằng tài khoản migration, xóa dòng V042 trong `dbo.SchemaVersion`, quay lại bản ứng dụng trước V042. Đã thử lên – xuống – lên – chạy lại trên bản sao cơ sở dữ liệu.

### Đối chiếu sao kê ngân hàng (V041)
- Bảng mới `pay.BankStatement`: một tệp sao kê đã nhập của một tài khoản (CompanyId, BankAccountId, FileName, FromDate ≤ ToDate, LineCount, SkippedDuplicates – số giao dịch trùng sao kê trước không nhập lại, Note, ImportedAt / ImportedBy). Chỉ mục danh sách và chỉ mục cho mọi khóa ngoại.
- Bảng mới `pay.BankStatementLine` (StatementId, BankAccountId, RowNo – dòng trong tệp, TxnDate, Direction IN / OUT, Amount > 0, Reference, Description, CounterpartyName, CounterpartyAccount, Status `UNMATCHED` / `MATCHED` / `IGNORED`, BankTransactionId, MatchMethod `REF` / `DATE_AMT` / `MANUAL` / `CREATED`, IgnoreReason, ResolvedAt / ResolvedBy). `CK_pay_BankStatementLine_Status` buộc trạng thái khớp các cột (đã ghép thì có giao dịch, bỏ qua thì có lý do). Một giao dịch chỉ ghép với một dòng (`UX_pay_BankStatementLine_BankTransactionId`, duy nhất có lọc). Chỉ mục (BankAccountId, TxnDate, Amount) cho kiểm tra trùng khi nhập.
- Dùng cột có sẵn `pay.BankTransaction.IsReconciled` (trước đây luôn 0): bật khi ghép, tắt khi bỏ ghép / hủy giao dịch. Giao dịch ghi từ dòng sao kê có `Source = STATEMENT_IMPORT` (giá trị đã có trong ràng buộc).
- Nhập sao kê không tạo tiền: số dư chỉ thay đổi qua phiếu thu, lệnh chi, giao dịch ghi nhận.

Rollback: `database/rollback/V041__bank_statement.down.sql` – tắt `IsReconciled` của các giao dịch đã ghép, xóa 2 bảng mới. Giao dịch, phiếu thu đã ghi từ dòng sao kê giữ nguyên. Sao lưu trước, chạy bằng tài khoản migration, rồi xóa dòng V041 trong `dbo.SchemaVersion`; quay lại bản ứng dụng trước V041 cùng lúc. Đã thử lên – xuống – lên – chạy lại trên bản sao cơ sở dữ liệu.

### Phiếu thu đợt 2 – tiền chưa phân bổ, hoàn trả, quỹ tiền mặt (V040)
- `pay.ReceiptVoucher.PartnerId` cho phép NULL: tiền về chưa xác định người chuyển. Chỉ mục danh sách, chỉ mục và khóa ngoại PartnerId được gỡ rồi tạo lại quanh lệnh ALTER.
- `pay.ReceiptAllocation` thêm `AllocatedAt` + `AllocatedBy` (NULL, → `core.AppUser`, chỉ mục có lọc): dòng phân bổ sau khi lập phiếu (NULL = phân bổ ngay lúc lập).
- Bảng mới `pay.ReceiptRefund` (VoucherId → phiếu, RefundDate, Amount > 0, BankTransactionId → `pay.BankTransaction` duy nhất, Reference, Description, CreatedAt, CreatedBy): hoàn trả tiền thừa; mỗi lần hoàn trả là một giao dịch OUT.
- `pay.BankAccount.AccountType` `nvarchar(10) NOT NULL DEFAULT 'BANK'`, `CK` ∈ {`BANK`, `CASH`}: quỹ tiền mặt dùng chung sổ giao dịch / số dư với tài khoản ngân hàng. Dữ liệu hiện có nhận `BANK`.
- Số chưa phân bổ của phiếu = tiền về − tổng phân bổ − tổng hoàn trả (chỉ tính phiếu `POSTED`), tính khi đọc, không lưu.

Rollback: `database/rollback/V040__receipt_unallocated_cash.down.sql` – nếu còn phiếu chưa có khách hàng thì dừng (`THROW 50040`), không xóa gì (gán khách hàng hoặc hủy các phiếu đó trước). Ngược lại xóa `AccountType`, bảng `pay.ReceiptRefund`, hai cột phân bổ, khôi phục `PartnerId NOT NULL` cùng khóa ngoại / chỉ mục. Giao dịch hoàn trả vẫn còn trong sổ ngân hàng (thành giao dịch thủ công); quỹ tiền mặt trở thành tài khoản thường. Sao lưu trước, chạy bằng tài khoản migration, rồi xóa dòng V040 trong `dbo.SchemaVersion`; quay lại bản ứng dụng trước V040 cùng lúc. Đã thử lên – xuống – lên trên bản sao cơ sở dữ liệu.

### Phiếu thu (V039)
- Bảng mới `pay.ReceiptVoucher`: một khoản tiền khách hàng / chủ đầu tư chuyển về theo sao kê (CompanyId, VoucherNo `PT-YYYY-nnnnn` duy nhất theo công ty, PartnerId, BankAccountId, ReceiptDate, Amount > 0, BankReference bắt buộc, Description, Status `POSTED` / `CANCELLED`, CancelReason + CancelledAt + CancelledBy bắt buộc khi hủy – `CK_pay_ReceiptVoucher_Cancel`). Chỉ mục danh sách (TenantId, CompanyId, ReceiptDate) và chỉ mục cho mọi khóa ngoại.
- Bảng mới `pay.ReceiptAllocation` (VoucherId → phiếu, ReceivableId → `fin.Receivable`, Amount > 0): phân bổ cho từng công nợ, có thể ở nhiều dự án; duy nhất (VoucherId, ReceivableId).
- `pay.BankTransaction` thêm `ReceiptVoucherId` (NULL, → phiếu, duy nhất có lọc): giao dịch IN của phiếu. `CK_pay_BankTransaction_OneSource`: một giao dịch không vừa trỏ công nợ (cách ghi cũ) vừa trỏ phiếu thu.
- Không sửa dữ liệu hiện có: các khoản thu trước V039 giữ `BankTransaction.ReceivableId`; báo cáo, dòng tiền, so sánh chuẩn đọc cả hai cách qua truy vấn dùng chung `ReceiptSql.Flows`.

Rollback: `database/rollback/V039__receipt_voucher.down.sql` – gỡ ràng buộc / khóa ngoại, gán lại `BankTransaction.ReceivableId` cho phiếu chỉ có một dòng phân bổ (giữ liên kết), xóa cột `ReceiptVoucherId` và 2 bảng mới. Phiếu nhiều dòng sẽ mất chi tiết phân bổ (giao dịch ngân hàng, số đã thu của công nợ và bút toán giữ nguyên) – xuất danh sách phiếu thu trước khi rollback. Sao lưu trước, chạy bằng tài khoản migration, rồi xóa dòng V039 trong `dbo.SchemaVersion`; cần quay lại bản ứng dụng trước V039 cùng lúc.

### Hóa đơn bán ra (V038)
- `fin.ArInvoice` (bảng có sẵn, trước đây chưa dùng) thêm cột (đều NULL): `Description`, `CancelReason`, `PostedAt`, `PostedBy` (→ `core.[User]`, chỉ mục có lọc).
- Ràng buộc: tiền hàng > 0, 0 ≤ VAT ≤ tiền hàng (`CK_fin_ArInvoice_Amounts`); có hồ sơ thanh toán thì phải có hợp đồng (`CK_fin_ArInvoice_ClaimNeedsContract`); hạn thanh toán ≥ ngày hóa đơn (`CK_fin_ArInvoice_DueDate`). Chỉ mục danh sách `IX_fin_ArInvoice_List` (TenantId, CompanyId, InvoiceDate).
- `fin.Receivable`: `CK_fin_Receivable_ArInvoice` – công nợ loại `AR_INVOICE` phải trỏ `ArInvoiceId`.
- Hóa đơn theo hợp đồng chủ đầu tư **không** sinh công nợ (công nợ đã có từ hồ sơ thanh toán); hóa đơn bán hàng / dịch vụ khác sinh một công nợ `AR_INVOICE` khi ghi sổ. Không sửa dữ liệu hiện có.

Rollback: `database/rollback/V038__ar_invoice.down.sql` (xóa ràng buộc, chỉ mục, khóa ngoại và 4 cột mới). Sao lưu trước, chạy bằng tài khoản migration, rồi xóa dòng V038 trong `dbo.SchemaVersion`. Hóa đơn và công nợ đã sinh giữ nguyên.

### Sổ chứng thư bảo lãnh (V037)
- `ctr.Guarantee` thêm cột (đều NULL): `StatusDate`, `StatusNote` (ngày và lý do giải tỏa / yêu cầu thanh toán / đánh dấu hết hạn), `LastReminderStage` (`D30` / `D7` / `EXPIRED` – mỗi mốc nhắc một lần, gia hạn thì xóa), `RemindedOn`; chỉ mục `IX_ctr_Guarantee_Register` (TenantId, Status, ExpiryDate).
- Bảng mới `ctr.GuaranteeExtension` (GuaranteeId → `ctr.Guarantee`, AmendmentNo, AmendmentDate, OldExpiryDate → NewExpiryDate (không lùi), OldAmount → NewAmount (> 0), Note, CreatedBy): lịch sử sửa đổi theo văn bản ngân hàng, có ít nhất một thay đổi, không sửa / xóa.
- Bảo lãnh của hợp đồng doanh thu là bảo lãnh công ty phát hành; của hợp đồng chi phí là bảo lãnh nhận từ đối tác (suy từ `ctr.Contract.Direction`, không thêm cột). Không sửa dữ liệu hiện có.

Rollback: `database/rollback/V037__guarantee_register.down.sql` (xóa bảng lịch sử, chỉ mục, ràng buộc và 4 cột mới). Ngày hết hạn / giá trị / trạng thái hiện tại giữ nguyên. Sao lưu trước, chạy bằng tài khoản migration, rồi xóa dòng V037 trong `dbo.SchemaVersion`.

### Phiếu yêu cầu thanh toán chi phí (V036)
- Bảng mới `fin.ExpenseRequest` (CompanyId, RequestNo duy nhất theo tenant, ProjectId NULL = chi phí chung của công ty, PartnerId = đơn vị nhận tiền, Category `ELECTRICITY` / `WATER` / `TELECOM` / `RENT` / `FUEL` / `TRANSPORT` / `OFFICE` / `REPAIR` / `FEE` / `OTHER`, CostCodeId NULL → `est.CostCode`, RequestDate, ExpenseDate, PeriodFrom/To (kỳ sử dụng, Từ ≤ Đến), DueDate, InvoiceSeries / InvoiceNo / InvoiceDate (ký hiệu và ngày chỉ có khi có số), Description, SubtotalAmount > 0, 0 ≤ VatAmount ≤ Subtotal, TotalAmount tính sẵn, Status `DRAFT` / `PENDING_APPROVAL` / `APPROVED` / `REJECTED` / `CANCELLED`, WorkflowInstanceId, PayableId (bắt buộc khi `APPROVED`), ApprovedAt, CancelReason, cột kiểm toán, RowVersion).
- `fin.Payable` thêm cột `ExpenseRequestId` (FK, chỉ mục duy nhất có lọc) – mỗi phiếu tối đa một khoản phải trả loại `EXPENSE`.
- Chỉ mục theo công ty, dự án, (PartnerId, InvoiceNo), mã chi phí, quy trình, công nợ. Không sửa dữ liệu hiện có.

Rollback: `database/rollback/V036__expense_request.down.sql` (xóa chỉ mục, khóa ngoại, cột `ExpenseRequestId` trên `fin.Payable`, rồi xóa bảng). Khoản phải trả và bút toán đã sinh giữ nguyên (chỉ mất liên kết về phiếu). Sao lưu trước, chạy bằng tài khoản migration, rồi xóa dòng V036 trong `dbo.SchemaVersion`.

### `core.NotificationTemplate` <sub>ten</sub>
Mẫu thông báo Email/SMS/In-app

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| TemplateCode | nvarchar(50) |  |  |  |
| Channel | nvarchar(30) |  |  | EMAIL · SMS · INAPP |
| Subject | nvarchar(255) | ✓ |  |  |
| Body | nvarchar(max) |  |  |  |

**Unique:** (TenantId, TemplateCode, Channel)

### `core.OutboxMessage` <sub>log</sub>
Hàng đợi gửi Email/SMS (background job, retry)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| Channel | nvarchar(30) |  |  | EMAIL · SMS |
| Recipient | nvarchar(255) |  |  |  |
| Subject | nvarchar(255) | ✓ |  |  |
| Body | nvarchar(max) |  |  |  |
| Status | nvarchar(30) |  | 'PENDING' | PENDING · SENT · FAILED |
| Attempts | int |  | 0 |  |
| NextAttemptAt | datetime2(3) | ✓ |  |  |
| SentAt | datetime2(3) | ✓ |  |  |
| LastError | nvarchar(2000) | ✓ |  |  |

### `core.IntegrationEndpoint` <sub>ten</sub>
Cấu hình tích hợp (HrOnline, kế toán, ngân hàng, email, SMS, AI)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| EndpointCode | nvarchar(50) |  |  |  |
| EndpointName | nvarchar(255) |  |  |  |
| SystemType | nvarchar(30) |  |  | HRONLINE · ACCOUNTING · BANK · EMAIL · SMS · AI · OTHER |
| BaseUrl | nvarchar(500) | ✓ |  |  |
| AuthType | nvarchar(30) |  | 'NONE' | NONE · API_KEY · OAUTH2 · BASIC |
| SecretEncrypted | nvarchar(2000) | ✓ |  |  |
| IsActive | bit |  | 1 |  |

**Unique:** (TenantId, EndpointCode)

### `core.ApiClient` <sub>ten</sub>
Ứng dụng ngoài gọi API CONBASE (client credentials)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ClientId | nvarchar(100) |  |  |  |
| ClientName | nvarchar(255) |  |  |  |
| ClientSecretHash | nvarchar(500) |  |  |  |
| Scopes | nvarchar(2000) | ✓ |  |  |
| IsActive | bit |  | 1 |  |

**Unique:** (ClientId)

## M17 – Workflow & Phê duyệt (`wf`, giai đoạn 1)

### `wf.WorkflowDefinition` <sub>ten</sub>
Định nghĩa quy trình theo loại chứng từ, công ty, chi nhánh, dự án, khoảng giá trị

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| WorkflowCode | nvarchar(50) |  |  |  |
| WorkflowName | nvarchar(255) |  |  |  |
| DocumentType | nvarchar(50) |  |  |  |
| CompanyId | bigint | ✓ |  | → `core.Company` |
| BranchId | bigint | ✓ |  | → `core.Branch` |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| MinAmount | decimal(19,4) | ✓ |  |  |
| MaxAmount | decimal(19,4) | ✓ |  |  |
| Priority | int |  | 0 |  |
| VersionNo | int |  | 1 |  |
| IsActive | bit |  | 1 |  |

**Unique:** (TenantId, WorkflowCode, VersionNo)

### `wf.WorkflowStep` <sub>line</sub>
Bước phê duyệt (tuần tự theo StepNo; song song trong một bước với mode ALL/ANY)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| DefinitionId | bigint |  |  | → `wf.WorkflowDefinition` |
| StepNo | int |  |  |  |
| StepName | nvarchar(255) |  |  |  |
| ApprovalMode | nvarchar(30) |  | 'ANY' | ANY · ALL |
| ApproverType | nvarchar(30) |  |  | ROLE · USER · PROJECT_MANAGER · DEPARTMENT_HEAD · REQUESTER_MANAGER · PARENT_DEPARTMENT_HEAD (V081) |
| ApproverRoleId | bigint | ✓ |  | → `core.Role` |
| ApproverUserId | bigint | ✓ |  | → `core.AppUser` |
| MinAmount | decimal(19,4) | ✓ |  |  |
| SlaHours | int | ✓ |  |  |
| AllowDelegate | bit |  | 1 |  |
| SkipIfApproved | bit |  | 0 | V081: tự duyệt bước khi người duyệt đã duyệt ở bước trước (`AUTO_APPROVE`) |
| EscalateToRoleId | bigint | ✓ |  | → `core.Role` |

**Unique:** (DefinitionId, StepNo)

**Check:** `ApproverType <> 'ROLE' OR ApproverRoleId IS NOT NULL`; `ApproverType <> 'USER' OR ApproverUserId IS NOT NULL`

### `wf.WorkflowInstance` <sub>biz</sub>
Một lần trình duyệt của một chứng từ

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| DefinitionId | bigint |  |  | → `wf.WorkflowDefinition` |
| DocumentType | nvarchar(50) |  |  |  |
| DocumentId | bigint |  |  |  |
| DocumentNo | nvarchar(50) | ✓ |  |  |
| Title | nvarchar(255) | ✓ |  |  |
| Amount | decimal(19,4) | ✓ |  |  |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| CurrentStepNo | int |  |  |  |
| SubmittedBy | bigint |  |  | → `core.AppUser` |
| SubmittedAt | datetime2(3) |  |  |  |
| CompletedAt | datetime2(3) | ✓ |  |  |
| Status | nvarchar(30) |  | 'PENDING' | PENDING · APPROVED · REJECTED · RETURNED · CANCELLED |

**Unique:** (TenantId, DocumentType, DocumentId) WHERE IsDeleted = 0 AND Status = 'PENDING'

### `wf.WorkflowTask` <sub>line</sub>
Nhiệm vụ phê duyệt của từng người

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| InstanceId | bigint |  |  | → `wf.WorkflowInstance` |
| StepId | bigint |  |  | → `wf.WorkflowStep` |
| StepNo | int |  |  |  |
| AssigneeUserId | bigint |  |  | → `core.AppUser` |
| DelegatedFromUserId | bigint | ✓ |  | → `core.AppUser` |
| DueAt | datetime2(3) | ✓ |  |  |
| ActedAt | datetime2(3) | ✓ |  |  |
| Comment | nvarchar(2000) | ✓ |  |  |
| ReminderCount | int |  | 0 |  |
| Status | nvarchar(30) |  | 'PENDING' | PENDING · APPROVED · REJECTED · RETURNED · SKIPPED · CANCELLED |

### `wf.WorkflowHistory` <sub>log</sub>
Lịch sử phê duyệt bất biến

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| InstanceId | bigint |  |  | → `wf.WorkflowInstance` |
| TaskId | bigint | ✓ |  | → `wf.WorkflowTask` |
| Action | nvarchar(30) |  |  | SUBMIT · APPROVE · REJECT · RETURN · DELEGATE · ESCALATE · CANCEL · COMMENT · REMIND |
| ActorUserId | bigint | ✓ |  | → `core.AppUser` |
| Comment | nvarchar(2000) | ✓ |  |  |

### `wf.ApprovalDelegation` <sub>ten</sub>
Ủy quyền phê duyệt theo thời gian

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| FromUserId | bigint |  |  | → `core.AppUser` |
| ToUserId | bigint |  |  | → `core.AppUser` |
| DocumentType | nvarchar(50) | ✓ |  |  |
| StartDate | date |  |  |  |
| EndDate | date |  |  |  |
| IsActive | bit |  | 1 |  |

**Check:** `EndDate >= StartDate`; `FromUserId <> ToUserId`

## M16 – Quản lý tài liệu (`doc`, giai đoạn 1)

### `doc.Folder` <sub>biz</sub>
Thư mục tài liệu

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| ParentFolderId | bigint | ✓ |  | → `doc.Folder` |
| FolderName | nvarchar(255) |  |  |  |
| ProjectId | bigint | ✓ |  | → `prj.Project` |

### `doc.Document` <sub>biz</sub>
Tài liệu (có phiên bản)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| DocumentNo | nvarchar(50) |  |  |  |
| Title | nvarchar(255) |  |  |  |
| Category | nvarchar(30) |  |  | PROJECT · CONTRACT · LEGAL · DESIGN · TECHNICAL · ACCEPTANCE · PAYMENT · ASBUILT · SUPPLIER · SUBCONTRACTOR · TENDER · PHOTO · OTHER |
| FolderId | bigint | ✓ |  | → `doc.Folder` |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| PartnerId | bigint | ✓ |  | → `core.Partner` |
| CurrentVersionNo | int |  | 1 |  |
| Confidentiality | nvarchar(30) |  | 'INTERNAL' | PUBLIC · INTERNAL · CONFIDENTIAL · RESTRICTED |
| Tags | nvarchar(500) | ✓ |  |  |
| Description | nvarchar(2000) | ✓ |  |  |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · ARCHIVED |

**Unique:** (CompanyId, DocumentNo)

### `doc.DocumentVersion` <sub>log</sub>
Phiên bản tệp (bất biến; lưu trữ theo StorageKey)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| DocumentId | bigint |  |  | → `doc.Document` |
| VersionNo | int |  |  |  |
| FileName | nvarchar(255) |  |  |  |
| ContentType | nvarchar(100) |  |  |  |
| FileSize | bigint |  |  |  |
| StorageKey | nvarchar(500) |  |  |  |
| Sha256 | nvarchar(64) |  |  |  |
| ChangeNote | nvarchar(500) | ✓ |  |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |

**Unique:** (DocumentId, VersionNo)

**Check:** `FileSize >= 0`

### `doc.DocumentLink` <sub>log</sub>
Liên kết tài liệu với chứng từ nghiệp vụ (EntityName thuộc whitelist)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| DocumentId | bigint |  |  | → `doc.Document` |
| EntityName | nvarchar(100) |  |  |  |
| EntityId | bigint |  |  |  |
| Purpose | nvarchar(50) | ✓ |  |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |

**Unique:** (DocumentId, EntityName, EntityId)

### `doc.DocumentAccess` <sub>line</sub>
Phân quyền truy cập tài liệu (bổ sung cho quyền theo dự án)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| DocumentId | bigint |  |  | → `doc.Document` |
| UserId | bigint | ✓ |  | → `core.AppUser` |
| RoleId | bigint | ✓ |  | → `core.Role` |
| AccessLevel | nvarchar(30) |  |  | VIEW · EDIT · MANAGE |

**Check:** `UserId IS NOT NULL OR RoleId IS NOT NULL`

## M02 – CRM & Cơ hội kinh doanh (`crm`, giai đoạn 2)

### `crm.Opportunity` <sub>biz</sub>
Cơ hội dự án / cơ hội đấu thầu

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| OpportunityCode | nvarchar(50) |  |  |  |
| OpportunityName | nvarchar(255) |  |  |  |
| CustomerPartnerId | bigint |  |  | → `core.Partner` |
| InvestorPartnerId | bigint | ✓ |  | → `core.Partner` |
| ContactId | bigint | ✓ |  | → `core.PartnerContact` |
| SourceId | bigint | ✓ |  | → `core.LookupValue` |
| ProjectTypeId | bigint | ✓ |  | → `core.LookupValue` |
| Location | nvarchar(255) | ✓ |  |  |
| EstimatedValue | decimal(19,4) |  | 0 |  |
| WinProbability | decimal(9,4) |  | 0 |  |
| ExpectedAwardDate | date | ✓ |  |  |
| OwnerUserId | bigint |  |  | → `core.AppUser` |
| Stage | nvarchar(30) |  | 'LEAD' | LEAD · QUALIFIED · PROPOSAL · TENDERING · NEGOTIATION · WON · LOST · CANCELLED |
| LostReason | nvarchar(1000) | ✓ |  |  |
| ConvertedProjectId | bigint | ✓ |  | → `prj.Project` |
| Description | nvarchar(max) | ✓ |  |  |
| ExpectedRevenue | computed | | | `CAST(EstimatedValue * WinProbability / 100 AS decimal(19,4)) PERSISTED` |

**Unique:** (CompanyId, OpportunityCode)

**Check:** `WinProbability BETWEEN 0 AND 100`; `EstimatedValue >= 0`

### `crm.Activity` <sub>biz</sub>
Hoạt động bán hàng, lịch hẹn, lịch sử giao dịch

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| ActivityType | nvarchar(30) |  |  | CALL · MEETING · EMAIL · VISIT · TASK · NOTE |
| Subject | nvarchar(255) |  |  |  |
| Description | nvarchar(max) | ✓ |  |  |
| PartnerId | bigint | ✓ |  | → `core.Partner` |
| ContactId | bigint | ✓ |  | → `core.PartnerContact` |
| OpportunityId | bigint | ✓ |  | → `crm.Opportunity` |
| ScheduledAt | datetime2(3) | ✓ |  |  |
| CompletedAt | datetime2(3) | ✓ |  |  |
| OwnerUserId | bigint |  |  | → `core.AppUser` |
| Outcome | nvarchar(1000) | ✓ |  |  |
| Status | nvarchar(30) |  | 'PLANNED' | PLANNED · DONE · CANCELLED |

### `crm.CapabilityProfile` <sub>biz</sub>
Hồ sơ năng lực công ty (dùng cho CRM & đấu thầu)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| ProfileName | nvarchar(255) |  |  |  |
| Description | nvarchar(max) | ✓ |  |  |
| ValidUntil | date | ✓ |  |  |
| DocumentId | bigint | ✓ |  | → `doc.Document` |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · EXPIRED |

## M06 – Quản lý dự án (trung tâm liên kết dữ liệu) (`prj`, giai đoạn 2)

### `prj.Project` <sub>biz</sub>
Dự án – trục liên kết của mọi module

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| ProjectCode | nvarchar(50) |  |  |  |
| ProjectName | nvarchar(255) |  |  |  |
| InvestorPartnerId | bigint |  |  | → `core.Partner` |
| MainContractorPartnerId | bigint | ✓ |  | → `core.Partner` |
| ProjectTypeId | bigint | ✓ |  | → `core.LookupValue` |
| BranchId | bigint | ✓ |  | → `core.Branch` |
| OpportunityId | bigint | ✓ |  | → `crm.Opportunity` |
| Location | nvarchar(500) | ✓ |  |  |
| ContractValue | decimal(19,4) |  | 0 |  |
| BudgetAmount | decimal(19,4) |  | 0 |  |
| CurrencyId | bigint |  |  | → `core.Currency` |
| StartDate | date | ✓ |  |  |
| PlannedEndDate | date | ✓ |  |  |
| ActualEndDate | date | ✓ |  |  |
| ProjectManagerUserId | bigint | ✓ |  | → `core.AppUser` |
| ProgressPercent | decimal(9,4) |  | 0 |  |
| Description | nvarchar(max) | ✓ |  |  |
| Status | nvarchar(30) |  | 'PLANNING' | PLANNING · ACTIVE · ON_HOLD · COMPLETED · CLOSED · CANCELLED |

**Unique:** (CompanyId, ProjectCode)

**Check:** `ProgressPercent BETWEEN 0 AND 100`; `PlannedEndDate IS NULL OR StartDate IS NULL OR PlannedEndDate >= StartDate`

### `prj.ProjectMember` <sub>line</sub>
Nhân sự dự án / Ban chỉ huy (nguồn phạm vi dữ liệu ASSIGNED_PROJECTS)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ProjectId | bigint |  |  | → `prj.Project` |
| UserId | bigint |  |  | → `core.AppUser` |
| ProjectRole | nvarchar(30) |  |  | DIRECTOR · PROJECT_MANAGER · SITE_COMMANDER · QS · ENGINEER · QA_QC · SAFETY · ACCOUNTANT · PROCUREMENT · VIEWER |
| HrOnlineEmployeeRef | nvarchar(100) | ✓ |  |  |
| FromDate | date | ✓ |  |  |
| ToDate | date | ✓ |  |  |
| IsActive | bit |  | 1 |  |

**Unique:** (ProjectId, UserId, ProjectRole)

### `prj.Phase` <sub>line</sub>
Giai đoạn dự án

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ProjectId | bigint |  |  | → `prj.Project` |
| PhaseCode | nvarchar(50) |  |  |  |
| PhaseName | nvarchar(255) |  |  |  |
| SortOrder | int |  | 0 |  |
| PlannedStart | date | ✓ |  |  |
| PlannedEnd | date | ✓ |  |  |
| ActualStart | date | ✓ |  |  |
| ActualEnd | date | ✓ |  |  |
| Status | nvarchar(30) |  | 'NOT_STARTED' | NOT_STARTED · IN_PROGRESS · DONE |

**Unique:** (ProjectId, PhaseCode)

### `prj.WbsItem` <sub>line</sub>
Cấu trúc phân chia công việc (WBS) – nền Gantt & tiến độ

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ProjectId | bigint |  |  | → `prj.Project` |
| ParentId | bigint | ✓ |  | → `prj.WbsItem` |
| PhaseId | bigint | ✓ |  | → `prj.Phase` |
| WbsCode | nvarchar(50) |  |  |  |
| WbsName | nvarchar(255) |  |  |  |
| Level | smallint |  | 1 |  |
| SortOrder | int |  | 0 |  |
| PlannedStart | date | ✓ |  |  |
| PlannedEnd | date | ✓ |  |  |
| ActualStart | date | ✓ |  |  |
| ActualEnd | date | ✓ |  |  |
| Weight | decimal(9,4) |  | 0 |  |
| ProgressPercent | decimal(9,4) |  | 0 |  |
| ResponsibleUserId | bigint | ✓ |  | → `core.AppUser` |
| IsMilestone | bit |  | 0 |  |
| NodeType | nvarchar(30) | ✓ |  | V062 – nhãn tự do |
| Status | nvarchar(20) |  | 'ACTIVE' | ACTIVE · INACTIVE (V062) |
| Description | nvarchar(1000) | ✓ |  | V062 |

**Unique:** (ProjectId, WbsCode)

**Check:** `ProgressPercent BETWEEN 0 AND 100`

### `prj.WbsDependency` <sub>line</sub>
Quan hệ phụ thuộc công việc (Gantt)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| PredecessorId | bigint |  |  | → `prj.WbsItem` |
| SuccessorId | bigint |  |  | → `prj.WbsItem` |
| DependencyType | nvarchar(30) |  | 'FS' | FS · SS · FF · SF |
| LagDays | int |  | 0 |  |

**Unique:** (PredecessorId, SuccessorId)

**Check:** `PredecessorId <> SuccessorId`

### `prj.Milestone` <sub>line</sub>
Mốc dự án (nghiệm thu, thanh toán, bàn giao)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ProjectId | bigint |  |  | → `prj.Project` |
| WbsItemId | bigint | ✓ |  | → `prj.WbsItem` |
| MilestoneName | nvarchar(255) |  |  |  |
| MilestoneType | nvarchar(30) |  |  | ACCEPTANCE · PAYMENT · HANDOVER · OTHER |
| PlannedDate | date |  |  |  |
| ActualDate | date | ✓ |  |  |
| Status | nvarchar(30) |  | 'PLANNED' | PLANNED · ACHIEVED · DELAYED · CANCELLED |

### `prj.ProjectTask` <sub>biz</sub>
Công việc giao cho cá nhân

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| ProjectId | bigint |  |  | → `prj.Project` |
| WbsItemId | bigint | ✓ |  | → `prj.WbsItem` |
| Title | nvarchar(255) |  |  |  |
| Description | nvarchar(max) | ✓ |  |  |
| AssigneeUserId | bigint | ✓ |  | → `core.AppUser` |
| DueDate | date | ✓ |  |  |
| Priority | nvarchar(30) |  | 'MEDIUM' | LOW · MEDIUM · HIGH · URGENT |
| CompletedAt | datetime2(3) | ✓ |  |  |
| Status | nvarchar(30) |  | 'TODO' | TODO · IN_PROGRESS · DONE · CANCELLED |

### `prj.Risk` <sub>biz</sub>
Sổ đăng ký rủi ro

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| ProjectId | bigint |  |  | → `prj.Project` |
| RiskCode | nvarchar(50) |  |  |  |
| Title | nvarchar(255) |  |  |  |
| Category | nvarchar(30) |  |  | SCHEDULE · COST · QUALITY · SAFETY · LEGAL · FINANCIAL · OTHER |
| Probability | smallint |  |  |  |
| Impact | smallint |  |  |  |
| MitigationPlan | nvarchar(max) | ✓ |  |  |
| OwnerUserId | bigint | ✓ |  | → `core.AppUser` |
| Status | nvarchar(30) |  | 'OPEN' | OPEN · MITIGATING · CLOSED |
| Score | computed | | | `CAST(Probability * Impact AS int) PERSISTED` |

**Unique:** (ProjectId, RiskCode)

**Check:** `Probability BETWEEN 1 AND 5`; `Impact BETWEEN 1 AND 5`

## M03b – BOQ, Dự toán & Mã chi phí (dùng chung) (`est`, giai đoạn 2)

### `est.CostCode` <sub>ten</sub>
Mã khoản mục chi phí (Cost Breakdown Structure)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CostCode | nvarchar(50) |  |  |  |
| CostName | nvarchar(255) |  |  |  |
| ParentId | bigint | ✓ |  | → `est.CostCode` |
| CostElement | nvarchar(30) |  |  | MATERIAL · LABOR · EQUIPMENT · SUBCONTRACT · OVERHEAD · OTHER |
| IsActive | bit |  | 1 |  |
| Description | nvarchar(1000) | ✓ |  | V061 |
| CostBehavior | nvarchar(20) |  | 'DIRECT' | DIRECT · INDIRECT (V061) |
| Variability | nvarchar(20) |  | 'VARIABLE' | FIXED · VARIABLE (V061) |
| DefaultUomId | bigint | ✓ |  | → `mat.Uom` (V061) |
| AllocationRule | nvarchar(20) |  | 'NONE' | NONE · VALUE · RATIO · QUANTITY · TIME · FACTOR (V061) |
| IsTimeRelated | bit |  | 0 | V061 |
| SortOrder | int |  | 0 | V061 |

**Unique:** (TenantId, CostCode)

### `est.Boq` <sub>biz</sub>
Bảng khối lượng (BOQ) có phiên bản: TENDER → CONTRACT → BASELINE

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| BoqNo | nvarchar(50) |  |  |  |
| BoqName | nvarchar(255) |  |  |  |
| BoqType | nvarchar(30) |  |  | TENDER · CONTRACT · BASELINE · VARIATION |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| TenderPackageId | bigint | ✓ |  | → `tnd.TenderPackage` |
| SourceBoqId | bigint | ✓ |  | → `est.Boq` |
| VersionNo | int |  | 1 |  |
| CurrencyId | bigint |  |  | → `core.Currency` |
| TotalAmount | decimal(19,4) |  | 0 |  |
| IsLocked | bit |  | 0 |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · APPROVED · LOCKED · SUPERSEDED |

**Unique:** (CompanyId, BoqNo, VersionNo)

**Check:** `ProjectId IS NOT NULL OR TenderPackageId IS NOT NULL`

### `est.BoqItem` <sub>line</sub>
Dòng BOQ (cây hạng mục)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| BoqId | bigint |  |  | → `est.Boq` |
| ParentItemId | bigint | ✓ |  | → `est.BoqItem` |
| ItemNo | nvarchar(50) |  |  |  |
| ItemType | nvarchar(30) |  |  | SECTION · WORK · MATERIAL · LABOR · EQUIPMENT · PROVISIONAL |
| Description | nvarchar(1000) |  |  |  |
| Specification | nvarchar(2000) | ✓ |  |  |
| UomId | bigint | ✓ |  | → `mat.Uom` |
| Quantity | decimal(19,6) |  | 0 |  |
| UnitPrice | decimal(19,4) |  | 0 |  |
| MaterialId | bigint | ✓ |  | → `mat.Material` |
| WbsItemId | bigint | ✓ |  | → `prj.WbsItem` |
| CostCodeId | bigint | ✓ |  | → `est.CostCode` |
| SourceItemId | bigint | ✓ |  | → `est.BoqItem` |
| SortOrder | int |  | 0 |  |
| Amount | computed | | | `CAST(Quantity * UnitPrice AS decimal(19,4)) PERSISTED` |

**Unique:** (BoqId, ItemNo)

**Check:** `Quantity >= 0`; `UnitPrice >= 0`

### `est.Estimate` <sub>biz</sub>
Dự toán (dự thầu / ngân sách / điều chỉnh)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| EstimateNo | nvarchar(50) |  |  |  |
| EstimateType | nvarchar(30) |  |  | TENDER · BUDGET · REVISED |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| TenderPackageId | bigint | ✓ |  | → `tnd.TenderPackage` |
| BoqId | bigint |  |  | → `est.Boq` |
| VersionNo | int |  | 1 |  |
| DirectCost | decimal(19,4) |  | 0 |  |
| OverheadPct | decimal(9,4) |  | 0 |  |
| ProfitPct | decimal(9,4) |  | 0 |  |
| VatPct | decimal(9,4) |  | 0 |  |
| TotalAmount | decimal(19,4) |  | 0 |  |
| WorkflowInstanceId | bigint | ✓ |  | → `wf.WorkflowInstance` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · APPROVED · REJECTED · SUPERSEDED |

**Unique:** (CompanyId, EstimateNo, VersionNo)

### `est.EstimateLine` <sub>line</sub>
Phân tích đơn giá theo định mức (vật liệu, nhân công, máy, thầu phụ)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| EstimateId | bigint |  |  | → `est.Estimate` |
| BoqItemId | bigint |  |  | → `est.BoqItem` |
| CostElement | nvarchar(30) |  |  | MATERIAL · LABOR · EQUIPMENT · SUBCONTRACT · OTHER |
| MaterialId | bigint | ✓ |  | → `mat.Material` |
| CostCodeId | bigint | ✓ |  | → `est.CostCode` |
| Description | nvarchar(1000) |  |  |  |
| UomId | bigint | ✓ |  | → `mat.Uom` |
| NormQuantity | decimal(19,6) |  | 0 |  |
| Quantity | decimal(19,6) |  | 0 |  |
| UnitCost | decimal(19,4) |  | 0 |  |
| Amount | computed | | | `CAST(Quantity * UnitCost AS decimal(19,4)) PERSISTED` |

**Check:** `Quantity >= 0`; `UnitCost >= 0`

## M03 – Quản lý đấu thầu (dự thầu với chủ đầu tư) (`tnd`, giai đoạn 2)

### `tnd.TenderPackage` <sub>biz</sub>
Gói thầu

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| PackageCode | nvarchar(50) |  |  |  |
| PackageName | nvarchar(255) |  |  |  |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| OpportunityId | bigint | ✓ |  | → `crm.Opportunity` |
| InvestorPartnerId | bigint |  |  | → `core.Partner` |
| EstimatedValue | decimal(19,4) |  | 0 |  |
| PlannedBudget | decimal(19,4) |  | 0 |  |
| BidSecurityAmount | decimal(19,4) |  | 0 |  |
| IssueDate | date | ✓ |  |  |
| SubmissionDeadline | datetime2(3) | ✓ |  |  |
| OpeningDate | datetime2(3) | ✓ |  |  |
| OwnerUserId | bigint |  |  | → `core.AppUser` |
| ContractType | nvarchar(30) | ✓ |  | LUMP_SUM · UNIT_PRICE · COST_PLUS · MIXED |
| BidPrice | decimal(19,4) | ✓ |  |  |
| BidPriceApprovedAt | datetime2(3) | ✓ |  |  |
| ResultDate | date | ✓ |  |  |
| ResultNote | nvarchar(2000) | ✓ |  |  |
| Status | nvarchar(30) |  | 'PREPARING' | PREPARING · PRICE_APPROVAL · SUBMITTED · OPENED · WON · LOST · CANCELLED |

**Unique:** (CompanyId, PackageCode)

### `tnd.TenderTask` <sub>line</sub>
Tiến độ chuẩn bị hồ sơ dự thầu

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| TenderPackageId | bigint |  |  | → `tnd.TenderPackage` |
| Title | nvarchar(255) |  |  |  |
| AssigneeUserId | bigint | ✓ |  | → `core.AppUser` |
| DueDate | date | ✓ |  |  |
| DoneAt | datetime2(3) | ✓ |  |  |
| Status | nvarchar(30) |  | 'TODO' | TODO · IN_PROGRESS · DONE |

### `tnd.PriceRevision` <sub>line</sub>
Lịch sử thay đổi & phê duyệt giá dự thầu

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| TenderPackageId | bigint |  |  | → `tnd.TenderPackage` |
| RevisionNo | int |  |  |  |
| EstimateId | bigint | ✓ |  | → `est.Estimate` |
| BidPrice | decimal(19,4) |  |  |  |
| DiscountPct | decimal(9,4) |  | 0 |  |
| Reason | nvarchar(2000) | ✓ |  |  |
| WorkflowInstanceId | bigint | ✓ |  | → `wf.WorkflowInstance` |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · APPROVED · REJECTED |

**Unique:** (TenderPackageId, RevisionNo)

**Check:** `BidPrice >= 0`

### `tnd.Competitor` <sub>line</sub>
Nhà thầu tham gia & kết quả mở thầu

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| TenderPackageId | bigint |  |  | → `tnd.TenderPackage` |
| PartnerId | bigint | ✓ |  | → `core.Partner` |
| CompetitorName | nvarchar(255) |  |  |  |
| BidPrice | decimal(19,4) | ✓ |  |  |
| TechnicalScore | decimal(18,4) | ✓ |  |  |
| Rank | int | ✓ |  |  |
| IsWinner | bit |  | 0 |  |
| Note | nvarchar(1000) | ✓ |  |  |

## M08 – Danh mục vật tư chuẩn hóa (`mat`, giai đoạn 3)

### `mat.Uom` <sub>sys</sub>
Đơn vị tính (TenantId NULL = chuẩn hệ thống)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint | ✓ |  | → `core.Tenant` |
| UomCode | nvarchar(20) |  |  |  |
| UomName | nvarchar(100) |  |  |  |
| UomType | nvarchar(30) |  |  | LENGTH · AREA · VOLUME · WEIGHT · COUNT · TIME · SET · OTHER |

**Unique:** (TenantId, UomCode)

### `mat.UomConversion` <sub>line</sub>
Quy đổi đơn vị (chung hoặc theo vật tư)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| MaterialId | bigint | ✓ |  | → `mat.Material` |
| FromUomId | bigint |  |  | → `mat.Uom` |
| ToUomId | bigint |  |  | → `mat.Uom` |
| Factor | decimal(19,6) |  |  |  |

**Unique:** (MaterialId, FromUomId, ToUomId)

**Check:** `Factor > 0`; `FromUomId <> ToUomId`

### `mat.Category` <sub>ten</sub>
Loại vật tư (cấp 1)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CategoryCode | nvarchar(50) |  |  |  |
| CategoryName | nvarchar(255) |  |  |  |
| EnglishName | nvarchar(255) | ✓ |  |  |
| SortOrder | int |  | 0 |  |

**Unique:** (TenantId, CategoryCode)

### `mat.MaterialGroup` <sub>ten</sub>
Nhóm vật tư (cấp 2)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CategoryId | bigint |  |  | → `mat.Category` |
| GroupCode | nvarchar(50) |  |  |  |
| GroupName | nvarchar(255) |  |  |  |
| EnglishName | nvarchar(255) | ✓ |  |  |

**Unique:** (TenantId, GroupCode)

### `mat.Brand` <sub>ten</sub>
Thương hiệu

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| BrandName | nvarchar(150) |  |  |  |
| ManufacturerId | bigint | ✓ |  | → `mat.Manufacturer` |

**Unique:** (TenantId, BrandName)

### `mat.Manufacturer` <sub>ten</sub>
Nhà sản xuất

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ManufacturerName | nvarchar(150) |  |  |  |
| CountryId | bigint | ✓ |  | → `core.Country` |
| PartnerId | bigint | ✓ |  | → `core.Partner` |
| Website | nvarchar(255) | ✓ |  |  |

**Unique:** (TenantId, ManufacturerName)

### `mat.Material` <sub>ten</sub>
Vật tư chuẩn (mã nội bộ CONBASE, dùng chung toàn tenant)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| MaterialCode | nvarchar(50) |  |  |  |
| MaterialName | nvarchar(255) |  |  |  |
| EnglishName | nvarchar(255) | ✓ |  |  |
| CategoryId | bigint |  |  | → `mat.Category` |
| GroupId | bigint | ✓ |  | → `mat.MaterialGroup` |
| Specification | nvarchar(1000) | ✓ |  |  |
| BrandId | bigint | ✓ |  | → `mat.Brand` |
| ManufacturerId | bigint | ✓ |  | → `mat.Manufacturer` |
| OriginCountryId | bigint | ✓ |  | → `core.Country` |
| BaseUomId | bigint |  |  | → `mat.Uom` |
| StandardDescription | nvarchar(2000) | ✓ |  |  |
| TechnicalSpecification | nvarchar(max) | ✓ |  |  |
| IsStockItem | bit |  | 1 |  |
| TrackLot | bit |  | 0 |  |
| TrackSerial | bit |  | 0 |  |
| NormalizedKey | nvarchar(450) |  |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · ACTIVE · INACTIVE |

**Unique:** (TenantId, MaterialCode); (TenantId, NormalizedKey)

### `mat.ClassificationSystem` <sub>sys</sub>
Hệ phân loại quốc tế (UNSPSC, MasterFormat, OmniClass, …)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| SystemCode | nvarchar(50) |  |  |  |
| SystemName | nvarchar(255) |  |  |  |
| Edition | nvarchar(50) | ✓ |  |  |
| Publisher | nvarchar(255) | ✓ |  |  |

**Unique:** (SystemCode, Edition)

### `mat.MaterialCode` <sub>line</sub>
Ánh xạ mã: công ty / nhà sản xuất / NCC / quốc tế (IsVerified phân biệt đã xác minh)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| MaterialId | bigint |  |  | → `mat.Material` |
| CodeType | nvarchar(30) |  |  | COMPANY · MANUFACTURER · SUPPLIER · INTERNATIONAL |
| Code | nvarchar(100) |  |  |  |
| CompanyId | bigint | ✓ |  | → `core.Company` |
| PartnerId | bigint | ✓ |  | → `core.Partner` |
| ManufacturerId | bigint | ✓ |  | → `mat.Manufacturer` |
| ClassificationSystemId | bigint | ✓ |  | → `mat.ClassificationSystem` |
| IsVerified | bit |  | 0 |  |
| VerifiedBy | bigint | ✓ |  | → `core.AppUser` |
| VerifiedAt | datetime2(3) | ✓ |  |  |
| Note | nvarchar(500) | ✓ |  |  |

**Unique:** (MaterialId, CodeType, Code, CompanyId, PartnerId, ClassificationSystemId)

**Check:** `CodeType <> 'COMPANY' OR CompanyId IS NOT NULL`; `CodeType <> 'SUPPLIER' OR PartnerId IS NOT NULL`; `CodeType <> 'MANUFACTURER' OR ManufacturerId IS NOT NULL`; `CodeType <> 'INTERNATIONAL' OR ClassificationSystemId IS NOT NULL`; `IsVerified = 0 OR VerifiedBy IS NOT NULL`

### `mat.Certificate` <sub>line</sub>
Chứng nhận chất lượng, CO/CQ, tài liệu kỹ thuật

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| MaterialId | bigint |  |  | → `mat.Material` |
| CertType | nvarchar(30) |  |  | CO · CQ · TEST_REPORT · DATASHEET · ISO · OTHER |
| CertNo | nvarchar(100) | ✓ |  |  |
| IssuedBy | nvarchar(255) | ✓ |  |  |
| IssueDate | date | ✓ |  |  |
| ExpiryDate | date | ✓ |  |  |
| DocumentId | bigint | ✓ |  | → `doc.Document` |

### `mat.PriceHistory` <sub>log</sub>
Lịch sử giá (tự ghi từ báo giá, PO; hoặc nhập tay)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| MaterialId | bigint |  |  | → `mat.Material` |
| PartnerId | bigint | ✓ |  | → `core.Partner` |
| UomId | bigint |  |  | → `mat.Uom` |
| UnitPrice | decimal(19,4) |  |  |  |
| CurrencyId | bigint |  |  | → `core.Currency` |
| PriceDate | date |  |  |  |
| SourceType | nvarchar(30) |  |  | QUOTATION · PURCHASE_ORDER · MANUAL · MARKET |
| QuotationLineId | bigint | ✓ |  | → `pur.QuotationLine` |
| PoLineId | bigint | ✓ |  | → `pur.PurchaseOrderLine` |
| ProjectId | bigint | ✓ |  | → `prj.Project` |

**Check:** `UnitPrice >= 0`

## M04 – Cổng nhà cung cấp & hồ sơ nhà cung ứng (`sup`, giai đoạn 3)

### `sup.VendorRegistration` <sub>ten</sub>
Đăng ký tự phục vụ của NCC/thầu phụ (chờ duyệt → tạo Partner)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| RegistrationNo | nvarchar(50) |  |  |  |
| CompanyName | nvarchar(255) |  |  |  |
| TaxCode | nvarchar(20) |  |  |  |
| Email | nvarchar(255) |  |  |  |
| Phone | nvarchar(30) | ✓ |  |  |
| Address | nvarchar(500) | ✓ |  |  |
| VendorType | nvarchar(30) |  |  | SUPPLIER · SUBCONTRACTOR · BOTH |
| Description | nvarchar(max) | ✓ |  |  |
| ReviewedBy | bigint | ✓ |  | → `core.AppUser` |
| ReviewedAt | datetime2(3) | ✓ |  |  |
| PartnerId | bigint | ✓ |  | → `core.Partner` |
| Status | nvarchar(30) |  | 'SUBMITTED' | SUBMITTED · APPROVED · REJECTED |

**Unique:** (TenantId, RegistrationNo)

### `sup.VendorProfile` <sub>ten</sub>
Hồ sơ năng lực cung ứng / thầu phụ

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| PartnerId | bigint |  |  | → `core.Partner` |
| EstablishedYear | smallint | ✓ |  |  |
| CharterCapital | decimal(19,4) | ✓ |  |  |
| EmployeeCount | int | ✓ |  |  |
| SupplyCapacity | nvarchar(max) | ✓ |  |  |
| ServiceAreas | nvarchar(1000) | ✓ |  |  |
| Certifications | nvarchar(2000) | ✓ |  |  |
| ApprovalStatus | nvarchar(30) |  | 'PENDING' | PENDING · APPROVED · REJECTED · SUSPENDED |
| ApprovedBy | bigint | ✓ |  | → `core.AppUser` |
| ApprovedAt | datetime2(3) | ✓ |  |  |

**Unique:** (PartnerId)

### `sup.VendorLegalDocument` <sub>line</sub>
Hồ sơ pháp lý của NCC/thầu phụ (có hạn – cảnh báo hết hạn)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| PartnerId | bigint |  |  | → `core.Partner` |
| DocType | nvarchar(30) |  |  | BUSINESS_LICENSE · TAX_REGISTRATION · ISO · PERMIT · FINANCIAL_STATEMENT · INSURANCE · OTHER |
| DocNo | nvarchar(100) | ✓ |  |  |
| IssueDate | date | ✓ |  |  |
| ExpiryDate | date | ✓ |  |  |
| DocumentId | bigint | ✓ |  | → `doc.Document` |
| VerifiedBy | bigint | ✓ |  | → `core.AppUser` |
| VerifiedAt | datetime2(3) | ✓ |  |  |

### `sup.VendorMaterial` <sub>line</sub>
Danh mục vật tư NCC cung ứng

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| PartnerId | bigint |  |  | → `core.Partner` |
| MaterialId | bigint |  |  | → `mat.Material` |
| VendorMaterialCode | nvarchar(100) | ✓ |  |  |
| LeadTimeDays | int | ✓ |  |  |
| MinOrderQty | decimal(19,6) | ✓ |  |  |
| IsActive | bit |  | 1 |  |

**Unique:** (PartnerId, MaterialId)

### `sup.VendorTrade` <sub>line</sub>
Chuyên ngành thi công của thầu phụ (phần thô, kết cấu, điện, nước, …)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| PartnerId | bigint |  |  | → `core.Partner` |
| TradeId | bigint |  |  | → `core.LookupValue` |
| ExperienceYears | int | ✓ |  |  |
| MaxContractValue | decimal(19,4) | ✓ |  |  |

**Unique:** (PartnerId, TradeId)

## M05 – Quản lý thầu phụ (`sub`, giai đoạn 3)

### `sub.WorkPackage` <sub>biz</sub>
Gói công việc thầu phụ tách từ BOQ dự án

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| ProjectId | bigint |  |  | → `prj.Project` |
| PackageCode | nvarchar(50) |  |  |  |
| PackageName | nvarchar(255) |  |  |  |
| TradeId | bigint | ✓ |  | → `core.LookupValue` |
| ScopeOfWork | nvarchar(max) | ✓ |  |  |
| BudgetAmount | decimal(19,4) |  | 0 |  |
| PlannedStart | date | ✓ |  |  |
| PlannedEnd | date | ✓ |  |  |
| ContractId | bigint | ✓ |  | → `ctr.Contract` |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · BIDDING · AWARDED · CONTRACTED · CANCELLED |

**Unique:** (ProjectId, PackageCode)

### `sub.WorkPackageItem` <sub>line</sub>
Dòng BOQ phân bổ vào gói (tổng phân bổ ≤ khối lượng BOQ)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| WorkPackageId | bigint |  |  | → `sub.WorkPackage` |
| BoqItemId | bigint |  |  | → `est.BoqItem` |
| Quantity | decimal(19,6) |  |  |  |
| Note | nvarchar(500) | ✓ |  |  |

**Unique:** (WorkPackageId, BoqItemId)

**Check:** `Quantity > 0`

### `sub.Violation` <sub>biz</sub>
Vi phạm hợp đồng / chế tài

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| ContractId | bigint |  |  | → `ctr.Contract` |
| PartnerId | bigint |  |  | → `core.Partner` |
| ViolationDate | date |  |  |  |
| ViolationType | nvarchar(30) |  |  | SCHEDULE · QUALITY · SAFETY · CONTRACT · OTHER |
| Description | nvarchar(max) |  |  |  |
| PenaltyAmount | decimal(19,4) |  | 0 |  |
| Status | nvarchar(30) |  | 'OPEN' | OPEN · RESOLVED · WAIVED |

### `sub.WarrantyClaim` <sub>biz</sub>
Yêu cầu bảo hành

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| ContractId | bigint |  |  | → `ctr.Contract` |
| ClaimDate | date |  |  |  |
| Description | nvarchar(max) |  |  |  |
| DueDate | date | ✓ |  |  |
| ResolvedAt | datetime2(3) | ✓ |  |  |
| CostAmount | decimal(19,4) |  | 0 |  |
| Status | nvarchar(30) |  | 'OPEN' | OPEN · IN_PROGRESS · RESOLVED · REJECTED |

## M09 – Mua hàng & Phiên báo giá (dùng chung NCC và thầu phụ) (`pur`, giai đoạn 3)

### `pur.PurchasePlan` <sub>biz</sub>
Kế hoạch mua hàng

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| PlanNo | nvarchar(50) |  |  |  |
| ProjectId | bigint |  |  | → `prj.Project` |
| PeriodFrom | date |  |  |  |
| PeriodTo | date |  |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · APPROVED · CLOSED |

**Unique:** (CompanyId, PlanNo)

### `pur.PurchasePlanLine` <sub>line</sub>
Dòng kế hoạch mua

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| PlanId | bigint |  |  | → `pur.PurchasePlan` |
| MaterialId | bigint |  |  | → `mat.Material` |
| UomId | bigint |  |  | → `mat.Uom` |
| Quantity | decimal(19,6) |  |  |  |
| PlannedDate | date | ✓ |  |  |
| BoqItemId | bigint | ✓ |  | → `est.BoqItem` |

**Check:** `Quantity > 0`

### `pur.PurchaseRequest` <sub>biz</sub>
Đề nghị mua hàng

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| PrNo | nvarchar(50) |  |  |  |
| ProjectId | bigint |  |  | → `prj.Project` |
| RequestDate | date |  |  |  |
| RequiredDate | date | ✓ |  |  |
| RequestedBy | bigint |  |  | → `core.AppUser` |
| DepartmentId | bigint | ✓ |  | → `core.Department` |
| Purpose | nvarchar(1000) | ✓ |  |  |
| EstimatedAmount | decimal(19,4) |  | 0 |  |
| WorkflowInstanceId | bigint | ✓ |  | → `wf.WorkflowInstance` |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · APPROVED · REJECTED · PARTIALLY_ORDERED · ORDERED · CANCELLED · CLOSED |

**Unique:** (CompanyId, PrNo)

### `pur.PurchaseRequestLine` <sub>line</sub>
Dòng đề nghị mua (gắn BOQ, mã chi phí)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| PrId | bigint |  |  | → `pur.PurchaseRequest` |
| LineNo | int |  |  |  |
| MaterialId | bigint |  |  | → `mat.Material` |
| Description | nvarchar(1000) | ✓ |  |  |
| UomId | bigint |  |  | → `mat.Uom` |
| Quantity | decimal(19,6) |  |  |  |
| EstimatedUnitPrice | decimal(19,4) |  | 0 |  |
| BoqItemId | bigint | ✓ |  | → `est.BoqItem` |
| CostCodeId | bigint | ✓ |  | → `est.CostCode` |
| RequiredDate | date | ✓ |  |  |
| OrderedQuantity | decimal(19,6) |  | 0 |  |

**Unique:** (PrId, LineNo)

**Check:** `Quantity > 0`; `OrderedQuantity >= 0`

### `pur.Rfq` <sub>biz</sub>
Phiên yêu cầu báo giá (niêm phong, nhiều vòng) – vật tư hoặc gói thầu phụ

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| RfqNo | nvarchar(50) |  |  |  |
| Title | nvarchar(255) |  |  |  |
| RfqType | nvarchar(30) |  |  | MATERIAL · SUBCONTRACT · SERVICE |
| ProjectId | bigint |  |  | → `prj.Project` |
| PurchaseRequestId | bigint | ✓ |  | → `pur.PurchaseRequest` |
| WorkPackageId | bigint | ✓ |  | → `sub.WorkPackage` |
| RoundNo | int |  | 1 |  |
| PreviousRoundId | bigint | ✓ |  | → `pur.Rfq` |
| IssueDate | datetime2(3) | ✓ |  |  |
| DeadlineAt | datetime2(3) |  |  |  |
| IsSealed | bit |  | 1 |  |
| ClosedAt | datetime2(3) | ✓ |  |  |
| ClosedBy | bigint | ✓ |  | → `core.AppUser` |
| OpenedAt | datetime2(3) | ✓ |  |  |
| OpenedBy | bigint | ✓ |  | → `core.AppUser` |
| CurrencyId | bigint |  |  | → `core.Currency` |
| DeliveryLocation | nvarchar(500) | ✓ |  |  |
| Terms | nvarchar(max) | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · OPEN · CLOSED · OPENED · AWARDED · CANCELLED |

**Unique:** (CompanyId, RfqNo)

**Check:** `RfqType <> 'SUBCONTRACT' OR WorkPackageId IS NOT NULL`; `OpenedAt IS NULL OR ClosedAt IS NOT NULL`

### `pur.RfqLine` <sub>line</sub>
Dòng yêu cầu báo giá

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| RfqId | bigint |  |  | → `pur.Rfq` |
| LineNo | int |  |  |  |
| MaterialId | bigint | ✓ |  | → `mat.Material` |
| BoqItemId | bigint | ✓ |  | → `est.BoqItem` |
| PrLineId | bigint | ✓ |  | → `pur.PurchaseRequestLine` |
| Description | nvarchar(1000) |  |  |  |
| Specification | nvarchar(2000) | ✓ |  |  |
| UomId | bigint |  |  | → `mat.Uom` |
| Quantity | decimal(19,6) |  |  |  |

**Unique:** (RfqId, LineNo)

**Check:** `Quantity > 0`

### `pur.RfqInvitation` <sub>line</sub>
Lời mời từng NCC – đường link riêng (lưu hash token)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| RfqId | bigint |  |  | → `pur.Rfq` |
| PartnerId | bigint |  |  | → `core.Partner` |
| ContactEmail | nvarchar(255) |  |  |  |
| AccessTokenHash | nvarchar(128) |  |  |  |
| TokenExpiresAt | datetime2(3) |  |  |  |
| InvitedAt | datetime2(3) |  |  |  |
| EmailSentAt | datetime2(3) | ✓ |  |  |
| FirstViewedAt | datetime2(3) | ✓ |  |  |
| Status | nvarchar(30) |  | 'INVITED' | INVITED · VIEWED · SUBMITTED · DECLINED · EXPIRED |

**Unique:** (RfqId, PartnerId); (AccessTokenHash)

### `pur.Quotation` <sub>line</sub>
Báo giá (mỗi lần sửa = một Revision mới, bản cũ SUPERSEDED)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| RfqId | bigint |  |  | → `pur.Rfq` |
| InvitationId | bigint |  |  | → `pur.RfqInvitation` |
| PartnerId | bigint |  |  | → `core.Partner` |
| RevisionNo | int |  |  |  |
| IsLatest | bit |  | 1 |  |
| SubmittedAt | datetime2(3) |  |  |  |
| SubmittedByUserId | bigint | ✓ |  | → `core.AppUser` |
| SubmittedByName | nvarchar(150) |  |  |  |
| SubmittedIp | nvarchar(64) | ✓ |  |  |
| ValidUntil | date | ✓ |  |  |
| DeliveryDays | int | ✓ |  |  |
| PaymentTerms | nvarchar(1000) | ✓ |  |  |
| WarrantyMonths | int | ✓ |  |  |
| ShippingCost | decimal(19,4) |  | 0 |  |
| OtherCost | decimal(19,4) |  | 0 |  |
| DiscountAmount | decimal(19,4) |  | 0 |  |
| SubtotalAmount | decimal(19,4) |  | 0 |  |
| VatAmount | decimal(19,4) |  | 0 |  |
| TotalAmount | decimal(19,4) |  | 0 |  |
| ProposedStartDate | date | ✓ |  |  |
| ProposedDurationDays | int | ✓ |  |  |
| Note | nvarchar(max) | ✓ |  |  |
| Status | nvarchar(30) |  | 'SUBMITTED' | SUBMITTED · SUPERSEDED · WITHDRAWN |

**Unique:** (RfqId, PartnerId, RevisionNo); (RfqId, PartnerId) WHERE IsLatest = 1

### `pur.QuotationLine` <sub>line</sub>
Đơn giá theo từng dòng

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| QuotationId | bigint |  |  | → `pur.Quotation` |
| RfqLineId | bigint |  |  | → `pur.RfqLine` |
| Quantity | decimal(19,6) |  |  |  |
| UnitPrice | decimal(19,4) |  |  |  |
| VatRate | decimal(9,4) |  | 0 |  |
| BrandOffered | nvarchar(150) | ✓ |  |  |
| Origin | nvarchar(100) | ✓ |  |  |
| DeliveryDays | int | ✓ |  |  |
| Note | nvarchar(1000) | ✓ |  |  |
| Amount | computed | | | `CAST(Quantity * UnitPrice AS decimal(19,4)) PERSISTED` |

**Unique:** (QuotationId, RfqLineId)

**Check:** `UnitPrice >= 0`; `Quantity >= 0`

### `pur.BidEvaluation` <sub>line</sub>
Chấm điểm đa tiêu chí (giá, năng lực, kinh nghiệm, tiến độ, chất lượng, lịch sử)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| RfqId | bigint |  |  | → `pur.Rfq` |
| QuotationId | bigint |  |  | → `pur.Quotation` |
| PartnerId | bigint |  |  | → `core.Partner` |
| PriceScore | decimal(18,4) |  | 0 |  |
| CapabilityScore | decimal(18,4) |  | 0 |  |
| ExperienceScore | decimal(18,4) |  | 0 |  |
| ScheduleScore | decimal(18,4) |  | 0 |  |
| QualityScore | decimal(18,4) |  | 0 |  |
| HistoryScore | decimal(18,4) |  | 0 |  |
| TotalScore | decimal(18,4) |  | 0 |  |
| Rank | int | ✓ |  |  |
| EvaluatorUserId | bigint |  |  | → `core.AppUser` |
| Note | nvarchar(2000) | ✓ |  |  |

**Unique:** (QuotationId, EvaluatorUserId)

### `pur.RfqAward` <sub>biz</sub>
Đề xuất & quyết định trúng thầu (người có thẩm quyền phê duyệt)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| RfqId | bigint |  |  | → `pur.Rfq` |
| QuotationId | bigint |  |  | → `pur.Quotation` |
| PartnerId | bigint |  |  | → `core.Partner` |
| AwardedAmount | decimal(19,4) |  |  |  |
| Reason | nvarchar(2000) | ✓ |  |  |
| IsAiSuggested | bit |  | 0 |  |
| WorkflowInstanceId | bigint | ✓ |  | → `wf.WorkflowInstance` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| Status | nvarchar(30) |  | 'PROPOSED' | PROPOSED · PENDING_APPROVAL · APPROVED · REJECTED · CANCELLED |

### `pur.RfqAwardLine` <sub>line</sub>
Trao thầu theo dòng (cho phép chia nhiều NCC)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| AwardId | bigint |  |  | → `pur.RfqAward` |
| RfqLineId | bigint |  |  | → `pur.RfqLine` |
| QuotationLineId | bigint |  |  | → `pur.QuotationLine` |
| Quantity | decimal(19,6) |  |  |  |
| UnitPrice | decimal(19,4) |  |  |  |

**Unique:** (AwardId, RfqLineId)

**Check:** `Quantity > 0`

### `pur.PurchaseOrder` <sub>biz</sub>
Đơn đặt hàng

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| PoNo | nvarchar(50) |  |  |  |
| ProjectId | bigint |  |  | → `prj.Project` |
| SupplierPartnerId | bigint |  |  | → `core.Partner` |
| RfqAwardId | bigint | ✓ |  | → `pur.RfqAward` |
| ContractId | bigint | ✓ |  | → `ctr.Contract` |
| OrderDate | date |  |  |  |
| ExpectedDeliveryDate | date | ✓ |  |  |
| DeliveryWarehouseId | bigint | ✓ |  | → `inv.Warehouse` |
| CurrencyId | bigint |  |  | → `core.Currency` |
| PaymentTerms | nvarchar(1000) | ✓ |  |  |
| SubtotalAmount | decimal(19,4) |  | 0 |  |
| VatAmount | decimal(19,4) |  | 0 |  |
| TotalAmount | decimal(19,4) |  | 0 |  |
| WorkflowInstanceId | bigint | ✓ |  | → `wf.WorkflowInstance` |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · APPROVED · SENT · PARTIALLY_RECEIVED · RECEIVED · CLOSED · CANCELLED |

**Unique:** (CompanyId, PoNo)

### `pur.PurchaseOrderLine` <sub>line</sub>
Dòng đơn hàng (theo dõi nhận/trả/hóa đơn)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| PoId | bigint |  |  | → `pur.PurchaseOrder` |
| LineNo | int |  |  |  |
| MaterialId | bigint |  |  | → `mat.Material` |
| Description | nvarchar(1000) | ✓ |  |  |
| UomId | bigint |  |  | → `mat.Uom` |
| Quantity | decimal(19,6) |  |  |  |
| UnitPrice | decimal(19,4) |  |  |  |
| VatRate | decimal(9,4) |  | 0 |  |
| PrLineId | bigint | ✓ |  | → `pur.PurchaseRequestLine` |
| AwardLineId | bigint | ✓ |  | → `pur.RfqAwardLine` |
| BoqItemId | bigint | ✓ |  | → `est.BoqItem` |
| CostCodeId | bigint | ✓ |  | → `est.CostCode` |
| ReceivedQuantity | decimal(19,6) |  | 0 |  |
| ReturnedQuantity | decimal(19,6) |  | 0 |  |
| InvoicedQuantity | decimal(19,6) |  | 0 |  |
| Amount | computed | | | `CAST(Quantity * UnitPrice AS decimal(19,4)) PERSISTED` |

**Unique:** (PoId, LineNo)

**Check:** `Quantity > 0`; `UnitPrice >= 0`; `ReceivedQuantity >= 0`; `ReturnedQuantity <= ReceivedQuantity`; `InvoicedQuantity <= ReceivedQuantity - ReturnedQuantity`

### `pur.Delivery` <sub>line</sub>
Theo dõi giao hàng của PO

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| PoId | bigint |  |  | → `pur.PurchaseOrder` |
| DeliveryNo | nvarchar(50) |  |  |  |
| ExpectedDate | date | ✓ |  |  |
| ActualDate | date | ✓ |  |  |
| Carrier | nvarchar(150) | ✓ |  |  |
| VehicleNo | nvarchar(30) | ✓ |  |  |
| Note | nvarchar(1000) | ✓ |  |  |
| Status | nvarchar(30) |  | 'SCHEDULED' | SCHEDULED · IN_TRANSIT · DELIVERED · DELAYED · CANCELLED |

**Unique:** (PoId, DeliveryNo). V034 thêm OriginalDate, DelayReason, CancelReason, DispatchedAt/By, StockDocumentId và bảng dòng `pur.DeliveryLine` (xem mục V034).

## M07 – Quản lý hợp đồng (thu & chi) (`ctr`, giai đoạn 2)

### `ctr.Contract` <sub>biz</sub>
Hợp đồng chủ đầu tư / tổng thầu / thầu phụ / NCC / dịch vụ

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| ContractNo | nvarchar(50) |  |  |  |
| ContractName | nvarchar(255) |  |  |  |
| ContractType | nvarchar(30) |  |  | INVESTOR · MAIN_CONTRACTOR · SUBCONTRACT · SUPPLY · SERVICE · EQUIPMENT_RENTAL |
| Direction | nvarchar(30) |  |  | REVENUE · COST |
| ProjectId | bigint |  |  | → `prj.Project` |
| PartnerId | bigint |  |  | → `core.Partner` |
| ParentContractId | bigint | ✓ |  | → `ctr.Contract` |
| SignedDate | date | ✓ |  |  |
| EffectiveDate | date | ✓ |  |  |
| ExpiryDate | date | ✓ |  |  |
| CurrencyId | bigint |  |  | → `core.Currency` |
| OriginalValue | decimal(19,4) |  | 0 |  |
| ApprovedVariationValue | decimal(19,4) |  | 0 |  |
| VatRate | decimal(9,4) |  | 0 |  |
| AdvancePercent | decimal(9,4) |  | 0 |  |
| RetentionPercent | decimal(9,4) |  | 0 |  |
| WarrantyMonths | int |  | 0 |  |
| PricingType | nvarchar(30) |  | 'UNIT_PRICE' | LUMP_SUM · UNIT_PRICE · COST_PLUS · MIXED |
| BoqId | bigint | ✓ |  | → `est.Boq` |
| WorkPackageId | bigint | ✓ |  | → `sub.WorkPackage` |
| RfqAwardId | bigint | ✓ |  | → `pur.RfqAward` |
| TenderPackageId | bigint | ✓ |  | → `tnd.TenderPackage` |
| OwnerUserId | bigint | ✓ |  | → `core.AppUser` |
| WorkflowInstanceId | bigint | ✓ |  | → `wf.WorkflowInstance` |
| Note | nvarchar(max) | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · ACTIVE · SUSPENDED · COMPLETED · LIQUIDATED · TERMINATED · CANCELLED |
| CurrentValue | computed | | | `CAST(OriginalValue + ApprovedVariationValue AS decimal(19,4)) PERSISTED` |

**Unique:** (CompanyId, ContractNo)

**Check:** `OriginalValue >= 0`; `AdvancePercent BETWEEN 0 AND 100`; `RetentionPercent BETWEEN 0 AND 100`; `(Direction = 'REVENUE' AND ContractType IN ('INVESTOR','MAIN_CONTRACTOR')) OR (Direction = 'COST' AND ContractType NOT IN ('INVESTOR'))`

### `ctr.Appendix` <sub>line</sub>
Phụ lục hợp đồng (phát sinh, gia hạn, điều chỉnh giá)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ContractId | bigint |  |  | → `ctr.Contract` |
| AppendixNo | nvarchar(50) |  |  |  |
| AppendixType | nvarchar(30) |  |  | VARIATION · EXTENSION · PRICE_ADJUSTMENT · OTHER |
| SignedDate | date | ✓ |  |  |
| ValueChange | decimal(19,4) |  | 0 |  |
| NewExpiryDate | date | ✓ |  |  |
| Description | nvarchar(max) | ✓ |  |  |
| WorkflowInstanceId | bigint | ✓ |  | → `wf.WorkflowInstance` |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · APPROVED · REJECTED |

**Unique:** (ContractId, AppendixNo)

### `ctr.PaymentTerm` <sub>line</sub>
Điều khoản / đợt thanh toán

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ContractId | bigint |  |  | → `ctr.Contract` |
| TermNo | int |  |  |  |
| Description | nvarchar(500) |  |  |  |
| TermType | nvarchar(30) |  |  | ADVANCE · PROGRESS · MILESTONE · FINAL · RETENTION_RELEASE |
| Percent | decimal(9,4) | ✓ |  |  |
| Amount | decimal(19,4) | ✓ |  |  |
| MilestoneId | bigint | ✓ |  | → `prj.Milestone` |
| DueDays | int | ✓ |  |  |
| PlannedDate | date | ✓ |  |  |

**Unique:** (ContractId, TermNo)

### `ctr.Guarantee` <sub>line</sub>
Bảo lãnh (dự thầu, thực hiện HĐ, tạm ứng, bảo hành)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ContractId | bigint | ✓ |  | → `ctr.Contract` |
| TenderPackageId | bigint | ✓ |  | → `tnd.TenderPackage` |
| GuaranteeType | nvarchar(30) |  |  | BID · PERFORMANCE · ADVANCE · WARRANTY |
| IssuingBank | nvarchar(150) |  |  |  |
| GuaranteeNo | nvarchar(100) |  |  |  |
| Amount | decimal(19,4) |  |  |  |
| IssueDate | date |  |  |  |
| ExpiryDate | date |  |  |  |
| DocumentId | bigint | ✓ |  | → `doc.Document` |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · RELEASED · EXPIRED · CLAIMED |

**Check:** `ContractId IS NOT NULL OR TenderPackageId IS NOT NULL`; `ExpiryDate >= IssueDate`

### `ctr.ContractLine` <sub>line</sub>
Khối lượng hợp đồng theo dòng BOQ + kiểm soát nghiệm thu lũy kế (chặn ghi trùng ở mức DB)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ContractId | bigint |  |  | → `ctr.Contract` |
| BoqItemId | bigint |  |  | → `est.BoqItem` |
| ContractQuantity | decimal(19,6) |  |  |  |
| VariationQuantity | decimal(19,6) |  | 0 |  |
| UnitPrice | decimal(19,4) |  |  |  |
| AcceptedQuantity | decimal(19,6) |  | 0 |  |

**Unique:** (ContractId, BoqItemId)

**Check:** `ContractQuantity >= 0`; `AcceptedQuantity >= 0`; `AcceptedQuantity <= ContractQuantity + VariationQuantity`

### `ctr.Variation` <sub>biz</sub>
Phát sinh (Variation Order)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| ProjectId | bigint |  |  | → `prj.Project` |
| ContractId | bigint |  |  | → `ctr.Contract` |
| VariationNo | nvarchar(50) |  |  |  |
| Title | nvarchar(255) |  |  |  |
| Reason | nvarchar(max) | ✓ |  |  |
| VariationType | nvarchar(30) |  |  | ADDITION · OMISSION · SUBSTITUTION |
| ProposedAmount | decimal(19,4) |  | 0 |  |
| ApprovedAmount | decimal(19,4) | ✓ |  |  |
| TimeImpactDays | int |  | 0 |  |
| AppendixId | bigint | ✓ |  | → `ctr.Appendix` |
| WorkflowInstanceId | bigint | ✓ |  | → `wf.WorkflowInstance` |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · APPROVED · REJECTED · CANCELLED |

**Unique:** (ContractId, VariationNo)

### `ctr.VariationLine` <sub>line</sub>
Dòng phát sinh

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| VariationId | bigint |  |  | → `ctr.Variation` |
| BoqItemId | bigint | ✓ |  | → `est.BoqItem` |
| Description | nvarchar(1000) |  |  |  |
| UomId | bigint | ✓ |  | → `mat.Uom` |
| Quantity | decimal(19,6) |  |  |  |
| UnitPrice | decimal(19,4) |  |  |  |
| Amount | computed | | | `CAST(Quantity * UnitPrice AS decimal(19,4)) PERSISTED` |

### `ctr.Liquidation` <sub>line</sub>
Thanh lý hợp đồng

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ContractId | bigint |  |  | → `ctr.Contract` |
| LiquidationDate | date |  |  |  |
| FinalValue | decimal(19,4) |  |  |  |
| PaidAmount | decimal(19,4) |  |  |  |
| RetentionAmount | decimal(19,4) |  | 0 |  |
| Note | nvarchar(max) | ✓ |  |  |
| DocumentId | bigint | ✓ |  | → `doc.Document` |
| WorkflowInstanceId | bigint | ✓ |  | → `wf.WorkflowInstance` |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · APPROVED |

**Unique:** (ContractId)

## M10 – Quản lý kho (`inv`, giai đoạn 3)

### `inv.Warehouse` <sub>biz</sub>
Kho tổng / kho công trình / kho chi nhánh

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| WarehouseCode | nvarchar(50) |  |  |  |
| WarehouseName | nvarchar(255) |  |  |  |
| WarehouseType | nvarchar(30) |  |  | CENTRAL · SITE · BRANCH |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| BranchId | bigint | ✓ |  | → `core.Branch` |
| Address | nvarchar(500) | ✓ |  |  |
| KeeperUserId | bigint | ✓ |  | → `core.AppUser` |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · CLOSED |

**Unique:** (CompanyId, WarehouseCode)

**Check:** `WarehouseType <> 'SITE' OR ProjectId IS NOT NULL`

### `inv.Lot` <sub>line</sub>
Lô hàng

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| MaterialId | bigint |  |  | → `mat.Material` |
| LotNo | nvarchar(100) |  |  |  |
| ManufactureDate | date | ✓ |  |  |
| ExpiryDate | date | ✓ |  |  |

**Unique:** (TenantId, MaterialId, LotNo)

### `inv.Serial` <sub>line</sub>
Số serial (khi cần)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| MaterialId | bigint |  |  | → `mat.Material` |
| SerialNo | nvarchar(100) |  |  |  |
| LotId | bigint | ✓ |  | → `inv.Lot` |
| WarehouseId | bigint | ✓ |  | → `inv.Warehouse` |
| Status | nvarchar(30) |  | 'IN_STOCK' | IN_STOCK · ISSUED · RETURNED · DAMAGED |

**Unique:** (TenantId, MaterialId, SerialNo)

### `inv.StockDocument` <sub>biz</sub>
Chứng từ kho: nhập, xuất, chuyển, điều chỉnh, trả NCC, nhập trả, hỏng

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| DocNo | nvarchar(50) |  |  |  |
| DocType | nvarchar(30) |  |  | RECEIPT · ISSUE · TRANSFER_OUT · TRANSFER_IN · ADJUSTMENT · RETURN_TO_SUPPLIER · RETURN_FROM_SITE · DAMAGE |
| WarehouseId | bigint |  |  | → `inv.Warehouse` |
| CounterWarehouseId | bigint | ✓ |  | → `inv.Warehouse` |
| TransferPairId | bigint | ✓ |  | → `inv.StockDocument` |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| PoId | bigint | ✓ |  | → `pur.PurchaseOrder` |
| DeliveryId | bigint | ✓ |  | → `pur.Delivery` |
| PartnerId | bigint | ✓ |  | → `core.Partner` |
| IssuedToUserId | bigint | ✓ |  | → `core.AppUser` |
| WbsItemId | bigint | ✓ |  | → `prj.WbsItem` |
| StockCountId | bigint | ✓ |  | → `inv.StockCount` |
| DocDate | date |  |  |  |
| FiscalPeriodId | bigint | ✓ |  | → `core.FiscalPeriod` |
| Reason | nvarchar(1000) | ✓ |  |  |
| PostedAt | datetime2(3) | ✓ |  |  |
| PostedBy | bigint | ✓ |  | → `core.AppUser` |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · POSTED · CANCELLED |

**Unique:** (CompanyId, DocNo)

**Check:** `DocType NOT IN ('TRANSFER_OUT','TRANSFER_IN') OR CounterWarehouseId IS NOT NULL`; `DocType <> 'RETURN_TO_SUPPLIER' OR PartnerId IS NOT NULL`

### `inv.StockDocumentLine` <sub>line</sub>
Dòng chứng từ kho

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| DocumentId | bigint |  |  | → `inv.StockDocument` |
| LineNo | int |  |  |  |
| MaterialId | bigint |  |  | → `mat.Material` |
| LotId | bigint | ✓ |  | → `inv.Lot` |
| SerialId | bigint | ✓ |  | → `inv.Serial` |
| UomId | bigint |  |  | → `mat.Uom` |
| Quantity | decimal(19,6) |  |  |  |
| BaseQuantity | decimal(19,6) |  |  |  |
| UnitCost | decimal(19,4) |  | 0 |  |
| PoLineId | bigint | ✓ |  | → `pur.PurchaseOrderLine` |
| BoqItemId | bigint | ✓ |  | → `est.BoqItem` |
| CostCodeId | bigint | ✓ |  | → `est.CostCode` |
| QcStatus | nvarchar(30) |  | 'NA' | NA · PENDING · PASSED · FAILED |
| Note | nvarchar(500) | ✓ |  |  |
| Amount | computed | | | `CAST(BaseQuantity * UnitCost AS decimal(19,4)) PERSISTED` |

**Unique:** (DocumentId, LineNo)

**Check:** `Quantity <> 0`; `UnitCost >= 0`

### `inv.StockBalance` <sub>line</sub>
Tồn kho hiện thời (cập nhật trong transaction khi ghi sổ)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| WarehouseId | bigint |  |  | → `inv.Warehouse` |
| MaterialId | bigint |  |  | → `mat.Material` |
| LotId | bigint | ✓ |  | → `inv.Lot` |
| Quantity | decimal(19,6) |  | 0 |  |
| ReservedQuantity | decimal(19,6) |  | 0 |  |
| AvgUnitCost | decimal(19,4) |  | 0 |  |
| TotalValue | decimal(19,4) |  | 0 |  |
| LastMovementAt | datetime2(3) | ✓ |  |  |

**Unique:** (WarehouseId, MaterialId, LotId)

**Check:** `Quantity >= 0`; `ReservedQuantity >= 0`

### `inv.StockLedger` <sub>log</sub>
Sổ kho bất biến (nguồn báo cáo Nhập – Xuất – Tồn)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| WarehouseId | bigint |  |  | → `inv.Warehouse` |
| MaterialId | bigint |  |  | → `mat.Material` |
| LotId | bigint | ✓ |  | → `inv.Lot` |
| DocumentLineId | bigint |  |  | → `inv.StockDocumentLine` |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| MovementDate | date |  |  |  |
| QtyIn | decimal(19,6) |  | 0 |  |
| QtyOut | decimal(19,6) |  | 0 |  |
| UnitCost | decimal(19,4) |  | 0 |  |
| ValueIn | decimal(19,4) |  | 0 |  |
| ValueOut | decimal(19,4) |  | 0 |  |
| BalanceQty | decimal(19,6) |  |  |  |

**Unique:** (DocumentLineId)

**Check:** `QtyIn >= 0`; `QtyOut >= 0`

### `inv.StockCount` <sub>biz</sub>
Phiếu kiểm kê

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| CountNo | nvarchar(50) |  |  |  |
| WarehouseId | bigint |  |  | → `inv.Warehouse` |
| CountDate | date |  |  |  |
| Note | nvarchar(1000) | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · COUNTING · COMPLETED · ADJUSTED |

**Unique:** (CompanyId, CountNo)

### `inv.StockCountLine` <sub>line</sub>
Dòng kiểm kê

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CountId | bigint |  |  | → `inv.StockCount` |
| MaterialId | bigint |  |  | → `mat.Material` |
| LotId | bigint | ✓ |  | → `inv.Lot` |
| SystemQuantity | decimal(19,6) |  |  |  |
| CountedQuantity | decimal(19,6) | ✓ |  |  |
| DiffQuantity | computed | | | `CAST(ISNULL(CountedQuantity, SystemQuantity) - SystemQuantity AS decimal(19,6)) PERSISTED` |

**Unique:** (CountId, MaterialId, LotId)

### `inv.MinStockLevel` <sub>line</sub>
Tồn tối thiểu & điểm đặt hàng

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| WarehouseId | bigint |  |  | → `inv.Warehouse` |
| MaterialId | bigint |  |  | → `mat.Material` |
| MinQuantity | decimal(19,6) |  |  |  |
| ReorderQuantity | decimal(19,6) |  | 0 |  |

**Unique:** (WarehouseId, MaterialId)

**Check:** `MinQuantity >= 0`

## M11 – Quản lý thi công (`ops`, giai đoạn 4)

### `ops.SiteDiary` <sub>biz</sub>
Nhật ký công trình (một ngày / một dự án)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| ProjectId | bigint |  |  | → `prj.Project` |
| DiaryDate | date |  |  |  |
| WeatherMorning | nvarchar(50) | ✓ |  |  |
| WeatherAfternoon | nvarchar(50) | ✓ |  |  |
| TemperatureC | decimal(18,4) | ✓ |  |  |
| ManpowerCount | int |  | 0 |  |
| EquipmentSummary | nvarchar(2000) | ✓ |  |  |
| WorkSummary | nvarchar(max) | ✓ |  |  |
| Issues | nvarchar(max) | ✓ |  |  |
| Instructions | nvarchar(max) | ✓ |  |  |
| ConfirmedBy | bigint | ✓ |  | → `core.AppUser` |
| ConfirmedAt | datetime2(3) | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · SUBMITTED · CONFIRMED |

**Unique:** (ProjectId, DiaryDate)

### `ops.SiteDiaryManpower` <sub>line</sub>
Nhân lực theo đội/thầu phụ trong ngày

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| DiaryId | bigint |  |  | → `ops.SiteDiary` |
| PartnerId | bigint | ✓ |  | → `core.Partner` |
| TradeName | nvarchar(100) |  |  |  |
| HeadCount | int |  |  |  |

**Check:** `HeadCount >= 0`

### `ops.ProgressEntry` <sub>biz</sub>
Khối lượng thi công thực hiện (từ hiện trường/mobile)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| ProjectId | bigint |  |  | → `prj.Project` |
| WbsItemId | bigint | ✓ |  | → `prj.WbsItem` |
| BoqItemId | bigint | ✓ |  | → `est.BoqItem` |
| ContractId | bigint | ✓ |  | → `ctr.Contract` |
| EntryDate | date |  |  |  |
| Quantity | decimal(19,6) |  | 0 |  |
| ProgressPercent | decimal(9,4) | ✓ |  |  |
| SiteDiaryId | bigint | ✓ |  | → `ops.SiteDiary` |
| ReportedBy | bigint |  |  | → `core.AppUser` |
| VerifiedBy | bigint | ✓ |  | → `core.AppUser` |
| Note | nvarchar(2000) | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · SUBMITTED · VERIFIED · REJECTED |

**Check:** `WbsItemId IS NOT NULL OR BoqItemId IS NOT NULL`; `Quantity >= 0`

### `ops.QualityInspection` <sub>biz</sub>
Kiểm tra chất lượng (vật tư đầu vào, công việc, điểm dừng)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| ProjectId | bigint |  |  | → `prj.Project` |
| InspectionNo | nvarchar(50) |  |  |  |
| InspectionType | nvarchar(30) |  |  | MATERIAL_INCOMING · WORK · HOLD_POINT · FINAL |
| WbsItemId | bigint | ✓ |  | → `prj.WbsItem` |
| StockDocumentId | bigint | ✓ |  | → `inv.StockDocument` |
| InspectionDate | date |  |  |  |
| InspectorUserId | bigint |  |  | → `core.AppUser` |
| Findings | nvarchar(max) | ✓ |  |  |
| Result | nvarchar(30) |  | 'PENDING' | PENDING · PASS · FAIL · CONDITIONAL |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · DONE |

**Unique:** (ProjectId, InspectionNo)

### `ops.NonConformance` <sub>biz</sub>
Phiếu không phù hợp (NCR)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| ProjectId | bigint |  |  | → `prj.Project` |
| InspectionId | bigint | ✓ |  | → `ops.QualityInspection` |
| NcrNo | nvarchar(50) |  |  |  |
| Description | nvarchar(max) |  |  |  |
| Severity | nvarchar(30) |  |  | MINOR · MAJOR · CRITICAL |
| ResponsiblePartnerId | bigint | ✓ |  | → `core.Partner` |
| DueDate | date | ✓ |  |  |
| ClosedAt | datetime2(3) | ✓ |  |  |
| Status | nvarchar(30) |  | 'OPEN' | OPEN · IN_PROGRESS · CLOSED |

**Unique:** (ProjectId, NcrNo)

### `ops.SafetyRecord` <sub>biz</sub>
An toàn lao động (kiểm tra, huấn luyện, vi phạm)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| ProjectId | bigint |  |  | → `prj.Project` |
| RecordType | nvarchar(30) |  |  | INSPECTION · TOOLBOX_TALK · VIOLATION · TRAINING · PERMIT |
| RecordDate | date |  |  |  |
| Description | nvarchar(max) |  |  |  |
| Severity | nvarchar(30) | ✓ |  | LOW · MEDIUM · HIGH |
| ResponsiblePartnerId | bigint | ✓ |  | → `core.Partner` |
| CorrectiveAction | nvarchar(max) | ✓ |  |  |
| Status | nvarchar(30) |  | 'OPEN' | OPEN · CLOSED |

### `ops.Incident` <sub>biz</sub>
Sự cố công trường

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| ProjectId | bigint |  |  | → `prj.Project` |
| IncidentNo | nvarchar(50) |  |  |  |
| IncidentAt | datetime2(3) |  |  |  |
| IncidentType | nvarchar(30) |  |  | ACCIDENT · NEAR_MISS · DAMAGE · ENVIRONMENT · QUALITY · OTHER |
| Severity | nvarchar(30) |  |  | LOW · MEDIUM · HIGH · CRITICAL |
| Location | nvarchar(255) | ✓ |  |  |
| Description | nvarchar(max) |  |  |  |
| InjuredCount | int |  | 0 |  |
| RootCause | nvarchar(max) | ✓ |  |  |
| CorrectiveAction | nvarchar(max) | ✓ |  |  |
| ReportedBy | bigint |  |  | → `core.AppUser` |
| Status | nvarchar(30) |  | 'REPORTED' | REPORTED · INVESTIGATING · RESOLVED · CLOSED |

**Unique:** (ProjectId, IncidentNo)

### `ops.SitePhoto` <sub>log</sub>
Ảnh hiện trường (tệp lưu ở doc.Document, có GPS)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ProjectId | bigint |  |  | → `prj.Project` |
| DocumentId | bigint |  |  | → `doc.Document` |
| TakenAt | datetime2(3) | ✓ |  |  |
| Latitude | decimal(9,6) | ✓ |  |  |
| Longitude | decimal(9,6) | ✓ |  |  |
| Caption | nvarchar(500) | ✓ |  |  |
| WbsItemId | bigint | ✓ |  | → `prj.WbsItem` |
| SiteDiaryId | bigint | ✓ |  | → `ops.SiteDiary` |
| IncidentId | bigint | ✓ |  | → `ops.Incident` |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |

## M12 – Nghiệm thu, khối lượng & hồ sơ thanh toán (`acp`, giai đoạn 4)

### `acp.Acceptance` <sub>biz</sub>
Biên bản nghiệm thu (nội bộ, thầu phụ, chủ đầu tư, giai đoạn, vật tư)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| AcceptanceNo | nvarchar(50) |  |  |  |
| AcceptanceType | nvarchar(30) |  |  | WORK · STAGE · MATERIAL_INCOMING · SUBCONTRACTOR · INVESTOR |
| ProjectId | bigint |  |  | → `prj.Project` |
| ContractId | bigint | ✓ |  | → `ctr.Contract` |
| PartnerId | bigint | ✓ |  | → `core.Partner` |
| MilestoneId | bigint | ✓ |  | → `prj.Milestone` |
| WbsItemId | bigint | ✓ |  | → `prj.WbsItem` |
| InspectionId | bigint | ✓ |  | → `ops.QualityInspection` |
| PeriodFrom | date | ✓ |  |  |
| PeriodTo | date | ✓ |  |  |
| AcceptanceDate | date |  |  |  |
| IsInternal | bit |  | 0 |  |
| TotalAmount | decimal(19,4) |  | 0 |  |
| WorkflowInstanceId | bigint | ✓ |  | → `wf.WorkflowInstance` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · APPROVED · REJECTED · CANCELLED |

**Unique:** (CompanyId, AcceptanceNo)

**Check:** `AcceptanceType NOT IN ('SUBCONTRACTOR','INVESTOR') OR ContractId IS NOT NULL`

### `acp.AcceptanceLine` <sub>line</sub>
Khối lượng nghiệm thu kỳ này (đối chiếu HĐ & lũy kế kỳ trước)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| AcceptanceId | bigint |  |  | → `acp.Acceptance` |
| BoqItemId | bigint |  |  | → `est.BoqItem` |
| ContractLineId | bigint | ✓ |  | → `ctr.ContractLine` |
| ContractQuantity | decimal(19,6) |  | 0 |  |
| PreviousQuantity | decimal(19,6) |  | 0 |  |
| CurrentQuantity | decimal(19,6) |  |  |  |
| UnitPrice | decimal(19,4) |  | 0 |  |
| VariationLineId | bigint | ✓ |  | → `ctr.VariationLine` |
| Note | nvarchar(500) | ✓ |  |  |
| CumulativeQuantity | computed | | | `CAST(PreviousQuantity + CurrentQuantity AS decimal(19,6)) PERSISTED` |
| AmountDecimals | tinyint | ✓ |  | V097: số lẻ của loại tiền (hợp đồng, không có thì dự án) – NULL = dòng trước V097 (không làm tròn); CHECK ≤ 4 |
| Amount | computed | | | V097: `CAST(CASE WHEN AmountDecimals IS NULL THEN CurrentQuantity * UnitPrice ELSE ROUND(CurrentQuantity * UnitPrice, AmountDecimals) END AS decimal(19,4)) PERSISTED` (trước V097: `CAST(CurrentQuantity * UnitPrice AS decimal(19,4))`) |

**Unique:** (AcceptanceId, BoqItemId)

**Check:** `CurrentQuantity > 0`

### `acp.PaymentClaim` <sub>biz</sub>
Hồ sơ đề nghị thanh toán theo kỳ (IPC) – thu CĐT hoặc trả thầu phụ

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| ClaimNo | nvarchar(50) |  |  |  |
| ContractId | bigint |  |  | → `ctr.Contract` |
| ProjectId | bigint |  |  | → `prj.Project` |
| Direction | nvarchar(30) |  |  | RECEIVABLE · PAYABLE |
| PeriodNo | int |  |  |  |
| ClaimDate | date |  |  |  |
| GrossAmount | decimal(19,4) |  | 0 |  |
| AdvanceRecovery | decimal(19,4) |  | 0 |  |
| RetentionAmount | decimal(19,4) |  | 0 |  |
| Deductions | decimal(19,4) |  | 0 |  |
| VatAmount | decimal(19,4) |  | 0 |  |
| CertifiedAmount | decimal(19,4) | ✓ |  |  |
| CertifiedDate | date | ✓ |  |  |
| WorkflowInstanceId | bigint | ✓ |  | → `wf.WorkflowInstance` |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · SUBMITTED · CERTIFIED · REJECTED · CANCELLED |
| NetAmount | computed | | | `CAST(GrossAmount - AdvanceRecovery - RetentionAmount - Deductions + VatAmount AS decimal(19,4)) PERSISTED` |

**Unique:** (CompanyId, ClaimNo); (ContractId, PeriodNo)

### `acp.PaymentClaimAcceptance` <sub>line</sub>
Biên bản nghiệm thu đưa vào hồ sơ thanh toán (mỗi biên bản chỉ được thanh toán 1 lần)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ClaimId | bigint |  |  | → `acp.PaymentClaim` |
| AcceptanceId | bigint |  |  | → `acp.Acceptance` |
| Amount | decimal(19,4) |  |  |  |

**Unique:** (AcceptanceId)

### `acp.FinalSettlement` <sub>biz</sub>
Hồ sơ quyết toán hợp đồng

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| ContractId | bigint |  |  | → `ctr.Contract` |
| SettlementDate | date |  |  |  |
| ContractValue | decimal(19,4) |  |  |  |
| VariationValue | decimal(19,4) |  |  |  |
| AcceptedValue | decimal(19,4) |  |  |  |
| PaidValue | decimal(19,4) |  |  |  |
| RetentionValue | decimal(19,4) |  |  |  |
| FinalValue | decimal(19,4) |  |  |  |
| WorkflowInstanceId | bigint | ✓ |  | → `wf.WorkflowInstance` |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · APPROVED |

**Unique:** (ContractId)

## M15 – Thiết bị & tài sản (`eqp`, giai đoạn 4)

### `eqp.Equipment` <sub>biz</sub>
Máy móc, phương tiện, công cụ dụng cụ

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| EquipmentCode | nvarchar(50) |  |  |  |
| EquipmentName | nvarchar(255) |  |  |  |
| EquipmentType | nvarchar(30) |  |  | MACHINE · VEHICLE · TOOL · OTHER |
| CategoryId | bigint | ✓ |  | → `core.LookupValue` |
| Model | nvarchar(100) | ✓ |  |  |
| SerialNo | nvarchar(100) | ✓ |  |  |
| PlateNo | nvarchar(30) | ✓ |  |  |
| OwnershipType | nvarchar(30) |  |  | OWNED · RENTED · LEASED |
| OwnerPartnerId | bigint | ✓ |  | → `core.Partner` |
| PurchaseDate | date | ✓ |  |  |
| PurchaseCost | decimal(19,4) |  | 0 |  |
| UsefulLifeMonths | int | ✓ |  |  |
| ResidualValue | decimal(19,4) |  | 0 |  |
| CurrentProjectId | bigint | ✓ |  | → `prj.Project` |
| Condition | nvarchar(30) |  | 'AVAILABLE' | AVAILABLE · IN_USE · MAINTENANCE · BROKEN · DISPOSED |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · DISPOSED |

**Unique:** (CompanyId, EquipmentCode)

**Check:** `OwnershipType = 'OWNED' OR OwnerPartnerId IS NOT NULL`

### `eqp.Assignment` <sub>line</sub>
Cấp phát / điều chuyển thiết bị về dự án

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| EquipmentId | bigint |  |  | → `eqp.Equipment` |
| ProjectId | bigint |  |  | → `prj.Project` |
| FromDate | date |  |  |  |
| ToDate | date | ✓ |  |  |
| DailyRate | decimal(19,4) |  | 0 |  |
| ResponsibleUserId | bigint | ✓ |  | → `core.AppUser` |
| Status | nvarchar(30) |  | 'PLANNED' | PLANNED · ACTIVE · RETURNED |

**Check:** `ToDate IS NULL OR ToDate >= FromDate`

### `eqp.Maintenance` <sub>line</sub>
Bảo trì / sửa chữa

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| EquipmentId | bigint |  |  | → `eqp.Equipment` |
| MaintenanceType | nvarchar(30) |  |  | PREVENTIVE · REPAIR · INSPECTION |
| PlannedDate | date | ✓ |  |  |
| PerformedDate | date | ✓ |  |  |
| VendorPartnerId | bigint | ✓ |  | → `core.Partner` |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| Cost | decimal(19,4) |  | 0 |  |
| MeterReading | decimal(18,4) | ✓ |  |  |
| Description | nvarchar(2000) | ✓ |  |  |
| Status | nvarchar(30) |  | 'PLANNED' | PLANNED · DONE · CANCELLED |

### `eqp.UsageLog` <sub>line</sub>
Nhật ký sử dụng (giờ máy, nhiên liệu)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| EquipmentId | bigint |  |  | → `eqp.Equipment` |
| ProjectId | bigint |  |  | → `prj.Project` |
| UsageDate | date |  |  |  |
| Hours | decimal(18,4) |  | 0 |  |
| FuelLiters | decimal(18,4) |  | 0 |  |
| OperatorName | nvarchar(150) | ✓ |  |  |
| Note | nvarchar(500) | ✓ |  |  |

**Unique:** (EquipmentId, ProjectId, UsageDate)

### `eqp.Depreciation` <sub>line</sub>
Khấu hao theo kỳ

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| EquipmentId | bigint |  |  | → `eqp.Equipment` |
| FiscalPeriodId | bigint |  |  | → `core.FiscalPeriod` |
| Amount | decimal(19,4) |  |  |  |
| AccumulatedAmount | decimal(19,4) |  |  |  |

**Unique:** (EquipmentId, FiscalPeriodId)

### `eqp.OperatingCost` <sub>line</sub>
Chi phí vận hành phân bổ dự án

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| EquipmentId | bigint |  |  | → `eqp.Equipment` |
| ProjectId | bigint |  |  | → `prj.Project` |
| CostDate | date |  |  |  |
| CostType | nvarchar(30) |  |  | FUEL · RENTAL · REPAIR · OPERATOR · TRANSPORT · OTHER |
| Amount | decimal(19,4) |  |  |  |
| Description | nvarchar(500) | ✓ |  |  |

**Check:** `Amount >= 0`

## M13 – Tài chính & chi phí dự án (`fin`, giai đoạn 5)

### `fin.Budget` <sub>biz</sub>
Ngân sách dự án có phiên bản

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| ProjectId | bigint |  |  | → `prj.Project` |
| BudgetNo | nvarchar(50) |  |  |  |
| VersionNo | int |  | 1 |  |
| BudgetType | nvarchar(30) |  |  | ORIGINAL · REVISED |
| EstimateId | bigint | ✓ |  | → `est.Estimate` |
| TotalAmount | decimal(19,4) |  | 0 |  |
| IsCurrent | bit |  | 0 |  |
| WorkflowInstanceId | bigint | ✓ |  | → `wf.WorkflowInstance` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · APPROVED · REJECTED · SUPERSEDED |

**Unique:** (ProjectId, VersionNo); (ProjectId) WHERE IsDeleted = 0 AND IsCurrent = 1

### `fin.BudgetLine` <sub>line</sub>
Ngân sách theo mã chi phí / WBS

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| BudgetId | bigint |  |  | → `fin.Budget` |
| CostCodeId | bigint |  |  | → `est.CostCode` |
| WbsItemId | bigint | ✓ |  | → `prj.WbsItem` |
| Description | nvarchar(500) | ✓ |  |  |
| Amount | decimal(19,4) |  |  |  |

**Unique:** (BudgetId, CostCodeId, WbsItemId)

**Check:** `Amount >= 0`

### `fin.ApInvoice` <sub>biz</sub>
Hóa đơn đầu vào (NCC, thầu phụ, dịch vụ)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| InvoiceNo | nvarchar(50) |  |  |  |
| InvoiceSeries | nvarchar(20) | ✓ |  |  |
| InvoiceDate | date |  |  |  |
| PartnerId | bigint |  |  | → `core.Partner` |
| ProjectId | bigint |  |  | → `prj.Project` |
| ContractId | bigint | ✓ |  | → `ctr.Contract` |
| PoId | bigint | ✓ |  | → `pur.PurchaseOrder` |
| PaymentClaimId | bigint | ✓ |  | → `acp.PaymentClaim` (V060: hồ sơ PAYABLE đã xác nhận; CHECK không cùng `PoId`) |
| OutsideContract | bit |  | 0 | V060: xác nhận hóa đơn ngoài hợp đồng chi phí |
| SubtotalAmount | decimal(19,4) |  |  |  |
| VatAmount | decimal(19,4) |  | 0 |  |
| DueDate | date | ✓ |  |  |
| FiscalPeriodId | bigint | ✓ |  | → `core.FiscalPeriod` |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · POSTED · CANCELLED |
| TotalAmount | computed | | | `CAST(SubtotalAmount + VatAmount AS decimal(19,4)) PERSISTED` |

**Unique:** (PartnerId, InvoiceSeries, InvoiceNo)

### `fin.ArInvoice` <sub>biz</sub>
Hóa đơn đầu ra (chủ đầu tư)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| InvoiceNo | nvarchar(50) |  |  |  |
| InvoiceSeries | nvarchar(20) | ✓ |  |  |
| InvoiceDate | date |  |  |  |
| PartnerId | bigint |  |  | → `core.Partner` |
| ProjectId | bigint |  |  | → `prj.Project` |
| ContractId | bigint | ✓ |  | → `ctr.Contract` |
| PaymentClaimId | bigint | ✓ |  | → `acp.PaymentClaim` |
| SubtotalAmount | decimal(19,4) |  |  |  |
| VatAmount | decimal(19,4) |  | 0 |  |
| DueDate | date | ✓ |  |  |
| FiscalPeriodId | bigint | ✓ |  | → `core.FiscalPeriod` |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · POSTED · CANCELLED |
| TotalAmount | computed | | | `CAST(SubtotalAmount + VatAmount AS decimal(19,4)) PERSISTED` |

**Unique:** (CompanyId, InvoiceSeries, InvoiceNo)

### `fin.Payable` <sub>biz</sub>
CÔNG NỢ PHẢI TRẢ – sổ duy nhất; mỗi nguồn sinh tối đa 1 khoản (chặn trùng bằng unique)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| PayableNo | nvarchar(50) |  |  |  |
| PartnerId | bigint |  |  | → `core.Partner` |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| ContractId | bigint | ✓ |  | → `ctr.Contract` |
| SourceType | nvarchar(30) |  |  | AP_INVOICE · PAYMENT_CLAIM · ADVANCE · RETENTION_RELEASE · EXPENSE · OTHER |
| ApInvoiceId | bigint | ✓ |  | → `fin.ApInvoice` |
| PaymentClaimId | bigint | ✓ |  | → `acp.PaymentClaim` |
| PaymentTermId | bigint | ✓ |  | → `ctr.PaymentTerm` |
| Description | nvarchar(1000) |  |  |  |
| Amount | decimal(19,4) |  |  |  |
| ScheduledAmount | decimal(19,4) |  | 0 |  |
| PaidAmount | decimal(19,4) |  | 0 |  |
| DueDate | date |  |  |  |
| Status | nvarchar(30) |  | 'OPEN' | OPEN · PARTIALLY_PAID · PAID · CANCELLED |
| OpenAmount | computed | | | `CAST(Amount - PaidAmount AS decimal(19,4)) PERSISTED` |

**Unique:** (CompanyId, PayableNo); (ApInvoiceId) WHERE ApInvoiceId IS NOT NULL AND IsDeleted = 0; (PaymentClaimId) WHERE PaymentClaimId IS NOT NULL AND IsDeleted = 0; (PaymentTermId, SourceType) WHERE PaymentTermId IS NOT NULL AND IsDeleted = 0

**Check:** `Amount > 0`; `PaidAmount >= 0`; `ScheduledAmount >= 0`; `PaidAmount + ScheduledAmount <= Amount`; `SourceType <> 'AP_INVOICE' OR ApInvoiceId IS NOT NULL`; `SourceType <> 'PAYMENT_CLAIM' OR PaymentClaimId IS NOT NULL`

### `fin.Receivable` <sub>biz</sub>
CÔNG NỢ PHẢI THU

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| ReceivableNo | nvarchar(50) |  |  |  |
| PartnerId | bigint |  |  | → `core.Partner` |
| ProjectId | bigint |  |  | → `prj.Project` |
| ContractId | bigint | ✓ |  | → `ctr.Contract` |
| SourceType | nvarchar(30) |  |  | AR_INVOICE · PAYMENT_CLAIM · ADVANCE · OTHER |
| ArInvoiceId | bigint | ✓ |  | → `fin.ArInvoice` |
| PaymentClaimId | bigint | ✓ |  | → `acp.PaymentClaim` |
| Description | nvarchar(1000) |  |  |  |
| Amount | decimal(19,4) |  |  |  |
| ReceivedAmount | decimal(19,4) |  | 0 |  |
| DueDate | date |  |  |  |
| Status | nvarchar(30) |  | 'OPEN' | OPEN · PARTIALLY_RECEIVED · RECEIVED · CANCELLED |
| OpenAmount | computed | | | `CAST(Amount - ReceivedAmount AS decimal(19,4)) PERSISTED` |

**Unique:** (CompanyId, ReceivableNo); (ArInvoiceId) WHERE ArInvoiceId IS NOT NULL AND IsDeleted = 0; (PaymentClaimId) WHERE PaymentClaimId IS NOT NULL AND IsDeleted = 0

**Check:** `Amount > 0`; `ReceivedAmount BETWEEN 0 AND Amount`

### `fin.ProjectLedger` <sub>log</sub>
Sổ chi phí/doanh thu dự án: COMMITTED / INCURRED / SETTLED – unique theo nguồn để không ghi trùng

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| ProjectId | bigint |  |  | → `prj.Project` |
| Category | nvarchar(30) |  |  | COST · REVENUE |
| Stage | nvarchar(30) |  |  | COMMITTED · INCURRED · SETTLED |
| CostCodeId | bigint | ✓ |  | → `est.CostCode` |
| WbsItemId | bigint | ✓ |  | → `prj.WbsItem` |
| PartnerId | bigint | ✓ |  | → `core.Partner` |
| EntryDate | date |  |  |  |
| Amount | decimal(19,4) |  |  |  |
| SourceType | nvarchar(50) |  |  |  |
| SourceId | bigint |  |  |  |
| SourceLineId | bigint |  | 0 |  |
| FiscalPeriodId | bigint | ✓ |  | → `core.FiscalPeriod` |
| ReversalOfId | bigint | ✓ |  | → `fin.ProjectLedger` |
| Description | nvarchar(500) | ✓ |  |  |

**Unique:** (TenantId, Category, Stage, SourceType, SourceId, SourceLineId, ReversalOfId)

### `fin.CostForecast` <sub>line</sub>
Dự báo chi phí còn lại (ETC) theo mã chi phí

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ProjectId | bigint |  |  | → `prj.Project` |
| CostCodeId | bigint |  |  | → `est.CostCode` |
| ForecastDate | date |  |  |  |
| EstimateToComplete | decimal(19,4) |  |  |  |
| Note | nvarchar(1000) | ✓ |  |  |

**Unique:** (ProjectId, CostCodeId, ForecastDate)

### `fin.LaborCostImport` <sub>line</sub>
Chi phí nhân công nhận từ HrOnline (không tính lương tại CONBASE)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ProjectId | bigint |  |  | → `prj.Project` |
| FiscalPeriodId | bigint |  |  | → `core.FiscalPeriod` |
| HrOnlineBatchRef | nvarchar(100) |  |  |  |
| EmployeeCount | int |  |  |  |
| Amount | decimal(19,4) |  |  |  |
| ImportedAt | datetime2(3) |  |  |  |

**Unique:** (ProjectId, FiscalPeriodId, HrOnlineBatchRef)

## M14 – Kế hoạch thanh toán tuần & ngân hàng (`pay`, giai đoạn 5)

### `pay.BankAccount` <sub>biz</sub>
Tài khoản ngân hàng doanh nghiệp

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| AccountCode | nvarchar(50) |  |  |  |
| BankName | nvarchar(150) |  |  |  |
| BankBranch | nvarchar(150) | ✓ |  |  |
| AccountNo | nvarchar(50) |  |  |  |
| AccountName | nvarchar(150) |  |  |  |
| CurrencyId | bigint |  |  | → `core.Currency` |
| OpeningBalance | decimal(19,4) |  | 0 |  |
| OpeningDate | date |  |  |  |
| MinimumBalance | decimal(19,4) |  | 0 |  |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · CLOSED |

**Unique:** (CompanyId, AccountCode); (CompanyId, BankName, AccountNo)

### `pay.BankTransaction` <sub>biz</sub>
Giao dịch tiền vào/ra (nhập tay, import sao kê, API ngân hàng)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| BankAccountId | bigint |  |  | → `pay.BankAccount` |
| TxnDate | date |  |  |  |
| Direction | nvarchar(30) |  |  | IN · OUT |
| Amount | decimal(19,4) |  |  |  |
| Description | nvarchar(1000) | ✓ |  |  |
| CounterpartyName | nvarchar(255) | ✓ |  |  |
| Reference | nvarchar(100) | ✓ |  |  |
| ExternalRef | nvarchar(100) | ✓ |  |  |
| Source | nvarchar(30) |  | 'MANUAL' | MANUAL · STATEMENT_IMPORT · BANK_API |
| PaymentVoucherId | bigint | ✓ |  | → `pay.PaymentVoucher` |
| ReceivableId | bigint | ✓ |  | → `fin.Receivable` |
| IsReconciled | bit |  | 0 |  |
| Status | nvarchar(30) |  | 'POSTED' | POSTED · VOID |

**Unique:** (BankAccountId, ExternalRef) WHERE ExternalRef IS NOT NULL AND IsDeleted = 0

**Check:** `Amount > 0`

### `pay.PaymentPlan` <sub>biz</sub>
Kế hoạch thanh toán tuần

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| PlanNo | nvarchar(50) |  |  |  |
| WeekYear | smallint |  |  |  |
| WeekNo | smallint |  |  |  |
| WeekStart | date |  |  |  |
| WeekEnd | date |  |  |  |
| TotalProposed | decimal(19,4) |  | 0 |  |
| TotalApproved | decimal(19,4) |  | 0 |  |
| Note | nvarchar(2000) | ✓ |  |  |
| WorkflowInstanceId | bigint | ✓ |  | → `wf.WorkflowInstance` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · APPROVED · REJECTED · EXECUTING · CLOSED · CANCELLED |

**Unique:** (CompanyId, PlanNo); (CompanyId, WeekYear, WeekNo) WHERE IsDeleted = 0 AND Status <> 'CANCELLED'

**Check:** `WeekNo BETWEEN 1 AND 53`; `WeekEnd >= WeekStart`

### `pay.PaymentPlanLine` <sub>line</sub>
Khoản đề xuất thanh toán (giữ chỗ ScheduledAmount trên Payable)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| PlanId | bigint |  |  | → `pay.PaymentPlan` |
| LineNo | int |  |  |  |
| PayableId | bigint |  |  | → `fin.Payable` |
| PartnerId | bigint |  |  | → `core.Partner` |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| ContractId | bigint | ✓ |  | → `ctr.Contract` |
| Description | nvarchar(1000) |  |  |  |
| OpenAmountSnapshot | decimal(19,4) |  |  |  |
| ProposedAmount | decimal(19,4) |  |  |  |
| ApprovedAmount | decimal(19,4) | ✓ |  |  |
| DueDate | date |  |  |  |
| Priority | nvarchar(30) |  | 'NORMAL' | CRITICAL · HIGH · NORMAL · LOW |
| SourceBankAccountId | bigint | ✓ |  | → `pay.BankAccount` |
| ProposedBy | bigint |  |  | → `core.AppUser` |
| Status | nvarchar(30) |  | 'PROPOSED' | PROPOSED · APPROVED · REJECTED · DEFERRED · PAID · CANCELLED |

**Unique:** (PlanId, LineNo); (PlanId, PayableId)

**Check:** `ProposedAmount > 0`; `ApprovedAmount IS NULL OR (ApprovedAmount >= 0 AND ApprovedAmount <= ProposedAmount)`

### `pay.PaymentOrder` <sub>biz</sub>
Lệnh chi / UNC sinh khi kế hoạch được duyệt (chưa phải đã chi)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| OrderNo | nvarchar(50) |  |  |  |
| PlanLineId | bigint |  |  | → `pay.PaymentPlanLine` |
| PayableId | bigint |  |  | → `fin.Payable` |
| PartnerId | bigint |  |  | → `core.Partner` |
| PartnerBankAccountId | bigint | ✓ |  | → `core.PartnerBankAccount` |
| BankAccountId | bigint |  |  | → `pay.BankAccount` |
| Amount | decimal(19,4) |  |  |  |
| BankReference | nvarchar(100) | ✓ |  |  |
| SentAt | datetime2(3) | ✓ |  |  |
| ConfirmedAt | datetime2(3) | ✓ |  |  |
| ConfirmedBy | bigint | ✓ |  | → `core.AppUser` |
| FailureReason | nvarchar(1000) | ✓ |  |  |
| Status | nvarchar(30) |  | 'CREATED' | CREATED · SENT_TO_BANK · CONFIRMED · FAILED · CANCELLED |

**Unique:** (CompanyId, OrderNo); (PlanLineId) WHERE IsDeleted = 0 AND Status <> 'CANCELLED' AND Status <> 'FAILED'

**Check:** `Amount > 0`

### `pay.PaymentVoucher` <sub>biz</sub>
Chứng từ chi (ghi sổ khi lệnh chi được xác nhận thành công)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint |  |  | → `core.Company` |
| VoucherNo | nvarchar(50) |  |  |  |
| PaymentOrderId | bigint |  |  | → `pay.PaymentOrder` |
| VoucherDate | date |  |  |  |
| Amount | decimal(19,4) |  |  |  |
| FiscalPeriodId | bigint | ✓ |  | → `core.FiscalPeriod` |
| Description | nvarchar(1000) | ✓ |  |  |
| PostedAt | datetime2(3) | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · POSTED · CANCELLED |

**Unique:** (CompanyId, VoucherNo); (PaymentOrderId) WHERE IsDeleted = 0 AND Status <> 'CANCELLED'

**Check:** `Amount > 0`

## M18 – Dynamic Dashboard & Report Builder (`rpt`, giai đoạn 6)

### `rpt.DataSource` <sub>sys</sub>
Whitelist nguồn dữ liệu (chỉ VIEW rpt.vw_*), cột Tenant/Company/Project dùng để ép phạm vi

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| SourceCode | nvarchar(50) |  |  |  |
| DisplayName | nvarchar(255) |  |  |  |
| ViewName | nvarchar(128) |  |  |  |
| ModuleCode | nvarchar(50) |  |  |  |
| RequiredPermission | nvarchar(150) |  |  |  |
| TenantColumn | nvarchar(128) |  | 'TenantId' |  |
| CompanyColumn | nvarchar(128) | ✓ |  |  |
| ProjectColumn | nvarchar(128) | ✓ |  |  |
| MaxRows | int |  | 10000 |  |
| IsActive | bit |  | 1 |  |

**Unique:** (SourceCode)

**Check:** `ViewName LIKE 'rpt.vw[_]%'`

### `rpt.DataSourceField` <sub>sys</sub>
Whitelist trường & phép tổng hợp được phép

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| DataSourceId | bigint |  |  | → `rpt.DataSource` |
| FieldCode | nvarchar(50) |  |  |  |
| ColumnName | nvarchar(128) |  |  |  |
| DisplayName | nvarchar(255) |  |  |  |
| DataType | nvarchar(30) |  |  | STRING · NUMBER · MONEY · DATE · DATETIME · BOOL |
| IsFilterable | bit |  | 1 |  |
| IsGroupable | bit |  | 1 |  |
| AllowedAggregates | nvarchar(100) |  | '' |  |
| SortOrder | int |  | 0 |  |

**Unique:** (DataSourceId, FieldCode)

### `rpt.DataSourceJoin` <sub>sys</sub>
Các phép JOIN được phép giữa nguồn

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| LeftSourceId | bigint |  |  | → `rpt.DataSource` |
| RightSourceId | bigint |  |  | → `rpt.DataSource` |
| LeftFieldId | bigint |  |  | → `rpt.DataSourceField` |
| RightFieldId | bigint |  |  | → `rpt.DataSourceField` |
| JoinType | nvarchar(30) |  | 'LEFT' | INNER · LEFT |

**Unique:** (LeftSourceId, RightSourceId)

### `rpt.Dashboard` <sub>ten</sub>
Dashboard do người dùng tạo

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| DashboardName | nvarchar(255) |  |  |  |
| Description | nvarchar(1000) | ✓ |  |  |
| OwnerUserId | bigint |  |  | → `core.AppUser` |
| IsShared | bit |  | 0 |  |
| IsDefault | bit |  | 0 |  |
| LayoutJson | nvarchar(max) | ✓ |  |  |

### `rpt.Widget` <sub>line</sub>
Widget (KPI, Bar, Line, Pie, Donut, Area, Table, Pivot, Gauge, Progress, Funnel, Timeline)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| DashboardId | bigint |  |  | → `rpt.Dashboard` |
| Title | nvarchar(255) |  |  |  |
| WidgetType | nvarchar(30) |  |  | KPI · BAR · LINE · PIE · DONUT · AREA · TABLE · PIVOT · GAUGE · PROGRESS · FUNNEL · TIMELINE |
| DataSourceId | bigint |  |  | → `rpt.DataSource` |
| QueryJson | nvarchar(max) |  |  |  |
| VisualJson | nvarchar(max) | ✓ |  |  |
| PosX | int |  | 0 |  |
| PosY | int |  | 0 |  |
| Width | int |  | 4 |  |
| Height | int |  | 3 |  |

### `rpt.Report` <sub>ten</sub>
Báo cáo tự thiết kế

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ReportName | nvarchar(255) |  |  |  |
| Description | nvarchar(1000) | ✓ |  |  |
| DataSourceId | bigint |  |  | → `rpt.DataSource` |
| QueryJson | nvarchar(max) |  |  |  |
| OwnerUserId | bigint |  |  | → `core.AppUser` |
| IsShared | bit |  | 0 |  |

### `rpt.Share` <sub>line</sub>
Chia sẻ dashboard/báo cáo (người xem vẫn bị giới hạn bởi quyền dữ liệu của chính mình)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| DashboardId | bigint | ✓ |  | → `rpt.Dashboard` |
| ReportId | bigint | ✓ |  | → `rpt.Report` |
| UserId | bigint | ✓ |  | → `core.AppUser` |
| RoleId | bigint | ✓ |  | → `core.Role` |
| CanEdit | bit |  | 0 |  |

**Check:** `(DashboardId IS NULL AND ReportId IS NOT NULL) OR (DashboardId IS NOT NULL AND ReportId IS NULL)`; `UserId IS NOT NULL OR RoleId IS NOT NULL`

## AI – AI Gateway & Agents (`ai`, giai đoạn 6)

### `ai.Provider` <sub>ten</sub>
Nhà cung cấp LLM do doanh nghiệp tự cấu hình (API key mã hóa)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ProviderCode | nvarchar(30) |  |  | OPENAI · ANTHROPIC · AZURE_OPENAI · COMPATIBLE |
| DisplayName | nvarchar(255) |  |  |  |
| BaseUrl | nvarchar(500) | ✓ |  |  |
| ApiKeyEncrypted | nvarchar(2000) |  |  |  |
| DefaultModel | nvarchar(100) |  |  |  |
| IsActive | bit |  | 1 |  |

### `ai.UsageBudget` <sub>line</sub>
Ngân sách sử dụng AI theo tháng

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CompanyId | bigint | ✓ |  | → `core.Company` |
| PeriodMonth | nvarchar(7) |  |  |  |
| TokenLimit | bigint | ✓ |  |  |
| CostLimit | decimal(19,4) | ✓ |  |  |
| UsedTokens | bigint |  | 0 |  |
| UsedCost | decimal(19,4) |  | 0 |  |

**Unique:** (TenantId, CompanyId, PeriodMonth)

### `ai.Conversation` <sub>ten</sub>
Hội thoại AI

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| UserId | bigint |  |  | → `core.AppUser` |
| AgentType | nvarchar(30) |  |  | ASSISTANT · PROJECT · PROCUREMENT · FINANCE · DOCUMENT |
| Title | nvarchar(255) | ✓ |  |  |

### `ai.Message` <sub>log</sub>
Tin nhắn & lời gọi công cụ (tool calls chỉ đọc dữ liệu theo quyền người dùng)

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ConversationId | bigint |  |  | → `ai.Conversation` |
| Role | nvarchar(30) |  |  | USER · ASSISTANT · TOOL · SYSTEM |
| Content | nvarchar(max) |  |  |  |
| ToolCallsJson | nvarchar(max) | ✓ |  |  |
| TokensIn | int |  | 0 |  |
| TokensOut | int |  | 0 |  |

### `ai.UsageLog` <sub>log</sub>
Nhật ký sử dụng AI

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ProviderId | bigint |  |  | → `ai.Provider` |
| UserId | bigint | ✓ |  | → `core.AppUser` |
| Model | nvarchar(100) |  |  |  |
| Feature | nvarchar(50) |  |  |  |
| TokensIn | int |  |  |  |
| TokensOut | int |  |  |  |
| Cost | decimal(19,4) |  | 0 |  |

### `ai.ActionProposal` <sub>ten</sub>
Đề xuất hành động của AI – BẮT BUỘC người có quyền xác nhận, không tự thực thi

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ConversationId | bigint | ✓ |  | → `ai.Conversation` |
| ActionType | nvarchar(100) |  |  |  |
| TargetEntity | nvarchar(100) |  |  |  |
| TargetId | bigint | ✓ |  |  |
| PayloadJson | nvarchar(max) |  |  |  |
| Rationale | nvarchar(max) | ✓ |  |  |
| RequiredPermission | nvarchar(150) |  |  |  |
| ConfirmedBy | bigint | ✓ |  | → `core.AppUser` |
| ConfirmedAt | datetime2(3) | ✓ |  |  |
| Status | nvarchar(30) |  | 'PROPOSED' | PROPOSED · CONFIRMED · REJECTED · EXECUTED · EXPIRED |

**Check:** `Status NOT IN ('CONFIRMED','EXECUTED') OR ConfirmedBy IS NOT NULL`

### Phân bổ theo dòng, hạng mục không nhận chi phí, mẫu mã WBS (V069)
- `fin.CostAllocation.SourceLineId bigint NULL` – dòng chứng từ (cùng nghĩa `fin.ProjectLedger.SourceLineId`); NULL = cả chứng từ. Chỉ mục duy nhất `UX_fin_CostAllocation_Version` (ProjectId, SourceType, SourceId, SourceLineId, VersionNo) và `UX_fin_CostAllocation_Active` (… , SourceLineId) WHERE Status = 'ACTIVE'.
- `fin.fn_ProjectCostAllocated` (CREATE OR ALTER, cột như V063): với mỗi bút toán, phân bổ đang áp dụng của **dòng** được ưu tiên hơn của chứng từ; kế thừa hợp đồng chỉ dùng phân bổ cấp chứng từ; `Basis` thêm `LINE`.
- `prj.WbsItem.IsCostBearing bit NOT NULL DEFAULT 1` (`DF_prj_WbsItem_IsCostBearing`).
- Bảng mới `prj.WbsSetting` (CompanyId PK/FK, TenantId FK, CodePattern nvarchar(100) NULL, UpdatedAt, UpdatedBy FK, RowVersion) – mẫu mã WBS theo công ty.

Rollback: `database/rollback/V069__cost_allocation_lines.down.sql` – **từ chối** (THROW 50069) khi có phân bổ theo dòng (`SourceLineId IS NOT NULL`, mọi trạng thái). Nếu không: khôi phục hàm V063, tạo lại hai chỉ mục không có SourceLineId, bỏ cột, bỏ `IsCostBearing` và `prj.WbsSetting` (mất cờ *không nhận chi phí* và mẫu mã). Sao lưu trước, chạy bằng tài khoản migration, xóa dòng V069 trong `dbo.SchemaVersion`, quay lại bản ứng dụng trước V069. Đã thử trên dev.

### Quy đổi đơn vị tính khi mua / nhập kho (V070)
- `inv.StockDocumentLine`: thêm `EntryUomId` (FK `mat.Uom`, chỉ mục lọc), `EntryQuantity decimal(18,4)`, `ConversionFactor decimal(18,6)`; CHECK `CK_inv_StockDocumentLine_Entry` (ba cột cùng có hoặc cùng trống, số > 0). `Quantity` / `UomId` vẫn theo ĐVT cơ sở – tồn kho không đổi cách tính.
- `pur.PurchaseOrderLine.BaseFactor decimal(18,6) NULL` (CHECK > 0) – hệ số của ĐVT đặt hàng so với ĐVT cơ sở, chốt lúc lưu đơn.
- `mat.UomConversion`: khóa duy nhất `UX_mat_UomConversion_1` thành (TenantId, MaterialId, FromUomId, ToUomId); chỉ mục `IX_mat_UomConversion_MaterialId`.

Rollback: `database/rollback/V070__uom_conversion_receipt.down.sql` – **từ chối** (THROW 50070) khi có dòng phiếu kho nhập theo ĐVT khác, dòng đơn hàng có `BaseFactor`, hoặc hai tenant khai cùng một quy đổi. Nếu không: bỏ cột, ràng buộc, chỉ mục mới; khôi phục khóa cũ. Sao lưu trước, chạy bằng tài khoản migration, xóa dòng V070 trong `dbo.SchemaVersion`, quay lại bản ứng dụng trước V070. Đã thử trên dev (xuống → lên).

### Theo dõi số serial (V071)
- `inv.Serial`: thêm `ProjectId` (FK, công trình khi đã xuất), `LastDocumentId` (FK `inv.StockDocument`) – chỉ mục lọc; chỉ mục `IX_inv_Serial_Stock`.
- Bảng mới `inv.StockDocumentLineSerial` (Id, TenantId FK, DocumentLineId FK CASCADE, SerialNo nvarchar(100), SerialId FK NULL, CreatedAt) – duy nhất (DocumentLineId, SerialNo). Lịch sử serial = các dòng phiếu đã ghi sổ chứa serial.

Rollback: `database/rollback/V071__stock_serials.down.sql` – **từ chối** (THROW 50071) khi đã có serial (`inv.Serial` hoặc dòng serial). Nếu không: xóa bảng, cột, chỉ mục mới (số lượng / giá trị tồn kho không bị ảnh hưởng). Đã thử trên dev: xuống → lên (1 migration) → chạy lại (0).

### Nghiệm thu hợp đồng trọn gói theo giai đoạn (V072)
- `acp.AcceptanceLine`: thêm `Description nvarchar(500) NULL`; `BoqItemId` cho phép NULL; khóa duy nhất `UX_acp_AcceptanceLine_1` lọc `WHERE BoqItemId IS NOT NULL`; CHECK `CK_acp_AcceptanceLine_LumpSum` – dòng không có hạng mục phải có mô tả, không gắn dòng hợp đồng, đơn giá = 1 (khối lượng = giá trị giai đoạn).

Rollback: `database/rollback/V072__lump_sum_acceptance.down.sql` – **từ chối** (THROW 50072) khi còn dòng nghiệm thu trọn gói. Nếu không: khôi phục NOT NULL và chỉ mục cũ, bỏ cột. Đã thử chạy xuống / lên trên dev.

### Phát thải vật tư giao thẳng công trình (V073)
- `esg.ActivityRecord`: CHECK `CK_esg_ActivityRecord_SourceType` thêm `DIRECT_DELIVERY` (nguồn = ghép dòng hóa đơn mua ↔ dòng đơn hàng chưa nhập kho).

Rollback: `database/rollback/V073__carbon_direct_delivery.down.sql` – **từ chối** (THROW 50073) khi còn bản ghi `DIRECT_DELIVERY`. Nếu không: khôi phục CHECK cũ. Đã thử chạy xuống / lên trên dev.

### Tùy chọn kế toán và phương pháp khấu hao (V074 – nhóm E)
- `gl.Setting`: thêm `InventoryMethod nvarchar(10) NOT NULL DEFAULT 'PERPETUAL'` (CHECK `PERPETUAL` / `PERIODIC` – kê khai thường xuyên / kiểm kê định kỳ, TK 631) và `FiscalYearStartMonth tinyint NOT NULL DEFAULT 1` (CHECK 1–12 – tháng bắt đầu năm tài chính).
- `eqp.Equipment`: thêm `DepreciationMethod nvarchar(20) NOT NULL DEFAULT 'STRAIGHT_LINE'` và `TotalUnits decimal(18,2) NULL`; CHECK `CK_eqp_Equipment_DepreciationMethod` – phương pháp thuộc `STRAIGHT_LINE` / `DECLINING` (số dư giảm dần có điều chỉnh) / `UNITS` (theo sản lượng – giờ máy), `TotalUnits` NULL hoặc > 0, `UNITS` bắt buộc có `TotalUnits`.
- Không thêm bảng / khóa ngoại. Dữ liệu cũ nhận giá trị mặc định = hành vi trước V074.

Rollback: `database/rollback/V074__accounting_options.down.sql` – **từ chối** (THROW 50074) khi có công ty dùng kiểm kê định kỳ / năm tài chính không bắt đầu tháng 1, hoặc thiết bị dùng phương pháp khấu hao khác đường thẳng / có `TotalUnits`. Nếu không: bỏ ràng buộc, mặc định, cột. Đã thử trên dev (xuống → lên → chạy lại 0).

### Quản lý công việc – công việc lõi (V084)
Mở rộng bảng có sẵn `prj.ProjectTask` (không tạo bảng công việc thứ hai):
- Cột mới: `TaskNo nvarchar(30)` (duy nhất theo công ty khi có, `UX_prj_ProjectTask_TaskNo`), `ParentTaskId` (FK chính nó, CHECK không tự làm cha), `StatusCode nvarchar(30) NOT NULL` (điền từ `Status`), `StartDate`, `ActualStart`, `ProgressPercent decimal(5,2)` 0–100, `EstimatedHours decimal(9,2)` 0–100000, `SortOrder`, `ReminderAt`, `ReminderSentAt`, `OverdueNotifiedOn`, `RequiresApproval bit`. CHECK ngày bắt đầu ≤ hạn. Chỉ mục: ParentTaskId, (ProjectId, StatusCode), WbsItemId, ReminderAt (lọc chưa gửi).
- `Status` giữ 4 nhóm cố định, luôn bằng `prj.TaskStatus.Category` của `StatusCode`.

Bảng mới (đều có `TenantId` → `core.Tenant`):
| Bảng | Nội dung | Khóa / ràng buộc |
|---|---|---|
| `prj.TaskStatus` | Trạng thái của doanh nghiệp: mã, tên, nhóm (TODO/IN_PROGRESS/DONE/CANCELLED), thứ tự, giới hạn WIP 1–1000, bắt đầu, đang dùng, RowVersion | UQ (TenantId, StatusCode); một trạng thái bắt đầu/tenant (`UX_prj_TaskStatus_Default`); mã chữ hoa/số/_ 2–30 ký tự. Dữ liệu mặc định: Cần làm, Đang làm, Chờ kiểm tra, Hoàn thành, Đã hủy |
| `prj.TaskTransition` | Bước chuyển được phép (không có dòng = tự do) | UQ (FromStatusId, ToStatusId), không tự chuyển về chính nó |
| `prj.TaskStatusHistory` | Lịch sử chuyển trạng thái (từ, đến, ghi chú, người, thời điểm) | Chỉ thêm |
| `prj.TaskMember` | Phối hợp / theo dõi / duyệt (người thực hiện vẫn ở `AssigneeUserId`) | UQ (TaskId, UserId, MemberRole) |
| `prj.TaskChecklistItem` | Mục kiểm tra, người + thời điểm hoàn thành, RowVersion | CHECK IsDone ↔ DoneAt |
| `prj.TaskComment` | Bình luận ≤ 4000 ký tự, `ClientRequestId` chống gửi trùng, xóa mềm, RowVersion | UQ lọc (TenantId, ClientRequestId) |

Khác: `core.Notification.DedupKey nvarchar(200)` + UQ lọc (TenantId, UserId, DedupKey); view `rpt.vw_ProjectTask` + nguồn Report Studio `TASK`. Đính kèm dùng `doc.DocumentLink` (EntityName `prj.ProjectTask`).

Rollback: `database/rollback/V084__work_management_core.down.sql` – **từ chối** (THROW 50084) khi có công việc có mã/công việc cha, thành viên, mục kiểm tra, bình luận hoặc lịch sử trạng thái. Nếu không: bỏ bảng, cột, ràng buộc, chỉ mục, `DedupKey`, view; ngừng nguồn `TASK`. Đã thử trên bản sao DB dev (lên lại → xuống bị chặn → xuống → xuống lại → lên).

### Quản lý công việc – Gantt (V085)
- `prj.ProjectTask.IsMilestone bit NOT NULL DEFAULT 0` + `CK_prj_ProjectTask_Milestone` (mốc: ngày bắt đầu = hạn khi có cả hai).

| Bảng | Nội dung | Khóa / ràng buộc |
|---|---|---|
| `prj.TaskDependency` | Phụ thuộc giữa hai công việc cùng dự án: `TenantId`, `ProjectId`, `PredecessorTaskId`, `SuccessorTaskId`, `DependencyType` FS/SS/FF/SF, `LagDays` −365…365, người/thời điểm tạo | UQ (Predecessor, Successor); CHECK không tự phụ thuộc, loại, trễ; chỉ mục theo dự án và theo công việc sau. Không vòng lặp: kiểm tra ở server trong giao dịch có khóa |
| `prj.TaskBaselineItem` | Ảnh chụp công việc khi lưu phiên bản kế hoạch: `BaselineId` → `prj.WbsBaseline`, `TaskId`, mã, tên, cha, ngày bắt đầu/hạn, mốc, %, trạng thái | UQ (BaselineId, TaskId); chỉ thêm |

Rollback: `database/rollback/V085__work_management_gantt.down.sql` – **từ chối** (THROW 50085) khi có phụ thuộc, dòng ảnh chụp công việc hoặc công việc là mốc; nếu không bỏ 2 bảng, ràng buộc, cột. Đã thử trên bản sao DB dev.


### Quản lý công việc – lịch, tải công việc, bảng giờ công (V086)
Không thêm bảng nhân sự/nghỉ phép: người trong tải công việc là `core.AppUser` nối tại chỗ với `core.HrEmployee` và `core.Department`. Năng lực mặc định dùng lại bảng có sẵn `core.Setting` (khóa `work.capacity`, JSON `{"hoursPerDay":8,"workingDays":[1,2,3,4,5]}`).

| Bảng | Nội dung | Khóa / ràng buộc |
|---|---|---|
| `prj.Timesheet` | Bảng giờ công tuần: `TenantId`, `CompanyId`, `UserId`, `WeekStart` (Thứ Hai), `Status` DRAFT/SUBMITTED/APPROVED/REJECTED, `TotalHours` 0–168, `WorkflowInstanceId` → `wf.WorkflowInstance` (bắt buộc khi SUBMITTED), `SubmittedAt`/`SubmitNote`, `DecidedAt`/`DecidedBy`, `ReopenCount`/`ReopenedAt`/`ReopenedBy`/`ReopenReason`, `RowVersion` | UX (TenantId, CompanyId, UserId, WeekStart); CHECK `WeekStart` là Thứ Hai |
| `prj.TimeEntry` | Giờ công: `TimesheetId`, `UserId`, `TaskId`, `ProjectId` (lưu kèm để lọc phạm vi dự án), `WorkDate`, `Hours` 0,25–24 bước 0,25, `Note` ≤ 500 | UX (TimesheetId, TaskId, WorkDate); CHECK giờ |

Khác: view `rpt.vw_TimeEntry` + nguồn Report Studio `TIMESHEET` (quyền `prj.time.view`); loại chứng từ workflow `TIMESHEET`. 2 bảng mới.

Rollback: `database/rollback/V086__work_management_time.down.sql` (chạy bằng `sqlcmd -b`) – **từ chối** (THROW 50086, không đổi gì) khi đã có bảng giờ, dòng giờ công hoặc yêu cầu duyệt `TIMESHEET`. Nếu không: xóa view, hai bảng, quy trình `TIMESHEET` chưa dùng, khóa `work.capacity`, tắt nguồn báo cáo; sau đó `DELETE dbo.SchemaVersion WHERE Version = 86`. Đã thử trên bản sao (chạy lại up → down bị chặn khi có dữ liệu → down → down lặp lại → up lại).

### Quản lý công việc – mẫu công việc, công việc lặp lại, báo cáo (V087)
- `prj.ProjectTask`: thêm `TemplateId` (công việc tạo từ mẫu), `RecurrenceOccurrenceId` (công việc sinh từ một lần lặp).

| Bảng | Nội dung | Khóa / ràng buộc |
|---|---|---|
| `prj.TaskTemplate` | Mẫu công việc dùng chung toàn doanh nghiệp (tenant), đang dùng/ngừng dùng; sửa có khóa lạc quan `rowVersion` | – |
| `prj.TaskTemplateItem` | Cây công việc của mẫu (tối đa 200 việc, 5 cấp): tên, mô tả, ưu tiên, giờ ước tính, số ngày bắt đầu/hạn tương đối 0…3650, cần duyệt hoàn thành | bắt đầu ≤ hạn |
| `prj.TaskTemplateChecklistItem` | Mục kiểm tra của từng việc trong mẫu (≤ 50 mục/việc) | – |
| `prj.TaskRecurrence` | Lịch lặp: mẫu + dự án + người thực hiện (tùy chọn), kiểu hằng ngày/tuần/tháng, ngày bắt đầu/kết thúc hoặc số lần tối đa, số ngày tạo trước, trạng thái | – |
| `prj.TaskRecurrenceOccurrence` | Một lần lặp đã sinh công việc, ghi cùng giao dịch với các công việc | UNIQUE (RecurrenceId, OccurrenceDate) – job không sinh trùng |

Report Studio: view mới `rpt.vw_TaskStatusChange` (nguồn `TASK_FLOW`), `rpt.vw_TaskDependency` (nguồn `TASK_DEPENDENCY`); `rpt.vw_ProjectTask` được định nghĩa lại (giữ nguyên tên/thứ tự cột V084, thêm cột cuối). 5 bảng mới.

Rollback: `database/rollback/V087__work_management_templates.down.sql` – **từ chối** (THROW 50087, không đổi gì) khi đã có mẫu/lịch/lần lặp/công việc tạo từ mẫu, hoặc báo cáo/dashboard/mẫu Excel/công thức tenant/chính sách trường dùng chỉ số, chiều, nguồn của V087; nếu không thì gỡ toàn bộ và khôi phục `rpt.vw_ProjectTask` của V084.

### Quản lý công việc – lịch làm việc doanh nghiệp (V092)
- `prj.TaskRecurrence`: thêm `HolidayPolicy` (`KEEP`/`SHIFT`/`SKIP`, mặc định `KEEP`, CHECK). `prj.TaskRecurrenceOccurrence`: thêm `TaskDate` (ngày thực tạo việc khi dời; NULL = đúng ngày lặp).

| Bảng | Nội dung | Khóa / ràng buộc |
|---|---|---|
| `prj.WorkCalendarDay` | Ngày nghỉ lễ (`HOLIDAY`, có thể nửa ngày qua `WorkingHours`) và ngày làm bù (`WORKDAY`) của doanh nghiệp; `CompanyId` NULL = cả doanh nghiệp, có giá trị = chỉ công ty đó (thay dòng doanh nghiệp cùng ngày); tên ngày, ghi chú, `RowVersion` | UX (TenantId, ScopeCompanyId = ISNULL(CompanyId,0), CalendarDate); CHECK loại, năm 2000–2100, giờ bước 0,25, ngày nghỉ < 24 giờ |

Không nạp sẵn ngày lễ. 1 bảng mới.

Rollback: `database/rollback/V092__work_calendar.down.sql` – **từ chối** (THROW 50092, không đổi gì) khi đã có ngày trong lịch, lịch lặp không phải `KEEP` hoặc lần lặp có `TaskDate`; nếu không thì xóa bảng và hai cột. Đã thử trên bản sao (chạy lại up → down bị chặn → down → down lặp lại → up lại).

### Quản lý công việc – Trợ lý AI (V088)
- `ai.Setting.WorkAssistEnabled bit NULL` – công tắc theo doanh nghiệp (NULL = theo cấu hình AI chung, 1 = bật, 0 = tắt).

| Bảng | Nội dung | Khóa / ràng buộc |
|---|---|---|
| `ai.WorkDraft` | Bản nháp AI của Quản lý công việc: `TenantId`, `CompanyId`, `ProjectId`, `TaskId?`, `DraftType` (TASK_BREAKDOWN · STATUS_UPDATE · WEEKLY_REPORT · SCHEDULE_REVIEW), `PromptVersion`, `FactsJson` (dữ liệu đã gửi + nguồn), `OutputJson` (kết quả sau kiểm tra), `WarningsJson`, `Status` (DRAFT · APPLIED · DISCARDED), `ProviderId`, `Model`, `TokensIn/Out`, `CreatedBy/At`, `AppliedBy/At`, `AppliedJson` (đúng nội dung đã áp dụng), `DiscardedBy/At`, `RowVersion` | CHECK loại/trạng thái hợp lệ; loại theo công việc phải có `TaskId`; APPLIED phải có người/thời điểm/nội dung áp dụng; DISCARDED phải có người/thời điểm |

Không dùng lại `ai.ActionProposal` vì đó là hàng đợi phê duyệt toàn tenant mà “xác nhận” thực thi nguyên payload; bản nháp ở đây riêng tư, được sửa từng mục và lưu phiên bản prompt + dữ liệu nguồn. 1 bảng mới.

Rollback: `database/rollback/V088__work_management_ai.down.sql` – **từ chối** (THROW 50088, không đổi gì) khi đã có bản nháp hoặc doanh nghiệp đã đặt công tắc; ngược lại xóa `ai.WorkDraft` và cột `ai.Setting.WorkAssistEnabled`; sau đó `DELETE dbo.SchemaVersion WHERE Version = 88`.

### Quản lý công việc – liên kết công việc ↔ bản ghi nghiệp vụ (V089)

| Bảng | Nội dung | Khóa / ràng buộc |
|---|---|---|
| `prj.TaskLink` | Liên kết công việc ↔ bản ghi nghiệp vụ: `Id`, `TenantId`, `CompanyId`, `ProjectId`, `TaskId` → `prj.ProjectTask`, `EntityName` (danh sách trắng 12 loại), `EntityId`, `LinkKind` (`RELATED`/`SOURCE`/`PROGRESS`), `ClientRequestId` (chống tạo trùng khi "Tạo công việc"), `LastSeenStatus`, `LastSeenAt`, `SeenChanges` (trạng thái bản ghi đã thông báo), `CreatedAt`, `CreatedBy`, `RowVersion` | CHECK `CK_prj_TaskLink_Entity`; UQ (TaskId, EntityName, EntityId); UQ lọc (TenantId, ClientRequestId); chỉ mục (TenantId, EntityName, EntityId) cho màn hình bản ghi |

Không sao chép dữ liệu bản ghi; không phải WBS thứ hai (WBS vẫn là `prj.ProjectTask.WbsItemId` → `prj.WbsItem`). 1 bảng mới.

Rollback: `database/rollback/V089__work_management_links.down.sql` – **từ chối** (THROW 50089, không đổi gì) khi bảng có dòng; nếu trống thì xóa bảng. Sau đó xóa dòng 89 trong `dbo.SchemaVersion`. Đã thử trên bản sao DB dev (lên lại → xuống bị chặn khi có dữ liệu → xuống khi trống → xuống lại → lên lại).

### Watermark (V090)

| Bảng | Tương ứng đặc tả §43 | Nội dung |
|---|---|---|
| `sec.WatermarkPolicy` | Security_WatermarkPolicies | Một dòng mỗi doanh nghiệp (`TenantId` duy nhất; `NULL` = mặc định hệ thống, chỉ migration ghi). `CurrentVersionNo`, `UpdatedAt/By`, `RowVersion` (khóa lạc quan). |
| `sec.WatermarkPolicyVersion` | (phiên bản) | Phiên bản không sửa được: `PolicyId`, `TenantId`, `VersionNo` (duy nhất theo policy), `CopyrightText`, `AllowUserEmail/IpAddress/SessionId`, `UiModules` (mã nhóm màn hình hoặc `ALL`), `UiTemplateKey`, `ChangeNote`, `CreatedAt/By`. |
| `sec.WatermarkTemplate` | Security_WatermarkTemplates | Mẫu thuộc một phiên bản: `TemplateKey` (duy nhất trong phiên bản), `ContentText`, `HeaderText`, `FooterText`, `FontFamily`, `FontSize`, `ColorHex`, `Opacity`, `RotationDegrees`, `Position`, `SpacingX/Y`, `LogoAssetId` → `sec.WatermarkAsset`, `Layer` (OVERLAY/BACKGROUND). |
| `sec.WatermarkRule` | Security_WatermarkRules | Quy tắc thuộc một phiên bản: `ScopeType` (SYSTEM…CLASSIFICATION), `ScopeValue`, `Format`, `Purpose` (NULL = tất cả), 9 cột `Enable*` bit NULL (NULL = kế thừa), `TemplateKey`, `Note`, `SortOrder`. |
| `sec.WatermarkAsset` | Security_WatermarkAssets | Logo: `AssetKind` (COMPANY_LOGO/CONBASE_LOGO), `ContentType` image/png\|jpeg, `FileSize` ≤ 1 MB, `Width/Height` ≤ 4096, `StorageKey` (kho tệp, không có URL công khai), `IsArchived`. |

Mọi cột khóa ngoại đều có chỉ mục. Security_ExportPolicies, Security_ExportAuditLogs và Security_DocumentClassifications thuộc Export Security Pipeline (V091), không thuộc V090. 5 bảng mới.

Rollback: `database/rollback/V090__watermark.down.sql` – **từ chối** (THROW 50090, không đổi gì) khi đã có chính sách, phiên bản hoặc logo của doanh nghiệp; khi chạy được xóa 5 bảng `sec.Watermark*`, sau đó `DELETE dbo.SchemaVersion WHERE Version = 90`.

### Export Security Pipeline – phân loại, chính sách và nhật ký xuất (V091)

| Bảng | Mục đích |
|---|---|
| `sec.DocumentClassificationRule` | Quy tắc phân loại (TenantId NULL = cấp hệ thống) theo Module và DocumentType (NULL = cả phân hệ) → PUBLIC/INTERNAL/CONFIDENTIAL/HIGHLY_CONFIDENTIAL. Có VersionNo, IsActive, IsDeleted, RowVersion. Unique (TenantId, Module, DocumentType) khi chưa xóa. |
| `sec.ExportPolicy` | Quy tắc xuất: PolicyAction (ALLOW, DENY, REQUIRE_MFA, REQUIRE_APPROVAL, MAX_ROWS, MAX_FILE_SIZE), RoleId (FK `core.Role`), Module, DocumentType, Classification, ExportFormat, Purpose, LimitValue (CHECK: > 0 với giới hạn, NULL với hành động khác), VersionNo, RowVersion. |
| `sec.ExportPolicyChange` | Lịch sử phiên bản của hai bảng trên: EntityType CLASSIFICATION/POLICY, VersionNo, ChangeType CREATE/UPDATE/DELETE, SnapshotJson, ChangedBy, ChangedAt. |
| `sec.ExportApprovalRequest` | Yêu cầu phê duyệt xuất: RequestNo (YCX-…, unique theo tenant), Fingerprint SHA-256 của phạm vi, phạm vi xuất, Status (PENDING, APPROVED, REJECTED, RETURNED, CANCELLED), WorkflowInstanceId, DecidedAt, ExpiresAt, UsedAt, UsedAuditId. |
| `sec.ExportAuditLog` | Nhật ký xuất **chỉ thêm** (`conbase_runtime` bị DENY UPDATE/DELETE). Ghi người thực hiện (USER/SYSTEM), phân hệ, loại, định dạng, mục đích, mức bảo mật, tên tệp, mã/đối tượng, Result (SUCCESS, DENIED, FAILED, PENDING_APPROVAL), ReasonCode, chính sách và phiên bản, watermark (chính sách, phiên bản, template), Watermarked, số dòng, kích thước, SHA-256, yêu cầu duyệt, ghi chú, IP, UA, thiết bị, phiên, correlation id. Không lưu nội dung. |

- `sec.UserSession.StepUpMethod` (cột mới) – cách xác nhận lại gần nhất (PASSWORD, TOTP…), dùng để phân biệt yếu tố thứ hai.
- Loại chứng từ workflow mới `EXPORT_REQUEST`; quy trình mặc định "Phê duyệt xuất tài liệu" được seed khi khởi động.
- Không migration (kiểm kê xuất tệp, `27-export-inventory.md`): `est.EstimateExport.FileSha256` nay là SHA-256 của tệp **đã giao** (sau watermark nếu có).

5 bảng mới. **Sau V091: 377 bảng nghiệp vụ (không tính `dbo`).**

Rollback: `database/rollback/V091__export_security.down.sql` – **từ chối** (THROW 50091) nếu còn dữ liệu trong 5 bảng; nếu không còn dữ liệu: xóa 5 bảng và cột `StepUpMethod`. Đã thử trên bản sao (chạy lại up → down bị chặn khi có dữ liệu → dọn dữ liệu → down → chạy lại down → up).

### Làm tròn thành tiền nghiệm thu (V097)

- `acp.AcceptanceLine.AmountDecimals` (tinyint NULL, CHECK ≤ 4) – cột mới; ứng dụng ghi số lẻ của loại tiền hợp đồng (không có hợp đồng: loại tiền dự án) khi lập / sửa biên bản.
- `acp.AcceptanceLine.Amount` (cột tính toán, PERSISTED) định nghĩa lại: làm tròn `CurrentQuantity × UnitPrice` tới `AmountDecimals` chữ số (VND: đồng); `AmountDecimals` NULL giữ công thức cũ – dữ liệu trước V097 không đổi.
- Không thêm bảng (vẫn 379 bảng nghiệp vụ).

Rollback: `database/rollback/V097__acceptance_amount_rounding.down.sql` – **từ chối** (THROW 50097, không đổi gì) khi có dòng đã làm tròn khác khối lượng × đơn giá; nếu không thì trả cột tính toán về công thức cũ và xóa `AmountDecimals`. Chạy lại được. Sau đó xóa dòng 97 trong `dbo.SchemaVersion`.

### Mua hàng – Thầu phụ – Kho: dòng điều chỉnh theo báo giá, duyệt kiểm kê (V098)
- `acp.Acceptance`: thêm `AdjustmentAmount decimal(19,4) NOT NULL DEFAULT 0` – phần dòng điều chỉnh của hợp đồng mà biên bản nghiệm thu (theo đơn giá) gánh; đã gồm trong `TotalAmount`.
- `inv.StockCount`: thêm `WorkflowInstanceId` (FK `wf.WorkflowInstance`, chỉ mục lọc); `CK_inv_StockCount_Status` thêm `PENDING_APPROVAL` (kết quả có chênh lệch đang chờ duyệt – kho vẫn khóa ghi sổ như `COUNTING`).

| Bảng | Nội dung | Khóa / ràng buộc |
|---|---|---|
| `ctr.ContractAdjustment` | Dòng điều chỉnh của hợp đồng lập từ kết quả chọn thầu: `TenantId` → `core.Tenant`, `ContractId`, `LineNo`, `AdjustmentType` (`DISCOUNT` · `SHIPPING` · `OTHER`), `Description`, `VatRate`, `GrossAmount` (số trên báo giá, đã gồm VAT), `Amount` (chưa VAT, = Gross/(1+VAT%), làm tròn theo tiền tệ), `QuotationId` → `pur.Quotation`, `CreatedAt/By` | UX (ContractId, LineNo); CHECK loại, dấu (chiết khấu ≤ 0, chi phí ≥ 0), VAT 0–100 |
| `pur.PurchaseOrderAdjustment` | Như trên cho đơn mua hàng (`PoId` → `pur.PurchaseOrder`); đơn đặt một phần kết quả mang phần tương ứng theo giá trị lũy kế, đơn cuối chốt đúng số báo giá | UX (PoId, LineNo); CHECK như trên |

Giá trị hợp đồng (`OriginalValue`) và giá trị đơn (`SubtotalAmount`, `VatAmount`) gồm các dòng điều chỉnh; bút toán sổ cam kết (COMMITTED) bằng giá trị sau điều chỉnh. 2 bảng mới. **Sau V098: 381 bảng nghiệp vụ (không tính `dbo`).**

Rollback: `database/rollback/V098__award_adjustments_stock_count_approval.down.sql` – **từ chối** (THROW 50098, không đổi gì) khi đã có dòng điều chỉnh, biên bản có `AdjustmentAmount ≠ 0`, hoặc phiên kiểm kê đã qua quy trình duyệt / đang `PENDING_APPROVAL`; nếu không thì khôi phục CHECK trạng thái cũ, xóa cột và hai bảng (chạy lại được). Sau đó `DELETE dbo.SchemaVersion WHERE Version = 98`.

### Chỉ mục bao phủ chống deadlock (V099)

Không thêm bảng, không đổi dữ liệu. `IX_wf_WorkflowTask_InstanceId` → khóa `(InstanceId, StepNo, Id)` + INCLUDE các cột `WorkflowRepository` đọc; `IX_wf_WorkflowHistory_InstanceId` → `(InstanceId, Id)` + INCLUDE; mới `IX_prj_WbsItem_ProjectId (ProjectId, Id)` + INCLUDE (`ParentId, WbsCode, Level, Weight, ProgressPercent, ActualStart, ActualEnd, Status`) cho `WbsRowsAsync(forUpdate)` (UPDLOCK, HOLDLOCK); `IX_est_BoqItem_Sheet` thêm INCLUDE (`ItemType, Amount`); mới `IX_tnd_BidEvaluation_Package (TenderPackageId, Status)`; mới `IX_fin_BudgetLine_Budget (BudgetId, Id)` + INCLUDE (`CostCodeId, WbsItemId, Description, Amount`), `IX_acp_AcceptanceLine_Acceptance (AcceptanceId, Id)` + INCLUDE (`BoqItemId, ContractLineId, CurrentQuantity, UnitPrice, Amount`), `IX_ctr_ContractAdjustment_Contract (ContractId)` + INCLUDE (`Amount`), `IX_pur_PurchaseRequestLine_Pr (PrId, Id)` + INCLUDE (`Quantity, OrderedQuantity`); `IX_acp_Acceptance_ContractId` thêm INCLUDE (`IsDeleted, Status, AdjustmentAmount`); `IX_tnd_TenderPackage_OpportunityId` thêm INCLUDE (`PackageCode, PackageName, BidPrice, Status, IsDeleted`). Lý do và kiểm chứng: `docs/08-roadmap-risks-deployment.md` §1ai. Vẫn 381 bảng.

Rollback: `database/rollback/V099__concurrency_covering_indexes.down.sql` – đưa hai chỉ mục wf về một cột (như V003), `IX_est_BoqItem_Sheet` về như V075, `IX_acp_Acceptance_ContractId`, `IX_tnd_TenderPackage_OpportunityId` về một cột, bỏ `IX_prj_WbsItem_ProjectId`, `IX_tnd_BidEvaluation_Package`, `IX_fin_BudgetLine_Budget`, `IX_acp_AcceptanceLine_Acceptance`, `IX_ctr_ContractAdjustment_Contract`, `IX_pur_PurchaseRequestLine_Pr` (đã chạy thử down → up). Sau đó `DELETE dbo.SchemaVersion WHERE Version = 99`.


### Chỉ mục bao phủ chống deadlock – đợt 2 (V100)

Không thêm bảng, không đổi dữ liệu. Mới: `IX_fin_Budget_Project (ProjectId, Id)` + INCLUDE (`IsDeleted, Status, IsCurrent, VersionNo`), `IX_ctr_ContractLine_Contract (ContractId, Id)` + INCLUDE (`ContractQuantity, UnitPrice`), `IX_pay_PaymentPlanLine_Plan (PlanId, Id)` + INCLUDE (`ProposedAmount, ApprovedAmount, Status`), `IX_prj_TimeEntry_Sheet (TimesheetId, Id)` + INCLUDE (`Hours`), `IX_pur_Delivery_Po (PoId, Id)` + INCLUDE (`Status, StockDocumentId`), `IX_sub_WorkPackage_Project (ProjectId, Id)`, `IX_ops_ProgressEntry_Project (ProjectId, WbsItemId, EntryDate, Id)` + INCLUDE (`ProgressPercent, IsDeleted, Status`), `IX_sub_WorkPackageItem_Boq (BoqItemId, Id)` + INCLUDE (`WorkPackageId, Quantity`), `IX_pur_RfqAward_Rfq (RfqId, Id)` + INCLUDE (`IsDeleted, Status, PartnerId`), `IX_pur_PurchaseOrderLine_Po (PoId, Id)` + INCLUDE (các cột số lượng/giá/liên kết, `BaseFactor`, `Description`), `IX_pur_PurchaseOrderLine_PrLine (PrLineId, Id)` + INCLUDE (`PoId, Quantity`), `IX_pur_DeliveryLine_PoLine (PoLineId, Id)` + INCLUDE (`DeliveryId, PlannedQuantity`). Lý do: `docs/08-roadmap-risks-deployment.md` §1ai. Vẫn 381 bảng.

Rollback: `database/rollback/V100__concurrency_covering_indexes_2.down.sql` – bỏ 12 chỉ mục trên, rồi `DELETE dbo.SchemaVersion WHERE Version = 100`.