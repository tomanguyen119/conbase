# Quy trình: Mua sắm

> Tệp sinh tự động từ `src/Conbase.Application/Processes/ProcessCatalog.cs` – không sửa tay. Sinh lại: `CONBASE_WRITE_WORKFLOWS=1 dotnet test tests/Conbase.Tests --filter "FullyQualifiedName~ProcessCatalogTests"`

Đề nghị mua → hỏi giá → chọn NCC → đơn hàng → giao hàng → nhập kho → hóa đơn → đề nghị thanh toán → chi tiền.

```mermaid
flowchart LR
  proc_pr["Đề nghị mua"]
  proc_rfq["Hỏi giá (RFQ)"]
  proc_award["Chọn nhà cung cấp"]
  proc_po["Đơn hàng"]
  proc_delivery["Giao hàng"]
  proc_receipt["Nhập kho"]
  proc_invoice["Hóa đơn nhà cung cấp"]
  proc_payment_request["Đề nghị thanh toán NCC"]
  proc_payment["Chi tiền (lệnh chi)"]
  proc_pr --> proc_rfq
  proc_rfq --> proc_award
  proc_award --> proc_po
  proc_pr -->|"mua trực tiếp"| proc_po
  proc_po --> proc_delivery
  proc_delivery --> proc_receipt
  proc_po --> proc_receipt
  proc_receipt --> proc_invoice
  proc_invoice --> proc_payment_request
  proc_payment_request --> proc_payment
```

## Các bước

| Bước | Mã | Duyệt (loại chứng từ) | Trạng thái | Kiểm soát (mã lỗi) |
|---|---|---|---|---|
| Đề nghị mua | `proc.pr` | `PURCHASE_REQUEST` | `DRAFT`, `PENDING_APPROVAL`, `APPROVED`, `REJECTED`, `PARTIALLY_ORDERED`, `ORDERED`, `CANCELLED`, `CLOSED` | `PR_NO_LINES`, `PROJECT_NOT_OPEN`, `PR_NOT_APPROVED` |
| Hỏi giá (RFQ) | `proc.rfq` | – | `DRAFT`, `OPEN`, `CLOSED`, `OPENED`, `AWARDED`, `CANCELLED` | `RFQ_SEALED`, `RFQ_DEADLINE_NOT_REACHED`, `RFQ_OPEN_SAME_USER`, `VENDOR_NOT_APPROVED` |
| Chọn nhà cung cấp | `proc.award` | `QUOTE_AWARD` | `PROPOSED`, `PENDING_APPROVAL`, `APPROVED`, `REJECTED`, `CANCELLED` | `AWARD_NOT_APPROVED`, `QTY_EXCEEDS_AWARD` |
| Đơn hàng | `proc.po` | `PURCHASE_ORDER` | `DRAFT`, `PENDING_APPROVAL`, `APPROVED`, `SENT`, `PARTIALLY_RECEIVED`, `RECEIVED`, `CLOSED`, `CANCELLED` | `VENDOR_NOT_APPROVED`, `QTY_EXCEEDS_REQUEST`, `PO_NO_LINES`, `BUDGET_EXCEEDED`, `WBS_SETTLED` |
| Giao hàng | `proc.delivery` | – | `SCHEDULED`, `IN_TRANSIT`, `DELAYED`, `DELIVERED`, `CANCELLED` | `PO_NOT_DELIVERABLE`, `DELIVERY_HAS_RECEIPT` |
| Nhập kho | `proc.receipt` | – | `DRAFT`, `POSTED`, `CANCELLED` | `QTY_EXCEEDS_PO`, `PO_NOT_RECEIVABLE`, `QC_HOLD`, `PERIOD_CLOSED` |
| Hóa đơn nhà cung cấp | `proc.invoice` | – | `DRAFT`, `POSTED`, `CANCELLED` | `INVOICE_EXCEEDS_PO`, `PO_SETTLED`, `DUPLICATE_INVOICE`, `MATCH_EXCEEDS_ORDER`, `PERIOD_CLOSED` |
| Đề nghị thanh toán NCC | `proc.payment-request` | `SUPPLIER_PAYMENT` | `DRAFT`, `PENDING_APPROVAL`, `APPROVED`, `REJECTED`, `CANCELLED` | `PAYABLE_IN_REQUEST`, `ADVANCE_NOT_RECOVERED`, `SETTLEMENT_BLOCKED`, `PO_SETTLED` |
| Chi tiền (lệnh chi) | `proc.payment` | – | `CREATED`, `SENT_TO_BANK`, `CONFIRMED`, `FAILED`, `CANCELLED` | `INSUFFICIENT_BALANCE`, `DUPLICATE_BANK_REFERENCE`, `ALREADY_CONFIRMED`, `PAYABLE_OVERPAID` |
