# Quy trình: Hợp đồng

> Tệp sinh tự động từ `src/Conbase.Application/Processes/ProcessCatalog.cs` – không sửa tay. Sinh lại: `CONBASE_WRITE_WORKFLOWS=1 dotnet test tests/Conbase.Tests --filter "FullyQualifiedName~ProcessCatalogTests"`

Ký hợp đồng chủ đầu tư / thầu phụ / nhà cung cấp và quản lý phát sinh.

```mermaid
flowchart LR
  contract_negotiation["Đàm phán hợp đồng<br/><i>chưa hỗ trợ</i>"]
  contract_contract["Hợp đồng"]
  contract_variation["Phát sinh / phụ lục"]
  contract_negotiation --> contract_contract
  contract_contract -->|"phát sinh"| contract_variation
  classDef unsupported stroke-dasharray: 5 5,fill:#f4f4f5,color:#71717a
  class contract_negotiation unsupported
```

## Các bước

| Bước | Mã | Duyệt (loại chứng từ) | Trạng thái | Kiểm soát (mã lỗi) |
|---|---|---|---|---|
| Đàm phán hợp đồng *(chưa hỗ trợ)* | `contract.negotiation` | – | – | – |
| Hợp đồng | `contract.contract` | `CONTRACT` | `DRAFT`, `PENDING_APPROVAL`, `ACTIVE`, `SUSPENDED`, `COMPLETED`, `LIQUIDATED`, `TERMINATED`, `CANCELLED` | `DUPLICATE_CONTRACT_NO`, `TENDER_NOT_WON`, `AWARD_NOT_APPROVED`, `PROJECT_NOT_OPEN`, `BUDGET_EXCEEDED`, `WBS_SETTLED` |
| Phát sinh / phụ lục | `contract.variation` | `VARIATION` | `DRAFT`, `PENDING_APPROVAL`, `APPROVED`, `REJECTED`, `CANCELLED` | `CONTRACT_NOT_ACTIVE`, `VARIATION_BELOW_ACCEPTED`, `VARIATION_PENDING` |
