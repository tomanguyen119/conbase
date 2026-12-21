# Sơ đồ quy trình nghiệp vụ

> Tệp sinh tự động từ `src/Conbase.Application/Processes/ProcessCatalog.cs` – không sửa tay. Sinh lại: `CONBASE_WRITE_WORKFLOWS=1 dotnet test tests/Conbase.Tests --filter "FullyQualifiedName~ProcessCatalogTests"`

Chuỗi giá trị (cấp 1 của Trung tâm quy trình, `/process-center`):

```mermaid
flowchart LR
  sales["CRM / Đấu thầu"]
  contract["Hợp đồng"]
  budget["Dự toán / Ngân sách"]
  procurement["Mua sắm"]
  inventory["Kho"]
  construction["Thi công / Chất lượng"]
  acceptance["Nghiệm thu"]
  cash["Thanh toán / Công nợ"]
  accounting["Kế toán"]
  sales --> contract
  contract --> budget
  budget --> procurement
  procurement --> inventory
  inventory --> construction
  construction --> acceptance
  acceptance --> cash
  cash --> accounting
```

| Phân hệ | Bước | Chưa hỗ trợ | Tệp |
|---|---|---|---|
| CRM / Đấu thầu | 3 | 1 | [sales.md](sales.md) |
| Hợp đồng | 3 | 1 | [contract.md](contract.md) |
| Dự toán / Ngân sách | 3 | 1 | [budget.md](budget.md) |
| Mua sắm | 9 | 0 | [procurement.md](procurement.md) |
| Kho | 6 | 1 | [inventory.md](inventory.md) |
| Thi công / Chất lượng | 5 | 1 | [construction.md](construction.md) |
| Nghiệm thu | 4 | 0 | [acceptance.md](acceptance.md) |
| Thanh toán / Công nợ | 6 | 0 | [cash.md](cash.md) |
| Kế toán | 3 | 1 | [accounting.md](accounting.md) |

Phân hệ chỉ có liên kết (không có sơ đồ cấp 2): Báo cáo (`/reports`), BIM / Digital Twin (`/projects`), Carbon / ESG (`/sustainability`), AI (`/ai/os`).
