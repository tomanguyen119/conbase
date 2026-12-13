# 01 – Kiến trúc tổng thể

## 1. Kiến trúc sản phẩm

```mermaid
flowchart LR
  subgraph Clients
    W[Web React<br/>desktop/tablet/mobile]
    P[Cổng NCC / Thầu phụ<br/>(cùng web, UserType)]
    X[Hệ thống ngoài<br/>HrOnline, Ngân hàng, Email]
  end
  W & P -->|HTTPS JSON + JWT| API
  X <-->|API client / webhook / Outbox| API
  subgraph API[ASP.NET Core 8 – Conbase.Api]
    MW[Middleware: lỗi chuẩn, rate-limit, tenant/company context, security stamp]
    C[Controllers mỏng]
    S[Application services: nghiệp vụ, quyền, phạm vi dữ liệu, audit, workflow]
    R[Infrastructure: Dapper repositories, SQL tham số hóa]
    J[Background jobs: Outbox e-mail, SLA phê duyệt]
  end
  MW --> C --> S --> R --> DB[(SQL Server<br/>20 schema · 162 bảng)]
  J --> DB
  S --> FS[(File storage<br/>tài liệu có phiên bản)]
```

### Phân lớp mã nguồn (Clean Architecture)

| Dự án | Trách nhiệm | Phụ thuộc |
|---|---|---|
| `Conbase.Shared` | Lỗi chuẩn (`AppException` → mã HTTP), `ApiResponse`, `ListQuery` (sort whitelist, giới hạn trang) | – |
| `Conbase.Domain` | Danh mục quyền, hằng số trạng thái & luật chuyển trạng thái | Shared |
| `Conbase.Application` | Dịch vụ nghiệp vụ, kiểm tra quyền + phạm vi, giao dịch, audit; interface repository | Domain |
| `Conbase.Infrastructure` | Dapper repositories, JWT/PBKDF2, file storage, numbering, migrations, seed, jobs | Application |
| `Conbase.Api` | HTTP: controllers, middleware, Swagger, rate-limit, phục vụ SPA | Infrastructure |
| `web/` | React SPA (design-system, layouts, pages, modules, services, stores…) | API qua HTTP |

**Quy tắc:** controller không chứa nghiệp vụ; mọi kiểm tra quyền nằm ở service (gọi từ đâu cũng bị kiểm tra); repository không tự quyết định quyền nhưng nhận `ProjectScope` để lọc dữ liệu ở SQL.

## 2. Nguyên tắc dữ liệu một nguồn (single source of truth)

Mỗi nghiệp vụ được ghi **một lần** ở bảng sở hữu; phân hệ khác **tham chiếu** chứ không sao chép.

| Dữ liệu | Bảng sở hữu duy nhất | Ai dùng lại |
|---|---|---|
| Pháp nhân đối tác (CĐT, KH, NCC, thầu phụ, đối thủ) | `core.Partner` (cờ vai trò) – chặn trùng MST | CRM, đấu thầu, mua hàng, hợp đồng, tài chính |
| Vật tư | `mat.Material` (`NormalizedKey` unique) + `mat.MaterialCode` (mã UNSPSC/MasterFormat/OmniClass – mã nội bộ không được gắn nhãn quốc tế, cờ `IsVerified`) | BOQ, mua hàng, kho |
| Báo giá NCC & thầu phụ | Một engine RFQ niêm phong `pur.Rfq/Quotation` | Supplier portal, subcontractor |
| Khối lượng nghiệm thu | `acp.AcceptanceLine` → cộng dồn vào `ctr.ContractLine.AcceptedQuantity` (CHECK ≤ KL hợp đồng + phát sinh) | Thanh toán, công nợ |
| Một nghiệm thu chỉ thanh toán một lần | `acp.PaymentClaimAcceptance` unique `AcceptanceId` | Hồ sơ thanh toán |
| Công nợ phải trả | `fin.Payable` unique theo chứng từ nguồn; CHECK `PaidAmount + ScheduledAmount ≤ Amount` | Kế hoạch thanh toán tuần |
| Sổ chi phí dự án | `fin.ProjectLedger` – 3 giai đoạn COMMITTED / INCURRED / SETTLED, unique (nguồn, dòng, giai đoạn, bút toán đảo) | Dashboard, báo cáo |
| Tồn kho | `inv.StockLedger` (append-only) → `inv.StockBalance` | Kho, giá vốn |
| Nhân sự / lương | **HrOnline** (chỉ lưu `HrOnlineEmployeeRef`, import chi phí nhân công vào `fin.LaborCostImport`) | – |

Các ràng buộc trên nằm **trong CSDL** (unique/CHECK/FK) nên dù có lỗi ứng dụng cũng không thể ghi trùng.

## 3. Mô hình dữ liệu

Mọi bảng sinh từ `database/model/conbase.model.mjs` → `generate.mjs` tạo migration `V001–V003` + tài liệu 03/04 (không lệch giữa tài liệu và CSDL).

| Loại bảng | Cột chuẩn |
|---|---|
| `biz` (chứng từ) | `Id, TenantId, CompanyId, CreatedAt/By, UpdatedAt/By, IsDeleted, RowVersion`, `Status` khi có vòng đời |
| `ten` (danh mục cấp tenant) | như `biz`, không có `CompanyId` |
| `line` (dòng chi tiết) | khóa cha, không xóa mềm riêng |
| `log` (append-only) | `TenantId, CreatedAt` – không sửa/xóa (audit, sổ kho, sổ chi phí, lịch sử phê duyệt) |
| `sys` | dữ liệu hệ thống dùng chung (tiền tệ, quốc gia, đơn vị, quyền) |

- Unique có lọc `WHERE IsDeleted = 0`; mọi cột FK đều có chỉ mục; enum bằng CHECK.
- Khóa lạc quan bằng `RowVersion` (API trả `CONCURRENCY_CONFLICT` 409).
- Khóa sổ theo kỳ: `core.FiscalPeriod` – `EnsurePeriodOpenAsync` chặn ghi vào kỳ đã khóa.
- Không xóa dữ liệu đã phát sinh giao dịch: xóa mềm có điều kiện (ví dụ dự án đã kích hoạt/có chứng từ → chỉ được Hủy/Đóng).
- Đánh số chứng từ không nhảy số: `core.NumberSequence` + `MERGE … WITH (UPDLOCK, HOLDLOCK)` trong cùng giao dịch, dạng `PREFIX-YYYY-00001`.

## 4. Đa tenant / đa công ty

- `TenantId` lấy từ JWT, **không bao giờ** từ tham số client.
- Công ty làm việc: header `X-Company-Id`, được kiểm tra với `core.UserCompany` ở middleware (sai → 403).
- Mọi truy vấn nghiệp vụ lọc `TenantId` (+ `CompanyId` cho bảng `biz`).

## 5. Luồng xuyên phân hệ (đích đến)

```mermaid
flowchart TD
  O[CRM: Cơ hội] --> T[Đấu thầu: gói thầu, giá dự thầu]
  T -->|Trúng thầu| PJ[Dự án]
  PJ --> B[BOQ / Dự toán] --> BG[Ngân sách]
  PJ --> CT[Hợp đồng chính / thầu phụ / NCC]
  BG --> PR[Đề nghị mua hàng] --> RFQ[RFQ niêm phong] --> AW[Chọn NCC] --> PO[Đơn mua hàng]
  PO --> GR[Nhập kho] --> IS[Xuất kho cho công trường]
  CT --> AC[Nghiệm thu khối lượng] --> CL[Hồ sơ thanh toán] --> AP[Công nợ phải trả]
  PO --> AP
  AP --> PP[Kế hoạch thanh toán tuần<br/>(số dư ngân hàng)] --> PV[Lệnh chi → xác nhận ngân hàng/người dùng]
  PO & GR & AC & PV --> LG[Sổ chi phí dự án<br/>COMMITTED/INCURRED/SETTLED]
  LG --> DB[Dashboard / Báo cáo động]
  WF{{Workflow phê duyệt}} -.-> PJ & PR & AW & CT & AC & PP
```

Giai đoạn 1 đã chạy thật phần **Đối tác → Dự án → Workflow kích hoạt → Tài liệu → Dashboard**. Các bước khác có lược đồ CSDL và sẽ được nối theo lộ trình.
