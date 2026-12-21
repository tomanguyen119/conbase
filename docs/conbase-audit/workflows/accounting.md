# Quy trình: Kế toán

> Tệp sinh tự động từ `src/Conbase.Application/Processes/ProcessCatalog.cs` – không sửa tay. Sinh lại: `CONBASE_WRITE_WORKFLOWS=1 dotnet test tests/Conbase.Tests --filter "FullyQualifiedName~ProcessCatalogTests"`

Sổ nhật ký chung, sổ cái, tờ khai thuế.

```mermaid
flowchart LR
  acc_journal["Bút toán sổ nhật ký chung"]
  acc_tax_return["Tờ khai thuế"]
  acc_consolidation["Hợp nhất tập đoàn<br/><i>chưa hỗ trợ</i>"]
  acc_journal --> acc_tax_return
  acc_journal --> acc_consolidation
  classDef unsupported stroke-dasharray: 5 5,fill:#f4f4f5,color:#71717a
  class acc_consolidation unsupported
```

## Các bước

| Bước | Mã | Duyệt (loại chứng từ) | Trạng thái | Kiểm soát (mã lỗi) |
|---|---|---|---|---|
| Bút toán sổ nhật ký chung | `acc.journal` | – | `AUTO`, `MANUAL`, `REVERSAL`, `OPENING`, `CLOSING` | `PERIOD_CLOSED`, `GL_NOT_SET_UP`, `GL_DISABLED` |
| Tờ khai thuế | `acc.tax-return` | – | `DRAFT`, `FINAL`, `CANCELLED` | `TAX_RETURN_EXISTS`, `TAX_PERIOD_OPEN` |
| Hợp nhất tập đoàn *(chưa hỗ trợ)* | `acc.consolidation` | – | – | – |
