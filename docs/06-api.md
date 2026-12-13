# 06 – Danh sách API

Swagger đầy đủ (schema request/response): `GET /swagger` khi `Swagger:Enabled = true`.

**Quy ước chung**
- Mọi endpoint yêu cầu `Authorization: Bearer <access token>` trừ khi ghi *công khai*. Header `X-Company-Id` chọn công ty làm việc (mặc định: công ty mặc định của người dùng).
- Phản hồi: `{ "success": bool, "data": T|null, "error": { "code", "message", "details": { field: [msg] } } | null, "traceId" }`.
- Mã lỗi: 400 `VALIDATION_ERROR` (lỗi theo trường) · 401 `UNAUTHORIZED` · 403 `FORBIDDEN` · 404 `NOT_FOUND` (kể cả ngoài phạm vi dữ liệu) · 409 `CONFLICT` / `CONCURRENCY_CONFLICT` / `DUPLICATE_TAX_CODE` / `TASK_CLOSED` · 422 nghiệp vụ (`INVALID_TRANSITION`, `NO_APPROVER`, `PROJECT_HAS_TRANSACTIONS`, `PERIOD_CLOSED`…) · 429 `RATE_LIMITED`.
- Danh sách: `?search=&status=&sort=<khóa whitelist>&desc=true&page=1&pageSize=20` (pageSize tối đa 200) → `{ items, page, pageSize, total }`.
- Cập nhật có khóa lạc quan: gửi lại `rowVersion` nhận được.

## Xác thực – `/api/auth`
| Method | Đường dẫn | Quyền | Ghi chú |
|---|---|---|---|
| POST | `/login` | công khai | `{tenantCode, userName, password}` → access + refresh token |
| POST | `/refresh` | công khai | xoay vòng refresh token |
| POST | `/logout` | công khai | thu hồi refresh token |
| GET | `/me` | đăng nhập | hồ sơ, công ty được truy cập, danh sách quyền |
| POST | `/change-password` | đăng nhập | thu hồi mọi phiên |

## Quản trị – `/api/admin/*`, `/api/lookups`
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET / POST / PUT | `/api/admin/companies[/{id}]` | `core.company.view` / `core.company.manage` |
| GET / POST / PUT | `/api/admin/branches[/{id}]`, `/api/admin/departments[/{id}]` | `core.company.view` / `core.company.manage` |
| GET | `/api/admin/users`, `/api/admin/users/{id}` | `core.user.view` |
| POST / PUT | `/api/admin/users`, `/api/admin/users/{id}` | `core.user.manage` |
| POST | `/api/admin/users/{id}/lock`, `/unlock`, `/reset-password` | `core.user.manage` (không tự khóa mình) |
| POST | `/api/admin/users/{id}/roles` | `core.role.manage` – gán vai trò + phạm vi |
| DELETE | `/api/admin/users/role-assignments/{assignmentId}` | `core.role.manage` |
| GET | `/api/admin/roles`, `/roles/{id}`, `/roles/permissions` | `core.role.view` |
| POST / PUT | `/api/admin/roles[/{id}]` | `core.role.manage` |
| GET | `/api/admin/audit-logs` | `core.audit.view` (lọc entityName, entityId, userId, from, to) |
| GET / POST | `/api/admin/fiscal-periods` | `core.period.manage` |
| POST | `/api/admin/fiscal-periods/{id}/close`, `/reopen` | `core.period.manage` |
| GET | `/api/lookups/currencies`, `/countries`, `/{typeCode}` | đăng nhập |

## Đối tác – `/api/partners`
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/partners` (`role=INVESTOR|CUSTOMER|SUPPLIER|SUBCONTRACTOR|COMPETITOR`), `/{id}`, `/export` (Excel) | `core.partner.view` |
| POST / PUT | `/api/partners`, `/{id}` | `core.partner.manage` – chặn trùng MST |
| POST / DELETE | `/{id}/contacts`, `/{id}/contacts/{contactId}` | `core.partner.manage` |
| POST | `/{id}/bank-accounts` | `core.partner.manage` |

## Dự án – `/api/projects`
| Method | Đường dẫn | Quyền (+ phạm vi dữ liệu) |
|---|---|---|
| GET | `/api/projects`, `/export` | `prj.project.view` (lọc theo phạm vi) |
| GET | `/api/projects/{id}` | `prj.project.view` trên dự án đó |
| POST | `/api/projects` | `prj.project.create` |
| PUT | `/api/projects/{id}` | `prj.project.update` |
| DELETE | `/api/projects/{id}` | `prj.project.update` – chỉ khi chưa phát sinh nghiệp vụ |
| POST | `/{id}/submit-activation` | `prj.project.update` → khởi tạo workflow `PROJECT_ACTIVATION` |
| POST | `/{id}/status` | `prj.project.approve` – theo ma trận chuyển trạng thái |
| POST / DELETE | `/{id}/members`, `/{id}/members/{memberId}` | `prj.member.manage` |

## Workflow – `/api/workflow`
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET / POST | `/definitions` | `wf.definition.manage` – lưu là tạo phiên bản mới |
| GET | `/tasks?box=inbox|done` | đăng nhập – nhiệm vụ của chính mình |
| POST | `/tasks/{taskId}/act` | chỉ người được giao; `{action: APPROVE|REJECT|RETURN|DELEGATE, comment, delegateToUserId}`; người trình không thể duyệt |
| GET | `/instances/{id}` | người tham gia hoặc `wf.instance.view` |
| POST | `/instances/{id}/cancel` | chỉ người trình |
| GET | `/documents/{documentType}/{documentId}` | người tham gia, `wf.instance.view`, hoặc xem được chứng từ gốc (ngược lại trả `null`) |

## Tài liệu – `/api/documents`
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/documents` (`category, projectId, partnerId, entityName, entityId`), `/{id}` | `doc.document.view` (+ phạm vi dự án, mức bảo mật) |
| POST | `/api/documents` (multipart: `file, title, category, projectId, partnerId, confidentiality, tags, description, entityName, entityId`) | `doc.document.upload` |
| POST | `/{id}/versions` (multipart: `file, changeNote`) | `doc.document.upload` |
| GET | `/{id}/download?version=` | `doc.document.view` |

## Dashboard & thông báo
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/dashboard/summary` | đăng nhập (số liệu dự án theo phạm vi `prj.project.view`) |
| GET | `/api/notifications?unreadOnly=` | đăng nhập (của chính mình) |
| POST | `/api/notifications/read`, `/api/notifications/{id}/read` | đăng nhập |
| GET | `/health` | công khai – kiểm tra kết nối CSDL |

Đường dẫn `/api/*` không tồn tại trả 404 JSON (không trả trang SPA).

## API theo lộ trình (giai đoạn 2–6)
Mỗi phân hệ sẽ theo cùng mẫu: `GET list/detail/export`, `POST/PUT` chứng từ nháp, `POST /{id}/submit` (workflow), các hành động nghiệp vụ (`/receive`, `/issue`, `/accept`, `/award`, `/confirm-payment`…). Danh sách dự kiến: `/api/opportunities`, `/api/tenders`, `/api/boqs`, `/api/estimates`, `/api/materials`, `/api/vendor-portal/*`, `/api/subcontracts`, `/api/contracts`, `/api/purchase-requests`, `/api/rfqs`, `/api/purchase-orders`, `/api/warehouses`, `/api/stock-documents`, `/api/site-diaries`, `/api/acceptances`, `/api/payment-claims`, `/api/budgets`, `/api/payables`, `/api/payment-plans`, `/api/bank-accounts`, `/api/equipment`, `/api/reports`, `/api/ai/*`.
