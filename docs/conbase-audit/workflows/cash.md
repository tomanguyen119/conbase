# Quy trình: Thanh toán / Công nợ

> Tệp sinh tự động từ `src/Conbase.Application/Processes/ProcessCatalog.cs` – không sửa tay. Sinh lại: `CONBASE_WRITE_WORKFLOWS=1 dotnet test tests/Conbase.Tests --filter "FullyQualifiedName~ProcessCatalogTests"`

Công nợ phải trả → kế hoạch chi → lệnh chi; công nợ phải thu → phiếu thu.

```mermaid
flowchart LR
  cash_expense["Đề nghị thanh toán chi phí"]
  cash_payable["Công nợ phải trả"]
  cash_plan["Kế hoạch chi tuần"]
  proc_payment["Chi tiền (lệnh chi)<br/><i>(Mua sắm)</i>"]
  cash_receivable["Công nợ phải thu"]
  cash_receipt_voucher["Phiếu thu"]
  cash_expense --> cash_payable
  cash_payable --> cash_plan
  cash_plan --> proc_payment
  cash_receivable --> cash_receipt_voucher
```

## Các bước

| Bước | Mã | Duyệt (loại chứng từ) | Trạng thái | Kiểm soát (mã lỗi) |
|---|---|---|---|---|
| Đề nghị thanh toán chi phí | `cash.expense` | `EXPENSE_REQUEST` | `DRAFT`, `PENDING_APPROVAL`, `APPROVED`, `REJECTED`, `CANCELLED` | `DUPLICATE_INVOICE`, `PROJECT_NOT_OPEN`, `PERIOD_CLOSED` |
| Công nợ phải trả | `cash.payable` | – | `OPEN`, `PARTIALLY_PAID`, `PAID`, `CANCELLED` | `PAYABLE_OVERPAID`, `PAYABLE_IN_USE` |
| Kế hoạch chi tuần | `cash.plan` | `PAYMENT_PLAN` | `DRAFT`, `PENDING_APPROVAL`, `APPROVED`, `REJECTED`, `EXECUTING`, `CLOSED`, `CANCELLED` | `PLAN_NO_LINES`, `PAYABLE_OVER_SCHEDULED`, `INSUFFICIENT_FUNDS` |
| Chi tiền (lệnh chi) | `proc.payment` | – | `CREATED`, `SENT_TO_BANK`, `CONFIRMED`, `FAILED`, `CANCELLED` | `INSUFFICIENT_BALANCE`, `DUPLICATE_BANK_REFERENCE`, `ALREADY_CONFIRMED`, `PAYABLE_OVERPAID` |
| Công nợ phải thu | `cash.receivable` | – | `OPEN`, `PARTIALLY_RECEIVED`, `RECEIVED`, `CANCELLED` | `RECEIVABLE_IN_USE` |
| Phiếu thu | `cash.receipt-voucher` | – | `POSTED`, `CANCELLED` | `RECEIPT_EXCEEDS_OPEN`, `DUPLICATE_BANK_REFERENCE`, `PERIOD_CLOSED` |
