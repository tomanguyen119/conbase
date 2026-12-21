# Chuẩn bị chuyển sang PostgreSQL (BAD-033)

**Quyết định (21/12/2026):** chủ sản phẩm sẽ chuyển CSDL sang PostgreSQL để giảm chi phí bản quyền, **sau khi** nghiệp vụ ổn định và
vận hành thử nghiệm đạt hết. Chưa làm bây giờ. Tài liệu này ghi phạm vi đã đo và quy ước cho mã mới để việc chuyển sau này rẻ hơn.

## 1. Phạm vi đo được (mã tại commit f829bda)

| Hạng mục | Số lượng |
|---|---|
| Migration | 127 tệp, ~18.300 dòng T-SQL; 400 bảng; 26 view `rpt.*`; 2 hàm/thủ tục |
| Tệp C# có câu SQL | 123 |
| `ISNULL(` | 549 |
| `OUTPUT inserted` | 217 |
| Gợi ý khóa `WITH (UPDLOCK / HOLDLOCK / ROWLOCK / READPAST)` | 203 |
| `TOP (` | 112 |
| `CROSS / OUTER APPLY` | 91 |
| `DATEADD / DATEDIFF` | 64 |
| `MERGE` | 23 |
| `sp_getapplock` / `SqlBulkCopy` | 6 / 6 |
| Tham chiếu `rowversion` (kiểm soát ghi đè đồng thời) | 804 |
| Xử lý `SqlException` theo mã lỗi | 14 |

Ước lượng: 3–4 tháng cho 1–2 lập trình viên (viết lại migration 2–3 tuần; câu SQL, khóa, mã lỗi, bộ sinh SQL Report Studio 4–6 tuần;
hạ tầng test / deploy / sao lưu 1–2 tuần; chuyển + đối soát dữ liệu production 1–2 tuần; hồi quy, E2E, hiệu năng 2–3 tuần).

## 2. Rủi ro phải xử lý khi chuyển

- **So sánh chuỗi:** SQL Server đang dùng collation không phân biệt hoa thường; PostgreSQL mặc định phân biệt → tìm kiếm, kiểm tra
  trùng mã (đối tác, vật tư, số chứng từ), sắp xếp tiếng Việt có thể đổi kết quả. Cần chọn citext / collation ICU và test riêng.
- **Khóa và đồng thời:** chống trùng thanh toán, đánh số chứng từ, khóa quyết toán, chống ghi đè (`rowversion`) → `SELECT … FOR UPDATE`,
  `pg_advisory_xact_lock`, cột version hoặc `xmin`. Sai ở đây làm sai số liệu tài chính.
- **Mã lỗi:** trùng khóa 2627/2601 → 23505; deadlock 1205 → 40P01; timeout.
- **Báo cáo:** view `rpt.*` và bộ sinh SQL của Report Studio.
- **Dữ liệu production** (conbase.hronline.vn, SQL 2022): công cụ chuyển, đối soát số dư sổ cái / công nợ / tồn kho trước–sau, giờ dừng,
  phương án quay lại SQL Server. Cần kế hoạch và phê duyệt riêng.
- Lớp tương thích SQL 2014 (`Database__SqlCompatibility = legacy`) bỏ được khi không còn máy SQL 2014.

## 3. Quy ước cho mã MỚI từ nay (không sửa mã cũ chỉ vì mục đích này)

| Thay vì (chỉ SQL Server) | Dùng (chạy cả hai) |
|---|---|
| `ISNULL(a, b)` | `COALESCE(a, b)` |
| `GETDATE()` / `SYSUTCDATETIME()` trong câu lệnh mới | truyền thời điểm từ `IClock` qua tham số |
| `DATEADD` / `DATEDIFF` trong SQL | tính ngày trong C# rồi truyền tham số, khi được |
| Hàm / view / thủ tục mới trong CSDL | logic trong C# (Application), CSDL chỉ lưu dữ liệu |
| `MERGE` | `UPDATE` rồi `INSERT` khi không có dòng (trong cùng giao dịch, có khóa) |
| Kiểm tra trùng bằng mã lỗi SQL rải rác | qua một chỗ xử lý chung (để đổi mã lỗi một lần) |

Vẫn được dùng khi cần (đã có tương đương rõ ràng, sẽ đổi hàng loạt): `OUTPUT inserted` (→ `RETURNING`), `TOP` (→ `LIMIT`),
gợi ý khóa (→ `FOR UPDATE`), `APPLY` (→ `LATERAL`), `rowversion`.
Mọi migration mới vẫn phải tương thích SQL 2014 và có file rollback như hiện nay.

## 4. Điều kiện để bắt đầu

1. Nghiệp vụ ổn định, vận hành thử nghiệm đạt hết, không còn đợt sửa lớn đang chạy.
2. Kế hoạch chuyển (gồm chuyển dữ liệu, đối soát, giờ dừng, rollback) được chủ sản phẩm duyệt và ghi vào Decision Log.
3. So sánh chi phí: bản quyền SQL Server Standard hiện tại vs. công chuyển + vận hành PostgreSQL (sao lưu, giám sát, nhân sự).
   SQL Server Express (miễn phí, giới hạn 10 GB/CSDL) là lựa chọn tạm cho máy nhỏ / demo.
