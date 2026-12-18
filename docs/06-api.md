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
| GET | `/site` | công khai (giới hạn như `refresh`) | (V083) `{resolved, tenantName}` – doanh nghiệp của đường link đang mở (theo tên miền); `resolved=false` khi link chưa gán |
| POST | `/login` | công khai | `{userName, password}` → access + refresh token. **Doanh nghiệp lấy từ đường link** (`core.TenantHost`, tên miền của yêu cầu; V083). `tenantCode` cũ vẫn nhận nhưng chỉ để xác nhận: khác doanh nghiệp của link → 400 *Đường dẫn này thuộc doanh nghiệp khác*; link chưa gán và không gửi mã → 400 *chưa được gán cho doanh nghiệp nào*. Cùng quy tắc cho `/passkey/options`, `/passkey/login`, `/qr/start`, `/password/forgot` và `POST /api/public/vendor-registrations` |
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
| POST | `/api/admin/fiscal-periods/generate` `{year}` | `core.period.manage` – tạo các kỳ tháng còn thiếu của năm (bỏ qua kỳ chồng lấn) |
| POST | `/api/admin/fiscal-periods/{id}/close` `{reason?}` | `core.period.manage` – khóa theo thứ tự trong năm (`PERIOD_SEQUENCE`, `PERIOD_ALREADY_CLOSED`) |
| POST | `/api/admin/fiscal-periods/{id}/reopen` `{reason}` | `core.period.reopen` – lý do bắt buộc; chỉ kỳ khóa gần nhất của năm (`PERIOD_SEQUENCE`, `PERIOD_NOT_CLOSED`); ghi nhật ký `REOPEN_PERIOD` |
| GET | `/api/lookups/currencies`, `/countries`, `/{typeCode}` | đăng nhập |
| GET | `/api/lookups/staff?search=` | tài khoản nội bộ đang hoạt động (cổng NCC / CĐT: 403) – tối đa 20 đồng nghiệp cùng công ty, dùng cho ô chọn người thực hiện / phụ trách |

## Đối tác – `/api/partners`
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/partners` (`role=INVESTOR|CUSTOMER|SUPPLIER|SUBCONTRACTOR|COMPETITOR|VENDOR` – V060: `VENDOR` = nhà cung cấp hoặc thầu phụ), `/{id}`, `/export` (Excel) | `core.partner.view` |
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
| PUT | `/api/projects/{id}/investor-contract` `{contractId \| null}` | `prj.project.update` + `ctr.contract.view` – chọn/bỏ **HĐ chủ đầu tư** của dự án. HĐ phải thuộc dự án, chưa hủy, loại INVESTOR (ký với CĐT của dự án) hoặc MAIN_CONTRACTOR (ký với tổng thầu; không có tổng thầu thì CĐT). Khi liên kết, `ContractValue` của dự án = giá trị hiện hành của HĐ (gốc + phát sinh đã duyệt) và `PUT /api/projects/{id}` bỏ qua `contractValue`, không cho đổi CĐT/tổng thầu khác bên ký. HĐ doanh thu đầu tiên đúng bên ký tự được liên kết khi tạo; sửa HĐ nháp / duyệt phát sinh cập nhật giá trị; hủy HĐ thì bỏ liên kết (giữ giá trị cuối) |
| POST | `/{id}/submit-activation` | `prj.project.update` → khởi tạo workflow `PROJECT_ACTIVATION` |
| POST | `/{id}/status` | `prj.project.approve` – theo ma trận chuyển trạng thái |
| POST / DELETE | `/{id}/members`, `/{id}/members/{memberId}` | `prj.member.manage` |

## Workflow – `/api/workflow`
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET / POST | `/definitions` | `wf.definition.manage` – lưu là tạo phiên bản mới; kiểm tra vai trò/người duyệt/vai trò leo thang thuộc tenant, leo thang cần SLA, phạm vi (công ty/chi nhánh/dự án) tồn tại. Bước (V093) có thêm `managerLevel` (1..5, bắt buộc với `LINE_MANAGER`), `quorumCount` (mode `QUORUM`, chỉ với `ROLE`), `conditions[] {field, operator: eq|ne|gt|ge|lt|le|in, values[]}` (chỉ trường trong `/condition-fields`), `allowReturn`, `requireCommentOnReject` (mặc định `true`) |
| | | V094: `graph {nodes[{id, type: start|approval|condition|notify|approved|rejected|parallel|join (V095), x, y, name, step?, branches?[{id, label, conditions[]}], notify?{toRequester, roleId, userId, message, email, push (V095)}}], edges[{source, sourceHandle (id nhánh / "else" / null), target}]}` – có `graph` thì `steps` bỏ qua, bước duyệt lấy từ nút `approval` (đánh số theo sơ đồ, `stepName` bắt buộc); sơ đồ sai → 400 kèm lỗi bằng chữ. Kết quả GET có `graph`, `scopeLabel`, bước có `nodeId`. Trình duyệt theo sơ đồ: 422 `NO_BRANCH` / `ROUTE_REJECTED`. `POST /simulate` trả thêm `route[] {nodeId, type, name, branch}` và `outcome` (APPROVED / REJECTED / NO_BRANCH) |
| GET | `/condition-fields?documentType=` | `wf.definition.manage` – trường điều kiện được phép cho loại chứng từ |
| POST | `/simulate` `{documentType, definitionId?, draft?, amount?, projectId?, branchId?, requesterUserId?, values?, documentId?}` | `wf.definition.manage`; chứng từ có sẵn cần thêm `wf.instance.view` hoặc xem được chứng từ (khác → 404). Chỉ đọc |
| GET | `/simulate/documents?documentType=&search=` | `wf.definition.manage` – chứng từ để chọn khi mô phỏng |
| POST | `/definitions/{id}/deactivate` | `wf.definition.manage` (`DEFINITION_INACTIVE`) |
| GET | `/document-types` | đăng nhập |
| GET | `/delegate-candidates?search=` | người dùng nội bộ – đồng nghiệp cùng công ty (chỉ tên + tên đăng nhập) |
| GET | `/delegations?box=mine|all&activeOnly=` | `all` cần `wf.delegation.manage` |
| POST | `/delegations` `{fromUserId?, toUserId, documentType?, startDate, endDate}` | của mình; thay người khác cần `wf.delegation.manage`; trùng thời gian → 409 `DELEGATION_OVERLAP`; tối đa 1 năm |
| POST | `/delegations/{id}/cancel` | người ủy quyền hoặc `wf.delegation.manage` (người khác → 404) |
| GET | `/tasks?box=inbox|done&documentType=&overdue=` | đăng nhập – nhiệm vụ của chính mình; mỗi dòng có `allowReturn`, `allowDelegate`, `requireCommentOnReject` |
| POST | `/tasks/bulk-act` `{action: APPROVE|REJECT, comment, taskIds[1..50]}` | như `/act` cho từng task, xử lý độc lập; trả `{succeeded, failed, items:[{taskId, ok, code, message, instanceStatus}]}`; `REJECT` bắt buộc lý do |
| POST | `/tasks/{taskId}/act` | chỉ người được giao; `{action: APPROVE|REJECT|RETURN|RETURN_PREVIOUS|DELEGATE, comment, delegateToUserId}`; `RETURN_PREVIOUS` (V095) bắt buộc lý do, trả về bước duyệt liền trước (422 `RETURN_NO_PREVIOUS`, `RETURN_ACROSS_PARALLEL`); người trình không thể duyệt; `RETURN` bị chặn khi bước tắt `allowReturn` (`RETURN_NOT_ALLOWED`); task đã được người khác xử lý → 409 `TASK_CLOSED` |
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
| GET · PUT · DELETE | `/api/me/preferences/{key}` | đăng nhập – chỉ đọc/ghi của chính mình (tenant và người dùng lấy từ phiên, không nhận từ client). Khóa hợp lệ: `nav.layout`, `notify.channels` (V095: `{emailApproval: bool}` – bắt buộc boolean). PUT kiểm tra ở máy chủ: `version = 1`, ≤ 20 nhóm, mã nhóm `[a-z0-9-]` ≤ 40, tên ≤ 60 ký tự, ≤ 60 chức năng/nhóm, đường dẫn dạng `/…` (≤ 100), không trùng giữa các nhóm, body ≤ 16 KB; trường lạ bị bỏ. DELETE = khôi phục menu mặc định. Cấu hình menu chỉ đổi cách hiển thị – không cấp quyền |
| GET | `/api/push/config` | đăng nhập – `{enabled, publicKey}` (khóa công khai VAPID) |
| POST | `/api/push/subscriptions/list` `{endpoint?}` | đăng nhập – thiết bị đang bật của chính mình (`thisDevice` đánh dấu trình duyệt gửi endpoint) |
| POST | `/api/push/subscriptions` `{endpoint, p256dh, auth, userAgent}` | đăng nhập – đăng ký trình duyệt này; endpoint `https` thuộc `Push:AllowedHosts`, khóa P-256 65 byte, auth 16 byte (400); máy chủ chưa bật → 422 `PUSH_DISABLED`; tối đa 10 thiết bị (cũ nhất bị thay); audit `PUSH_SUBSCRIBE` |
| POST | `/api/push/subscriptions/remove` `{endpoint}` | đăng nhập – gỡ trình duyệt này (của chính mình) |
| DELETE | `/api/push/subscriptions/{id}` | đăng nhập – gỡ một thiết bị của chính mình (của người khác → 404) |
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
| GET / POST / DELETE | V070 `/uom-conversions[?materialId=]`, `POST {materialId?, fromUomId, toUomId, factor}` (1 ĐVT `from` = `factor` ĐVT `to`; `materialId` trống = dùng chung; trùng → 409), `DELETE /uom-conversions/{id}` | xem `mat.material.view`, sửa `mat.material.manage` |

## Nhà cung cấp – `/api/public`, `/api/vendors`
| Method | Đường dẫn | Quyền |
|---|---|---|
| POST | `/api/public/vendor-registrations` | *công khai* (giới hạn tần suất) – `{companyName, taxCode, email, …}` – bên mua lấy từ đường link (V083) |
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
| POST | `/{id}/open` – mở niêm phong sau khi đóng. V098: nguyên tắc bốn mắt – người lập RFQ (`CreatedBy`) gọi → 422 `RFQ_OPEN_SAME_USER`; phải là người khác có quyền | `pur.rfq.open` |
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
| GET | `/purchase-orders/{id}/deliveries` | đợt giao của đơn của mình (≥ `SENT`); không có trường nội bộ (người lập, phiếu kho) |
| POST | `/deliveries/{id}/dispatch` `{carrier, vehicleNo, rowVersion}` | NCC xác nhận xuất hàng: **bắt buộc biển số xe**; đợt Đã lên lịch / Giao chậm → `IN_TRANSIT`; đơn phải `SENT` / `PARTIALLY_RECEIVED` |
| POST | `/deliveries/{id}/reschedule` `{expectedDate, reason, rowVersion}` | NCC báo ngày giao mới: bắt buộc lý do (lưu "NCC báo: …"), ngày ≥ hôm nay và khác ngày hiện tại; sau hẹn ban đầu → `DELAYED`, hẹn ban đầu giữ nguyên |

Đợt giao của đối tác khác → 404; người dùng cổng gọi `/api/deliveries/*` nội bộ → 403; `rowVersion` cũ → 409. Thủ kho kho nhận và người lập đơn được thông báo; ghi nhật ký `PORTAL_DISPATCH` / `PORTAL_RESCHEDULE`.

## CRM, đấu thầu, BOQ
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/crm/opportunities`, `/opportunities/{id}`, `/pipeline`, `/activities` | `crm.opportunity.view` |
| POST / PUT | `/api/crm/opportunities[/{id}]`, `/opportunities/{id}/stage` | `crm.opportunity.manage` |
| POST | `/api/crm/activities`, `/activities/{id}/complete` | `crm.activity.manage` |
| GET | `/api/tenders`, `/{id}` | `tnd.package.view` |
| POST / PUT / DELETE | `/api/tenders[/{id}]`, `/tasks[/{taskId}][/status]`, `/competitors[/{id}]`, `/submit`, `/opened`, `/result`, `/cancel` | `tnd.package.manage` |
| POST | `/api/tenders/{id}/price-revisions` → workflow `TENDER_PRICE` (duyệt cần `tnd.price.approve`) | `tnd.package.manage` |
| POST | `/api/tenders/{id}/project` (thân như tạo dự án) – **khởi tạo dự án từ gói thầu đã trúng** chưa có dự án; CĐT và cơ hội lấy theo gói thầu (giá trị gửi lên bị bỏ qua); gói thầu trỏ tới dự án mới, cơ hội của gói ghi `convertedProjectId` (nếu chưa có); 409 `TENDER_HAS_PROJECT` nếu đã có. HĐ có `tenderPackageId` phải thuộc dự án của gói thầu và ký với bên mời thầu | `tnd.package.manage` + `prj.project.create` |
| GET | `/api/boqs?projectId=&tenderPackageId=&owner=PROJECT\|TENDER&boqType=&status=&search=`, `/{id}`, `/cost-codes` | `est.boq.view` (+ phạm vi; BOQ dự thầu cần thêm `tnd.package.view`) |
| POST / PUT / DELETE | `/api/boqs`, `/{id}/items[/{itemId}]`, `/{id}/lock`, `/{id}/versions`, `/cost-codes` | `est.boq.manage` |
| POST / PUT | V061 CBS: `/api/boqs/cost-codes` và `/cost-codes/{codeId}` thân `{costCode, costName, parentId, costElement, description, costBehavior: DIRECT\|INDIRECT, variability: FIXED\|VARIABLE, defaultUomId, allocationRule: NONE\|VALUE\|RATIO\|QUANTITY\|TIME\|FACTOR, isTimeRelated, sortOrder, rowVersion (PUT)}` – trường sau `costElement` không bắt buộc (client cũ vẫn chạy). Lỗi: 400 mã cha là chính mã / mã con, mã cha ngừng dùng, giá trị sai; 409 rowVersion; 422 `COST_CODE_IN_USE` khi đổi **mã** đã dùng. GET trả thêm các thuộc tính, `defaultUomCode`, `rowVersion`, sắp theo `sortOrder`, mã | `est.boq.manage` |
| POST | `/api/boqs/cost-codes/{codeId}/active` `{isActive}` – ngừng dùng cả nhánh / dùng lại một mã (422 `PARENT_INACTIVE` khi mã cha đang ngừng); trả cả danh sách | `est.boq.manage` |
| DELETE | `/api/boqs/cost-codes/{codeId}` – xóa mềm; 422 `COST_CODE_HAS_CHILDREN`, `COST_CODE_IN_USE` (thông báo nêu nơi dùng, đếm theo mọi khóa ngoại trỏ tới mã) | `est.boq.manage` |
| POST | `/api/boqs/cost-codes/defaults` – nạp 11 nhóm CBS mặc định còn thiếu, không ghi đè; trả `{added, skipped, items}` | `est.boq.manage` |
| ~~POST~~ | V081: **bỏ** `/api/boqs/{id}/approve` (404). BOQ độc lập trình duyệt qua `GET /api/boqs/{id}/review` + `POST /api/boqs/{id}/submit-review` (loại chứng từ `ESTIMATE_VERSION`), duyệt trong hộp phê duyệt nhiều bước | — |
| POST | `/api/estimates` | `est.estimate.manage` |
| GET | V081 `/api/estimates/{id}` | `est.boq.view` (+ phạm vi dự án) |
| POST | V081 `/api/estimates/{id}/submit` `{note}` – trình duyệt dự toán (loại `COST_ESTIMATE`) theo quy trình nhiều bước; 422 `BOQ_NOT_APPROVED`, `ESTIMATE_STALE`, `NO_APPROVER`. Bỏ `/{id}/approve`, `/{id}/reject` (404): duyệt / từ chối / trả lại trong hộp phê duyệt; người lập không tự duyệt | `est.estimate.manage` |

## Mua hàng – `/api/purchase-requests`, `/api/purchase-orders`
| Method | Đường dẫn | Quyền (+ phạm vi dự án) |
|---|---|---|
| GET | `/api/purchase-requests[?projectId=]`, `/{id}` | `pur.request.view` |
| POST / PUT | `/api/purchase-requests`, `/{id}` (Nháp/Từ chối) | `pur.request.create` |
| POST | `/{id}/submit` → workflow `PURCHASE_REQUEST` (duyệt: `pur.request.approve`), `/{id}/cancel` `{reason}`, `/{id}/close` | `pur.request.create` |
| POST | `/api/purchase-requests/{id}/rfq` – RFQ từ PR đã duyệt | `pur.rfq.manage` |
| GET | `/api/purchase-requests/stock-check?projectId=&materialIds=…[&excludePrId=]` (khi lập/sửa phiếu, tối đa 200 vật tư), `/{id}/stock-check` – tồn kho công trình, kho khác, đang về (đơn hàng dự án còn mở), đề nghị khác chưa đặt; danh sách theo kho chỉ khi có `inv.stock.view`. Chỉ tham khảo, không chặn | `pur.request.view` |
| GET | `/api/purchase-orders[?projectId=&supplierPartnerId=]`, `/{id}` (kèm `ledgerCommitted`) | `pur.order.view` |
| POST | `/api/purchase-orders`, `/from-award/{awardId}`, `/from-request/{prId}` | `pur.order.manage` |
| PUT | `/api/purchase-orders/{id}` (Nháp) | `pur.order.manage` |
| POST | `/{id}/submit` → workflow `PURCHASE_ORDER` (duyệt: `pur.order.approve`, ghi COMMITTED), `/{id}/send`, `/{id}/cancel` `{reason}` (đã duyệt → bút toán đảo) | `pur.order.manage` |
| GET | `/api/purchase-orders/framework-contracts?supplierPartnerId=&onDate=` – HĐ nguyên tắc còn hiệu lực + bảng giá, KL đã đặt | `pur.order.manage` |

V098 – dòng điều chỉnh theo báo giá: đơn lập từ kết quả chọn (`/from-award/{awardId}`, và khi sửa đơn có `rfqAwardId`) trả thêm `adjustments: [{id, lineNo, adjustmentType (DISCOUNT|SHIPPING|OTHER), description, vatRate, grossAmount, amount}]` – chiết khấu / phí vận chuyển / chi phí khác của báo giá trúng (số trên báo giá đã gồm VAT, `amount` chưa VAT). Đơn giá dòng giữ nguyên như báo giá; `subtotalAmount`/`vatAmount`/`totalAmount` gồm dòng điều chỉnh, sổ COMMITTED = `subtotalAmount`. Đơn đặt một phần kết quả mang phần theo tỷ lệ giá trị lũy kế; đơn cuối chốt đúng số báo giá. Dòng điều chỉnh do máy chủ tính, không nhận từ thân yêu cầu. Cổng NCC `GET /api/portal/purchase-orders/{id}` cũng trả `adjustments`.

Đơn hàng nhận thêm `contractId` (HĐ nguyên tắc: cùng NCC, cùng tiền tệ, đang hiệu lực vào ngày đặt; vật tư phải có trong bảng giá; đơn giá/VAT lấy từ hợp đồng; lỗi `FRAMEWORK_EXPIRED`, `FRAMEWORK_QTY_EXCEEDED`, `FRAMEWORK_CEILING_EXCEEDED`, `FRAMEWORK_NO_MATCH`) và `deliveryWarehouseId` (kho đang hoạt động; kho công trình phải của dự án; bỏ trống → kho công trình duy nhất của dự án). Khi đơn được duyệt và khi gửi NCC, thủ kho của kho nhận nhận thông báo (`INVENTORY`).

## Kế hoạch mua hàng – `/api/purchase-plans`
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/purchase-plans[?projectId=&status=&search=]`, `/{id}` | `pur.order.view` (+ phạm vi dự án) |
| GET | `/candidates?projectId=&excludePlanId=` – dòng phiếu yêu cầu đã duyệt còn phải mua, chưa nằm trong kế hoạch mở, kèm người mua gợi ý | `pur.order.manage` |
| POST / PUT | `/api/purchase-plans`, `/{id}` (Nháp) | `pur.order.manage` |
| POST | `/{id}/issue` (đủ người mua + cách mua → thông báo từng người), `/{id}/close`, `/{id}/cancel` `{reason}` | `pur.order.manage` |
| PUT | `/{id}/lines/{lineId}` – đổi người mua / cách mua / HĐ / hạn (kế hoạch đã ban hành: báo người mua mới) | `pur.order.manage` |
| GET | `/my-tasks[?openOnly=true]` – dòng được giao cho người đang đăng nhập | `pur.order.view` |
| GET | `/buyers?search=` – người dùng nội bộ đang hoạt động (chỉ id, tên) | `pur.order.manage` |
| GET / PUT / DELETE | `/buyer-rules`, `/buyer-rules/{ruleId}` – người mua mặc định theo nhóm vật tư | xem `pur.order.view`; sửa `pur.order.manage` |

## Kho – đơn hàng chờ nhận
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/stock-documents/pending-receipts[?warehouseId=&projectId=&mine=&search=]` – đơn đã duyệt / đã gửi / nhận một phần còn hàng chưa nhập; `mine=true`: kho do người đang đăng nhập phụ trách; kèm phiếu nhập nháp mới nhất | `inv.stock.view` (+ phạm vi dự án) |

## Biên bản sai lệch giao nhận – `/api/receipt-discrepancies`
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/receipt-discrepancies[?projectId=&poId=&status=&search=]`, `/{id}` | `inv.stock.view` hoặc `pur.order.view` (+ phạm vi dự án) |
| GET | `/po/{poId}` – dòng đơn hàng (đặt / đã nhận / đã trả, đơn giá) để lập biên bản | `inv.stock.post` |
| POST / PUT | `/api/receipt-discrepancies`, `/{id}` (Nháp) – đơn phải đã duyệt..đã nhận đủ; phiếu nhập (nếu có) phải là phiếu nhập của chính đơn đó. Số sai lệch: thiếu = theo phiếu giao − thực nhận; khác = thực nhận − đạt; phải > 0 | `inv.stock.post` |
| POST | `/{id}/confirm` (khóa, báo người lập đơn và người mua phụ trách) | `inv.stock.post` |
| POST | `/{id}/resolve` `{lines:[{lineId, resolution, discountAmount}], note}` – mọi dòng phải có cách xử lý hợp lệ (thiếu: trả lại / giao bù; thừa: trả lại / chấp nhận); giảm giá ≤ số sai lệch × đơn giá | `pur.order.manage` |
| POST | `/{id}/cancel` `{reason}` (Nháp / Đã xác nhận) | `inv.stock.post` hoặc `pur.order.manage` |

Giảm giá đã chốt làm giảm giá trị được xuất hóa đơn của đơn hàng (`/api/ap-invoices` chặn vượt). Đơn đã quyết toán: không nhập kho (`PO_NOT_RECEIVABLE`), không ghi hóa đơn (`PO_SETTLED`).

## Đề nghị thanh toán nhà cung cấp – `/api/supplier-payment-requests`
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/supplier-payment-requests[?projectId=&poId=&requestType=&status=&search=]`, `/{id}` | `pur.order.view` hoặc `fin.payable.view` (+ phạm vi) |
| GET | `/po/{poId}/position[?excludeRequestId=]` – giá trị đặt / nhận / giảm giá / hóa đơn, tạm ứng (đề nghị, đã chi, đã và đang thu hồi), hóa đơn còn nợ, lý do chưa quyết toán được | như trên |
| POST / PUT | `/api/supplier-payment-requests`, `/{id}` (Nháp) `{requestType, poId, requestDate, dueDate, description, amount (tạm ứng), payableIds (thanh toán), advanceRecovery}` | `pur.order.manage` hoặc `fin.payable.manage` |
| POST | `/{id}/submit` – kiểm tra lại toàn bộ rồi trình quy trình `SUPPLIER_PAYMENT`; `/{id}/cancel` `{reason}` (Nháp) | như trên |

Kiểm tra ở máy chủ: tạm ứng ≤ giá trị đơn − tạm ứng đã đề nghị; thanh toán chỉ gồm hóa đơn mua của đơn, còn phần chưa lên kế hoạch chi, không nằm trong đề nghị khác (`PAYABLE_IN_REQUEST`); thu hồi ≤ tạm ứng còn lại và ≤ số đề nghị; quyết toán bị chặn (`SETTLEMENT_BLOCKED`) khi còn biên bản chưa xử lý, còn đề nghị khác đang mở, còn thiếu hàng chưa lập biên bản, hóa đơn không khớp giá trị nhận sau giảm giá, tạm ứng đã duyệt chưa chi, hoặc tạm ứng còn lại lớn hơn số còn phải trả. Khi duyệt: tạm ứng → khoản phải trả `ADVANCE`; thanh toán / quyết toán → bù trừ thu hồi vào hóa đơn (không phát sinh tiền); quyết toán → đơn `CLOSED`. Tiền chi vẫn qua kế hoạch thanh toán → lệnh chi.

BUG-KT-02 (sửa sau mô phỏng): khi đơn còn **tạm ứng đã chi chưa thu hồi** (đã chi − thu hồi đã duyệt), kế hoạch thanh toán và lệnh chi cho công nợ hóa đơn của đơn phải chừa lại đủ phần chưa lên kế hoạch để thu hồi: số được lên kế hoạch (thêm dòng / tăng dòng) tối đa = Σ phần còn phải trả chưa lên kế hoạch của các hóa đơn của đơn − tạm ứng chưa thu hồi; lập lệnh chi bị chặn khi phần đó đã nhỏ hơn tạm ứng chưa thu hồi (ví dụ tạm ứng chi sau khi kế hoạch đã duyệt). Lỗi 422 `ADVANCE_NOT_RECOVERED` nêu số tối đa và cách làm: lập đề nghị loại PAYMENT có khấu trừ tạm ứng, duyệt rồi mới chi phần còn lại.

## Hóa đơn bán ra – `/api/ar-invoices`

| Phương thức | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/ar-invoices[?projectId=&partnerId=&contractId=&paymentClaimId=&kind=CONTRACT\|OTHER&status=&from=&to=&search=&sort=&page=&pageSize=]` | `fin.receivable.view` (+ phạm vi dự án) |
| GET | `/summary` – số nháp, số đã ghi sổ, tiền hàng / VAT đã ghi sổ, số hồ sơ đã xác nhận chưa xuất đủ và giá trị còn lại | như trên |
| GET | `/uninvoiced-claims[?projectId=]` – hồ sơ thanh toán chủ đầu tư đã xác nhận còn giá trị chưa xuất hóa đơn (tối đa 200) | như trên |
| GET | `/{id}` – kèm `canManage`, công nợ liên quan, phần còn được xuất của hợp đồng / hồ sơ; V048: `invoiceKind`, hóa đơn gốc (`originalInvoiceId`, ký hiệu, số, ngày), `adjustmentReason`, `agreementRef`, `lines`, `related` (hóa đơn điều chỉnh / thay thế của hóa đơn này) | như trên |
| GET | `/vat-register?from=&to=&projectId=` (V048) – bảng kê thuế GTGT đầu ra: hóa đơn đã ghi sổ trong kỳ, nhóm theo thuế suất (KCT, KKKNT, 0, 5, 8, 10, KHAC), mỗi hóa đơn một dòng mỗi thuế suất; hóa đơn điều chỉnh mang số có dấu và số hóa đơn gốc; hóa đơn hủy / đã bị thay thế không đưa vào; kèm tên, MST, địa chỉ công ty. Thiếu ngày, đến < từ hoặc quá 1 năm → 400 | như trên |
| POST | `{projectId, partnerId, contractId?, paymentClaimId?, invoiceSeries?, invoiceNo, invoiceDate, dueDate?, subtotalAmount, vatAmount, description?, lines?}` – tạo nháp. `lines` (V048, tối đa 200): `{description, uomName?, quantity?, unitPrice?, amount, vatRateCode, vatAmount?}`; có dòng thì tiền hàng / thuế = tổng dòng (bỏ qua `subtotalAmount`, `vatAmount`); thuế dòng 5 / 8 / 10 % do máy chủ tính (làm tròn đến đồng), `0` / `KCT` / `KKKNT` = 0, `KHAC` lấy `vatAmount` gửi lên; có cả số lượng và đơn giá thì thành tiền phải bằng tích. Không gửi dòng: máy chủ tạo một dòng từ tiền hàng / thuế (tương thích cũ) | `fin.receivable.manage` |
| POST | `/{id}/adjustments` (V048) – nháp hóa đơn điều chỉnh cho hóa đơn đã ghi sổ (không phải hóa đơn điều chỉnh), cùng thân như trên + `adjustmentReason` (bắt buộc), `agreementRef?`; số có dấu; tổng hóa đơn gốc + điều chỉnh đã ghi sổ không âm (422 `ADJUSTMENT_BELOW_ZERO`) | như trên |
| POST | `/{id}/replacements` (V048) – nháp hóa đơn thay thế; 422 `HAS_ADJUSTMENTS` khi gốc đã có điều chỉnh ghi sổ, 409 `REPLACEMENT_EXISTS` khi đã có hóa đơn thay thế chưa hủy | như trên |
| PUT | `/{id}` (+ `rowVersion`) – chỉ khi nháp; lệch phiên bản → 409 | như trên |
| POST | `/{id}/post` – ghi sổ; bán khác sinh công nợ `AR_INVOICE` (hạn = hạn thanh toán hoặc +30 ngày) và doanh thu `INCURRED`. V048: điều chỉnh tăng của bán khác tạo công nợ riêng; điều chỉnh giảm giảm công nợ của hóa đơn gốc (không dưới số đã thu, không về 0 – 422 `RECEIVABLE_BELOW_RECEIVED`); doanh thu ghi theo số có dấu. Thay thế: hóa đơn gốc → `REPLACED`; bán khác thì hủy công nợ gốc (422 `RECEIVABLE_IN_USE` khi đã thu tiền), đảo doanh thu gốc rồi ghi như hóa đơn mới. Giới hạn hợp đồng / hồ sơ tính theo tổng có dấu, không tính hóa đơn đã bị thay thế | như trên |
| POST | `/{id}/cancel` `{reason}` – hủy; bán khác đã ghi sổ thì hủy công nợ và đảo bút toán (điều chỉnh giảm: khôi phục công nợ gốc). Không hủy được: hóa đơn đã bị thay thế, hóa đơn thay thế đã ghi sổ (`INVALID_STATUS`), hóa đơn có điều chỉnh đã ghi sổ (`HAS_ADJUSTMENTS`) | như trên |

Mã lỗi 422: `PROJECT_NOT_OPEN`, `CONTRACT_NOT_INVOICEABLE`, `CLAIM_NOT_SUBMITTED`, `INVOICE_EXCEEDS_CLAIM`, `INVOICE_EXCEEDS_CONTRACT`, `PERIOD_CLOSED`, `RECEIVABLE_IN_USE`, (V048) `ORIGINAL_NOT_POSTED`, `ORIGINAL_IS_ADJUSTMENT`, `HAS_ADJUSTMENTS`, `ADJUSTMENT_BELOW_ZERO`, `RECEIVABLE_BELOW_RECEIVED`; 409 `DUPLICATE_INVOICE`, `CONCURRENCY_CONFLICT`, `REPLACEMENT_EXISTS`. Mọi thay đổi ghi nhật ký (`fin.ArInvoice`: CREATE / UPDATE / POST / CANCEL / REPLACE).

## Phiếu thu – `/api/receipt-vouchers`

| Phương thức | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/receipt-vouchers[?partnerId=&projectId=&bankAccountId=&receivableId=&status=&from=&to=&search=&sort=voucherNo\|receiptDate\|amount\|partnerName\|status&page=&pageSize=]` | `fin.receivable.view` (+ phạm vi: mọi dự án của phiếu) |
| GET | `/summary[?…cùng bộ lọc]` – số phiếu / tiền đã thu, số phiếu hủy, công nợ còn mở và quá hạn trong phạm vi | như trên |
| GET | `/{id}` – kèm `canManage`, các dòng phân bổ và tình trạng hiện tại của từng công nợ | như trên |
| POST | `{partnerId, bankAccountId, receiptDate?, bankReference, description?, allocations:[{receivableId, amount}]}` – ghi sổ ngay: giao dịch ngân hàng IN, số đã thu của công nợ, doanh thu `SETTLED` theo dự án | `fin.receivable.manage` |
| POST | `/{id}/cancel` `{reason}` – hủy giao dịch, trả lại công nợ, đảo bút toán; số phiếu và số tham chiếu không dùng lại | như trên |
| POST | `/{id}/allocate` `{partnerId?, allocations:[{receivableId, amount}]}` – phân bổ tiền chưa phân bổ (V040); phiếu chưa có khách hàng thì gán `partnerId` | như trên |
| POST | `/{id}/refund` `{amount, refundDate?, reference?, description?}` – hoàn trả tiền thừa: giao dịch OUT trên tài khoản của phiếu (V040) | như trên |

V040: khi lập, `partnerId` tùy chọn nếu `allocations` rỗng; `amount` (tùy chọn, mặc định = tổng dòng) là số tiền về, phần dư là tiền chưa phân bổ; `bankReference` tùy chọn với quỹ tiền mặt. Danh sách thêm lọc `unallocated=true` và cột `unallocated`, `accountType`; tổng hợp thêm `unallocatedCount` / `unallocatedAmount`; chi tiết thêm `allocated`, `refunded`, `unallocated`, `refunds[]`, thông tin công ty / địa chỉ khách hàng (in phiếu) và `allocatedAt` / `allocatedByName` cho dòng phân bổ sau. Mã lỗi thêm: 422 `ALLOCATION_EXCEEDS_UNALLOCATED`, `REFUND_EXCEEDS_UNALLOCATED`.

Mã lỗi: 400 (thiếu / sai trường, ngày tương lai, trùng công nợ, tiền lẻ); 409 `DUPLICATE_BANK_REFERENCE`, `CONCURRENCY_CONFLICT` (đổi trạng thái đồng thời); 422 `RECEIVABLE_OTHER_PARTNER`, `RECEIVABLE_CLOSED`, `RECEIPT_EXCEEDS_OPEN`, `BANK_ACCOUNT_CLOSED`, `PERIOD_CLOSED`, `INVALID_STATUS`, `INSUFFICIENT_BALANCE`, `ADVANCE_ALREADY_RECOVERED`. Chi tiết công nợ phải thu (`receipts[]`) và giao dịch ngân hàng có thêm `voucherId` / `voucherNo` (`receiptVoucherId` / `receiptVoucherNo`).

## Phiếu thu / chi khác – `/api/cash-vouchers` (V042)

| Phương thức | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/cash-vouchers[?direction=IN\|OUT&category=&bankAccountId=&from=&to=&status=&search=&sort=&page=&pageSize=]` – `bankAccountId` lấy cả phiếu chuyển đến tài khoản đó | `pay.bank.view` |
| GET | `/summary` (cùng bộ lọc) – số phiếu / tiền thu khác, chi khác, chuyển nội bộ (đã ghi sổ), số phiếu đã hủy | như trên |
| GET | `/{id}` – chi tiết, thông tin công ty để in, giao dịch của phiếu (tài khoản, chiều, trạng thái, đã đối chiếu sao kê) | như trên |
| POST | `/` `{direction, category, bankAccountId, targetAccountId?, voucherDate?, amount, partnerId?, personName?, reference?, description, originalDocs?, statementLineId?}` – ghi sổ ngay | `pay.bank.manage` |
| POST | `/{id}/cancel` `{reason}` | như trên |

Mã lỗi: 400 (dữ liệu, dòng sao kê không khớp); 404; 409 `DUPLICATE_BANK_REFERENCE`, `CONCURRENCY_CONFLICT`; 422 `INSUFFICIENT_BALANCE`, `BANK_ACCOUNT_CLOSED`, `PERIOD_CLOSED`, `STATEMENT_LINE_RESOLVED`, `INVALID_STATUS`. Giao dịch ngân hàng (`GET /api/bank-accounts/{id}/transactions`) trả thêm `cashVoucherId`, `cashVoucherNo`; dòng sao kê và giao dịch gợi ý ghép cũng có số phiếu. `POST /api/bank-accounts/{id}/transactions` (ghi tay) giữ nguyên để tương thích, giao diện chuyển sang phiếu thu / chi khác.

## Sổ quỹ / sổ tiền gửi – `/api/bank-accounts/{id}/book` (V043)

| Phương thức | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/bank-accounts/{id}/book?from=&to=` – thông tin tài khoản và công ty (để in), `openingBalance` (số dư đầu tài khoản + giao dịch đã ghi trước `from`), `lines` (giao dịch đã ghi trong kỳ, theo ngày rồi thứ tự ghi: `docKind` CASH / RECEIPT / REFUND / PAYMENT / RECEIVABLE, `docId`, `docNo`, diễn giải, đối tượng, tham chiếu, `inAmount`, `outAmount`, `balance` lũy kế), `totalIn`, `totalOut`, `closingBalance`, `inCount`, `outCount`. Giao dịch đã hủy không vào sổ | `pay.bank.view` |

Mã lỗi: 400 (thiếu kỳ, đến ngày trước từ ngày, quá 366 ngày, quá 5.000 giao dịch); 404 (tài khoản không thuộc công ty). Đối chiếu sao kê (V043): `POST /api/bank-statements/preview` và `POST /api/bank-statements` nhận thêm cột `balanceColumn` (tự nhận cột "Số dư" / "Balance"); bản xem trước trả `balances` `{consistent, order ASC|DESC, opening, closing, closingDate, brokenRowNo, missingCount}`; `GET /api/bank-statements/{id}` trả thêm `openingBalance`, `closingBalance`, `balanceDate`, `bookBalance` (số dư sổ sách đến hết `balanceDate`), `balanceDifference` (sao kê − sổ).

## Chứng từ hồ sơ thanh toán, đối chiếu hợp đồng (V045)

| Phương thức | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/payment-claims/{id}` trả thêm `documents` (danh mục: `docType`, `title`, `isRequired`, `isReceived`, `receivedAt`, `receivedByName`, `documentId` / `documentNo` / `documentTitle`, `note`, `autoSource` – chứng từ tự có từ dữ liệu Conbase, `satisfied`) và `documentsMissing` | `acp.claim.view` |
| POST | `/api/payment-claims/{id}/documents/init` – tạo danh mục theo mẫu cho hồ sơ lập trước V045 (409 `CHECKLIST_EXISTS` nếu đã có) | `acp.claim.manage` + phạm vi dự án |
| POST | `/api/payment-claims/{id}/documents` `{title, isRequired}` – thêm chứng từ riêng (hồ sơ Nháp; tối đa 30; tên trùng → 400) | như trên |
| PUT | `/api/payment-claims/{id}/documents/{itemId}` `{isRequired?, isReceived?, documentId, note}` – đánh dấu đã nhận / bỏ, gắn tài liệu, ghi chú (gửi đủ `documentId`, `note`); đổi bắt buộc chỉ khi Nháp | như trên |
| DELETE | `/api/payment-claims/{id}/documents/{itemId}` – bỏ khỏi danh mục (Nháp; không bỏ biên bản nghiệm thu) | như trên |
| GET | `/api/contracts/{id}/reconciliation` – giá trị hợp đồng (gồm phát sinh), nghiệm thu đã duyệt / chờ duyệt, hồ sơ (giá trị, xác nhận, hóa đơn gắn hồ sơ, đã thu / trả), hóa đơn đã ghi sổ, `issues` (`danger`: `OVER_CONTRACT`, `OVER_INVOICED`, `INVOICE_ON_VOID_CLAIM`; `warning`: `INVOICE_AMOUNT`, `INVOICE_VAT`, `NO_INVOICE`, `UNCLAIMED`; `info`: `INVOICE_NOT_LINKED`, `ACCEPTANCE_PENDING`) | `acp.claim.view` + phạm vi dự án + `fin.receivable.view` / `fin.payable.view` theo chiều |

Mọi lệnh ghi trả lại chi tiết hồ sơ. `POST /api/payment-claims/{id}/submit` trả 422 `CLAIM_DOCS_MISSING` (kèm tên chứng từ) khi còn chứng từ bắt buộc chưa có. Mã lỗi khác: 400, 403, 404, 409, 422 `INVALID_STATUS`, `CHECKLIST_LOCKED`.

## Tài sản: vị trí kho, hợp đồng, thanh lý, kiểm kê (V047)

| Phương thức | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/equipment?warehouseId=&contractId=` – thêm bộ lọc; dòng có `currentWarehouseId`, `currentWarehouseName`, `contractNo` | `eqp.equipment.view` |
| GET | `/api/equipment/{id}` – thêm kho hiện tại, hợp đồng (số, tên, loại), `transfers`, `disposal`, `accumulatedDepreciation`, `bookValue` (đến hôm nay, tài sản sở hữu đang dùng) | `eqp.equipment.view` |
| POST / PUT | `/api/equipment` nhận thêm (V074 – E19) `depreciationMethod` `STRAIGHT_LINE` / `DECLINING` / `UNITS` và `totalUnits` (bắt buộc > 0 với `UNITS`; bỏ qua với phương pháp khác); 422 `DEPRECIATION_METHOD_LOCKED` khi đổi phương pháp / sản lượng sau khi đã trích khấu hao; `GET /api/equipment/{id}` trả thêm hai trường này | `eqp.equipment.manage` |
| POST / PUT | `/api/equipment` nhận thêm `contractId` (sở hữu → HĐ nhà cung cấp; thuê → HĐ thuê thiết bị cùng bên cho thuê; không nhận HĐ đã hủy; PUT không gửi = bỏ liên kết) và `warehouseId` (chỉ khi tạo: nhập kho ngay) | `eqp.equipment.manage` (+ `ctr.contract.view` khi gắn HĐ) |
| POST | `/api/equipment/{id}/transfer` `{warehouseId, transferDate?, note?}` – nhập / chuyển kho; 422 `EQUIPMENT_IN_USE` khi đang điều động, 400 khi cùng kho hoặc ngày trước lần di chuyển gần nhất / ở tương lai | `eqp.equipment.manage` |
| POST | `/api/equipment/{id}/return` nhận thêm `warehouseId?` – thu hồi về kho (ghi `RETURN`) | `eqp.equipment.manage` |
| POST | `/api/equipment/{id}/dispose` `{reason, disposalDate?, method?, buyerPartnerId?, proceeds?, disposalCost?, members?}` – cấp số TLTS, chốt nguyên giá / hao mòn / giá trị còn lại; mặc định `SCRAP` (sở hữu) hoặc `RETURN_OWNER` (thuê); `SALE` bắt buộc bên mua; thuê không có giá trị thu hồi | `eqp.equipment.manage` |
| GET | `/api/equipment/{id}/disposal` – dữ liệu in biên bản thanh lý 02-TSCĐ | `eqp.equipment.view` |
| GET | `/api/asset-counts?status=&from=&to=&search=` – mới nhất trước | `eqp.equipment.view` |
| GET | `/api/asset-counts/{id}` – biên bản, dòng (theo sổ / thực tế), tổng hợp `checked`, `found`, `missing`, `elsewhere`, `conditionChanged`, `missingCost` | `eqp.equipment.view` |
| POST | `/api/asset-counts` `{countDate?, warehouseId?, projectId?, members?, note?}` – chốt danh sách tài sản đang dùng trong phạm vi; 422 `NO_ASSETS` khi rỗng | `eqp.equipment.manage` |
| PUT | `/api/asset-counts/{id}/lines/{lineId}` `{result?, actualCondition?, note?}` – `MISSING` không ghi tình trạng, `ELSEWHERE` bắt buộc ghi chú | `eqp.equipment.manage` |
| POST | `/api/asset-counts/{id}/complete` `{conclusion?, rowVersion}` – 422 `COUNT_INCOMPLETE` khi còn dòng chưa kiểm; 409 khi `rowVersion` cũ | `eqp.equipment.manage` |
| POST | `/api/asset-counts/{id}/cancel` `{reason}` | `eqp.equipment.manage` |

## Biên bản thanh lý hợp đồng, lịch sử kết quả đấu thầu (V046)

| Phương thức | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/settlements/{id}/liquidation` – dữ liệu in biên bản: số, trạng thái, hợp đồng (số, tên, loại, ngày ký, chiều), dự án, công ty và đối tác (địa chỉ, MST, người đại diện theo pháp luật), giá trị hợp đồng / phát sinh / quyết toán / đã thanh toán / giữ lại bảo hành / còn phải thanh toán, công nợ hoàn trả bảo hành (số, hạn), `companyIsPartyA` | `ctr.contract.view` + phạm vi dự án |
| PUT | `/api/settlements/{id}/liquidation` `{place, ownerRepName, ownerRepTitle, partnerRepName, partnerRepTitle, note}` – cấp số BBTL ở lần lưu đầu; `note` chỉ đổi khi quyết toán Nháp | `ctr.contract.manage` + phạm vi dự án |
| GET | `/api/tenders/results?from=&to=&investorPartnerId=` – gói có kết quả (trúng / trượt / hủy) trong kỳ theo ngày kết quả: tổng hợp (tỷ lệ trúng = trúng / (trúng + trượt)), từng gói (đơn vị trúng, giá trúng, chênh lệch %), theo chủ đầu tư, theo đối thủ; tối đa 2000 gói (`truncated`); `from > to` → 400 | `tnd.view` |
| GET | `/api/tenders/{id}/history` – diễn biến trạng thái của gói (cũ → mới) | `tnd.view` |

## Phân bổ phiếu chi khác cho dự án, kiểm kê quỹ (V044)

| Phương thức | Đường dẫn | Quyền |
|---|---|---|
| PUT | `/api/cash-vouchers/{id}/allocations` `{lines:[{projectId, costCodeId?, amount, note?}]}` – thay toàn bộ phân bổ (mảng rỗng = bỏ phân bổ); đảo bút toán cũ rồi ghi INCURRED + SETTLED cho từng dòng. Chi tiết phiếu trả thêm `allocations`, `canAllocate`, `cashCountId`, `cashCountNo` | `pay.bank.manage` + phạm vi từng dự án |
| GET | `/api/cash-counts?bankAccountId=&status=&from=&to=&search=&sort=countNo|countDate|difference|status` | `pay.bank.view` |
| GET | `/api/cash-counts/{id}` – biên bản, `lines` (mệnh giá, số tờ, thành tiền), phiếu xử lý, thông tin công ty để in | `pay.bank.view` |
| POST | `/api/cash-counts` `{bankAccountId, countDate?, actualAmount?, lines?:[{denomination, quantity}], members?, cashierName?, reason?, conclusion?}` – có `lines` thì thực tế = tổng mệnh giá (`actualAmount` nếu gửi phải bằng); có chênh lệch thì `reason` bắt buộc | `pay.bank.manage` |
| POST | `/api/cash-counts/{id}/cancel` `{reason}` | `pay.bank.manage` |

`POST /api/cash-vouchers` nhận thêm `cashCountId`: phiếu xử lý chênh lệch – cùng quỹ, thừa → `IN` + `OTHER_IN`, thiếu → `OUT` + `OTHER_OUT`, số tiền = |chênh lệch|. Mã lỗi: 400 (dữ liệu, tổng phân bổ vượt phiếu, trùng dự án + mã chi phí, số lẻ đồng, thiếu lý do chênh lệch, ngày tương lai); 403 (không quyền / ngoài phạm vi dự án); 404; 409 (đổi trạng thái đồng thời); 422 `NOT_ALLOCATABLE`, `INVALID_STATUS`, `PROJECT_NOT_OPEN`, `NOT_CASH_FUND`, `BANK_ACCOUNT_CLOSED`, `CASH_COUNT_SETTLED`, `CASH_COUNT_NO_DIFFERENCE`.

## Đối chiếu sao kê – `/api/bank-statements` (V041)

| Phương thức | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/bank-statements[?bankAccountId=&search=&page=&pageSize=]` – sao kê đã nhập, số dòng đã ghép / bỏ qua / chưa ghép | `pay.bank.view` |
| GET | `/{id}`, `/{id}/lines[?status=UNMATCHED\|MATCHED\|IGNORED&direction=&search=&page=&pageSize=]` – chi tiết, tổng tiền vào / ra (chưa ghép), các dòng kèm giao dịch / phiếu đã ghép | như trên |
| POST | `/preview` (multipart: `file`, `bankAccountId`, cột tùy chọn `headerRow`, `dateColumn`, `creditColumn`, `debitColumn`, `amountColumn`, `referenceColumn`, `descriptionColumn`, `counterpartyNameColumn`, `counterpartyAccountColumn`) – đọc tệp, trả cột nhận được, 20 dòng đầu, tổng, số dòng trùng, lỗi; không lưu | `pay.bank.manage` |
| POST | `/` (multipart như trên + `note`) – nhập các dòng mới và tự ghép ngay | như trên |
| POST | `/{id}/auto-match` – chạy lại tự ghép (theo số tham chiếu, rồi theo ngày + số tiền khi chỉ có một khả năng) | như trên |
| DELETE | `/{id}` – xóa sao kê không còn dòng đã ghép | như trên |
| GET | `/lines/{lineId}/candidates` – giao dịch chưa ghép cùng tài khoản / chiều / số tiền trong ±10 ngày; với tiền vào: gợi ý khách hàng (tài khoản đối ứng, mã số thuế, tên) và công nợ (số công nợ / hồ sơ thanh toán trong nội dung, hoặc cùng khách hàng và đúng số còn phải thu) | `pay.bank.view` |
| POST | `/lines/{lineId}/match` `{bankTransactionId}`, `/unmatch`, `/ignore` `{reason}`, `/restore` | `pay.bank.manage` |

V049: tệp nhận `.xlsx`, `.xls` (Excel 97-2003, hoặc bảng HTML / XML Spreadsheet 2003 / văn bản phân tách tab mà ngân hàng lưu đuôi .xls – nhận theo nội dung), `.csv`, MT940 (`.sta`, `.mt940`, `.940`, `.txt`; bỏ qua các cột tùy chọn). Bản xem trước trả thêm `format` (`XLSX` / `XLS` / `CSV` / `MT940`) và với MT940 `statements` `[{reference, account, currency, opening, openingDate, closing, closingDate, lineCount, balanceMismatch}]`; danh sách / chi tiết trả `format` (thêm `API` cho sao kê lấy qua kết nối). MT940 của tài khoản khác hoặc loại tiền khác → 400; nội dung không phải MT940 / không phải bảng tính → 400.

Lập chứng từ từ dòng: `POST /api/receipt-vouchers` và `POST /api/bank-accounts/{id}/transactions` nhận thêm `statementLineId` – tài khoản, ngày, (chiều) và số tiền phải đúng của dòng; để trống số tham chiếu thì lấy của dòng. Mã lỗi: 400 (tệp / cột / dòng không đọc được, không đúng dòng sao kê); 422 `STATEMENT_NO_NEW_LINES`, `STATEMENT_LINE_RESOLVED`, `STATEMENT_MISMATCH`, `STATEMENT_HAS_MATCHES`, `INVALID_STATUS`; 409 `CONCURRENCY_CONFLICT`.

## Kết nối API ngân hàng – `/api/bank-connections` (V049)
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/providers` – chuẩn kết nối có sẵn `[{code, name, description, needsBaseUrl, needsSecret, usesClientId}]` (hiện có `CONBASE_JSON`) | `pay.bank.view` |
| GET | `/`, `/{id}` – kết nối của các tài khoản ngân hàng: chuẩn, địa chỉ, client ID, `hasSecret`, `secretHint` (che), lịch, lấy lùi, bật / tắt, lần lấy gần nhất; **không bao giờ trả khóa bí mật** | như trên |
| GET | `/{id}/runs` – 50 lần lấy gần nhất | như trên |
| POST | `/` `{bankAccountId, providerCode, baseUrl?, clientId?, secret?, syncIntervalMinutes?, lookbackDays?, isActive, rowVersion?}` – tạo / sửa kết nối của tài khoản (chỉ tài khoản loại BANK). Khóa bắt buộc khi tạo và khi đổi máy chủ / chuẩn; để trống = giữ khóa đã lưu | `pay.bank.manage` + `core.integration.manage` |
| POST | `/{id}/sync` – lấy ngay: kỳ = từ ngày cuối của sao kê gần nhất trừ số ngày lấy lùi (lần đầu 30 ngày), tối đa 92 ngày, không trước ngày mở tài khoản, đến hôm nay; giao dịch mới thành sao kê `format = API` (loại trùng, kiểm tra số dư, tự ghép như tệp). Lỗi phía ngân hàng / dữ liệu sai trả **200** với lần lấy `FAILED` và lời nhắn (không nhập dòng nào) | `pay.bank.manage` |

Mã lỗi: 422 `CONNECTION_INACTIVE` (kết nối đang tắt), `CONNECTOR_MISSING` (chuẩn đã cấu hình không còn trong bản ứng dụng); 409 `CONCURRENCY_CONFLICT`; 400 địa chỉ không phải https / trỏ vào mạng nội bộ, thiếu khóa, lịch ngoài 60–10.080 phút, lấy lùi ngoài 0–31 ngày. Nhật ký `pay.BankConnection`: CREATE / UPDATE (không chứa khóa) / SYNC. Tác vụ nền 15 phút một lần lấy các kết nối bật có lịch đã đến hạn.

**Chuẩn kết nối Conbase v1 (`CONBASE_JSON`)** – cổng của ngân hàng hoặc bộ chuyển đổi nội bộ trả:
`GET {baseUrl}/accounts/{accountNo}/transactions?from=yyyy-MM-dd&to=yyyy-MM-dd&page=n`, tiêu đề `Authorization: Bearer {khóa}`, `X-Client-Id: {client ID}` (nếu có) →
`{ "accountNo": "...", "currency": "VND", "items": [ { "date": "yyyy-MM-dd", "direction": "IN|OUT" (hoặc C/CR/CREDIT, D/DR/DEBIT), "amount": 1000000, "reference": "...", "description": "...", "counterpartyName": "...", "counterpartyAccount": "...", "balance": 5000000 } ], "nextPage": 2 | null }`.
Số tài khoản và loại tiền phải trùng tài khoản trong hệ thống; số tiền > 0, nguyên đồng với VND; ngày trong kỳ yêu cầu; tối đa 100 trang, 5.000 giao dịch mỗi lần. Bộ chuyển đổi riêng của từng ngân hàng là một `IBankApiConnector` mới, cần đặc tả / hợp đồng API của ngân hàng đó.

## Sổ chứng thư bảo lãnh – `/api/guarantees`
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/guarantees[?projectId=&partnerId=&contractId=&tenderPackageId=&direction=REVENUE\|COST&guaranteeType=&status=&attention=true&search=&sort=]` – mặc định bảo lãnh còn hiệu lực trước, gần hết hạn trước; `attention` = còn hiệu lực và hết hạn trong 30 ngày hoặc đã quá hạn | `ctr.contract.view` (+ phạm vi dự án) |
| GET | `/summary` (số đang hiệu lực, tổng công ty phát hành / nhận từ đối tác, số sắp hết hạn / quá hạn), `/{id}` (kèm lịch sử sửa đổi, `canManage`) | như trên |
| POST | `/{id}/release` `{note?, date?}`; `/{id}/claim` `{note (bắt buộc), date?}` – chỉ trong thời hạn; `/{id}/expire` `{note?}` – chỉ khi đã quá ngày hết hạn | `ctr.contract.manage` (+ phạm vi) |
| POST | `/{id}/extend` `{amendmentNo?, amendmentDate?, newExpiryDate?, newAmount?, note?}` – hết hạn không lùi, giá trị > 0 nguyên đồng, phải có thay đổi; bảo lãnh đã hết hạn hoặc hợp đồng đã hủy → 422 | như trên |

V049 – bảo lãnh dự thầu: `POST /api/tenders/{id}/bid-bonds` `{issuingBank, guaranteeNo, amount?, issueDate, expiryDate}` (`tnd.package.manage`) – trống giá trị = mức bảo đảm dự thầu của gói, không được thấp hơn mức đó; hết hạn không trước thời điểm đóng thầu; trùng ngân hàng + số → 400; gói đã trúng / trượt / hủy → 422 `TENDER_CLOSED`; nhật ký `ADD_BID_BOND`. Trong sổ: `contractId` = null, có `tenderPackageId`, `tenderPackageCode`, `tenderPackageName`, `tenderStatus`; đối tác = bên mời thầu, dự án khi gói có dự án. Người chỉ có `tnd.package.view` xem được bảo lãnh dự thầu; gia hạn bảo lãnh của gói đã trượt / hủy → 422. Nhắc hạn gửi người phụ trách gói thầu và người ghi bảo lãnh.

Chỉ thao tác trên bảo lãnh còn hiệu lực (`GUARANTEE_CLOSED`). Dự án ngoài phạm vi → 404. Mọi thay đổi ghi nhật ký (`ctr.Guarantee`: RELEASE / CLAIM / EXPIRE / EXTEND). Nhắc hạn: tác vụ hệ thống 12 giờ một lần (cùng tác vụ nhắc nghĩa vụ hợp đồng) gửi thông báo cho người phụ trách hợp đồng (không có thì người lập) và người ghi bảo lãnh, mỗi mốc một lần: còn 30 ngày, còn 7 ngày, quá hạn chưa đóng.

## Phân bổ theo tỷ lệ, kiểm kê quỹ ngoại tệ, lịch kiểm kê (V050)
| Method | Đường dẫn | Quyền |
|---|---|---|
| POST | `/api/cash-vouchers/{id}/allocation-proposal` `{basis: PERCENT\|COST\|REVENUE\|CONTRACT_VALUE, amount, from?, to?, costCodeId?, projects?:[{projectId, percent}]}` – chỉ tính, không ghi: trả `{basis, from, to, amount, totalWeight, lines:[{projectId, projectCode, projectName, costCodeId, weight, ratio, amount}]}`; chia theo phần dư lớn nhất nên tổng dòng đúng bằng `amount` (nguyên đồng). `PERCENT` cần danh sách dự án, tổng 100 %; `COST` / `REVENUE` cần kỳ (tổng phát sinh trong sổ cái dự án, không tính chính các phiếu chi khác); `CONTRACT_VALUE` theo giá trị hợp đồng của dự án đang mở | `pay.bank.manage` |
| PUT | `/api/cash-vouchers/{id}/allocations` nhận thêm `basis`, `from`, `to` và `ratio` mỗi dòng (0 < tỷ lệ ≤ 1, 6 chữ số thập phân; tổng ≤ 1) – không gửi `basis` = `MANUAL`. Chi tiết phiếu trả `allocationBasis`, `allocationFrom`, `allocationTo`, mỗi dòng `ratio` | như trên |
| POST | `/api/cash-counts` nhận thêm `exchangeRate` – bắt buộc với quỹ ngoại tệ (> 0, tối đa 6 chữ số thập phân, ≤ 1.000.000), không nhận với quỹ VND. Danh sách / chi tiết trả `currencyCode`, `exchangeRate`; chi tiết thêm `formCode` (`08a-TT` / `08b-TT`), `bookBalanceVnd`, `actualAmountVnd`, `differenceVnd` | `pay.bank.manage` (xem `pay.bank.view`) |
| GET | `/api/cash-counts/schedules` – mọi quỹ tiền mặt đang dùng (hoặc đã có lịch): tần suất, người phụ trách, hiệu lực từ, lần kiểm kê gần nhất, `dueStatus` (`NONE` / `UPCOMING` / `DUE` / `OVERDUE` / `DONE`), `periodEnd` | `pay.bank.view` |
| GET | `/api/cash-counts/schedules/staff?search=` – người có thể phụ trách | `pay.bank.manage` |
| PUT | `/api/cash-counts/schedules/{bankAccountId}` `{frequency, responsibleUserId?, isActive, effectiveFrom?, rowVersion?}` – tạo / sửa lịch (bắt buộc `rowVersion` khi sửa) | `pay.bank.manage` |

Mã lỗi: 422 `NOT_ALLOCATABLE`, `NO_ALLOCATION_BASIS` (không dự án nào có căn cứ khác 0), `TOO_MANY_PROJECTS`, `NOT_CASH_FUND`, `BANK_ACCOUNT_CLOSED`; 409 `CONCURRENCY_CONFLICT`; 400 tỷ lệ / tỷ giá / kỳ / tần suất không hợp lệ, người phụ trách không hợp lệ. Nhật ký: phân bổ ghi cả cách và tỷ lệ; biên bản ghi loại tiền và tỷ giá; `pay.CashCountSchedule` CREATE / UPDATE. Nhắc kiểm kê: tác vụ hệ thống 12 giờ một lần, mỗi kỳ (cuối tháng / quý / năm) gửi tối đa 2 thông báo cho người phụ trách (không có thì người lập lịch): *đến hạn* từ 2 ngày trước cuối kỳ, *quá hạn* sau 5 ngày; kỳ được coi là đã kiểm kê khi có biên bản ngày từ 4 ngày trước cuối kỳ trở đi.

## Sổ cái kế toán TT99 – `/api/gl` (V053)
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/gl/setting` – trạng thái sổ cái của công ty (`enabled`, `startDate`, `enabledAt`, `lastRunAt`, `accountCount`, `mappedRoles` / `totalRoles`, `entryCount`, `issueCount`, `canView` / `canManage` / `canSetup`; V074: `inventoryMethod` `PERPETUAL`/`PERIODIC`, `fiscalYearStartMonth` 1–12) | `fin.gl.view` |
| PUT | `/api/gl/setting/options` `{inventoryMethod, fiscalYearStartMonth, rowVersion?}` (V074 – E18/E20) – phương pháp hàng tồn kho và tháng bắt đầu năm tài chính; 400 khi giá trị sai, 409 khi `rowVersion` cũ, 422 `OPTIONS_MID_YEAR` khi lần kết chuyển gần nhất không phải ngày cuối năm tài chính; ghi nhật ký `SET_OPTIONS` | `fin.gl.setup` |
| GET | `/api/gl/accounts` | `fin.gl.view` |
| POST | `/api/gl/accounts/seed` – nạp hệ thống tài khoản TT99 (bỏ qua mã đã có) → số tài khoản thêm | `fin.gl.setup` |
| POST / PUT | `/api/gl/accounts`, `/api/gl/accounts/{id}` `{code, name, nature, isActive, trackPartner, trackProject, note?, rowVersion}` (tài khoản cha suy ra từ mã; sửa không đổi mã) | `fin.gl.setup` |
| GET / PUT | `/api/gl/roles` – vai trò định khoản → tài khoản (`[{roleCode, accountId}]`, chỉ tài khoản chi tiết đang dùng) | xem `fin.gl.view` / sửa `fin.gl.setup` |
| POST | `/api/gl/preview` `{startDate}` – **chỉ tính, không ghi**: số bút toán / đảo, tổng Nợ = Có, các vấn đề, đối chiếu với số dư nghiệp vụ (có giải thích từng phần) | `fin.gl.setup` |
| POST | `/api/gl/enable` `{startDate, confirm: true}` – định khoản lại toàn bộ chứng từ từ ngày bắt đầu (lần chạy `HISTORY`) rồi bật tự động | `fin.gl.setup` |
| POST | `/api/gl/disable` → setting – dừng định khoản tự động (bút toán đã ghi giữ nguyên) | `fin.gl.setup` |
| POST | `/api/gl/run` – định khoản ngay chứng từ mới / mới hủy | `fin.gl.manage` |
| GET | `/api/gl/runs`, `/api/gl/issues[?page=&search=]` | `fin.gl.view` |
| GET | `/api/gl/reconciliation` – sổ cái so với số dư nghiệp vụ: tiền từng tài khoản, phải thu, phải trả, tồn kho (`book`, `ledger`, `difference`, `explained[{label, amount}]`, `unexplained`). Tồn kho (152) được giải thích: phiếu kho trước ngày bắt đầu ghi sổ, bút toán số dư đầu kỳ / thủ công vào tài khoản vật tư, phiếu kho đã ghi sổ chưa có bút toán (chưa chạy định khoản / không quy đổi được), chênh lệch làm tròn chuyển kho (dữ liệu cũ) | `fin.gl.view` |
| GET | `/api/gl/entries[?search=&kind=&sourceType=&accountId=&from=&to=&page=]`, `/api/gl/entries/{id}` | `fin.gl.view` |
| POST | `/api/gl/entries` `{kind: MANUAL\|OPENING, entryDate, description, lines:[{accountId, debit, credit, partnerId?, projectId?, bankAccountId?, description?}]}` | `fin.gl.manage` |
| POST | `/api/gl/entries/{id}/reverse` `{reason, date?}` – lập bút toán đảo cho bút toán thủ công / số dư đầu kỳ (ngày không trước ngày bút toán) | `fin.gl.manage` |
| GET | `/api/gl/opening-suggestion` – gợi ý số dư đầu kỳ từ số dư tiền và tồn kho tại ngày bắt đầu | `fin.gl.manage` |
| GET | `/api/gl/reports/trial-balance?from=&to=` – cân đối phát sinh (đầu kỳ, phát sinh, cuối kỳ; cộng dồn lên tài khoản tổng hợp, có cấp tài khoản để lọc trên màn hình) | `fin.gl.view` |
| GET | `/api/gl/reports/account-ledger?accountId=&from=&to=&partnerId=&projectId=` – sổ cái / sổ chi tiết tài khoản (số dư đầu, từng dòng, lũy kế) | `fin.gl.view` |


**Chuyển tiền khác loại tiền (V058)**: `POST /api/cash-vouchers` nhận thêm `targetAmount` (số tiền nhận theo loại tiền của tài khoản đích) – bắt buộc khi `category = TRANSFER` và hai tài khoản khác loại tiền, từ chối (400) trong mọi trường hợp khác; danh sách và chi tiết phiếu trả `targetAmount`, chi tiết thêm `targetCurrencyCode`.

**Ngoại tệ (V057)**

| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/gl/fx?asOf=&currency=` – `{asOf, baseCurrency, maxRateAgeDays (31), currencies[{id, code, name, isBase}], rates[{id, currencyCode, rateDate, rate, note, updatedAt, updatedByName}], balances[{accountCode, partnerName, bankAccountCode, currencyCode, fxBalance, vndBalance, rate, rateDate, revalued, difference}], canManage}` – số dư có gốc ngoại tệ trên sổ cái tại ngày và chênh lệch nếu đánh giá lại | `fin.gl.view` |
| PUT | `/api/gl/fx/rates` `{currencyCode, rateDate, rate, note?}` – nhập / thay tỷ giá của ngày | `fin.gl.manage` |
| DELETE | `/api/gl/fx/rates/{id}` – xóa tỷ giá (bút toán đã ghi không đổi) | `fin.gl.manage` |

Thay đổi ở API có sẵn (không đổi đường dẫn): dòng bút toán (`GET /api/gl/entries/{id}`) có `currencyCode`, `fxAmount`; `POST /api/gl/entries` nhận `currencyCode`, `fxAmount` (dương, cùng bên Nợ / Có) trên dòng; gợi ý số dư đầu kỳ có tài khoản ngân hàng ngoại tệ (quy đổi theo tỷ giá ngày gợi ý); kết chuyển nhận `revalue` (mặc định `true`), xem trước có `fxDifference`, lần kết chuyển có `fxDiffAmount`; đối chiếu tài khoản ngân hàng ngoại tệ so theo nguyên tệ; B03 chỉ tiêu 61 lấy từ bút toán đánh giá lại tiền; mã cảnh báo mới `FX_RATE_MISSING`.

**Hoàn thiện báo cáo và tờ khai (V056)**

| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/gl/statements/b01/reclass?asOf=` – `lines[{lineCode, name, longTermCode, longTermName, shortTermBalance, amount, note}]`, `updatedAt`, `updatedByName`, `canManage` | `fin.gl.view` |
| PUT | `/api/gl/statements/b01/reclass` `{asOf, lines:[{lineCode, amount, note?}]}` – thay toàn bộ phân loại của ngày (danh sách rỗng = bỏ phân loại). 400: chỉ tiêu không phân loại được, số âm / lẻ, vượt số dư chỉ tiêu ngắn hạn, trùng chỉ tiêu | `fin.gl.manage` |

Thay đổi ở API có sẵn (không đổi đường dẫn): `GET /api/gl/statements/b01` thêm chỉ tiêu 211, 212, 215, 331, 332, 333, 336 và áp dụng phân loại dài hạn của ngày lập / ngày đầu năm (vượt số dư → chỉ chuyển phần có, kèm cảnh báo); `GET /api/gl/statements/b02` tính chỉ tiêu 23 từ tài khoản gán vai trò `INTEREST_EXPENSE` (tài khoản chi tiết của 635, mặc định 6351); `GET /api/gl/tax-returns/{id}` thêm `amendment` (tờ khai bổ sung: `previousId`, `lines[{code, label, declared, adjusted, difference}]`, `payableIncrease`, `payableDecrease`, `carryForwardChange`, `deadline`, `interestUntil`, `lateDays`, `lateInterestEstimate`, `note`) và `relief` / `reliefTruncated` (01/GTGT: dòng hóa đơn bán ra thuế suất 8%, tối đa 3000); bản xem trước / thực hiện kết chuyển có thêm bước `PROD` (621/622/623/627 → 154).

**Tờ khai thuế (V055)**

| Method | Đường dẫn | Quyền |
|---|---|---|
| | Nhóm E (V074): tờ khai TNDN tạm tính quý / 03-TNDN tính kỳ theo năm tài chính (`fiscalYearStartMonth`; năm = năm dương lịch bắt đầu năm tài chính, quý tính từ tháng đầu năm tài chính, nhãn kỳ kèm ngày khi khác dương lịch); 01/GTGT vẫn theo tháng / quý dương lịch. 03/TNDN thêm cảnh báo gợi ý C3a = lỗ các năm trước còn được chuyển (từ C1 − C2 âm của các 03/TNDN đã chốt, lỗ năm trước dùng trước, tối đa 5 năm) – không tự điền | |
| GET | `/api/gl/tax-returns?year=` – danh sách (tối đa 500): loại, kỳ, lần bổ sung, trạng thái, thuế suất, số phải nộp, chuyển kỳ sau / nộp thừa, người chốt / hủy | `fin.gl.view` |
| GET | `/api/gl/tax-returns/{id}` – chi tiết: `lines[{code, label, level, bold, editable, isManual, amount, formula, isRate, memo, source}]`, `checks`, `warnings`, `inputs` (chứng từ có thuế đầu vào, tối đa 3000 + `inputsTruncated`), `outputs` (bán ra theo thuế suất), tên / MST / địa chỉ công ty, `canManage` / `canFinalize` / `canCancel` / `canSupplement`, `live` (bản nháp: tính lại theo dữ liệu hiện tại mỗi lần đọc; đã chốt: số đã lưu + cảnh báo nếu dữ liệu đổi sau khi chốt) | `fin.gl.view` |
| POST | `/api/gl/tax-returns` `{formCode: '01/GTGT'|'TNDN_Q'|'03/TNDN', periodKind?: 'M'|'Q', year, periodNo?, supplement?, taxRate?, values?: {mã: số|null}, note?}` – lập bản nháp (định khoản chứng từ mới trước khi tính nếu sổ cái đang bật). `supplement: true` chỉ khi tờ khai gần nhất của kỳ đã chốt; bản bổ sung lấy lại các số nhập tay của bản trước | `fin.gl.manage` |
| PUT | `/api/gl/tax-returns/{id}` `{taxRate?, values?, note?, rowVersion?}` – lưu số nhập tay (null = dùng số tính) và tính lại; chỉ bản nháp | `fin.gl.manage` |
| POST | `/api/gl/tax-returns/{id}/finalize` – tính lại lần cuối và chốt (kỳ phải đã kết thúc) | `fin.gl.manage` |
| POST | `/api/gl/tax-returns/{id}/cancel` `{reason}` – hủy bản nháp hoặc tờ khai đã chốt chưa có bổ sung sau (giữ lại, không xóa) | `fin.gl.manage` |

Chỉ tiêu nhập tay: 01/GTGT `22` (mặc định = [43] tờ khai kỳ trước đã chốt), `23`, `23a`, `24a`, `25`, `37`, `38`, `39a`, `40b`, `42`; TNDN quý `T2`–`T5`, `T9`; 03/TNDN `B2`–`B7`, `B9`–`B11`, `B14`, `C2`, `C3a`, `C3b`, `C5`, `X3`, `X5`. Mã lỗi V055: 422 `TAX_RETURN_EXISTS`, `TAX_PERIOD_OVERLAP` (đã kê khai kỳ trùng theo tháng / quý), `TAX_SUPPLEMENT_NEEDS_FINAL`, `TAX_SUPPLEMENT_LIMIT`, `TAX_RETURN_NOT_DRAFT`, `TAX_PERIOD_OPEN` (chốt khi kỳ chưa kết thúc), `TAX_RETURN_CANCELLED`, `TAX_SUPPLEMENT_EXISTS`; 409 xung đột phiên bản; 400 loại / kỳ không hợp lệ, kỳ chưa bắt đầu, chỉ tiêu không được nhập, số âm / lẻ, ràng buộc của mẫu ([42] ≤ [41], [40b] ≤ [40a], [25] ≤ [24], lỗ chuyển ≤ thu nhập…), thuế suất ngoài 0–50%, thiếu lý do hủy.

**Kết chuyển cuối kỳ và báo cáo tài chính (V054)**

| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/gl/closings` – các lần kết chuyển (kỳ, giá vốn, GTGT khấu trừ, thuế TNDN, LN trước / sau thuế, số bút toán, trạng thái, người ghi / hủy, `canCancel` = lần mới nhất và có quyền) | `fin.gl.view` |
| POST | `/api/gl/closings/preview` `{to, from?, cogs?:[{projectId, amount}], vatOffset, citAmount?, carryForward, note?}` – **chỉ tính, không ghi**: kỳ (từ mặc định = sau lần kết chuyển trước hoặc 01/01), dự án (dở dang 154, doanh thu trong kỳ, giá vốn gợi ý = toàn bộ dở dang của dự án có doanh thu; `cogs` bỏ trống = theo gợi ý), số GTGT, LN trước thuế, thuế gợi ý 20% (`citAmount` bỏ trống = theo gợi ý, 0 = không ghi), các bút toán sẽ ghi, `warnings`, `blockers` | `fin.gl.manage` |
| | Nhóm E (V074): thêm `cogsBasis` `WIP` (mặc định – như trên) / `RATIO` (giá vốn gợi ý = doanh thu trong kỳ × ngân sách chi phí ÷ giá trị hợp đồng của dự án, tối đa bằng dở dang; dự án thiếu số liệu → toàn bộ dở dang + cảnh báo); dòng dự án thêm `costRatio`. Từ ngày mặc định = ngày đầu năm tài chính; `carryForward` chỉ khi ngày kết chuyển là ngày cuối năm tài chính (`canCarryForward`). Công ty dùng kiểm kê định kỳ: bước `PROD` chuyển dở dang 154x đầu kỳ và 621–627 → 631 (vai trò `PERIODIC_COST`), giá vốn lấy từ 631, bước mới `WIPEND` chuyển phần còn lại 631 → 154 | |
| POST | `/api/gl/closings` (cùng nội dung + `confirm: true`) – định khoản chứng từ mới trước (khi đang bật), rồi tính lại và ghi trong một giao dịch | `fin.gl.manage` |
| POST | `/api/gl/closings/{id}/cancel` `{reason}` – bút toán đảo cùng ngày cho lần kết chuyển mới nhất | `fin.gl.manage` |
| GET | `/api/gl/statements/b01?asOf=` – B01-DN tại ngày; cột so sánh = đầu năm (31/12 năm trước + bút toán số dư đầu kỳ ngày 01/01); `lines[{code, name, level, bold, current, previous, source}]`, `checks` (270 = 440 cuối kỳ và đầu năm), `warnings`, `basis`, tên / MST / địa chỉ công ty | `fin.gl.view` |
| GET | `/api/gl/statements/b02?from=&to=` – B02-DN; cột so sánh = cùng kỳ năm trước; bỏ các bút toán kết chuyển sang 911 / 421 (giữ giá vốn và thuế TNDN do kết chuyển ghi) | `fin.gl.view` |
| GET | `/api/gl/statements/b03?from=&to=` – B03-DN phương pháp trực tiếp; bút toán số dư đầu kỳ tính vào chỉ tiêu 60, không phải dòng tiền; `checks` 70 = số dư tiền trên sổ cái (kỳ này, cùng kỳ năm trước) | `fin.gl.view` |

Mã lỗi V054: 422 `CLOSING_ROLES_MISSING` (chưa gán vai trò kết chuyển – nạp lại hệ thống tài khoản), `CLOSING_BLOCKED` (còn điều kiện chặn: tài khoản 621/622/623/627/631 còn số dư, không có gì để kết chuyển, kỳ đã khóa, đã có lần kết chuyển ngày sau), `LATER_CLOSING_EXISTS`, `CLOSING_CANCELLED`, `PERIOD_CLOSED`, `ENTRY_CLOSING`; 409 xung đột khi hủy đồng thời; 400 thiếu `confirm` / lý do, ngày kết chuyển ở tương lai, chuyển lũy kế khi ngày không phải 31/12, giá vốn vượt dở dang (`cogs[i].amount`) hoặc không nguyên đồng, quá 500 dự án, dự án trùng, B02 / B03 quá 366 ngày.

Mã lỗi: 422 `GL_NOT_SET_UP`, `ROLES_INCOMPLETE` (vai trò chưa gán tài khoản chi tiết), `GL_ALREADY_ENABLED`, `GL_DISABLED`, `GL_NO_START`, `PERIOD_CLOSED`, `ENTRY_AUTO` (bút toán tự động chỉ đổi theo chứng từ), `ENTRY_REVERSED`, `PARENT_IN_USE`, `ACCOUNT_MAPPED`; 409 `ACCOUNT_EXISTS`, xung đột phiên bản; 403 không có phạm vi toàn công ty; 400 thiếu `confirm`, Nợ ≠ Có, dòng ghi cả hai bên / tiền không nguyên đồng, tài khoản tổng hợp / ngừng dùng, khoảng báo cáo > 10 năm.

## Kết nối SePay – webhook + lấy bù (V052)
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/bank-connections/providers` – thêm `SEPAY` (không cần địa chỉ API; khóa bí mật = API Token của SePay; chỉ tài khoản VND) | `pay.bank.view` |
| POST | `/api/bank-connections` với `providerCode: "SEPAY"` – như V049; đổi sang chuẩn khác thì khóa webhook bị xóa | `pay.bank.manage` + `core.integration.manage` |
| POST | `/api/bank-connections/{id}/sync` – với SePay: `GET https://my.sepay.vn/userapi/transactions/list?account_number=&transaction_date_min=&transaction_date_max=&limit=5000` (Bearer API Token); 429 thì chờ theo `x-sepay-userapi-retry-after` (tối đa 2 lần, ≤ 10 giây); ≥ 5000 giao dịch → lỗi “giảm số ngày lấy lùi” | `pay.bank.manage` |
| POST | `/api/bank-connections/{id}/webhook-key` → `{key, hint, path}` – **khóa chỉ có trong phản hồi này**; tạo khóa mới thì khóa cũ hết hiệu lực ngay. 422 `WEBHOOK_NOT_SUPPORTED` nếu không phải SePay | `pay.bank.manage` + `core.integration.manage` |
| DELETE | `/api/bank-connections/{id}/webhook-key` – thu hồi khóa | `pay.bank.manage` + `core.integration.manage` |
| GET | `/api/bank-connections/{id}/webhook-events` – 100 webhook gần nhất (`status`, `externalId`, ngày, chiều, số tiền, tham chiếu, `statementId`, `matched`, `message`) | `pay.bank.view` |
| POST | `/api/integrations/sepay/webhook` – **không cần đăng nhập**; header `Authorization: Apikey <khóa>`; thân JSON (hoặc form) đúng mẫu SePay `{id, gateway, transactionDate "yyyy-MM-dd HH:mm:ss", accountNumber, subAccount, code, content, transferType "in"/"out", description, transferAmount, accumulated, referenceCode}` | khóa webhook |

Phản hồi webhook (theo hợp đồng SePay): `200 {"success": true, "message": "stored" \| "matched" \| "duplicate"}` – giao dịch đã có (cùng `id`, hoặc cùng số tham chiếu / cùng dòng với sao kê nhập trước) vẫn là thành công để SePay không gửi lại; `401` thiếu / sai khóa; `403` IP không nằm trong danh sách cho phép (khi bật); `400` thân không đọc được, thiếu / sai `id`, `transactionDate`, `transferType`, `transferAmount` (> 0, đồng); `409` kết nối tạm dừng / tài khoản ngừng dùng; `422` khác tài khoản của kết nối, không phải VND, ngày ở tương lai hoặc trước ngày mở tài khoản; `429` vượt giới hạn. Mọi phản hồi lỗi có `{"success": false}`. Dòng nhận được nối vào sao kê `WEBHOOK` của ngày đó và tự ghép như dòng nhập từ tệp.

### Bổ sung V082 – webhook ký HMAC-SHA256 (khuyến nghị của SePay)
| Method | Đường dẫn | Quyền |
|---|---|---|
| POST | `/api/bank-connections/{id}/webhook-key` thân `{auth: "HMAC" \| "APIKEY"}` (bỏ trống = `APIKEY`, như V052) → `{key, hint, path, auth}`. HMAC: `key` là **Secret Key** (dán vào SePay → Bảo mật → HMAC-SHA256), `path` là URL riêng `/api/integrations/sepay/webhook/{hookId}` (22 ký tự ngẫu nhiên) – cả hai **chỉ có trong phản hồi này**. Tạo lại (bất kỳ kiểu nào) thì khóa / URL cũ hết hiệu lực ngay. 400 kiểu khác | `pay.bank.manage` + `core.integration.manage` |
| POST | `/api/integrations/sepay/webhook/{hookId}` – **không cần đăng nhập**; header `X-SePay-Signature: sha256=<hex>` và `X-SePay-Timestamp: <Unix giây>`; Conbase tính `HMAC-SHA256(secret, "{timestamp}.{thân gốc}")` trên **byte gốc** của thân (JSON hoặc form), so sánh thời gian hằng, lệch giờ tối đa 300 giây. Sai / thiếu chữ ký, hết hạn → `401` và ghi lịch sử `REJECTED`; mã URL không tồn tại → `401`, không ghi gì. Phần còn lại như webhook API Key | chữ ký HMAC |

Mỗi kết nối chỉ nhận đúng kiểu đã tạo: mã URL của kết nối HMAC dùng làm API Key ở `/webhook` → 401; URL HMAC sau khi chuyển sang API Key → 401. `GET /api/bank-connections[/{id}]` thêm `webhookAuth`.

## Khấu hao theo kỳ, thanh lý gắn phiếu thu / chi, xử lý chênh lệch kiểm kê (V051)
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/equipment-depreciation[?year=]` – các lần trích (mới nhất trước), năm 1900–2200 | `eqp.equipment.view` |
| GET | `/api/equipment-depreciation/{id}` – lần trích + từng tài sản (lũy kế đầu kỳ, trích kỳ này, lũy kế cuối kỳ, giá trị còn lại, phần dự án theo ngày) + `canCancel` | `eqp.equipment.view` |
| GET | `/api/equipment-depreciation/periods` – kỳ kế toán để chọn | `eqp.equipment.manage` |
| POST | `/api/equipment-depreciation/preview` `{fiscalPeriodId, postToProjects, note?}` – chỉ tính, không ghi | `eqp.equipment.manage` |
| POST | `/api/equipment-depreciation` (cùng nội dung) – trích, ghi bút toán dự án ngày cuối kỳ | `eqp.equipment.manage` (+ phạm vi dự án nhận chi phí) |
| POST | `/api/equipment-depreciation/{id}/cancel` `{reason}` – chỉ lần trích mới nhất, kỳ chưa khóa; đảo bút toán dự án ngày hôm nay | `eqp.equipment.manage` |
| POST | `/api/cash-vouchers` nhận thêm `equipmentDisposalId` – thu `ASSET_SALE` / chi `OTHER_OUT` cho biên bản thanh lý. Chi tiết phiếu trả `equipmentDisposalId`, `equipmentDisposalNo`, `equipmentId`, `equipmentCode`. Chi tiết tài sản: `disposal` thêm `collected`, `paid`, `proceedsOutstanding`, `costOutstanding`, `entries[{step, debit, credit, amount}]` (định khoản gợi ý TT200) và `depreciations[]` | `pay.bank.manage` |
| POST | `/api/asset-counts/{id}/lines/{lineId}/resolve` `{action: TRANSFER\|CONDITION\|DISPOSE\|NO_ACTION, warehouseId?, note?}` – biên bản đã hoàn thành; danh sách / chi tiết trả `unresolved`, dòng trả `resolvedAction`, `resolutionNote`, `resolvedAt`, `resolvedByName`, `equipmentStatus`, `hasDifference` | `eqp.equipment.manage` |

Mã lỗi: 409 `DEPRECIATION_EXISTS` (kỳ đã trích), `CONCURRENCY_CONFLICT`; 422 `LATER_RUN_EXISTS` (đã trích kỳ sau – trích / hủy theo thứ tự), `PERIOD_CLOSED`, `PERIOD_NOT_ENDED`, `NOTHING_TO_DEPRECIATE`, `DISPOSAL_SETTLED` (đã thu / chi đủ), `INVALID_STATUS`, `ALREADY_RESOLVED`, `NO_DIFFERENCE`; 400 số tiền vượt số còn lại, sai chiều / nội dung, ngày trước ngày thanh lý, ngày thanh lý trong kỳ đã trích khấu hao, thiếu kho / lý do.

## Phiếu yêu cầu thanh toán chi phí – `/api/expense-requests`
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/expense-requests[?projectId=&partnerId=&category=&status=&companyOnly=&search=]`, `/{id}` (kèm trạng thái, số đã lên kế hoạch / đã chi của công nợ) | `fin.expense.view` (+ phạm vi; phiếu chi phí chung cần phạm vi công ty) |
| POST / PUT | `/api/expense-requests`, `/{id}` (Nháp, kèm `rowVersion`) `{projectId?, partnerId, category, costCodeId?, requestDate, expenseDate, periodFrom?, periodTo?, dueDate?, invoiceSeries?, invoiceNo?, invoiceDate?, description, subtotalAmount, vatAmount}` | `fin.expense.create` |
| POST | `/{id}/submit` – kiểm tra lại hóa đơn trùng và kỳ kế toán rồi trình quy trình `EXPENSE_REQUEST`; `/{id}/cancel` `{reason}` – Nháp: người lập; Đã duyệt: `fin.payable.manage`, hủy công nợ và đảo bút toán | `fin.expense.create` |

Kiểm tra ở máy chủ: dự án đang hoạt động, đơn vị nhận tiền `ACTIVE`, loại chi phí hợp lệ, mã chi phí còn dùng, ngày không ở tương lai, kỳ kế toán chưa khóa (khi có dự án), số tiền nguyên đồng, VAT ≤ tiền trước thuế; cùng đơn vị + ký hiệu + số hóa đơn đã có trên hóa đơn mua vào hoặc phiếu chi phí khác còn hiệu lực → 409 `DUPLICATE_INVOICE` (chiều ngược lại cũng chặn ở `/api/ap-invoices`). Khi duyệt: công nợ phải trả `EXPENSE` (tổng tiền, hạn = hạn thanh toán hoặc ngày duyệt) và, nếu có dự án, sổ chi phí `INCURRED` tiền trước thuế theo ngày phát sinh. Từ chối là kết thúc; trả lại / rút về Nháp. Tiền chi vẫn qua kế hoạch thanh toán → lệnh chi.

## Đợt giao hàng – `/api/purchase-orders/{id}/deliveries`, `/api/deliveries`
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/purchase-orders/{id}/deliveries`, `/api/deliveries/{id}` | `pur.order.view` hoặc `inv.stock.view` (+ phạm vi dự án) |
| POST | `/api/purchase-orders/{id}/deliveries` `{expectedDate, carrier, vehicleNo, note, lines:[{poLineId, plannedQuantity, note}]}` – số hiệu GH-01, GH-02… theo đơn | `pur.order.manage` |
| PUT | `/api/deliveries/{id}` (Đã lên lịch / Giao chậm) – dòng, vận chuyển, ghi chú; không đổi ngày | `pur.order.manage` |
| POST | `/{id}/reschedule` `{expectedDate, reason, rowVersion}` – sau ngày hẹn ban đầu → `DELAYED`; `/{id}/dispatch` `{carrier, vehicleNo, rowVersion}` → `IN_TRANSIT`; `/{id}/cancel` `{reason}` | `pur.order.manage` |

Kiểm tra ở máy chủ: đơn phải đã duyệt / đã gửi / nhận một phần (`PO_NOT_DELIVERABLE`); số giao mỗi dòng ≤ đặt − đã nhận ròng − đã xếp ở đợt mở khác; ngày giao không trước hôm nay; không hủy đợt đã có phiếu nhập (`DELIVERY_HAS_RECEIPT`). Thủ kho của kho nhận được thông báo khi lập, xuất hàng, đổi ngày, hủy. `POST /api/stock-documents/from-po/{poId}` nhận thêm `deliveryId`: phiếu nháp lấy số của đợt (không vượt phần còn lại), một phiếu nháp mỗi đợt; ghi sổ phiếu → đợt `DELIVERED`, ngày thực nhận = ngày phiếu. Đợt mở không còn gì để giao (đã nhận đủ qua phiếu khác) tự đóng. Danh sách chờ nhận trả thêm `nextDeliveryId/No/Date/Status`. Tỷ lệ giao đúng hạn (benchmark) so ngày thực nhận với **ngày hẹn ban đầu**.

## Đối chiếu 3 bên – `/api/po-matching`
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/po-matching?search&status&projectId&partnerId&sort&desc&page&pageSize` → `{summary:{total, overInvoiced, overInvoicedValue, uninvoiced, uninvoicedValue, waitingGoods, matched}, page}` – `status` ∈ `OVER_INVOICED`, `UNINVOICED`, `WAITING_GOODS`, `MATCHED`; summary tính trên toàn bộ bộ lọc (bỏ qua `status`) | `pur.order.view` hoặc `fin.payable.view` (+ phạm vi dự án) |
| GET | `/api/po-matching/{poId}` – đầu đơn + dòng (đặt / nhận / trả / còn phải giao; `invoicedQuantity` / `invoicedAmount` = ghép từ dòng hóa đơn đã ghi sổ, `overInvoicedQuantity` = phần vượt thực nhận), phiếu nhập & trả hàng (giá trị theo đơn giá, trả hàng âm), hóa đơn (đã trả, `lineCount`, `matchedAmount`), biên bản sai lệch, `unmatchedInvoicedAmount` (tiền hàng hóa đơn đã ghi sổ chưa ghép theo dòng) | như trên |

Chỉ đơn đã duyệt trở đi (không nháp / chờ duyệt / hủy). Giá trị chưa VAT; |chênh| ≤ 1 đồng coi là khớp.

## Sổ chi phí dự án – `/api/projects/{projectId}`
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/cost-summary` – ngân sách, cam kết, còn lại, doanh thu cam kết, đối chiếu sổ ↔ PO / HĐ (`poReconciled`, `contractReconciled`); V059: số tiền theo VND, đối chiếu với chứng từ theo số nguyên tệ (`bySource[].docAmount`) | `fin.ledger.view` (+ phạm vi) |
| GET | V063 `/cost-allocation/sources?unallocated=&sourceType=&search=` – chứng từ chi phí của dự án (đã ghi sổ + đang chờ duyệt): cam kết, thực hiện, phần chưa phân bổ, `basis` OWN / DOCUMENT / CONTRACT / NONE / MIXED, `activeVersionNo`, `posted`, `documentAmount`; `/cost-allocation/sources/{type}/{id}` → `{source, versions[{lines}], split[{stage, wbs…, costCode…, basis, amount}]}`; `/cost-allocation/breakdown` → cam kết / thực hiện theo WBS × mã chi phí, dòng *chưa phân bổ*, `missingWbsRule`; `/cost-allocation/policy` | `fin.ledger.view` (+ phạm vi) |
| POST | V063 `/cost-allocation` `{sourceType, sourceId, method, lines: [{wbsItemId, costCodeId, basisValue, note}], reason, expectedVersionNo}` – phiên bản mới, phiên bản cũ SUPERSEDED (400 dòng / tổng / WBS / mã không hợp lệ, thiếu lý do khi thay; 409 `CONCURRENCY_CONFLICT` khi phiên bản đang áp dụng ≠ `expectedVersionNo`); `/cost-allocation/cancel` `{sourceType, sourceId, reason, expectedVersionNo}` (422 `NO_ALLOCATION`). V069: thêm `sourceLineId` (dòng đã ghi sổ; không dùng cho CONTRACT) ở cả hai; `GET sources/{type}/{id}` trả thêm `lines` (dòng, cam kết, thực hiện, phiên bản riêng); `/cost-allocation/spread` `{basis: BUDGET\|DIRECT_COST, sourceTypes, onlyIndirect, fromDate, toDate, wbsItemIds, reason, apply}` → `{applied, targets[{wbsItemId, weight, percent}], sources[{…, result PREVIEW\|ALLOCATED\|SKIPPED, message}], allocated, skipped, notes}` (422 `NO_SPREAD_TARGET`, `WBS_SETTLED`; 400 thiếu lý do khi `apply`). Ghi sổ vào hạng mục không nhận chi phí: 422 `WBS_NOT_COST_BEARING` | `fin.budget.manage` (+ phạm vi) |
| PUT | V063 `/cost-allocation/policy` `{missingWbsRule: ALLOW\|WARN\|BLOCK, rowVersion, budgetOverrunRule?: NONE\|WARN\|BLOCK, eacMethod?: COMMITTED\|BUDGET_REMAINING\|CPI}` (lần đầu `rowVersion` null; 409 khi khác; V064/V065: bỏ trống = giữ nguyên). BLOCK: ghi sổ chi phí không WBS bị từ chối 422 `WBS_REQUIRED`; vượt ngân sách BLOCK: cam kết mới làm tổng cam kết của mã chi phí hoặc của dự án vượt ngân sách hiện hành bị từ chối 422 `BUDGET_EXCEEDED` | `fin.budget.manage` |
| GET | `/ledger?stage=&sourceType=` – bút toán (chỉ đọc); V059: `amount` luôn theo loại tiền dự án (VND), chứng từ ngoại tệ trả thêm `fxCurrencyCode`, `fxAmount`, `fxRate` (NULL với bút toán VND) | `fin.ledger.view` |

## Hợp đồng – `/api/contracts`, `/api/variations`
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/contracts[?projectId=&direction=&contractType=&status=]`, `/{id}` | `ctr.contract.view` |
| POST / PUT | `/api/contracts`, `/from-award/{awardId}`, `/{id}` (Nháp). Gói thầu phụ đã hủy → 422 `PACKAGE_CANCELLED` | `ctr.contract.manage` |
| POST | `/api/price-appendices/contract/{contractId}` – phụ lục điều chỉnh giá HĐ nguyên tắc đang hiệu lực `{signedDate, effectiveDate, newExpiryDate, newCeiling, description, items:[{materialId, unitPrice, vatRate, maxQuantity, note}]}`; mỗi HĐ chỉ một phụ lục nháp / chờ duyệt (`APPENDIX_OPEN`), HĐ thường → `NOT_FRAMEWORK` | `ctr.contract.manage` |
| GET / PUT | `/api/price-appendices/{id}` (sửa khi Nháp); POST `/{id}/submit` (quy trình `CONTRACT_APPENDIX`), `/{id}/cancel` `{reason}` | `ctr.contract.view` / `ctr.contract.manage` |
| POST | `/{id}/submit` → workflow `CONTRACT` (duyệt: `ctr.contract.approve`) | `ctr.contract.manage` |
| POST | `/{id}/status` `{status, reason}` – TERMINATED cần `ctr.contract.approve` | `ctr.contract.manage` |
| POST | `/{id}/guarantees`, `/{id}/guarantees/{gid}/release` (giải tỏa đi qua cùng quy tắc của `/api/guarantees`) | `ctr.contract.manage` |
| POST | `/{id}/variations` (HĐ đang hiệu lực). HĐ có bảng khối lượng: mỗi dòng phải gắn hạng mục – hạng mục của HĐ, hoặc hạng mục BOQ đã duyệt của dự án chưa có trong HĐ (khi duyệt thành dòng HĐ mới: KL HĐ 0, KL phát sinh, đơn giá phát sinh; không được cắt giảm); dòng gõ tay → 422 `VARIATION_NEEDS_BOQ_ITEM`. Hạng mục **đã có** trong HĐ: đơn giá phát sinh phải bằng đơn giá dòng HĐ (KL phát sinh cộng vào dòng, giữ đơn giá HĐ) → khác: 422 `VARIATION_PRICE_MISMATCH` (cả khi sửa, trình và duyệt – vd. hai phát sinh nháp cùng thêm một hạng mục mới với giá khác nhau); đơn giá mới thì đưa phần đó thành hạng mục riêng trong BOQ đã duyệt rồi chọn hạng mục đó. Nhờ vậy Σ (KL HĐ + KL phát sinh) × đơn giá các dòng = giá trị hiện hành. HĐ trọn gói: dòng mới bỏ trống hạng mục | `ctr.contract.manage` |
| GET / PUT | `/api/variations/{id}` | `ctr.contract.view` / `manage` |
| POST | `/api/variations/{id}/submit` → workflow `VARIATION` (duyệt: `ctr.variation.approve`), `/{id}/cancel` | `ctr.contract.manage` |

V098 – hợp đồng lập từ kết quả chọn có chiết khấu / phí vận chuyển / chi phí khác ở cấp báo giá: chi tiết trả `adjustments` (cùng cấu trúc với đơn mua hàng; quy về chưa VAT theo `vatRate` của hợp đồng). HĐ theo đơn giá: `originalValue` = Σ dòng + Σ điều chỉnh (máy chủ tính lại khi sửa, kể cả khi đổi `vatRate`); HĐ trọn gói: giá trị trúng đã gồm điều chỉnh. Giá trị sau điều chỉnh âm → 400 `originalValue`. Biên bản nghiệm thu theo đơn giá trả `adjustmentAmount` – phần điều chỉnh phân bổ theo giá trị nghiệm thu lũy kế (đã gồm trong `totalAmount`), nên tổng các biên bản khi nghiệm thu đủ khối lượng bằng giá trị hợp đồng.

## Gói thầu phụ – `/api/work-packages`
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/[?projectId=]`, `/{id}` | `sub.package.view` |
| GET | `/sources?projectId=&excludePackageId=` – hạng mục dự toán (BOQ đã duyệt/khóa) còn khối lượng + danh mục ĐVT cho hạng mục mới; `excludePackageId` (khi sửa) phải cùng dự án | `sub.package.view` (+ phạm vi dự án) |
| POST / PUT | `/`, `/{id}` (Nháp). Mỗi dòng `items[]`: `{boqItemId, quantity, note}` (từ dự toán) **hoặc** `{itemNo?, description, uomId, unitPrice, quantity, note}` (hạng mục mới) | `sub.package.manage` |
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
| PUT / POST | `/api/stock-counts/{id}/lines`, `/{id}/complete` – V098: không chênh lệch → `COMPLETED`; có chênh lệch → `PENDING_APPROVAL` và trình quy trình `STOCK_COUNT` (trả `workflowInstanceId`); phiếu điều chỉnh chỉ được lập + ghi sổ (sổ kho, sổ chi phí, định khoản) khi được duyệt → `ADJUSTED`; từ chối / trả lại / hủy → quay về `COUNTING`. Sửa số đếm khi chờ duyệt → 422 `COUNT_PENDING_APPROVAL`; người trình không tự duyệt (403). Kỳ kế toán đã khóa → 422 khi trình và khi duyệt | `inv.count.manage` |
| GET | `/api/inventory/balances`, `/stock-card?warehouseId=&materialId=&from=&to=`, `/movement-summary`, `/reconciliation` | `inv.stock.view` |
| GET | V071 `/api/inventory/serials?materialId=&warehouseId=&status=&search=&page=&pageSize=` (status ∈ IN_STOCK, ISSUED, DAMAGED…; sai → 400), `/api/inventory/serials/{id}/history` (RECEIPT, TRANSFER_OUT/IN, ISSUE, RETURN_FROM_SITE, DAMAGE…) | `inv.stock.view` |

V098 – phiếu điều chỉnh (`ADJUSTMENT`): `totalAmount` giữ nghĩa cũ (Σ |giá trị dòng|); chi tiết trả thêm `increaseAmount`, `decreaseAmount`, `netAmount` (tăng − giảm), danh sách trả thêm `netAmount`.

V070/V071 – dòng phiếu kho: chi tiết trả thêm `entryUomCode`, `entryQuantity` (ĐVT đơn hàng khi khác ĐVT cơ sở; `quantity` luôn theo ĐVT cơ sở) và `serialNos`. Thân dòng có `serialNos: string[]` – bắt buộc khi vật tư theo dõi serial (nhập kho: đủ số lượng, số lượng nguyên, không trùng; xuất / chuyển / trả lại / hỏng: serial phải đang ở kho đó) → 400 `lines[n].serialNos`, 422 `SERIAL_STATE`, `SERIAL_REQUIRED`. Dòng đơn hàng (V070): `uomId`, `baseFactor` – ĐVT khác ĐVT cơ sở cần quy đổi (422 `UOM_NO_CONVERSION`, `UOM_NOT_BASE`).

## Thi công – `/api/projects/{projectId}/…` và tài nguyên con
| Method | Đường dẫn | Quyền (+ phạm vi dự án; ghi cần dự án Lập kế hoạch/Đang thực hiện) |
|---|---|---|
| GET | `/wbs` (cây + tiến độ tính toán, `reconciled`), `/progress`, `/diaries`, `/inspections`, `/ncrs`, `/safety`, `/incidents` | `prj.project.view` |
| POST / PUT / DELETE | `/wbs`, `/wbs/{id}` (thân thêm `nodeType`, `description` – không bắt buộc; DELETE: 422 `WBS_HAS_CHILDREN`, `WBS_HAS_PROGRESS`, `WBS_IN_USE` nêu nơi dùng) | `prj.wbs.manage` |
| GET | V062 `/wbs/next-code?parentId=` → `{code}` (mã cha + `.NN`, cấp gốc `NN`); `/wbs/export` (Excel: Mã WBS, Mã cha, Tên, Loại nút, Mô tả, Thứ tự, Trọng số, Bắt đầu / Kết thúc KH, Mốc, Trạng thái, Tiến độ %); `/wbs/baselines`; `/wbs/baselines/{baselineId}/compare` → dòng `ADDED` / `REMOVED` / `CHANGED` (`fields`) / `SAME` | `prj.project.view` |
| POST | V062 `/wbs/move` `{items: [{id, parentId, sortOrder}]}` (một giao dịch; 400 vòng lặp, > 10 cấp, cha ngừng dùng / đã có báo cáo); `/wbs/{id}/status` `{status: ACTIVE\|INACTIVE}` (ngừng cả nhánh; 422 `PARENT_INACTIVE`); `/wbs/copy` `{sourceProjectId \| templateId, codePrefix, targetParentId}` (409 `DUPLICATE_CODE`, 422 `WBS_TOO_DEEP`, `NOTHING_TO_COPY`); `/wbs/from-boq` `{boqId, codePrefix, targetParentId}` (+ `est.boq.view`; BOQ phải của dự án); `/wbs/import` multipart `file` (.xlsx/.xls/.csv ≤ 3.000 dòng, 10 MB), `apply` (false = kiểm tra) → `{applied, created, updated, unchanged, errors: [{row, message}]}` – có lỗi thì không ghi; `/wbs/save-template` `{templateCode, templateName, description}`; `/wbs/baselines` `{baselineName, note}` | `prj.wbs.manage` |
| GET / DELETE | V062 `/api/wbs-templates`, `/api/wbs-templates/{id}` (xóa mềm; dự án đã chép không ảnh hưởng) | `prj.wbs.manage` |
| GET / PUT | V069 `/api/wbs-templates/settings` `{codePattern, rowVersion}` – mẫu mã WBS của công ty đang chọn (400 mẫu sai; 409 khi bị sửa đồng thời; `codePattern` null = mã cha + .NN). `next-code` dùng mẫu của công ty sở hữu dự án | `prj.wbs.manage` |
| POST | V069 `/api/projects/{id}/wbs/{itemId}/cost-bearing` `{isCostBearing}` – hạng mục nhận / không nhận chi phí | `prj.wbs.manage` (+ dự án đang mở) |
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

## Nghiệm thu & hồ sơ thanh toán – `/api/acceptances`, `/api/payment-claims`, `/api/settlements`
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/acceptances[?projectId=&contractId=&acceptanceType=&status=&unclaimed=]`, `/{id}` | `acp.acceptance.view` (+ phạm vi dự án) |
| POST / PUT | `/api/acceptances`, `/{id}`; `/{id}/submit`, `/{id}/cancel` | `acp.acceptance.manage` |
| POST | `/api/acceptances/{id}/revoke` `{reason}` (đảo bút toán) | `acp.acceptance.approve` |

V072 – hợp đồng **không có dòng** (trọn gói): dòng nghiệm thu `{boqItemId: null, description, quantity: giá trị giai đoạn, note}` (mô tả bắt buộc; giá trị > 0, ≤ 4 chữ số thập phân); tổng đã duyệt + chờ duyệt + phiếu này ≤ giá trị hợp đồng hiện hành → 422 `ACCEPTANCE_EXCEEDS_CONTRACT`. Hợp đồng có dòng hoặc nghiệm thu nội bộ vẫn bắt buộc `boqItemId` (400). Chi tiết hợp đồng trả thêm `lumpSumAccepted`.
| GET | `/api/payment-claims[?projectId=&contractId=&direction=RECEIVABLE|PAYABLE&contractType=&status=&partnerId=]` (V060: `partnerId` lọc theo đối tác – form hóa đơn mua vào dùng để chọn hồ sơ) (`contractType` ∈ INVESTOR, MAIN_CONTRACTOR, SUBCONTRACT, SUPPLY, SERVICE, EQUIPMENT_RENTAL; giá trị khác → 400), `/{id}` | `acp.claim.view` |
| POST | `/api/payment-claims/preview` (cùng công thức với lúc lưu), `/`, `PUT /{id}`, `/{id}/submit`, `/{id}/cancel` | `acp.claim.manage` |

Hồ sơ thanh toán **chi phí** (thầu phụ / NCC): tạm ứng đã chi còn lại sau hồ sơ phải nằm trong giá trị hợp đồng chưa đưa vào hồ sơ (giá trị hiện hành − gross các hồ sơ khác chưa hủy / từ chối − gross hồ sơ này). Không gửi `advanceRecovery`: số mặc định (gross × % tạm ứng) được nâng lên mức tối thiểu đó; gửi số nhỏ hơn → 422 `ADVANCE_NOT_RECOVERED`. V097: thành tiền dòng nghiệm thu làm tròn theo số lẻ của loại tiền hợp đồng (VND: đồng) nên gross hồ sơ là số đồng nguyên.
| POST | `/api/payment-claims/{id}/certify` `{certifiedAmount, certifiedDate}`, `/{id}/investor-reject` `{reason}` | `acp.claim.certify` |
| POST / PUT / DELETE | `/api/payment-claims/{id}/documents[/init\|/{itemId}]`; GET `/api/contracts/{id}/reconciliation` (V045) | `acp.claim.manage`; đối chiếu `acp.claim.view` + quyền công nợ |
| GET / PUT | `/api/settlements/{id}/liquidation`; GET `/api/tenders/results`, `/api/tenders/{id}/history` (V046) | thanh lý `ctr.contract.view` / `ctr.contract.manage` + phạm vi dự án; đấu thầu `tnd.view` |
| GET / POST | `/api/ar-invoices/vat-register`, `/{id}/adjustments`, `/{id}/replacements` (V048) | bảng kê `fin.receivable.view`; lập `fin.receivable.manage` + phạm vi dự án |
| GET / POST / PUT | `/api/equipment/{id}/transfer`, `/dispose`, `/disposal`; `/api/asset-counts` (V047) | xem `eqp.equipment.view`; ghi `eqp.equipment.manage` |
| POST | `/api/contracts/{id}/advance` `{amount?}` (một lần mỗi HĐ) | `fin.payable.manage` / `fin.receivable.manage` |
| GET / POST | `/api/contracts/{id}/settlement` (lấy / lập nháp); `/api/settlements/{id}`, `/{id}/submit` | `ctr.contract.view` / `ctr.contract.manage` |

## Công nợ, hóa đơn, ngân hàng
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/payables[?projectId=&partnerId=&contractId=&sourceType=&openOnly=&schedulable=&dueTo=]`, `/{id}`; `/api/receivables…` | `fin.payable.view` / `fin.receivable.view` |
| POST | `/api/payables/{id}/cancel`, `/api/receivables/{id}/cancel` `{reason}` | `.manage` |
| POST | `/api/receivables/{id}/receipts` `{bankAccountId, amount, txnDate?, reference, description?}` – từ V039 lập một **phiếu thu một dòng** (cùng quy tắc với `/api/receipt-vouchers`) | `fin.receivable.manage` |
| GET / POST / PUT | `/api/ap-invoices`, `/{id}`; `/{id}/post`, `/{id}/cancel` – V060: thân có `paymentClaimId` (hồ sơ thanh toán PAYABLE đã xác nhận cùng dự án / đối tác; không cùng `poId` → 400; 422 `CLAIM_NOT_CERTIFIED`, `INVOICE_EXCEEDS_CLAIM`) và `outsideContract` (bắt buộc `true` khi không có đơn hàng / hồ sơ mà đối tác có hợp đồng chi phí đã ký trên dự án, nếu không 422 `INVOICE_UNDER_CONTRACT` kèm số hợp đồng); hóa đơn gắn hồ sơ ghi sổ không tạo công nợ / sổ chi phí / bút toán. Danh sách trả thêm `paymentClaimId`, `claimNo`; chi tiết thêm `contractId`, `contractNo`, `outsideContract`. Thân POST/PUT có thêm `lines` (không bắt buộc): `[{description, uomText, quantity, unitPrice, vatRate, amount, vatAmount, matches:[{poLineId, quantity, amount}]}]`; `vatAmount` trống = tính từ `vatRate` (làm tròn đồng); PUT thay toàn bộ dòng (`lines` trống = chỉ ghi tổng). Chi tiết trả `lines[]` kèm `matches[]` | `fin.payable.view` / `fin.payable.manage` |
| PUT | `/api/ap-invoices/{id}/matches` `{rowVersion, lines:[{lineId, matches:[…]}]}` – ghép dòng hóa đơn (nháp hoặc đã ghi sổ, không với hóa đơn đã hủy) với dòng đơn hàng; dòng không gửi giữ nguyên, `matches: []` xóa ghép. Lỗi: 400 (dòng chiết khấu, vượt thành tiền dòng, dòng đơn hàng khác đơn), 422 `NO_INVOICE_LINES`, `MATCH_EXCEEDS_ORDER` (tổng ghép trên các hóa đơn chưa hủy > số lượng đặt), 409 rowVersion | `fin.payable.manage` (+ phạm vi dự án) |
| GET | `/api/ap-invoices/po-lines/{poId}?invoiceId` – dòng đơn hàng để ghép: đặt, thực nhận ròng, đã ghép ở hóa đơn khác | `fin.payable.view` (+ phạm vi dự án) |
| GET | `/api/bank-accounts[?activeOnly=]`, `/{id}`, `/{id}/transactions`, `/{id}/book?from=&to=` (V043) | `pay.bank.view` |
| GET / POST | `/api/cash-counts`, `/{id}`, `/{id}/cancel`; PUT `/api/cash-vouchers/{id}/allocations` (V044) | xem `pay.bank.view`; ghi `pay.bank.manage` |
| POST / PUT | `/api/bank-accounts`, `/{id}`, `/{id}/status`, `/{id}/transactions`, `/{id}/transactions/{txnId}/void` | `pay.bank.manage` |

Tài khoản có `accountType` = `BANK` (mặc định) hoặc `CASH` (quỹ tiền mặt, V040; không cần tên ngân hàng / số tài khoản). Không đổi loại khi đã có giao dịch (422 `BANK_ACCOUNT_IN_USE`). Giao dịch thêm `refundVoucherId` / `refundVoucherNo` (hoàn trả của phiếu thu).

## Kế hoạch thanh toán tuần & lệnh chi – `/api/payment-plans`, `/api/payment-orders`
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET | `/api/payment-plans`, `/{id}` (kèm tiền khả dụng, đã duyệt ở kế hoạch khác) | `pay.plan.view` |
| POST / PUT / DELETE | `/` `{weekDate, note}`, `/{id}/lines`, `/{id}/lines/{lineId}`, `/{id}/submit`, `/{id}/cancel`, `/{id}/close` | `pay.plan.manage` |
| POST | `/{id}/lines/{lineId}/approved-amount` (người duyệt khác người lập) | `pay.plan.approve` |
| POST | `/{id}/lines/{lineId}/order` `{bankAccountId?}` (mặc định tài khoản dự kiến của dòng) | `pay.plan.manage` |

Công nợ hóa đơn mua của đơn mua hàng còn tạm ứng đã chi chưa thu hồi: `POST /{id}/lines`, `PUT /{id}/lines/{lineId}` (khi tăng) và `POST /{id}/lines/{lineId}/order` trả 422 `ADVANCE_NOT_RECOVERED` khi khoản chi làm phần còn phải trả chưa lên kế hoạch của đơn nhỏ hơn tạm ứng chưa thu hồi (xem mục Đề nghị thanh toán nhà cung cấp).
| GET | `/api/payment-orders[?planId=&bankAccountId=&status=]`, `/{id}` | `pay.plan.view` |
| POST | `/api/payment-orders/{id}/sent`, `/{id}/cancel` `{reason}` | `pay.plan.manage` |
| POST | `/api/payment-orders/{id}/confirm` `{bankReference, paidDate?}`, `/{id}/fail` `{reason}` – khác người lập lệnh | `pay.order.confirm` |

## Ngân sách, báo cáo chi phí, nhân công
| Method | Đường dẫn | Quyền |
|---|---|---|
| GET / POST | `/api/projects/{id}/budgets`; `/api/budgets/{id}`, `PUT`, `/submit`, `/cancel` | `fin.budget.view` / `fin.budget.manage` |
| PUT | V064 `/api/budgets/{id}` `{lines: [{costCodeId, wbsItemId, description, amount, periods: [{month: "yyyy-MM", amount}]}], rowVersion}` – chỉ bản nháp; (mã chi phí, WBS) không trùng; phân kỳ: tháng hợp lệ, không trùng, tổng ≤ số tiền dòng (400); thay toàn bộ dòng và phân kỳ; 409 khi `rowVersion` khác | `fin.budget.manage` |
| GET | V064 `/api/projects/{id}/budget-estimates` – dự toán **đã duyệt** của dự án (`directCost`) để lập ngân sách | `fin.budget.manage` |
| POST | V064 `/api/budgets/{id}/from-estimate` `{estimateId, defaultCostCodeId?, rowVersion}` – thay dòng bản nháp bằng chi phí trực tiếp của dự toán, gộp theo (mã chi phí, WBS) của dòng dự toán, nếu dự toán không có dòng thì của dòng BOQ (trừ SECTION); làm tròn theo loại tiền dự án; ghi `EstimateId`. 422 `ESTIMATE_NOT_APPROVED`, `ESTIMATE_COST_CODE_MISSING` (nêu số tiền chưa gắn mã – chọn `defaultCostCodeId`), `ESTIMATE_EMPTY`, `COST_CODE_INACTIVE`; 409 | `fin.budget.manage` |
| GET | V064 `/api/budgets/{id}/export` – Excel: *Mã chi phí, Tên chi phí, Mã WBS, Tên hạng mục WBS, Diễn giải, Số tiền* + một cột `yyyy-MM` mỗi tháng có phân kỳ | `fin.budget.view` |
| POST | V064 `/api/budgets/{id}/import` (multipart: `file` .xlsx/.xls/.csv ≤ 10 MB, `apply` true/false, `rowVersion`) – kiểm tra **toàn bộ** tệp trước (≤ 3.000 dòng; lỗi theo số dòng: mã chi phí / WBS không có hoặc ngừng dùng, số tiền, phân kỳ, trùng); `apply=false` chỉ trả kết quả kiểm tra; `apply=true` và không lỗi mới thay dòng bản nháp (ghi nhật ký IMPORT); 409 khi `rowVersion` khác | `fin.budget.manage` |
| GET | `/api/projects/{id}/cost-report`, `/cost-forecasts`, `/labor-costs` | `fin.report.view` |
| POST | `/api/projects/{id}/cost-forecasts` `{costCodeId, wbsItemId?, method: MANUAL\|REMAINING_QTY, estimateToComplete, remainingQuantity?, unitCost?, note}` (V065: WBS thuộc dự án, đang dùng; REMAINING_QTY: ETC = khối lượng × đơn giá, làm tròn theo loại tiền dự án) | `fin.budget.manage` |
| POST | `/api/projects/{id}/labor-costs` (lô từ HrOnline) | `fin.cost.import` |
| GET | V065 `/api/projects/{id}/cost-control` – kiểm soát chi phí theo WBS × mã chi phí: ngân sách hiện hành, cam kết, thực hiện (sau phân bổ V063), đã chi, ETC, EAC, chênh lệch, tiến độ WBS, EV, CPI, `eacBasis`, `overBudget`; tổng; `unphasedBudget`; `months[]` kế hoạch (phân kỳ) – thực hiện theo tháng và lũy kế | `fin.report.view` (+ phạm vi dự án) |
| GET | V066 `/api/projects/{id}/boq-mapping` – liên kết BOQ thương mại – thi công: phiên bản áp dụng / đang mở / lịch sử, dòng thương mại (giá trị, phát sinh, đã / chưa phân bổ), dòng thi công (WBS), cảnh báo (tính khi đọc). Quyền `est.boq.view` + phạm vi dự án |
| POST | V066 `/api/projects/{id}/boq-mapping` `{copyCurrent}` – phiên bản nháp mới (trống / chép bản hiện hành sang dòng BOQ mới nhất); 422 `MAPPING_OPEN` khi đã có nháp / chờ duyệt. `est.boq.manage` |
| GET / PUT | V066 `/api/boq-mappings/{id}` – xem; sửa nháp `{effectiveDate, reason, lines:[{commercialBoqItemId, constructionBoqItemId \| wbsItemId, method: RATIO\|VALUE\|QUANTITY, rate\|value\|quantity, note}], rowVersion}` (≤ 2000 dòng; 400 với danh sách lỗi theo dòng; 409 khi bị sửa đồng thời) |
| POST | V066 `/api/boq-mappings/{id}/submit` (quy trình BOQ_MAPPING; 422 `MAPPING_EMPTY`), `/cancel` (nháp → hủy) |
| GET | V066 `/api/projects/{id}/profitability` – lợi nhuận theo WBS / dòng thương mại / hợp đồng doanh thu (doanh thu theo liên kết hiện hành, chi phí từ Kiểm soát chi phí), cảnh báo. `fin.profit.view` |
| GET | V066 `/api/projects/{id}/change-orders` – phát sinh (cần `ctr.contract.view`), phiên bản BOQ, dự toán, ngân sách (cần `fin.budget.view`), phiên bản liên kết; mới nhất trước. `est.boq.view` |
| GET | V067 `/api/projects/{id}/cost-control/delay-scenario?months=1..36` – kịch bản chậm tiến độ (ước tính, không lưu): chi phí theo thời gian (`IsTimeRelated`) × số tháng (bình quân 3 tháng gần nhất, không có thì ngân sách chia theo thời gian kế hoạch), EAC / chênh lệch / lợi nhuận trước – sau. `fin.report.view` |
| GET / POST | V067 `/api/projects/{id}/cost-settlements` – danh sách, WBS đang khóa, dự án đã khóa; lập nháp `{wbsItemId \| null, asOfDate ≤ hôm nay, note}` (422 `SETTLEMENT_OVERLAP` khi chồng phạm vi đang mở / đã quyết toán). Xem `fin.report.view`, lập `fin.budget.manage` + phạm vi dự án |
| GET / PUT | V067 `/api/cost-settlements/{id}` – chi tiết (nháp: tính trực tiếp; đã trình: số chốt), cảnh báo (cam kết còn mở, chi phí còn lại, chưa thanh toán, chưa có WBS, vượt ngân sách, chi phí ghi sau ngày duyệt); sửa nháp `{asOfDate, note, rowVersion}` |
| POST | V067 `/api/cost-settlements/{id}/submit` (chốt dòng, quy trình COST_SETTLEMENT), `/cancel` (nháp), `/reopen` `{reason, rowVersion}` (đã quyết toán → chờ duyệt mở lại; vẫn khóa tới khi duyệt). Chi phí mới vào phạm vi đã quyết toán (duyệt PO / hợp đồng / hóa đơn / phiếu chi, phân bổ chi phí) → 422 `WBS_SETTLED` |
| GET | V065 `/api/projects/{id}/cost-control/entries?wbsItemId=&costCodeId=` (0 = không có) – bút toán chi phí sau phân bổ của một ô (≤ 500 dòng mới nhất): ngày, giai đoạn, chứng từ, đối tác, cách phân bổ, số tiền | `fin.ledger.view` |
| GET | `/api/finance/fiscal-periods`, `/api/finance/cost-codes` (tra cứu cho người dùng tài chính) | `fin.*` tương ứng |

Lỗi nghiệp vụ tiêu biểu (422/409): `ACCEPTANCE_EXCEEDS_CONTRACT`, `ACCEPTANCE_ALREADY_CLAIMED`, `ADVANCE_EXISTS`, `ADVANCE_NOT_RECOVERED` (kế hoạch / lệnh chi hóa đơn đơn mua còn tạm ứng chưa thu hồi; hồ sơ thanh toán chi phí có số thu hồi tạm ứng nhỏ hơn mức tối thiểu = tạm ứng chưa thu hồi − giá trị hợp đồng còn lại sau hồ sơ), `PAYABLE_OVER_SCHEDULED`, `PLAN_WEEK_EXISTS`, `INSUFFICIENT_FUNDS`, `INSUFFICIENT_BALANCE`, `ORDER_EXISTS`, `ALREADY_CONFIRMED`, `DUPLICATE_BANK_REFERENCE`, `RECEIPT_EXCEEDS_OPEN`, `DUPLICATE_INVOICE`, `INVOICE_EXCEEDS_PO`, `LABOR_BATCH_EXISTS`, `CLAIM_UNPAID`.

## Báo cáo động – `/api/analytics`, `/api/reports`, `/api/dashboards`
| Phương thức | Đường dẫn | Quyền | Ghi chú |
|---|---|---|---|
| GET | `/api/analytics/sources` | `rpt.report.view` hoặc `.manage` | Danh mục nguồn + trường; `accessible=false` nếu thiếu quyền nguồn |
| POST | `/api/analytics/query` | `rpt.report.manage` / `rpt.dashboard.manage` | `{sourceCode, query}` – xem trước; trường/toán tử lạ → 400 |
| GET | `/api/analytics/share-targets?search=` | như trên | Người dùng/vai trò để chia sẻ |
| GET/POST | `/api/reports` | view / manage | Danh sách (của tôi + được chia sẻ) / tạo |
| GET/PUT/DELETE | `/api/reports/{id}` | view / chủ sở hữu hoặc quyền sửa | PUT cần `rowVersion` |
| POST | `/api/reports/{id}/run` | view + quyền nguồn | Kết quả trong phạm vi người xem |
| GET | `/api/reports/{id}/export?format=xlsx\|csv` | như trên | Tệp tải về |
| PUT | `/api/reports/{id}/shares` | chủ sở hữu | `[{userId\|roleId, canEdit}]` |
| GET/POST | `/api/dashboards` | view / `rpt.dashboard.manage` | |
| GET/PUT/DELETE | `/api/dashboards/{id}` | | |
| POST, PUT, DELETE | `/api/dashboards/{id}/widgets[/{widgetId}]` | sửa bảng | |
| GET | `/api/dashboards/{id}/widgets/{widgetId}/data` | xem bảng + quyền nguồn | |
| PUT | `/api/dashboards/{id}/layout`, `/shares` | sửa bảng / chủ sở hữu | |

## AI – `/api/ai`, `/api/ai/admin`
| Phương thức | Đường dẫn | Quyền | Ghi chú |
|---|---|---|---|
| GET | `/api/ai/status` | đăng nhập | Đã cấu hình chưa, ngân sách còn không, số đề xuất chờ |
| POST | `/api/ai/chat` | `ai.assistant.use` | `{conversationId?, agentType, message}`; 503 `AI_PROVIDER_ERROR` khi nhà cung cấp lỗi (không lộ khóa/nội dung lỗi); 422 `AI_NOT_CONFIGURED` / `AI_BUDGET_NOT_SET` / `AI_BUDGET_EXCEEDED` |
| GET/DELETE | `/api/ai/conversations[/{id}]` | `ai.assistant.use` | Chỉ hội thoại của mình |
| GET | `/api/ai/proposals[/{id}]` | `ai.assistant.use` hoặc `ai.action.confirm` | Người tạo hoặc người có quyền xác nhận |
| POST | `/api/ai/proposals/{id}/confirm` | quyền đích của đề xuất (vd. `pur.request.create`) + phạm vi dự án | Tạo chứng từ **nháp**; lần hai 409; hết hạn 422 |
| POST | `/api/ai/proposals/{id}/reject` | người tạo hoặc `ai.action.confirm` | `{reason?}`; đã xử lý → 409 `PROPOSAL_NOT_PENDING` |
| GET/POST/PUT/DELETE | `/api/ai/admin/providers[/{id}]`, `POST …/{id}/test` | `ai.provider.manage` | Khóa chỉ ghi, không đọc lại |
| GET, PUT | `/api/ai/admin/budgets`, `/api/ai/admin/budgets/{yyyy-MM}` | `ai.provider.manage` | Chỉ tháng hiện tại/tương lai |
| GET | `/api/ai/admin/usage?from&to` | `ai.provider.manage` | ≤ 366 ngày |

## AI OS – `/api/ai/os`
| Phương thức | Đường dẫn | Quyền | Ghi chú |
|---|---|---|---|
| GET | `/overview`, `/cost?from&to` | `ai.agent.view` | KPI Trung tâm điều hành, chi phí theo agent/mô hình/ngày |
| PUT | `/kill-switch` | `ai.killswitch.manage` | `{on, reason}` – bật cần lý do; hủy lượt chạy đang mở |
| GET/POST/PUT | `/agents[/{id}]` | xem: `ai.agent.view`; sửa: `ai.agent.manage` | Tạo agent = tạo danh tính SYSTEM; mã agent không đổi |
| POST | `/agents/{id}/versions`, `…/versions/{vid}/activate` | `ai.agent.manage` | Phiên bản bất biến; phiên bản mới hạ EXECUTE → PROPOSE |
| POST | `/agents/{id}/activate`, `/pause`, `/retire` | `ai.agent.manage` | Tạm dừng/ngừng cần lý do |
| PUT | `/agents/{id}/level` | `ai.agent.manage` | `{level, reason}`; EXECUTE khi chưa đạt đánh giá → 422 `AUTONOMY_GATE` |
| POST/DELETE | `/agents/{id}/roles[/{assignmentId}]` | `ai.agent.manage` + `core.role.manage` | Gán vai trò + phạm vi cho danh tính agent |
| GET | `/agents/{id}/metrics`, `/memory`; DELETE `/memory/{mid}` | `ai.agent.view` / `ai.agent.manage` | |
| GET/POST/PUT/DELETE | `/subscriptions`, `/agents/{id}/subscriptions` | `ai.automation.manage` | Agent đăng ký loại sự kiện |
| GET/POST/PUT | `/workflows[/{id}]`, PUT `/workflows/{id}/status` | `ai.agent.view` / `ai.automation.manage` | Bước AGENT/CONDITION/APPROVAL/NOTIFY; timeout, thử lại, xử lý lỗi |
| GET/POST | `/runs[/{id}]`, `/runs/{id}/cancel`, `/retry`, `/feedback` | xem: `ai.agent.view`; điều khiển: `ai.run.control` | Chi tiết gồm bước, nhật ký công cụ (quyết định policy), đề xuất |
| GET/POST | `/event-types`, `/events`, `/events/simulate` | `ai.agent.view` / `ai.automation.manage` | Mô phỏng sự kiện đi qua cùng outbox (chống trùng theo khóa) |
| GET/PUT | `/tools`, `/tools/{code}` | `ai.agent.view` / `ai.agent.manage` | Bật/tắt công cụ, buộc luôn duyệt, giới hạn lượt/giờ cho tenant |
| GET/POST/PUT/DELETE | `/knowledge[/{id}]` | `ai.knowledge.manage` | Tài liệu tri thức |
| POST | `/templates/procurement-pilot` | `ai.agent.manage` + `ai.automation.manage` + `core.role.manage` | Cài pilot; lần hai 409 `PILOT_INSTALLED`; thiếu vai trò 422 `PILOT_ROLE_MISSING` |
| GET/POST/PUT/DELETE | `/eval/suites[/{id}]`, `/eval/suites/{id}/cases[/{cid}]` | `ai.eval.run` | Bộ đánh giá và ca |
| POST, GET | `/eval/suites/{id}/run`, `/eval/runs/{id}` | `ai.eval.run` | Chạy giả lập; kết quả accuracy/tool success/hallucination/chi phí |

Đề xuất của agent/quy trình dùng chung `/api/ai/proposals` (loại `AGENT_TOOL`, `WORKFLOW_GATE`); xác nhận chạy với quyền người xác nhận.

## Field + Cost Intelligence (S1) – `/api`
| Phương thức | Đường dẫn | Quyền | Ghi chú |
|---|---|---|---|
| GET | `/projects/{id}/field-issues?status&severity&search&page` | `prj.project.view` | Danh sách vấn đề (có cờ quá hạn, số ảnh) |
| POST | `/projects/{id}/field-issues` | `ops.issue.report` | Dự án phải đang thi công; `clientRequestId` → gửi lại trả bản cũ; khác nội dung 409 `CLIENT_REQUEST_REUSED` |
| GET | `/projects/{id}/field-intelligence` | `prj.project.view` | Tổng hợp + cảnh báo hiện trường |
| GET, PUT | `/field-issues/{id}` | xem / `ops.issue.report` (người tạo hoặc `ops.issue.manage`) | Sau `RESOLVED` → 422 `ISSUE_LOCKED`; giao cho người khác chỉ `ops.issue.manage` (khác → 403), người được giao nhận thông báo. Giao diện: hộp thoại vấn đề → "Giao người xử lý" (gửi lại đủ trường + `rowVersion`) |
| POST | `/field-issues/{id}/start`, `/resolve` | `ops.issue.report` | Resolve: thiếu ảnh SAU → 422 `ISSUE_AFTER_PHOTO_REQUIRED`; HIGH/CRITICAL thiếu nguyên nhân → 400 |
| POST | `/field-issues/{id}/verify`, `/return` | `ops.issue.verify` | Người xử lý tự xác nhận → 422 `FOUR_EYES`; trả lại cần lý do |
| POST | `/field-issues/{id}/cancel` | `ops.issue.manage` | Cần lý do |
| POST | `/field-issues/{id}/photos` | `ops.issue.report` | multipart: `file`, `stage` (BEFORE/DURING/AFTER), `takenAt`, `latitude`, `longitude`, `caption`, `clientRequestId` |
| GET, POST | `/projects/{id}/site-photos` | xem / `ops.issue.report` | Ảnh hiện trường không gắn vấn đề (nhật ký) |
| GET | `/site-photos/{id}/file` | `prj.project.view` | Tải ảnh (có kiểm tra phạm vi dự án) |
| GET | `/projects/{id}/cost-intelligence` | `fin.profit.view` | Thực tế / kế hoạch / dự báo, EV (hoặc lý do), theo mã chi phí, xu hướng |
| GET, POST | `/projects/{id}/profit-snapshots` | xem: `fin.profit.view`; chụp: + `fin.anomaly.manage` | Một dòng/dự án/ngày |
| GET | `/projects/{id}/cost-anomalies?status&rule&page` | `fin.profit.view` | Mặc định OPEN + ACKNOWLEDGED; `status=ALL` lấy tất cả |
| POST | `/projects/{id}/cost-anomalies/scan` | `fin.anomaly.manage` | `{found, new, cleared}` – quét lại không tạo trùng |
| POST | `/cost-anomalies/{id}/status` | `fin.anomaly.manage` | `{status, note, rowVersion}`; RESOLVED/DISMISSED cần ghi chú; chuyển sai → 422 `INVALID_TRANSITION` |
| POST | `/ai/os/events/{id}/requeue` | `ai.automation.manage` | Chỉ sự kiện `DEAD_LETTER`/`FAILED`, khác → 422 `EVENT_NOT_DEAD_LETTER` |
| POST | `/ai/os/templates/s1-intelligence` | `ai.agent.manage` + `ai.automation.manage` + `core.role.manage` | Cài 2 agent S1 ở DRAFT; lần hai 409 `PILOT_INSTALLED` |

## Contract & Claim Intelligence (S2) – `/api`
| Phương thức | Đường dẫn | Quyền | Ghi chú |
|---|---|---|---|
| GET | `/contracts/{id}/intelligence` | `ctr.contract.view` | Tài liệu, lượt đọc, điều khoản, mâu thuẫn, nghĩa vụ, mốc, sự kiện, khiếu nại, `noticeDays` |
| POST | `/contracts/{id}/analyses` | `ctr.clause.analyze` | `{documentId}` – tài liệu phải gắn hợp đồng, PDF/DOCX/TXT; trả `status` ANALYZED / TEXT_ONLY / NO_TEXT / FAILED + số đề xuất/giữ/loại |
| GET | `/contract-analyses/{id}/pages/{pageNo}` | `ctr.contract.view` | Văn bản đúng một trang |
| POST | `/contracts/{id}/clauses` | `ctr.clause.confirm` | Nhập tay (đã xác nhận); gắn bản đọc thì trích dẫn phải nguyên văn |
| POST | `/clauses/{id}/confirm`, `/reject` | `ctr.clause.confirm` | Cần `rowVersion`; reject cần ghi chú; 422 `CLAUSE_NOT_PENDING`, `CLAUSE_CONFLICT`, `CLAUSE_IN_USE` |
| POST, PUT | `/contracts/{id}/obligations`, `/obligations/{id}` | `ctr.obligation.manage` | Điều khoản căn cứ phải đã xác nhận (`CLAUSE_NOT_CONFIRMED`) |
| POST | `/obligations/{id}/status` | `ctr.obligation.manage` | DONE / WAIVED (lý do) / OPEN (lý do); 422 `OBLIGATION_CLOSED` |
| POST | `/contracts/{id}/milestones`, `/contract-milestones/{id}/status` | `ctr.obligation.manage` | Ghi vào `prj.Milestone`; ACHIEVED cần ngày ≤ hôm nay |
| POST | `/contracts/{id}/events` | `ctr.event.manage` | Hợp đồng đang hiệu lực; hạn thông báo từ điều khoản đã xác nhận |
| POST | `/contract-events/{id}/notice`, `/close` | `ctr.event.manage` | Người ghi nhận đã gửi thông báo (ngày + số công văn); đóng cần lý do |
| POST | `/contracts/{id}/claims` | `ctr.claim.manage` | Nháp + căn cứ ban đầu tùy chọn |
| GET, PUT | `/contract-claims/{id}` | xem / `ctr.claim.manage` | Chi tiết + cảnh báo (hạn thông báo, căn cứ không còn xác nhận…); sửa chỉ khi DRAFT |
| POST, DELETE | `/contract-claims/{id}/evidence`, `/evidence/{evidenceId}` | `ctr.claim.manage` | CLAUSE (đã xác nhận) / EVENT / DOCUMENT / FIELD_ISSUE cùng dự án; trùng → 409 `EVIDENCE_EXISTS` |
| POST | `/contract-claims/{id}/submit` | `ctr.claim.manage` | Trình quy trình `CONTRACT_CLAIM`; 422 `CLAIM_NEEDS_CLAUSE` / `CLAIM_NEEDS_FACT` |
| POST | `/contract-claims/{id}/sent`, `/decision` | `ctr.claim.submit` | Ghi nhận do người thực hiện; trước khi duyệt → 422 `CLAIM_NOT_APPROVED` |
| POST | `/contract-claims/{id}/close` | `ctr.claim.manage` | Hủy (nháp) / rút (đã duyệt, đã gửi) – cần lý do, không xóa |
| POST | `/ai/os/templates/s2-contract` | `ai.agent.manage` + `ai.automation.manage` + `core.role.manage` | Cài CONTRACT_AGENT ở DRAFT/OBSERVE; lần hai 409 `PILOT_INSTALLED` |

## HrOnline – `/api/integrations/hronline` (quyền `core.integration.manage`)
| Method | Đường dẫn | Ghi chú |
|---|---|---|
| GET / PUT | `/config` | `{baseUrl, apiKey?, companyId, autoLockLeavers, syncIntervalMinutes?, isActive, rowVersion}` – khóa chỉ ghi (trả `••••••••`), mã hóa AES-GCM; `https://` hoặc `http://` loopback; chu kỳ 15–10080 phút hoặc `null` = thủ công |
| POST | `/test` | đọc thử phòng ban + nhân viên, không ghi gì |
| POST | `/sync` | đồng bộ phòng ban & nhân viên → `SyncRunDto` (`SUCCESS/PARTIAL/FAILED`); lỗi HrOnline không lộ nội dung phản hồi |
| POST | `/labor-pull` `{fiscalPeriodId}` | thêm `fin.cost.import`; kỳ đã khóa → 422 `PERIOD_CLOSED`; mỗi lô × dự án nhập một lần |
| GET | `/runs`, `/employees?status=&link=linked|unlinked&search=` | lịch sử đồng bộ, bản sao nhân viên |
| POST | `/employees/{id}/link` `{userId|null}` | thêm `core.user.manage`; một tài khoản chỉ liên kết một nhân viên (`USER_ALREADY_LINKED`) |

### Hợp đồng kết nối HrOnline v1 (Conbase là bên gọi, chỉ đọc)
`GET {baseUrl}/{resource}?page=N` với `Authorization: Bearer {apiKey}`; phản hồi `{"items": [...], "nextPage": number|null}` (tối đa 200 trang / 100.000 dòng).
| Resource | Trường của mỗi phần tử |
|---|---|
| `departments` | `ref`, `code`, `name`, `parentRef`, `headEmployeeRef`, `active` |
| `employees` | `ref`, `code`, `fullName`, `email`, `phone`, `departmentRef`, `jobTitle`, `status` (`ACTIVE`/`ON_LEAVE`/`TERMINATED`), `terminationDate` |
| `labor-costs?period=yyyy-MM` | `batchRef`, `projectCode`, `employeeCount`, `amount` (VND) |

Quy tắc đồng bộ: phòng ban khớp theo `ref` (phòng ban cùng mã chưa có `ref` được nhận làm của HrOnline; trùng mã khác `ref` → thêm hậu tố); cha và trưởng phòng đặt sau (không tạo vòng lặp); nhân viên được lưu bản sao `core.HrEmployee`; tài khoản liên kết theo `ref` đã gán, nếu chưa thì theo e-mail khớp đúng một tài khoản nội bộ; phòng ban của tài khoản theo HrOnline; người nghỉ việc (`TERMINATED` hoặc `terminationDate` ≤ hôm nay) bị khóa, đổi security stamp và thu hồi refresh token (trừ người đang thao tác), số việc phê duyệt còn treo được báo trong thống kê. Đồng bộ theo lịch chạy dưới ngữ cảnh hệ thống (không mượn người dùng; nhật ký ghi `UserId = null`).


## Cashflow & Financing Intelligence (S3) – `/api`
| Phương thức | Đường dẫn | Quyền | Ghi chú |
|---|---|---|---|
| GET | `/cashflow?horizonDays&grain&scenarioId&includeLines` | `fin.cashflow.view` (phạm vi công ty) | Dự báo công ty: `openingBalance` (null nếu chưa có tài khoản), `periods`, `fundingGap`, `firstShortfallDate`, `lines`, `unscheduled`, `categories`, `dataGaps`; `grain` DAY/WEEK/MONTH/QUARTER; ≤ 730 ngày (DAY ≤ 120) |
| GET | `/projects/{id}/cashflow` | `fin.cashflow.view` + phạm vi dự án | Dự báo một dự án; đầu kỳ = đã thu − đã chi |
| GET | `/cashflow/compare?scenarioId` | `fin.cashflow.view` | Gốc ↔ kịch bản + nhận xét |
| GET | `/cashflow/working-capital?projectId` | `fin.cashflow.view` | Tuổi nợ, giữ lại, tạm ứng, vốn bị chiếm dụng; `dso`/`dpo` = `{value, reason, formula}` |
| GET | `/cashflow/dashboard` | `fin.cashflow.view` (công ty) | Màn CEO/CFO |
| GET | `/cashflow/payment-priority?projectId` | `fin.cashflow.view` | Gợi ý thứ tự thanh toán (không tạo lệnh chi) |
| GET/POST | `/cashflow/items` | view / `fin.cashflow.manage` | Khoản dự kiến: `direction`, `category` (theo chiều), `amount` > 0, `startDate` ≥ hôm nay, `recurrence` NONE/MONTHLY/QUARTERLY + `endDate` |
| PUT | `/cashflow/items/{id}` | `fin.cashflow.manage` | Cần `rowVersion` (409 nếu cũ) |
| POST | `/cashflow/items/{id}/cancel` | `fin.cashflow.manage` | `{reason, rowVersion}` – không xóa |
| GET/POST | `/cashflow/scenarios`, `/cashflow/scenarios/{id}` | view / manage | Tên không trùng (`DUPLICATE_NAME`), 1–20 điều chỉnh |
| PUT | `/cashflow/scenarios/{id}` | `fin.cashflow.manage` | Thay toàn bộ điều chỉnh, cần `rowVersion` |
| POST | `/cashflow/scenarios/{id}/archive`, `/restore` | `fin.cashflow.manage` | `{rowVersion}` |
| POST | `/ai/os/templates/s3-finance` | `ai.agent.manage` + `ai.automation.manage` | Cài FINANCING_AGENT (DRAFT/OBSERVE) |

## Tender Intelligence (S4) – `/api`
| Phương thức | Đường dẫn | Quyền | Ghi chú |
|---|---|---|---|
| GET | `/tenders/{id}/intelligence` | `tnd.package.view` | Tài liệu gắn gói, lượt đọc, yêu cầu (tệp, trang, trích dẫn, độ tin cậy, trạng thái, đáp ứng), checklist `gaps` |
| GET | `/tender-analyses/{id}/pages/{n}` | `tnd.package.view` | Nội dung một trang đã trích |
| POST | `/tenders/{id}/analyses` | `tnd.document.analyze` + xem tài liệu | `{documentId}`; tài liệu phải gắn với gói; trả `status` ANALYZED/TEXT_ONLY/NO_TEXT/FAILED, số đề xuất/giữ/loại |
| POST | `/tenders/{id}/requirements` | `tnd.requirement.confirm` | Nhập tay (đã xác nhận) |
| POST | `/tender-requirements/{id}/confirm`, `/reject` | `tnd.requirement.confirm` | `rowVersion`; loại cần `note`; giá trị khác trích dẫn cần `note` |
| PUT | `/tender-requirements/{id}/compliance` | `tnd.package.manage` | `{compliance, note, responsibleUserId, dueDate, rowVersion}` |
| GET/PUT | `/tender-criteria` | view / `tnd.criteria.manage` | Tổng trọng số tiêu chí đang dùng = 100 |
| GET/POST | `/tenders/{id}/bid-evaluations` | view / `tnd.bid.evaluate` | Tạo lượt mới (409 nếu còn lượt nháp) |
| PUT | `/bid-evaluations/{id}` | `tnd.bid.evaluate` | `{scores:[{criterionId, score 0–5, note}], rowVersion}` |
| POST | `/bid-evaluations/{id}/refresh-facts` | `tnd.bid.evaluate` | Cập nhật dữ kiện hệ thống |
| POST | `/bid-evaluations/{id}/decide` | `tnd.bid.evaluate` | V081: **đề xuất** `{decision: BID/NO_BID, note (bắt buộc), rowVersion}` → trạng thái `PENDING_APPROVAL`, trình quy trình `BID_DECISION`; duyệt → `DECIDED`, từ chối/trả lại/hủy → `DRAFT`. Đang chờ duyệt thì không sửa điểm (422 `INVALID_STATUS`) |
| GET | `/tenders/{id}/pricing` | `tnd.pricing.view` | Dự toán của gói, kịch bản, giá đối thủ đã ghi nhận |
| POST | `/tenders/{id}/pricing-scenarios` | `tnd.pricing.manage` | `{scenarioName, scenarioType, estimateId, lines, companyOverheadPct, contingencyPct, insurancePct, profitPct, vatPct, note}` |
| PUT | `/pricing-scenarios/{id}` | `tnd.pricing.manage` | Cần `rowVersion` |
| POST | `/pricing-scenarios/{id}/archive`, `/restore` | `tnd.pricing.manage` | `{rowVersion}` |
| POST | `/pricing-scenarios/{id}/propose-price` | `tnd.package.manage` | `{discountPct, reason}` → lần trình giá mới (quy trình `TENDER_PRICE`) |
| GET | `/boqs/{id}/analysis` | `est.boq.view` | Vấn đề dữ liệu, gợi ý đơn vị, khoảng giá lịch sử, tổng theo nhóm chi phí |
| POST | `/boqs/{id}/import/preview` | `est.boq.manage` (BOQ nháp) + xem tài liệu | `{documentId, sheetName}` – .xlsx/.csv gắn với gói thầu/dự án của BOQ |
| POST | `/boqs/{id}/import` | `est.boq.manage` | `{documentId, sheetName, unitChoices: {dòng: uomId}, skipRows}` – dòng còn thiếu đơn vị/khối lượng bị bỏ qua và báo |
| POST | `/ai/os/templates/s4-tender` | `ai.agent.manage` + `ai.automation.manage` | Cài TENDER_AGENT (DRAFT/OBSERVE) |

## Project Digital Twin (S5) – `/api`
| Phương thức | Đường dẫn | Quyền | Ghi chú |
|---|---|---|---|
| GET | `/projects/{projectId}/bim/models`, `/bim/models` | `bim.model.view` | Danh sách theo phạm vi dự án (`search`, `status`, phân trang) |
| POST | `/projects/{projectId}/bim/models` | `bim.model.manage` | `{modelCode, modelName, discipline, description}`; trùng mã → 409 `DUPLICATE_CODE` |
| GET / PUT | `/bim/models/{id}` | view / manage | Chi tiết: phiên bản, tầng, loại cấu kiện, thống kê liên kết. PUT `{modelName, discipline, description, status ACTIVE/ARCHIVED, rowVersion}` |
| POST | `/bim/models/{id}/versions` | `bim.model.manage` | multipart `File` (.ifc, ≤ 2 GB) + `ChangeNote`; trả ngay phiên bản `PENDING` – xử lý ở job nền. `.rvt`/không phải IFC → 400. Tệp đọc được nhưng 0 cấu kiện → phiên bản `FAILED`, `error` chứa `BIM_NO_ELEMENTS`; không thành phiên bản hiện hành, liên kết ERP giữ nguyên |
| POST | `/bim/models/{id}/versions/{versionId}/retry` | `bim.model.manage` | Chỉ phiên bản `FAILED` |
| GET | `/bim/models/{id}/versions/{versionId}/file` | `bim.model.view` | Tệp IFC (hỗ trợ Range) cho viewer |
| GET | `/bim/models/{id}/compare?from&to&change` | `bim.model.view` | ADDED / REMOVED / CHANGED theo GlobalId, số liên kết trên cấu kiện bị xóa |
| GET | `/bim/models/{id}/elements` | `bim.model.view` | `versionId`, `search` (tên/tag/vật liệu/GlobalId), `ifcType`, `storeyId`, `mapped`, phân trang ≤ 200 |
| GET | `/bim/models/{id}/elements/{globalId}`, `/bim/elements/{globalId}?modelId` | `bim.model.view` | Cấu kiện + thuộc tính + liên kết (che đích không được xem) + lịch sử + trạng thái 4D + chi phí phân bổ |
| GET / POST / DELETE | `/bim/models/{id}/viewpoints[/{viewpointId}]` | view (xóa: người tạo hoặc `bim.model.manage`) | Camera + trạng thái hiển thị (JSON được kiểm tra) |
| GET | `/bim/models/{id}/mapping-targets?type&search` | `bim.mapping.manage` + quyền xem loại đích | Đối tượng cùng dự án |
| POST | `/bim/elements/mappings` | `bim.mapping.manage` | `{modelId, globalIds[], targetType, targetId, note}` trên phiên bản hiện hành; trả `{created, alreadyMapped}` |
| GET | `/projects/{projectId}/bim/mappings` | `bim.model.view` | `modelId`, `status` (mặc định chưa gỡ), `targetType` |
| GET | `/bim/models/{id}/orphans` | `bim.model.view` | Liên kết bị mất + cấu kiện cũ + gợi ý |
| POST | `/bim/mappings/{id}/remap`, `/remove` | `bim.mapping.manage` | `{globalId, note}` / `{reason}` (bắt buộc) |
| GET | `/bim/mappings/{id}/history` | `bim.model.view` | CREATED / ORPHANED / RESTORED / REMAPPED / REMOVED |
| GET | `/projects/{projectId}/bim/progress?modelId&date` | `bim.model.view` | 4D: WBS kế hoạch/thực tế (chỉ VERIFIED), trạng thái theo cấu kiện, đường găng |
| GET | `/projects/{projectId}/bim/cost?modelId&groupBy` | xem BOQ + ngân sách + sổ chi phí | 5D: `STOREY` / `IFC_TYPE` / `WBS` / `ELEMENT`; `allocated` + `unallocated` = `projectTotal` |
| GET | `/bim/models/{id}/quantity-check` | `bim.model.view` + `est.boq.view` | Khối lượng mô hình so với BOQ (tham khảo) |
| GET / POST | `/projects/{projectId}/wbs-dependencies` | `prj.project.view` / `prj.wbs.manage` | `{predecessorId, successorId, dependencyType FS/SS/FF/SF, lagDays}`; vòng lặp → 422 `WBS_DEPENDENCY_CYCLE` |
| DELETE | `/wbs-dependencies/{id}` | `prj.wbs.manage` | |
| POST | `/ai/os/templates/s5-digital-twin` | `ai.agent.manage` + `ai.automation.manage` | Cài DIGITAL_TWIN_AGENT (DRAFT, OBSERVE) |

## Project Benchmark (S6) – `/api`
| Phương thức | Đường dẫn | Quyền | Ghi chú |
|---|---|---|---|
| GET | `/benchmark/definitions` | `bmk.benchmark.view` | 31 chỉ số (định nghĩa, công thức, đơn vị, nguồn, kỳ, điều kiện, hướng, mẫu tối thiểu), nhóm bị ẩn theo quyền, danh mục vùng/phương thức/nhóm diện tích/nhóm giá trị/loại công trình, giới hạn hiện tại |
| GET / PUT | `/projects/{projectId}/benchmark-profile` | view / `prj.project.update` | `{grossFloorArea, floorsAbove, floorsBelow, region, province, deliveryMethod, benchmarkExcluded, benchmarkExcludedReason}`; loại khỏi benchmark bắt buộc lý do |
| GET | `/projects/{projectId}/benchmark` | `bmk.benchmark.view` + phạm vi dự án | Hồ sơ, bộ dữ liệu hiện hành, so sánh (hoặc lý do không so sánh được), chi phí theo mã gốc/m² |
| POST | `/benchmark/compare` | `bmk.benchmark.view` | `{projectId}` hoặc `{projectTypeCode, areaBand/valueBand}` + `region, startYearFrom/To, pricingType, deliveryMethod, metrics[], includeIndustry, dataSetId}`; 422 `BENCHMARK_NOT_COMPARABLE` / `BENCHMARK_NO_DATASET` / `BENCHMARK_PROJECT_NOT_IN_DATASET` |
| GET / POST | `/benchmark/datasets` | view / `bmk.benchmark.manage` | Danh sách / tính lại (201) |
| GET | `/benchmark/ranking?metric=` | `bmk.benchmark.view` (+ quyền nhóm) | Xếp hạng trong nhóm tương đồng, lý do loại |
| GET | `/benchmark/cost-risk` | view + `fin.ledger.view` | Dự án đang thi công vượt P75 chi phí/m² + bằng chứng |
| GET | `/benchmark/suppliers` | view + `sup.vendor.view` | Chỉ số NCC/thầu phụ (≥ 3 chứng từ) + điểm đánh giá |
| GET / POST | `/benchmark/comparisons` | view / manage | `projectId`, `includeArchived`; POST `{title, criteria}` → số `BM-…` |
| GET | `/benchmark/comparisons/{id}` | view | Tính lại theo quyền người đọc trên bộ dữ liệu đã chốt |
| POST | `/benchmark/comparisons/{id}/archive` | manage | |
| GET / PUT | `/benchmark/consent` | view / `bmk.consent.manage` | Chính sách, trạng thái từng loại, lịch sử; PUT `{decisions:[{category, granted}], policyVersion, note}` |
| POST | `/ai/os/templates/s6-benchmark` | `ai.agent.manage` + `ai.automation.manage` | Cài BENCHMARK_AGENT (DRAFT, OBSERVE) |

## Sustainability & Carbon (S7) – `/api`
| Phương thức | Đường dẫn | Quyền | Ghi chú |
|---|---|---|---|
| GET | `/esg/catalog` | `esg.carbon.view` | Loại hoạt động, loại nhập tay, nhiên liệu, phạm vi tính, mức tin cậy, đơn vị, phân loại Scope, loại chi tiết đã có hệ số, nhóm vật tư, lời miễn trừ |
| GET / POST | `/esg/emission-factors` | view / `esg.factor.manage` | Lọc `activityType`, `status`; POST `{factorCode, name, activityType, materialId/materialCategoryId/fuelType/subType, unit, value, gasBasis, source, sourceYear, versionLabel, method, boundary, region, validFrom, validTo, supersedesId, note}`; 409 `ESG_FACTOR_OVERLAP` / `ESG_FACTOR_CODE_EXISTS`; tính lại bản ghi liên quan |
| GET | `/esg/emission-factors/{id}` | view | |
| POST | `/esg/emission-factors/{id}/retire` | `esg.factor.manage` | `{reason}` |
| POST | `/esg/emission-factors/{id}/verify` | `esg.data.verify` | `{documentId, note}`; 422 `ESG_SELF_VERIFY` |
| GET / POST | `/projects/{projectId}/carbon-activities` | view / `esg.activity.manage` + phạm vi | Lọc `calcStatus, activityType, from, to, page, pageSize`; POST nhập tay (vật liệu bị từ chối; đo đếm/hóa đơn cần `documentId`) |
| GET / PUT | `/carbon-activities/{id}` | view / manage | Chi tiết + lịch sử tính; PUT chỉ bản ghi nhập tay chưa xác minh (`ESG_ACTIVITY_FROM_SOURCE`, `ESG_ACTIVITY_VERIFIED`) |
| POST | `/carbon-activities/{id}/void` | manage | `{reason}` |
| POST | `/carbon-activities/{id}/verify` | `esg.data.verify` | `{note}`; `ESG_SELF_VERIFY`, `ESG_VERIFY_NEEDS_DOCUMENT` |
| POST | `/projects/{projectId}/carbon-sync` | manage | Đồng bộ phiếu kho + nhật ký thiết bị, tính lại; trả `{added, updated, voided, calculated, notCalculated, changed}` |
| GET | `/projects/{projectId}/carbon-emissions` | view | Bản ghi phát thải đã tính (hệ số, nguồn, phương pháp) |
| GET | `/projects/{projectId}/sustainability-dashboard` | view | `from, to` |
| GET | `/esg/dashboard` | view | Toàn doanh nghiệp trong phạm vi; `from, to, projectId` |
| GET | `/esg/insights` | view | Bất thường có bằng chứng + gợi ý |
| POST | `/esg/material-options` | view | `{options:[{label, materialId, quantity, unit}], asOf}` (2–10 phương án) |
| GET / POST | `/esg/targets` | view / `esg.report.manage` | POST `{projectId, targetYear, scope, targetType ABSOLUTE/INTENSITY, targetValue, baselineValue, baselineYear, note}`; `/esg/targets/{id}/archive` |
| GET / POST | `/esg/reports` | view / `esg.report.manage` | POST `{title, projectId, periodFrom, periodTo}` → `ESG-…` (bản nháp); GET `/esg/reports/{id}`; `/esg/reports/{id}/archive` |
| GET | `/esg/equipment` | view | Thiết bị + loại nhiên liệu khai báo |
| PUT | `/esg/equipment/{id}/fuel-type` | `eqp.equipment.manage` | `{fuelType}` (DIESEL, GASOLINE, LPG, NATURAL_GAS, BIODIESEL, ELECTRIC, NONE); đồng bộ lại |
| POST | `/ai/os/templates/s7-sustainability` | `ai.agent.manage` + `ai.automation.manage` | Cài SUSTAINABILITY_AGENT (DRAFT, OBSERVE) |

## Client Portal (S8)
### Phía chủ đầu tư – `/api/client-portal` (chỉ tài khoản `CLIENT`; dự án không được cấp → 404)
| Phương thức | Đường dẫn | Ghi chú |
|---|---|---|
| GET | `/me`, `/projects` | Danh tính, tổ chức CĐT, dự án được cấp (vai trò, % thực tế, số chờ duyệt, trao đổi mở) |
| GET | `/projects/{id}/overview` | Tổng quan + các mục được bật (`sections`) + lời ghi chú nguồn |
| GET | `/projects/{id}/progress`, `/milestones`, `/acceptances`, `/finance` | 403 nếu nhà thầu chưa bật mục (tài chính: cần cả quyền xem tài chính của tài khoản) |
| GET | `/projects/{id}/photos?from&to`, `/issues`, `/models`, `/reports`, `/reports/{rid}` | Chỉ nội dung đã công bố |
| GET | `/projects/{id}/documents?category&search`, `/documents/{pubId}` | Tài liệu + các phiên bản đã công bố |
| POST | `/projects/{id}/documents` | multipart `file, title, category, note`; REVIEWER/APPROVER |
| GET | `/projects/{id}/files/{pubId}?version=` | Tải tệp (tài liệu: chỉ phiên bản đã công bố; ảnh/BIM: bản hiện hành) |
| GET / POST | `/projects/{id}/threads` | POST `{kind COMMENT/CLARIFICATION/FEEDBACK, subject, body, targetType, targetId}`; `/threads/{tid}`, `/threads/{tid}/messages` `{body}`, `/threads/{tid}/close` |
| GET | `/projects/{id}/approvals?status`, `/approvals/{aid}` | |
| POST | `/projects/{id}/approvals/{aid}/decision` | `{action APPROVE/REJECT/REQUEST_INFO, comment, password}`; APPROVER; 409 `APPROVAL_NOT_PENDING`, 422 `REAUTH_FAILED` / `REAUTH_LOCKED` |
| GET | `/projects/{id}/activity` | Hoạt động của chính tài khoản |
| POST | `/projects/{id}/ask` | `{question}` → `{intent, answer, facts, sources, asOf}` |

### Phía nhà thầu – `/api/projects/{projectId}/client-portal`
| Phương thức | Đường dẫn | Quyền | Ghi chú |
|---|---|---|---|
| GET | `` | `cpt.portal.view` | Cấu hình, quyền truy cập, tài khoản của CĐT, số đếm |
| PUT | `/settings` | `cpt.portal.manage` | `{isEnabled, showProgress, showMilestones, showAcceptances, showFinance, welcomeNote}` |
| POST | `/users` | `cpt.portal.manage` | `{userName, fullName, email, phone, accessRole, canViewFinance, validTo}` → mật khẩu tạm (một lần) |
| POST | `/users/{uid}/reset-password`, `/users/{uid}/deactivate` `{reason}` | `cpt.portal.manage` | Chỉ tài khoản CLIENT của CĐT có quyền ở dự án |
| POST / PUT | `/accesses`, `/accesses/{aid}`, `/accesses/{aid}/revoke` `{reason}` | `cpt.portal.manage` | |
| GET | `/publications?itemType&status&search`, `/candidates?itemType&search` | view / `cpt.content.publish` | Ứng viên chỉ gồm nội dung được phép |
| POST | `/publications` `{itemType, sourceId, category, title, note}`, `/publications/{pid}/versions`, `/publications/{pid}/withdraw` | `cpt.content.publish` | 409 `ALREADY_PUBLISHED`, `NO_NEW_VERSION`, `PUBLICATION_WITHDRAWN` |
| GET | `/milestones` | view | Mốc của dự án (cho yêu cầu xác nhận mốc) |
| GET / POST / PUT | `/reports`, `/reports/{rid}`; POST `/reports/{rid}/publish`, `/reports/{rid}/withdraw` | view / `cpt.content.publish` | Số `BCCDT-…`; chỉ sửa bản nháp (`REPORT_NOT_DRAFT`) |
| GET / POST | `/threads`, `/threads/{tid}`, `/threads/{tid}/messages`, `/threads/{tid}/close` | view / `cpt.content.publish` | |
| GET / POST | `/approvals`, `/approvals/{aid}`; POST `/approvals/{aid}/resubmit` `{comment, publicationIds}`, `/approvals/{aid}/cancel` `{reason}` | view / `cpt.approval.submit` | Số `PDCDT-…`; 422 `PORTAL_DISABLED`, `NO_CLIENT_APPROVER`; 409 `MILESTONE_PENDING` |
| GET | `/activity` | view | Hoạt động của cả hai phía |


## Unified Intelligence (S9)
### `/api/intelligence` (`intel.insight.view`, phạm vi dự án; mảng không có quyền → ở `hiddenDomains`)
| Phương thức | Đường dẫn | Ghi chú |
|---|---|---|
| GET | `/ceo` | CEO 360: danh mục, lợi nhuận (Dự báo), dòng tiền, rủi ro, hiệu suất, khuyến nghị ưu tiên, `sections[].visible` |
| GET | `/portfolio-risk?mine&level&search&page&pageSize` | Rủi ro theo dự án (từ đánh giá đã lưu; chưa tính → UNKNOWN) |
| GET | `/projects/{id}/overview` | Tổng hợp 360: đánh giá trực tiếp, tóm tắt, các mục theo mảng (fact có loại/thời điểm/nguồn), khuyến nghị, diễn biến |
| GET | `/projects/{id}/risk`, `/projects/{id}/trend?days=` | Đánh giá đã lưu (`stale` khi không phải hôm nay) |
| POST | `/projects/{id}/risk/refresh` | Tính lại + lưu + khuyến nghị; tăng mức → `Project.RiskEscalated` |
| GET | `/recommendations?projectId&status&domain&page&pageSize` | |
| POST | `/recommendations/{id}/decision` | `intel.recommendation.manage`; `{status ACKNOWLEDGED/DISMISSED/OPEN, note, rowVersion}`; DISMISSED cần lý do; 409 rowversion; RESOLVED → 400 |
| POST | `/command` | `{text (3–500), projectId?}` → `{intent, intentLabel, outcome ANSWERED/NAVIGATED/NEEDS_PROJECT/AMBIGUOUS/UNKNOWN, message, lines[], candidates[], suggestions[], route}` |
| GET | `/command/history`, `/command/examples` | Lịch sử lệnh của chính người dùng |
| GET | `/queue`; POST `/queue/{id}/requeue` | `ai.automation.manage`; hàng đợi đánh giá theo sự kiện, chạy lại dead-letter (audit) |
| POST | `/agent/install` | `ai.agent.manage`; agent tổng hợp mẫu DRAFT/OBSERVE; đã có → 409 `PILOT_INSTALLED` |

### `/api/ai/autonomy-policies` (xem: `ai.agent.view`; ghi: `ai.agent.manage`)
| Phương thức | Đường dẫn | Ghi chú |
|---|---|---|
| GET | `?includeInactive=` , `/domains` | |
| POST / PUT | (gốc), `/{id}` | `{agentId?, domain?, toolCode?, maxLevel OBSERVE/RECOMMEND/PROPOSE/EXECUTE, note, rowVersion}`; trùng → 409 |
| POST | `/{id}/deactivate` | `{rowVersion}` |
| GET | `/effective?agentId&toolCode` | `{level, agentLevel, cappedBy[]}` |

### `/api/studio` – Report Studio · Semantic layer (xem: bất kỳ quyền `rpt.*`)
| Phương thức | Đường dẫn | Ghi chú |
|---|---|---|
| GET | `/model` | `{sources, relationships, dimensions, measures, capabilities, functions}`; thông tin kỹ thuật (view, quyền nguồn) chỉ khi có `rpt.datasource.manage`; mỗi chỉ tiêu có `accessible`, `sensitive`, `dimensions` phân tích được |
| POST | `/query` | `{measures[≤12], dimensions[{dimension, bucket?}≤6], filters[{dimension, op, value/value2/values}], sort[{key, desc}], limit?, includeTotals}` → `{columns, rows, totals, truncated, lineage[], warnings[], subQueries, durationMs}`; nguồn/trường không có quyền → 403; cấu hình sai → 400 |
| POST | `/model/formulas/check` | `{expression, measureCode?}` → `{valid, error, position, canonical, references, baseMeasures, sources}` |
| POST / PUT | `/model/measures`, `/model/measures/{id}` | `rpt.model.manage`; BASE `{sourceCode, fieldCode, aggregate, filters}` hoặc FORMULA `{expression}`; PUT cần `rowVersion` (409), chỉ tiêu hệ thống → 403, tạo phiên bản mới |
| POST | `/model/measures/{id}/status` | `{active, rowVersion}`; đang được công thức khác dùng → 400 |
| GET | `/model/measures/{id}/versions` | Lịch sử phiên bản |
| PUT | `/model/fields/{id}/policy` | `rpt.datasource.manage`; `{sensitive: true/false/null}` (null = mặc định) |
| POST | `/model/dimensions`, `/model/dimensions/{id}/status` | `rpt.model.manage` |
| GET | `/model/query-log?page&pageSize` | Quản trị nguồn thấy mọi người, người khác chỉ thấy của mình |

### `/api/studio/reports` – Báo cáo Studio (Phase 2; xem: `rpt.report.view` hoặc `rpt.report.manage`, ghi: `rpt.report.manage`)
| Phương thức | Đường dẫn | Ghi chú |
|---|---|---|
| GET | `/` | Báo cáo STUDIO của mình + được chia sẻ + chia sẻ toàn công ty |
| GET | `/{id}` | `{report, definition, canEdit, isOwner, shares}`; không được xem → 404 |
| POST | `/` | `{name, description, isShared, definition{sections, parameters, filters, calculations}, changeNote}` → tạo phiên bản 1; kiểm tra cấu trúc + quyền của người lưu (400/403) |
| PUT | `/{id}` | Thêm `rowVersion` (409 khi cũ), `changeNote`; tạo phiên bản mới; chỉ chủ sở hữu đổi `isShared` |
| DELETE | `/{id}` | Chỉ chủ sở hữu |
| PUT | `/{id}/shares` | Chỉ chủ sở hữu; `[{userId/roleId, canEdit}]` |
| GET | `/{id}/versions`, `/{id}/versions/{v}` | Lịch sử phiên bản, ảnh chụp định nghĩa |
| POST | `/{id}/versions/{v}/restore` | `{rowVersion}` → phiên bản mới bằng nội dung phiên bản v |
| POST | `/{id}/run` | `{parameters[{code, value/value2/values}]}` → `{sections[{id, type, status OK/DENIED/ERROR, result | matrix, message}], parameters, durationMs}`; quyền của người xem tại thời điểm chạy |
| POST | `/preview` | `{definition, parameters}` – chạy định nghĩa chưa lưu (cần `rpt.report.manage`) |

### `/api/studio/dashboards` – Dashboard Studio (Phase 3; xem: `rpt.report.view`, `rpt.report.manage` hoặc `rpt.dashboard.manage`, ghi/xem trước/mẫu: `rpt.dashboard.manage`)
| Phương thức | Đường dẫn | Ghi chú |
|---|---|---|
| GET | `/?forMyRoles=` | Dashboard STUDIO của mình + được chia sẻ + toàn công ty + gán cho vai trò của mình (`forMyRoles`) |
| GET | `/{id}` | `{dashboard, definition, canEdit, isOwner, shares, roles}`; không được xem → 404 |
| POST | `/` | `{dashboardName, description, isShared, definition{widgets, filters, fixedFilters, calculations}, changeNote}` → phiên bản 1; kiểm tra cấu trúc + quyền người lưu (400/403) |
| PUT | `/{id}` | Thêm `rowVersion` (409), tạo phiên bản mới |
| DELETE | `/{id}` | Chỉ chủ sở hữu; gỡ chia sẻ và vai trò |
| PUT | `/{id}/shares` | Chỉ chủ sở hữu; gỡ chia sẻ của vai trò đang được gán → 400 |
| PUT | `/{id}/roles` | Chỉ chủ sở hữu; `{roleIds}` → thêm chia sẻ xem cho vai trò; audit `ASSIGN_ROLES` |
| GET | `/{id}/versions`, `/{id}/versions/{v}` | Lịch sử phiên bản |
| POST | `/{id}/versions/{v}/restore` | `{rowVersion}` → phiên bản mới |
| GET | `/templates` | 4 mẫu theo vai trò, mỗi widget ghi rõ người gọi có quyền xem không |
| POST | `/from-template` | `{templateCode, dashboardName}` → `{dashboard, omitted}` (widget không có quyền bị bỏ, liệt kê tên); mẫu lạ → 404 |
| POST | `/{id}/run` | `{filters, selections[{widgetId, key, label}], drill{widgetId: [{key, label}]}}` → `{widgets[{id, type, dimension, next, drillLevel, trail, crossFilter, drillThrough, result, error, denied, notes}], selections}`; quyền người xem tại thời điểm chạy; trạng thái sai → 400 |
| POST | `/preview` | `{definition, state}` – chạy định nghĩa chưa lưu |

### `/api/studio/ai` – AI Generator (Phase 4; cần `ai.assistant.use` + `rpt.report.manage` (REPORT) hoặc `rpt.dashboard.manage` (DASHBOARD))
| Phương thức | Đường dẫn | Ghi chú |
|---|---|---|
| POST | `/generate` | `{kind: REPORT/DASHBOARD, prompt (≤ 2000), currentReport?/currentDashboard?}` → `{generationId, status OK/INVALID/NO_PROVIDER/BUDGET/REFUSED/ERROR, message, mode CREATE/REFINE, title, report/dashboard (đã kiểm tra), mappings[{term, code, name, confidence, known}], unmapped, assumptions, warnings, explanation, lineage, changes, reportPreview/dashboardPreview, previewError, model, attempts, tokensIn, tokensOut}`. Không lưu gì; kind/prompt sai hoặc cấu hình hiện tại không hợp lệ → 400 |
| GET | `/history` | 30 yêu cầu gần nhất của chính người dùng |

### `/api/studio/templates` – Mẫu Excel / ảnh (Phase 5; cần `rpt.report.manage`, ảnh cần thêm `ai.assistant.use`; mẫu chỉ người tải lên thấy)
| Phương thức | Đường dẫn | Ghi chú |
|---|---|---|
| POST | `/` | multipart `file`: `.xlsx` ≤ 10 MB (không macro) hoặc `.png/.jpg/.webp` ≤ 5 MB → 201 `{id, fileName, sourceKind EXCEL/IMAGE, status ANALYZED/FAILED, message, layout{blocks[{id, sheet, kind TABLE/KPI/CHART, title, columns[{index, letter, header, kind, formula, formulaRow}], rowLabels, hasTotalRow, chartType}], notes}, mappings[{blockId, column, header, target MEASURE/DIMENSION/CALCULATION/IGNORE/NONE, code, bucket, name, confidence HIGH/MEDIUM/LOW/NONE/USER, alternatives, note}], draft{definition, warnings, blocks, lineage, preview, previewError}, model, tokensIn, tokensOut}`. Macro, định dạng sai, nội dung không khớp phần mở rộng → 400 |
| GET | `/` | 30 mẫu gần nhất của người dùng `{id, fileName, sourceKind, status, blockCount, createdAt}` |
| GET | `/{id}` | Bố cục + ánh xạ đã lưu (không có bản nháp) |
| POST | `/{id}/draft` | `{mappings[{blockId, column, target, code?, bucket?}]}` → lưu thay đổi ánh xạ (độ chắc chắn `USER`) và dựng lại bản nháp theo quyền hiện tại; mã ngoài quyền/không tồn tại, cột lạ → 400; mẫu FAILED → 400 |
| DELETE | `/{id}` | Xóa mềm mẫu của mình |

### `/api/studio` – Xuất tệp (Phase 6; xem báo cáo: `rpt.report.view` hoặc `rpt.report.manage`; tệp chỉ người yêu cầu/người nhận thấy)
| Phương thức | Đường dẫn | Ghi chú |
|---|---|---|
| POST | `/reports/{id}/exports` | `{format XLSX/PDF/CSV/XLSX_TEMPLATE, parameters?, templateId?}` → 201 việc xuất `QUEUED` (chạy nền theo quyền người yêu cầu); mẫu phải là mẫu Excel của mình; > 5 việc đang chờ → 400 |
| GET | `/exports` | Tệp của tôi (tự xuất và nhận theo lịch): trạng thái, ghi chú, kích thước, hạn tải, `canDownload` |
| GET | `/exports/{id}` | Một tệp của tôi (người khác → 404) |
| GET | `/exports/{id}/download` | Tải tệp `DONE` chưa hết hạn; audit `DOWNLOAD` |

### `/api/studio/schedules` – Lịch gửi báo cáo (Phase 6; cần `rpt.report.manage`; chỉ chủ lịch)
| Phương thức | Đường dẫn | Ghi chú |
|---|---|---|
| GET | `/` | Lịch của tôi (tần suất, lần tới, kết quả lần gần nhất, người nhận) |
| GET | `/{id}` | Chi tiết |
| POST | `/` | `{reportId, scheduleName, format, templateId?, parameters?, frequency DAILY/WEEKLY/MONTHLY, timeOfDay HH:mm (giờ VN), dayOfWeek 1–7?, dayOfMonth 1–28?, recipientUserIds[], deliverEmail, isActive}` → 201; người nhận không hợp lệ/không thấy báo cáo → 400 |
| PUT | `/{id}` | Như POST + `rowVersion` (409 khi xung đột) |
| DELETE | `/{id}` | Xóa mềm |
| POST | `/{id}/run` | *Gửi ngay* → lượt `MANUAL` (400 nếu lượt trước chưa xong) |
| GET | `/{id}/runs` | Lịch sử lượt gửi, từng người nhận: `DONE` / `DENIED` / `FAILED` + lý do |
| GET | `/recipients?search=` | Người dùng nội bộ đang hoạt động của công ty có thể nhận |

### `/api/studio/insights` – Phân tích nâng cao (Phase 7; cần `rpt.report.view` / `rpt.report.manage` / `rpt.dashboard.manage`)
| Phương thức | Đường dẫn | Ghi chú |
|---|---|---|
| POST | `/analyze` | `{kind FORECAST/ANOMALY/VARIANCE/CROSS_MODULE, measure?, dimension?, groupBy?, months 6–36?, horizon 1–12?, periodA/periodB yyyy-MM?, periodMonths 1–12?, filters[] ≤ 10 (thời gian chỉ với CROSS_MODULE), measures[]? (CROSS_MODULE), explain}` → `{runId, status OK/INSUFFICIENT, forecast?, anomalies?, variance?, cross?, findings[], recommendations[] (căn cứ, liên kết), summary, narrative? (AI, chỉ khi `explain` và có `ai.assistant.use`), warnings[], denied[], lineage[]}`; chỉ số/chiều không hợp lệ → 400; không có quyền → 403 |
| GET | `/history` | Các lần phân tích của tôi (`rpt.InsightRun`) |

Dashboard: widget `type: "INSIGHT"` với `insight: {kind FORECAST/ANOMALY/RECOMMENDATIONS, groupBy?, months?, horizon?}`; kết quả trong `widgets[].insight` khi chạy. Mẫu `CEO`, `CFO` trong `/api/studio/dashboards/templates`. V068: mẫu `COST_WBS` (*Kiểm soát chi phí theo WBS*, vai trò PROJECT_MANAGER) – KPI ngân sách / cam kết / thực hiện / % cam kết, cột theo WBS (đi sâu mã chi phí), đã quyết toán, đường kế hoạch – thực hiện theo tháng, bảng WBS × mã chi phí xếp vượt ngân sách trước; bộ lọc chung `PROJECT`. Không thêm endpoint.

### `/api/work` – Quản lý công việc (V084; xem `docs/20-work-management.md`)
Xem: `prj.task.view` trong phạm vi dự án **hoặc** là người thực hiện / thành viên của công việc (ngoài ra 404). Ghi công việc: `prj.task.manage`. Quy trình: `prj.task.config`. Mọi lệnh ghi nhận `rowVersion` (409 khi cũ). Tenant/công ty lấy từ token.

| Phương thức | Đường dẫn | Mô tả |
|---|---|---|
| GET / PUT | `/workflow` | Trạng thái (mã, tên, nhóm TODO/IN_PROGRESS/DONE/CANCELLED, thứ tự, WIP, bắt đầu, đang dùng) + bước chuyển. PUT cần `prj.task.config`; 422 `STATUS_IN_USE` |
| GET | `/my` | Việc của tôi: thẻ đếm (đang mở, quá hạn, hôm nay, tuần này, không hạn, đang theo dõi) + danh sách |
| GET | `/board?projectId=` | Kanban một dự án: `projectLabel`, cột (trạng thái, số lượng, vượt WIP), thẻ (tối đa 1000, `truncated`) |
| GET | `/tasks` | Danh sách phân trang: `projectId, search, category, priority, assigneeUserId, openOnly, overdueOnly, mine, parentTaskId, sort, desc`. Dòng có `requiresApproval`, `myRole` |
| POST | `/tasks` | Tạo (`projectId, parentTaskId?, title, description?, priority, assigneeUserId?, wbsItemId?, startDate?, dueDate?, estimatedHours?, reminderAt?, requiresApproval, statusCode?`) – sinh mã `CV-yyyy-nnnnn`, thông báo người được giao một lần |
| GET / PUT / DELETE | `/tasks/{id}` | Chi tiết (việc con, thành viên, checklist, lịch sử, bình luận, tệp, `allowedStatusCodes`, `can`), sửa, xóa mềm (`?rowVersion=`; 422 `TASK_HAS_SUBTASKS`) |
| POST | `/tasks/{id}/status` | `{statusCode, note?, rowVersion, sortOrder?}` – 422 `TRANSITION_NOT_ALLOWED` / `WIP_LIMIT` / `OPEN_SUBTASKS`; 403 khi người thực hiện tự duyệt việc cần duyệt hoặc người không quản lý hủy việc |
| POST | `/tasks/{id}/progress` | `{progressPercent 0–100, rowVersion}` |
| POST / DELETE | `/tasks/{id}/members[/{memberId}]` | `{userId, memberRole COLLABORATOR/WATCHER/APPROVER}` (idempotent; người thực hiện không làm người duyệt) |
| POST | `/tasks/{id}/watch` | Tự theo dõi / bỏ theo dõi qua DELETE thành viên của mình |
| POST / PUT / DELETE | `/tasks/{id}/checklist[/{itemId}]` | Mục kiểm tra (tối đa 200; `isDone` ghi người + thời điểm) |
| POST | `/tasks/{id}/comments` | `{body ≤ 4000, clientRequestId?, mentionUserIds[] ≤ 20}` – gửi lại cùng `clientRequestId` không tạo bản thứ hai |
| POST / GET | `/tasks/{id}/attachments[/{documentId}]` | Tải lên (multipart `file`, kiểm tra phần mở rộng + magic bytes) / tải xuống (`Cache-Control: private, no-store`) |
| GET | `/gantt?projectId=&baselineId=` | Gantt (V085): công việc (kế hoạch, thực tế, dự báo + `forecastLate`, ngày phiên bản đã chọn, `isCritical`, `totalFloat`, `locked`, `rowVersion`), phụ thuộc (`violated`), danh sách phiên bản, mốc hợp đồng của dự án, `plannedFinish`, `forecastFinish`, `canManage`, `truncated` (> 2.000). 404 khi `baselineId` không thuộc dự án |
| POST | `/gantt/preview` | `{projectId, changes[{taskId, startDate, dueDate, rowVersion}], newDependency?, cascade=true}` → `{changes[{…, oldStart, oldDue, newStart, newDue, cascaded, rowVersion}], violations[], finishBefore, finishAfter, criticalAfter[]}`. **Không ghi gì**. Cần `prj.task.manage` |
| POST | `/gantt/apply` | `{projectId, changes[]}` (mỗi dòng bắt buộc `rowVersion`) – lưu đúng các ngày đã xác nhận; 409 `CONCURRENCY_CONFLICT`, 422 `DEPENDENCY_VIOLATION` / `TASK_CLOSED` / `PROJECT_NOT_OPEN` |
| POST | `/gantt/dependencies` | `{projectId, predecessorTaskId, successorTaskId, dependencyType FS/SS/FF/SF, lagDays, shifts[]?}` – thêm phụ thuộc cùng các ngày phải dời trong một giao dịch; 422 `DEPENDENCY_EXISTS` / `DEPENDENCY_CYCLE` / `DEPENDENCY_VIOLATION` |
| DELETE | `/gantt/dependencies/{id}?projectId=` | Xóa phụ thuộc |

Phiên bản kế hoạch được lưu bằng API WBS có sẵn `POST /api/projects/{id}/wbs/baselines` (quyền `prj.wbs.manage`) – nay chụp cả công việc.

#### Lịch, tải công việc, bảng giờ công (V086; xem `docs/21-work-calendar-workload-timesheet.md`)
| Phương thức | Đường dẫn | Quyền / ghi chú |
|---|---|---|
| GET | `/calendar?from&to&projectId&mine` | `prj.task.view` + phạm vi dự án; tối đa 93 ngày, 1.000 công việc (`truncated`). Dời lịch đi qua `/gantt/preview` → `/gantt/apply` |
| GET | `/workload?from&to&granularity=day\|week&projectId&departmentId` | `prj.task.view` + phạm vi |
| GET / PUT | `/capacity` | xem: `prj.task.view`; lưu: `prj.task.config` + `rowVersion` |
| GET | `/time/week?week=` | `prj.time.log` |
| GET | `/time/tasks?search=` | `prj.time.log` |
| GET | `/time/sheets?box=mine\|all&status&weekFrom&weekTo` | `prj.time.log`; `all` cần `prj.time.manage` |
| GET | `/time/sheets/{id}` | chính chủ / `prj.time.manage` / người tham gia workflow (khác → 404) |
| POST | `/time/sheets/{id}/submit` | chính chủ; 422 `TIMESHEET_EMPTY` |
| POST | `/time/sheets/{id}/reopen` | `prj.time.manage`, không phải chính chủ (403); lý do ≥ 5 ký tự, `rowVersion` |
| GET | `/time/entries?projectId&userId&from&to` | giờ của mình + `prj.time.view` theo phạm vi |
| POST / PUT / DELETE | `/time/entries[/{id}]` | `prj.time.log`, chính chủ, bảng còn sửa được; 409 `ENTRY_EXISTS`, 422 `DAY_OVER_24` / `TIMESHEET_SUBMITTED` / `TIMESHEET_LOCKED` |

#### Lịch làm việc doanh nghiệp (V092; tiền tố `/api/work/calendar-days`)
| Phương thức | Đường dẫn | Quyền / ghi chú |
|---|---|---|
| GET | `?year=` | `prj.task.view`; ngày của năm, năng lực mặc định, `canManage` |
| GET | `/range?from&to` | `prj.task.view`; tối đa 1.100 ngày |
| POST / PUT | (gốc), `/{id}` | `prj.task.config`; 409 `DAY_EXISTS`; PUT cần `rowVersion` (409 `CONCURRENCY_CONFLICT`) |
| DELETE | `/{id}?rowVersion=` | `prj.task.config` |
| POST | `/copy` `{fromYear, toYear, ids?}` | `prj.task.config`; bỏ qua 29/02 và ngày đã có |
| POST | `/import` (multipart `file`, `apply`) | `prj.task.config`; .xlsx/.csv ≤ 2 MB, ≤ 500 dòng; `apply=false` chỉ xem trước |

`/workload` trả thêm `calendarDays`, kỳ có `capacityHours`, `holidays`; `/calendar` trả `calendarDays`; `/time/week`, `/time/sheets/{id}` trả `dayCapacity`, `calendarDays`. Lịch lặp có `holidayPolicy` (`KEEP`/`SHIFT`/`SKIP`), chi tiết có `plan`, lần lặp có `taskDate`.

Loại chứng từ workflow mới `TIMESHEET` (liên kết `/timesheets/{id}`); duyệt/từ chối/trả về dùng `/api/workflow/tasks/{id}/act`, rút lại dùng `/api/workflow/instances/{id}/cancel`.

#### Mẫu công việc, công việc lặp lại (V087; xem `docs/22-work-templates-reporting.md`)
| Phương thức | Đường dẫn | Quyền |
|---|---|---|
| GET | `/templates?includeInactive&search` | `prj.task.manage` hoặc `prj.task.config` (`includeInactive`: config) |
| GET | `/templates/{id}` | manage hoặc config |
| POST / PUT | `/templates`, `/templates/{id}` | config |
| POST | `/templates/from-task/{taskId}` | config + xem công việc |
| POST | `/templates/{id}/apply` | manage trong phạm vi dự án; 422 `PROJECT_NOT_OPEN` / `TEMPLATE_INACTIVE` / `TEMPLATE_EMPTY` |
| GET | `/recurrences?projectId`, `/recurrences/{id}` | `prj.task.view` trong phạm vi |
| POST / PUT | `/recurrences`, `/recurrences/{id}` | manage trong phạm vi |
| POST | `/recurrences/{id}/pause` · `resume` · `end` · `run` | manage trong phạm vi; `run` = *Tạo ngay*, bấm lại không tạo thêm |

#### Trợ lý AI (V088; tiền tố `/api/work/ai`; xem `docs/23-work-ai.md`)
| Phương thức | Đường dẫn | Quyền / ghi chú |
|---|---|---|
| GET | `/status` | Đăng nhập; trả `available`, `reason`, `tenantSetting` |
| PUT | `/settings` `{enabled: true\|false\|null}` | `ai.provider.manage` |
| POST | `/tasks/{id}/breakdown` | `ai.assistant.use` + làm việc trên công việc (mở) → 201 bản nháp |
| POST | `/tasks/{id}/status-update` | `ai.assistant.use` + xem công việc → 201 |
| POST | `/projects/{projectId}/weekly-report` | `ai.assistant.use` + `prj.task.view` trong phạm vi → 201 |
| POST | `/projects/{projectId}/schedule-review` | `ai.assistant.use` + `prj.task.manage` trong dự án → 201 |
| GET | `/drafts?projectId&taskId&draftType` | Bản nháp của chính mình (50 mới nhất) |
| GET | `/drafts/{id}` | Chỉ người tạo |
| POST | `/drafts/{id}/apply` `{confirm, rowVersion, subtasks?, checklist?, text?, suggestions?}` | Chỉ người tạo; quyền của service tương ứng |
| POST | `/drafts/{id}/discard` `{rowVersion}` | Chỉ người tạo |

Lỗi: 409 `DRAFT_NOT_PENDING` / `CONCURRENCY_CONFLICT`; 422 `AI_FEATURE_DISABLED` · `AI_KILL_SWITCH` · `AI_UNAVAILABLE` · `AI_OUTPUT_INVALID` · `AI_REFUSED` · `DRAFT_EXPIRED` · `TASK_CLOSED` · `NO_TASKS` · `NO_OPEN_TASKS`; 503 `AI_PROVIDER_ERROR`.

#### Liên kết công việc ↔ bản ghi (V089; xem `docs/24-work-construction-integration.md`)
| Phương thức | Đường dẫn | Ghi chú |
|---|---|---|
| GET | `/link-types` | Các loại bản ghi, người dùng có xem được không, trạng thái cho phép tạo công việc |
| GET | `/tasks/{id}/links` | Liên kết + đề xuất WBS của công việc |
| GET | `/tasks/{id}/link-candidates?entityName=&search=` | Tìm bản ghi cùng dự án (≤ 20); 403 nếu không có quyền xem loại |
| POST | `/tasks/{id}/links` `{entityName, entityId}` | Thêm (trùng → trả kết quả hiện có). 400 khác dự án/loại không hợp lệ, 404 không thấy/không quyền, 422 `TASK_CLOSED` / `TOO_MANY_LINKS` |
| DELETE | `/tasks/{id}/links/{linkId}` | Bỏ liên kết (422 `LINK_PROTECTED` với liên kết đề xuất tiến độ) |
| GET | `/records/{entityName}/{entityId}/tasks` | Công việc của bản ghi + bản nháp "Tạo công việc" |
| POST | `/records/{entityName}/{entityId}/tasks` `{clientRequestId, title, description, priority, assigneeUserId, wbsItemId, startDate, dueDate, estimatedHours, reminderAt, requiresApproval}` | Tạo công việc từ bản ghi (cần `prj.task.manage`; lặp cùng `clientRequestId` → cùng công việc; 409 `CLIENT_REQUEST_REUSED`; 422 `FOLLOW_UP_NOT_ALLOWED`) |
| GET | `/wbs-proposals?projectId=` | Hạng mục WBS có công việc gắn và trạng thái đề xuất |
| POST | `/wbs-proposals` `{projectId, wbsItemId, entryDate, progressPercent, note, submit}` | Tạo báo cáo tiến độ đề xuất (201; cần `ops.diary.manage`; 422 `PROPOSAL_NOT_READY`) |

## Bảo mật – Watermark – `/api/security/watermark` (V090; xem `docs/25-watermark.md`)
| Phương thức | Đường dẫn | Quyền | Ghi chú |
|---|---|---|---|
| GET | `` | `sec.watermark.manage` | Chính sách hiện tại, mặc định hệ thống, danh mục chọn, logo, `operatorEnabled` |
| PUT | `` | `sec.watermark.manage` | Lưu phiên bản mới (`settings`, `templates`, `rules`, `changeNote`, `rowVersion`); 400 khi không hợp lệ, 409 `CONCURRENCY_CONFLICT` |
| GET | `/versions` | `sec.watermark.manage` | Lịch sử phiên bản |
| GET | `/versions/{n}` | `sec.watermark.manage` | Nội dung một phiên bản |
| POST | `/versions/{n}/restore` | `sec.watermark.manage` | Khôi phục thành phiên bản mới (`rowVersion`) |
| POST | `/preview` | `sec.watermark.manage` | Bản nháp hoặc chính sách hiện tại, vẽ bằng bộ xử lý thật: `decision`, `pngBase64`, `pdfBase64`, `notes`; `templateKey` = vẽ mẫu đang mở |
| GET | `/effective?module&documentType&format&classification&purpose` | đăng nhập | Watermark của chính người gọi cho một lần xuất ("xem trước khi xuất") |
| GET | `/ui` | đăng nhập | Watermark giao diện của người gọi, hoặc `null`; `Cache-Control: private, no-store` |
| GET / POST | `/assets` | `sec.watermark.manage` | Danh sách / tải logo (multipart `file`, `name`, `kind`) |
| GET | `/assets/{id}/content` | `sec.watermark.manage` | Ảnh logo – trả qua Export Security Pipeline (SECURITY · WATERMARK_LOGO, DOWNLOAD); `no-store`, `nosniff` |
| POST | `/assets/{id}/archive?archived=` | `sec.watermark.manage` | Lưu trữ / dùng lại |

Bổ sung vào hợp đồng dùng chung (`ExportSecurity.cs`, chỉ thêm, không đổi chữ ký cũ): thuộc tính init của `WatermarkDecision` (`Classification`, `Invisible`, `InvisibleMark`, `AuditTracking`, `ExportedBy`, `ExportedAt`); record `WatermarkApplication(File, Applied, Notes)`; phương thức mặc định `IWatermarkService.ApplyDetailed`; `WatermarkStyle.Layer`.

## Bảo mật – Kiểm soát xuất tài liệu – `/api/security/exports` (V091; xem `docs/26-export-security.md`)
| Method | Đường dẫn | Quyền | Ghi chú |
|---|---|---|---|
| GET | `preflight?module=&documentType=&format=&purpose=` | đăng nhập | allowed, classification, requiresMfa, mfaSatisfied, requiresApproval, warning, maxRows, maxFileSize, denyMessage |
| GET | `catalog` | manage hoặc audit | phân hệ và loại (ExportCatalog cộng mã đã gặp), points, formats, purposes, classifications, actions, roles của tenant |
| GET / POST | `classifications` | `sec.export.manage` | |
| PUT / DELETE | `classifications/{id}` (DELETE `?rowVersion=`) | `sec.export.manage` | 409 khi trùng hoặc xung đột phiên bản |
| GET | `classifications/{id}/history` | `sec.export.manage` | |
| GET / POST | `policies` | `sec.export.manage` | |
| PUT / DELETE | `policies/{id}` (DELETE `?rowVersion=`) | `sec.export.manage` | |
| GET | `policies/{id}/history` | `sec.export.manage` | |
| GET | `audit` (from, to, userId, module, documentType, format, classification, result, purpose, search, page, pageSize) | `sec.export.audit` | ngày theo giờ VN |
| GET | `audit/stats` (cùng bộ lọc) | `sec.export.audit` | |
| GET | `audit/export?format=xlsx\|csv` (cùng bộ lọc) | `sec.export.audit` | đi qua pipeline, tối đa 50.000 dòng |
| GET | `approvals?box=mine\|all` | đăng nhập / `sec.export.audit` cho `all` | |
| GET | `/api/files/signed/{token}` | token (ẩn danh) | Liên kết tải có ký; 404 khi token không hợp lệ |

### Phản hồi tệp – Export Security Pipeline (V091 + kiểm kê `docs/27-export-inventory.md`)
- Mọi endpoint trả tệp (18 endpoint, danh sách ở `docs/27-export-inventory.md` §2 – gồm `GET /api/security/watermark/assets/{id}/content`) đi qua pipeline và thêm header: `X-Export-Audit-Id`, `X-Export-Watermarked` (`true|false`), `X-Export-Classification` (khi có), `X-Export-Notes` (mã hoá phần trăm), `Cache-Control: private, no-store`. Không đổi đường dẫn nào.
- Khi chính sách xuất từ chối, trả JSON lỗi thay cho tệp:

| Mã | HTTP | Ghi chú |
|---|---|---|
| `EXPORT_DENIED` | 403 | |
| `EXPORT_MFA_REQUIRED` | 422 | |
| `EXPORT_APPROVAL_REQUIRED` | 422 | details: approvalRequestId, requestNo, status |
| `EXPORT_TOO_MANY_ROWS` | 422 | |
| `EXPORT_TOO_LARGE` | 422 | |
| `STEP_UP_REQUIRED` | 403 | |
