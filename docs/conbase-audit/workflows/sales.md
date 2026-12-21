# Quy trình: CRM / Đấu thầu

> Tệp sinh tự động từ `src/Conbase.Application/Processes/ProcessCatalog.cs` – không sửa tay. Sinh lại: `CONBASE_WRITE_WORKFLOWS=1 dotnet test tests/Conbase.Tests --filter "FullyQualifiedName~ProcessCatalogTests"`

Từ cơ hội kinh doanh đến gói thầu và kết quả thầu.

```mermaid
flowchart LR
  sales_opportunity["Cơ hội kinh doanh"]
  sales_bid_plan["Kế hoạch đấu thầu / HSMT<br/><i>chưa hỗ trợ</i>"]
  sales_tender["Gói thầu & giá dự thầu"]
  sales_opportunity -->|"dự thầu"| sales_tender
  sales_opportunity --> sales_bid_plan
  sales_bid_plan --> sales_tender
  classDef unsupported stroke-dasharray: 5 5,fill:#f4f4f5,color:#71717a
  class sales_bid_plan unsupported
```

## Các bước

| Bước | Mã | Duyệt (loại chứng từ) | Trạng thái | Kiểm soát (mã lỗi) |
|---|---|---|---|---|
| Cơ hội kinh doanh | `sales.opportunity` | – | `LEAD`, `QUALIFIED`, `PROPOSAL`, `TENDERING`, `NEGOTIATION`, `WON`, `LOST`, `CANCELLED` | `OPPORTUNITY_TENDER_ACTIVE`, `OPPORTUNITY_CLOSED` |
| Kế hoạch đấu thầu / HSMT *(chưa hỗ trợ)* | `sales.bid-plan` | – | – | – |
| Gói thầu & giá dự thầu | `sales.tender` | `TENDER_PRICE` | `PREPARING`, `PRICE_APPROVAL`, `SUBMITTED`, `OPENED`, `WON`, `LOST`, `CANCELLED` | `PRICE_NOT_APPROVED`, `TENDER_CLOSED`, `TENDER_NOT_WON` |
