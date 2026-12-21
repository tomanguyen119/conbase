# Quy trình: Dự toán / Ngân sách

> Tệp sinh tự động từ `src/Conbase.Application/Processes/ProcessCatalog.cs` – không sửa tay. Sinh lại: `CONBASE_WRITE_WORKFLOWS=1 dotnet test tests/Conbase.Tests --filter "FullyQualifiedName~ProcessCatalogTests"`

Dự toán theo định mức – bộ giá và ngân sách dự án theo WBS × mã chi phí.

```mermaid
flowchart LR
  budget_investment["Tổng mức đầu tư<br/><i>chưa hỗ trợ</i>"]
  budget_boq["Dự toán / BOQ"]
  budget_budget["Ngân sách dự án"]
  budget_investment --> budget_boq
  budget_boq -->|"lập ngân sách"| budget_budget
  classDef unsupported stroke-dasharray: 5 5,fill:#f4f4f5,color:#71717a
  class budget_investment unsupported
```

## Các bước

| Bước | Mã | Duyệt (loại chứng từ) | Trạng thái | Kiểm soát (mã lỗi) |
|---|---|---|---|---|
| Tổng mức đầu tư *(chưa hỗ trợ)* | `budget.investment` | – | – | – |
| Dự toán / BOQ | `budget.boq` | `ESTIMATE_VERSION` | `DRAFT`, `PENDING_APPROVAL`, `APPROVED`, `LOCKED`, `SUPERSEDED` | `BOQ_LOCKED`, `ESTIMATE_STALE`, `ESTIMATE_VERSION_OUTDATED` |
| Ngân sách dự án | `budget.budget` | `BUDGET` | `DRAFT`, `PENDING_APPROVAL`, `APPROVED`, `REJECTED`, `SUPERSEDED` | `BUDGET_DRAFT_EXISTS`, `BUDGET_EMPTY`, `ESTIMATE_NOT_APPROVED`, `BUDGET_SOURCE_ESTIMATE_SUPERSEDED`, `BUDGET_EXCEEDED` |
