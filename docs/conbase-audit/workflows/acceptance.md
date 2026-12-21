# Quy trình: Nghiệm thu

> Tệp sinh tự động từ `src/Conbase.Application/Processes/ProcessCatalog.cs` – không sửa tay. Sinh lại: `CONBASE_WRITE_WORKFLOWS=1 dotnet test tests/Conbase.Tests --filter "FullyQualifiedName~ProcessCatalogTests"`

Nghiệm thu khối lượng → hồ sơ thanh toán → hóa đơn bán ra → quyết toán hợp đồng.

```mermaid
flowchart LR
  acp_acceptance["Nghiệm thu khối lượng"]
  acp_claim["Hồ sơ thanh toán"]
  acp_ar_invoice["Hóa đơn bán ra"]
  acp_final_settlement["Quyết toán hợp đồng"]
  acp_acceptance --> acp_claim
  acp_claim -->|"chủ đầu tư"| acp_ar_invoice
  acp_claim --> acp_final_settlement
```

## Các bước

| Bước | Mã | Duyệt (loại chứng từ) | Trạng thái | Kiểm soát (mã lỗi) |
|---|---|---|---|---|
| Nghiệm thu khối lượng | `acp.acceptance` | `ACCEPTANCE` | `DRAFT`, `PENDING_APPROVAL`, `APPROVED`, `REJECTED`, `CANCELLED` | `ACCEPTANCE_EXCEEDS_CONTRACT`, `ACCEPTANCE_EXCEEDS_BOQ`, `ACCEPTANCE_EXCEEDS_SITE_QUANTITY`, `ACCEPTANCE_QUALITY_OPEN_ISSUES`, `CONTRACT_NOT_ACTIVE`, `PROJECT_HAS_OPEN_ITEMS` |
| Hồ sơ thanh toán | `acp.claim` | `PAYMENT_CLAIM` | `DRAFT`, `PENDING_APPROVAL`, `SUBMITTED`, `CERTIFIED`, `REJECTED`, `CANCELLED` | `CLAIM_NOT_POSITIVE`, `ADVANCE_NOT_RECOVERED`, `VARIATION_PENDING`, `CONTRACT_NOT_ACTIVE` |
| Hóa đơn bán ra | `acp.ar-invoice` | – | `DRAFT`, `POSTED`, `CANCELLED`, `REPLACED` | `INVOICE_EXCEEDS_CLAIM`, `DUPLICATE_INVOICE`, `PERIOD_CLOSED` |
| Quyết toán hợp đồng | `acp.final-settlement` | `FINAL_SETTLEMENT` | `DRAFT`, `PENDING_APPROVAL`, `APPROVED` | `PROJECT_HAS_OPEN_ITEMS` |
