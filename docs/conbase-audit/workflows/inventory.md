# Quy trình: Kho

> Tệp sinh tự động từ `src/Conbase.Application/Processes/ProcessCatalog.cs` – không sửa tay. Sinh lại: `CONBASE_WRITE_WORKFLOWS=1 dotnet test tests/Conbase.Tests --filter "FullyQualifiedName~ProcessCatalogTests"`

Nhập – xuất – chuyển – kiểm kê; giữ chỗ tồn theo đề nghị cấp vật tư.

```mermaid
flowchart LR
  proc_receipt["Nhập kho<br/><i>(Mua sắm)</i>"]
  inv_coq["Hồ sơ CO/CQ<br/><i>chưa hỗ trợ</i>"]
  inv_issue_request["Đề nghị cấp vật tư"]
  inv_transfer["Chuyển kho"]
  inv_issue["Xuất kho"]
  inv_count["Kiểm kê"]
  proc_receipt --> inv_coq
  proc_receipt --> inv_transfer
  proc_receipt --> inv_issue
  inv_transfer --> inv_issue
  inv_issue_request -->|"cấp theo đề nghị"| inv_issue
  inv_issue --> inv_count
  classDef unsupported stroke-dasharray: 5 5,fill:#f4f4f5,color:#71717a
  class inv_coq unsupported
```

## Các bước

| Bước | Mã | Duyệt (loại chứng từ) | Trạng thái | Kiểm soát (mã lỗi) |
|---|---|---|---|---|
| Nhập kho | `proc.receipt` | – | `DRAFT`, `POSTED`, `CANCELLED` | `QTY_EXCEEDS_PO`, `PO_NOT_RECEIVABLE`, `QC_HOLD`, `PERIOD_CLOSED` |
| Hồ sơ CO/CQ *(chưa hỗ trợ)* | `inv.coq` | – | – | – |
| Đề nghị cấp vật tư | `inv.issue-request` | `PURCHASE_REQUEST` | `DRAFT`, `PENDING_APPROVAL`, `APPROVED`, `REJECTED`, `CANCELLED`, `CLOSED` | `STOCK_RESERVED`, `ISSUE_EXCEEDS_REQUEST`, `PR_PARTLY_ISSUED`, `WAREHOUSE_RESERVED` |
| Chuyển kho | `inv.transfer` | – | `DRAFT`, `POSTED`, `CANCELLED` | `INSUFFICIENT_STOCK`, `WAREHOUSE_CLOSED` |
| Xuất kho | `inv.issue` | – | `DRAFT`, `POSTED`, `CANCELLED` | `INSUFFICIENT_STOCK`, `QC_HOLD`, `QC_QUARANTINE`, `STOCK_RESERVED`, `WBS_SETTLED`, `PERIOD_CLOSED` |
| Kiểm kê | `inv.count` | `STOCK_COUNT` | `COUNTING`, `PENDING_APPROVAL`, `COMPLETED`, `ADJUSTED` | `WAREHOUSE_COUNTING` |
