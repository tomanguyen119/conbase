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

## Vật tư – `/api/materials`
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/catalog` (ĐVT, nhóm, danh mục, thương hiệu, NSX, hệ phân loại), `/`, `/{id}`, `/duplicates?name=&specification=&uomId=`, `/{id}/prices` | `mat.material.view` |
| POST / PUT / DELETE | `/`, `/{id}` (xóa chỉ khi chưa dùng), `/{id}/status` | `mat.material.manage` |
| POST / DELETE | `/{id}/codes`, `/{id}/codes/{codeId}` | `mat.material.manage` – mã quốc tế kiểm tra cấu trúc |
| POST | `/{id}/codes/{codeId}/verify` | `mat.code.verify` – không phải người tạo mã |
| POST | `/{id}/prices` | `mat.material.manage` |
| POST / PUT | `/categories[/{id}]`, `/groups`, `/brands`, `/manufacturers`, `/uoms` | `mat.material.manage` |

## Nhà cung cấp – `/api/public`, `/api/vendors`
| Method | Đường dẫn | Quyền |
|---|---|---|
| POST | `/api/public/vendor-registrations` | *công khai* (giới hạn tần suất) – `{tenantCode, companyName, taxCode, email, …}` |
| GET | `/api/vendors/registrations`, `/api/vendors`, `/{partnerId}`, `/expiring-documents?days=` | `sup.vendor.view` |
| POST | `/registrations/{id}/approve` (→ mật khẩu tạm, trả về một lần), `/registrations/{id}/reject` | `sup.vendor.approve` |
| PUT / POST / DELETE | `/{partnerId}/profile`, `/legal-documents[/{docId}]`, `/materials[/{id}]`, `/trades` | `sup.vendor.manage` |
| POST | `/{partnerId}/approval` (xếp hạng / đình chỉ), `/legal-documents/{docId}/verify` | `sup.vendor.approve` |

## RFQ – `/api/rfqs`
| Method | Đường dẫn | Quyền (+ phạm vi dự án) |
|---|---|---|
| GET | `/`, `/{id}` (giá `null` khi còn niêm phong) | `pur.rfq.view` |
| POST / PUT | `/`, `/{id}` (chỉ khi Nháp) | `pur.rfq.manage` |
| POST / DELETE | `/{id}/invitations[/{invitationId}]` – chỉ NCC đã duyệt | `pur.rfq.manage` |
| POST | `/{id}/issue`, `/{id}/close`, `/{id}/cancel` | `pur.rfq.manage` |
| POST | `/{id}/open` – mở niêm phong sau khi đóng | `pur.rfq.open` |
| GET / POST | `/{id}/comparison`, `/{id}/evaluations` (422 `RFQ_SEALED` khi chưa mở) | `pur.rfq.view` / `pur.rfq.manage` |
| POST | `/{id}/award` `{quotationId, reason}` → workflow `QUOTE_AWARD` | `pur.rfq.manage` |

## Cổng NCC – `/api/portal` (chỉ người dùng `UserType = SUPPLIER/SUBCONTRACTOR`)
| Method | Đường dẫn | Ghi chú |
|---|---|---|
| GET / PUT | `/profile` | hồ sơ của chính đối tác |
| POST | `/legal-documents` | khai báo giấy tờ (chờ nội bộ xác minh) |
| GET | `/rfqs`, `/rfqs/{id}` | chỉ RFQ được mời; chỉ báo giá và kết quả **của mình** |
| POST | `/rfqs/{id}/quotations`, `/rfqs/{id}/decline` | trước hạn; nộp lại tạo bản sửa đổi mới |
| GET | `/purchase-orders`, `/purchase-orders/{id}` | đơn của chính đối tác, trạng thái ≥ `SENT` |
| GET / POST | `/files` (multipart `file`, `title`) | tệp của chính đối tác (tài liệu `CONFIDENTIAL`) |
| GET | `/files/{id}/download` | tệp của đối tác khác → 404 |

## CRM, đấu thầu, BOQ
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/crm/opportunities`, `/opportunities/{id}`, `/pipeline`, `/activities` | `crm.opportunity.view` |
| POST / PUT | `/api/crm/opportunities[/{id}]`, `/opportunities/{id}/stage` | `crm.opportunity.manage` |
| POST | `/api/crm/activities`, `/activities/{id}/complete` | `crm.activity.manage` |
| GET | `/api/tenders`, `/{id}` | `tnd.package.view` |
| POST / PUT / DELETE | `/api/tenders[/{id}]`, `/tasks[/{taskId}][/status]`, `/competitors[/{id}]`, `/submit`, `/opened`, `/result`, `/cancel` | `tnd.package.manage` |
| POST | `/api/tenders/{id}/price-revisions` → workflow `TENDER_PRICE` (duyệt cần `tnd.price.approve`) | `tnd.package.manage` |
| GET | `/api/boqs?projectId=&tenderPackageId=`, `/{id}`, `/cost-codes` | `est.boq.view` (+ phạm vi) |
| POST / PUT / DELETE | `/api/boqs`, `/{id}/items[/{itemId}]`, `/{id}/lock`, `/{id}/versions`, `/cost-codes` | `est.boq.manage` |
| POST | `/api/boqs/{id}/approve` | `est.estimate.approve` |
| POST | `/api/estimates`, `/{id}/approve`, `/{id}/reject` | `est.estimate.manage` / `est.estimate.approve` |

## Mua hàng – `/api/purchase-requests`, `/api/purchase-orders`
| Method | Đường dẫn | Quyền (+ phạm vi dự án) |
|---|---|---|
| GET | `/api/purchase-requests[?projectId=]`, `/{id}` | `pur.request.view` |
| POST / PUT | `/api/purchase-requests`, `/{id}` (Nháp/Từ chối) | `pur.request.create` |
| POST | `/{id}/submit` → workflow `PURCHASE_REQUEST` (duyệt: `pur.request.approve`), `/{id}/cancel` `{reason}`, `/{id}/close` | `pur.request.create` |
| POST | `/api/purchase-requests/{id}/rfq` – RFQ từ PR đã duyệt | `pur.rfq.manage` |
| GET | `/api/purchase-orders[?projectId=&supplierPartnerId=]`, `/{id}` (kèm `ledgerCommitted`) | `pur.order.view` |
| POST | `/api/purchase-orders`, `/from-award/{awardId}`, `/from-request/{prId}` | `pur.order.manage` |
| PUT | `/api/purchase-orders/{id}` (Nháp) | `pur.order.manage` |
| POST | `/{id}/submit` → workflow `PURCHASE_ORDER` (duyệt: `pur.order.approve`, ghi COMMITTED), `/{id}/send`, `/{id}/cancel` `{reason}` (đã duyệt → bút toán đảo) | `pur.order.manage` |

## Sổ chi phí dự án – `/api/projects/{projectId}`
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/cost-summary` – ngân sách, cam kết, còn lại, doanh thu cam kết, đối chiếu sổ ↔ PO / HĐ (`poReconciled`, `contractReconciled`) | `fin.ledger.view` (+ phạm vi) |
| GET | `/ledger?stage=&sourceType=` – bút toán (chỉ đọc) | `fin.ledger.view` |

## Hợp đồng – `/api/contracts`, `/api/variations`
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/contracts[?projectId=&direction=&contractType=&status=]`, `/{id}` | `ctr.contract.view` |
| POST / PUT | `/api/contracts`, `/from-award/{awardId}`, `/{id}` (Nháp) | `ctr.contract.manage` |
| POST | `/{id}/submit` → workflow `CONTRACT` (duyệt: `ctr.contract.approve`) | `ctr.contract.manage` |
| POST | `/{id}/status` `{status, reason}` – TERMINATED cần `ctr.contract.approve` | `ctr.contract.manage` |
| POST | `/{id}/guarantees`, `/{id}/guarantees/{gid}/release` | `ctr.contract.manage` |
| POST | `/{id}/variations` (HĐ đang hiệu lực) | `ctr.contract.manage` |
| GET / PUT | `/api/variations/{id}` | `ctr.contract.view` / `manage` |
| POST | `/api/variations/{id}/submit` → workflow `VARIATION` (duyệt: `ctr.variation.approve`), `/{id}/cancel` | `ctr.contract.manage` |

## Gói thầu phụ – `/api/work-packages`
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/[?projectId=]`, `/{id}` | `sub.package.view` |
| POST / PUT | `/`, `/{id}` (Nháp) | `sub.package.manage` |
| POST | `/{id}/cancel` `{reason}`, `/{id}/rfq` – RFQ thầu phụ | `sub.package.manage` (+ `pur.rfq.manage` cho RFQ) |

## Kho – `/api/warehouses`, `/api/stock-documents`, `/api/stock-counts`, `/api/inventory`
| Method | Đường dẫn | Quyền (+ phạm vi dự án với kho công trình) |
|---|---|---|
| GET | `/api/warehouses[?projectId=&warehouseType=&status=]`, `/{id}` | `inv.stock.view` |
| POST / PUT | `/api/warehouses`, `/{id}`; `/{id}/close`; `PUT/DELETE /{id}/min-levels[/{materialId}]` | `inv.warehouse.manage` |
| GET | `/api/stock-documents[?warehouseId=&projectId=&docType=&status=&poId=]`, `/{id}` | `inv.stock.view` |
| POST / PUT | `/api/stock-documents`, `/{id}` (Nháp); `/from-po/{poId}` `{warehouseId, docDate}` | `inv.stock.post` |
| POST | `/{id}/post` (ghi sổ; chuyển kho tự ghi sổ phiếu nhận), `/{id}/cancel` `{reason}` (Nháp) | `inv.stock.post` |
| GET / POST | `/api/stock-counts[?warehouseId=]`, `/{id}`; `POST /api/stock-counts` (mở phiên) | `inv.stock.view` / `inv.count.manage` |
| PUT / POST | `/api/stock-counts/{id}/lines`, `/{id}/complete` (lập + ghi sổ điều chỉnh) | `inv.count.manage` |
| GET | `/api/inventory/balances`, `/stock-card?warehouseId=&materialId=&from=&to=`, `/movement-summary`, `/reconciliation` | `inv.stock.view` |

## Thi công – `/api/projects/{projectId}/…` và tài nguyên con
| Method | Đường dẫn | Quyền (+ phạm vi dự án; ghi cần dự án Lập kế hoạch/Đang thực hiện) |
|---|---|---|
| GET | `/wbs` (cây + tiến độ tính toán, `reconciled`), `/progress`, `/diaries`, `/inspections`, `/ncrs`, `/safety`, `/incidents` | `prj.project.view` |
| POST / PUT / DELETE | `/wbs`, `/wbs/{id}` | `prj.wbs.manage` |
| POST | `/progress`; `PUT/DELETE /api/progress-entries/{id}`; `POST /api/progress-entries/{id}/submit` | `ops.diary.manage` |
| POST | `/api/progress-entries/{id}/verify`, `/reject` `{reason}` (không phải người báo cáo) | `ops.progress.verify` |
| POST / GET / PUT | `/diaries`; `/api/site-diaries/{id}`; `/api/site-diaries/{id}/submit` | `ops.diary.manage` |
| POST | `/api/site-diaries/{id}/confirm`, `/return` `{reason}` (không phải người lập) | `ops.diary.confirm` |
| POST | `/inspections`, `/api/inspections/{id}/complete`, `/ncrs`, `/api/ncrs/{id}/status` | `ops.quality.manage` |
| POST | `/safety`, `/api/safety-records/{id}/close`, `/api/incidents/{id}/status` | `ops.safety.manage` |
| POST | `/incidents` (báo cáo sự cố) | `ops.incident.report` |

## Thiết bị – `/api/equipment`
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/[?search=&condition=&equipmentType=]`, `/{id}` (điều động, nhật ký máy, bảo dưỡng, chi phí) | `eqp.equipment.view` |
| POST / PUT | `/`, `/{id}`; `/{id}/condition`, `/{id}/dispose` `{reason}` | `eqp.equipment.manage` |
| POST | `/{id}/assign` (+ phạm vi dự án), `/{id}/return`, `/{id}/usage` | `eqp.equipment.manage` |
| POST | `/{id}/maintenance`, `/maintenance/{mid}/complete`, `/maintenance/{mid}/cancel` | `eqp.equipment.manage` |
| POST | `/{id}/costs` (ghi INCURRED), `/costs/{costId}/reverse` `{reason}` (bút toán đảo) | `eqp.equipment.manage` |

`GET /api/projects/{id}/cost-summary` bổ sung `incurredCost`, `stockIncurredLedger/Documents`, `equipmentIncurredLedger/Documents`, `stockReconciled`, `equipmentReconciled`.

## API theo lộ trình (giai đoạn 5–6)
Cùng mẫu: `GET list/detail/export`, `POST/PUT` chứng từ nháp, `POST /{id}/submit` (workflow), hành động nghiệp vụ. Dự kiến: `/api/acceptances`, `/api/payment-claims`, `/api/budgets`, `/api/payables`, `/api/payment-plans`, `/api/bank-accounts`, `/api/reports`, `/api/ai/*`.
