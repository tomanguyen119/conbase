# 14. Sao lưu và khôi phục (Backup & Recovery)

Dữ liệu Conbase gồm ba phần. Mất phần nào cũng làm hệ thống không khôi phục được đầy đủ:

| Phần | Nơi lưu | Công cụ |
|---|---|---|
| CSDL | SQL Server `Conbase` | `database/backup/backup-full.sql`, `backup-log.sql` |
| Kho tệp (tài liệu, ảnh, mô hình BIM, tệp xuất) | `Storage:RootPath` | `database/backup/backup-storage.sh` |
| Khóa | kho bí mật: `Jwt:SigningKey`, `Security:SecretKey` cùng các khóa cũ | quy trình của kho bí mật |

Thiếu khóa `Security:SecretKey` thì không giải mã được TOTP, API key AI và bí mật tích hợp có trong bản sao lưu. Giữ khóa **tách khỏi** bản sao lưu nhưng **lâu bằng** thời gian giữ bản sao lưu.

## 1. Mục tiêu khuyến nghị

| Chỉ số | Mục tiêu | Cách đạt |
|---|---|---|
| RPO (mất dữ liệu tối đa) | 15 phút | Recovery model FULL và log backup 15 phút/lần |
| RTO (thời gian khôi phục) | 4 giờ | Script khôi phục đã diễn tập, máy chủ dự phòng |
| Lưu giữ | Bản đầy đủ hằng ngày giữ 35 ngày, hằng tháng giữ 12 tháng | Chính sách của kho lưu trữ |
| Bản ngoài site | 1 bản, bất biến (immutable) / tách quyền | Phòng ransomware |

Hai thay đổi sau là **thay đổi cấu hình production**: chuyển sang recovery model FULL và bật `WITH ENCRYPTION` cho bản sao lưu. Chỉ thực hiện khi đã đánh giá dung lượng log, lịch sao lưu và nơi lưu chứng chỉ, và đã được phê duyệt. Không bật tự động.

## 2. Lịch sao lưu

Ví dụ dùng sqlcmd; tài khoản sao lưu có `db_backupoperator`, **không** dùng tài khoản runtime.

```bash
# Hằng ngày 01:00 – bản đầy đủ + kiểm tra
sqlcmd -S <server> -U <backup-login> -C -b -i database/backup/backup-full.sql \
  -v Compression="COMPRESSION" DbName="Conbase" BackupFile="/backup/sql/Conbase_FULL_$(date -u +%Y%m%d).bak"
# (Express edition: Compression="NO_COMPRESSION"; mọi biến đều bắt buộc)

# Mỗi 15 phút – log (chỉ khi recovery model = FULL)
sqlcmd -S <server> -U <backup-login> -C -b -i database/backup/backup-log.sql \
  -v DbName="Conbase" BackupFile="/backup/sql/Conbase_LOG_$(date -u +%Y%m%d%H%M).trn"

# Ngay sau bản đầy đủ – kho tệp
database/backup/backup-storage.sh /var/lib/conbase/storage /backup/files
```

* Mọi bản sao lưu dùng `CHECKSUM` và được `RESTORE VERIFYONLY` ngay sau khi ghi.
* Sao chép ra nơi lưu ngoài site có mã hóa khi lưu trữ, quyền tách biệt: người vận hành ứng dụng không xóa được.
* Theo dõi: `msdb.dbo.backupset` (script in ra bản ghi mới nhất). Cảnh báo nếu quá 26 giờ không có bản đầy đủ.

## 3. Diễn tập khôi phục (bắt buộc hằng tháng)

`restore-test.sql` thực hiện lần lượt:
1. Khôi phục bản sao lưu vào một **CSDL tạm** có tên khác.
2. Chạy `DBCC CHECKDB`.
3. Báo phiên bản lược đồ và số tenant, người dùng, phiên bản tài liệu.
4. Xóa bản tạm.

Script **không đụng** CSDL nguồn.

```bash
sqlcmd -S <test-server> -U <dba> -C -b -i database/backup/restore-test.sql \
  -v BackupFile="/backup/sql/Conbase_FULL_20261214.bak" TestDb="Conbase_RestoreTest" DataDir="/var/opt/mssql/data" KeepCopy="0"
tar -tzf /backup/files/storage_<stamp>.tar.gz > /dev/null && sha256sum -c /backup/files/storage_<stamp>.tar.gz.sha256
```

Ghi lại kết quả mỗi lần diễn tập: ngày, bản sao lưu đã dùng, thời gian khôi phục, kết quả CHECKDB, số liệu đối chiếu. Đã kiểm chứng trên SQL Server 2022 (Developer) với dữ liệu E2E: sao lưu → VERIFYONLY → khôi phục tạm → CHECKDB → báo cáo → xóa bản tạm.

## 4. Khôi phục thật (sự cố)

> Cần phê duyệt của người có thẩm quyền. **Không tự ý ghi đè CSDL production.** Luôn khôi phục vào tên mới trước, đối chiếu xong mới chuyển đổi.

1. Thông báo sự cố (`15-incident-response.md`), dừng ghi: dừng API hoặc bật trang bảo trì ở reverse proxy.
2. Sao lưu **tail-log** của CSDL hiện tại (nếu còn truy cập được) để không mất giao dịch cuối:
   `BACKUP LOG [Conbase] TO DISK = N'…_TAIL.trn' WITH NORECOVERY, CHECKSUM;`
3. Khôi phục bản đầy đủ gần nhất `WITH NORECOVERY`, rồi từng log theo thứ tự. Log cuối dùng `WITH STOPAT = '<thời điểm UTC trước sự cố>', RECOVERY` để khôi phục theo thời điểm.
4. Giải nén kho tệp tương ứng (bản ngay sau bản đầy đủ) vào `Storage:RootPath`. Tệp mới hơn CSDL là vô hại; tệp thiếu thì kiểm tra theo `doc.DocumentVersion`.
5. Kiểm tra:
   * `DBCC CHECKDB`.
   * `SELECT MAX(Version) FROM dbo.SchemaVersion` phải bằng phiên bản của bản phát hành đang chạy.
   * Đăng nhập thử bằng tài khoản kiểm thử, mở vài tài liệu.
6. Map lại tài khoản runtime nếu khôi phục sang máy chủ khác (login SID khác):
   `ALTER USER [conbase_app] WITH LOGIN = [conbase_app];`
   Sau đó chạy `--migrate` một lần để xác nhận role `conbase_runtime`.
7. Cấu hình **đúng các khóa** của thời điểm sao lưu. Nếu đã xoay khóa sau đó, khai báo khóa cũ trong `Security__PreviousSecretKeys__N` rồi chạy `--rotate-secrets`.
8. Mở lại hệ thống và ghi nhận vào báo cáo sự cố.

### Không có bản sao lưu khóa

* TOTP không giải mã được, nên người dùng đăng nhập bằng mã khôi phục hoặc passkey, hoặc quản trị *Đặt lại 2 lớp*.
* API key AI và bí mật HrOnline phải nhập lại.
* `--rotate-secrets` báo số mục `unreadable` để biết phạm vi ảnh hưởng.

## 5. Phạm vi không bao gồm

* Sao lưu cấp máy ảo/đĩa (snapshot) chỉ là bổ sung, không thay cho bản sao lưu SQL nhất quán giao dịch.
* Mã hóa TDE do DBA quyết định theo đánh giá hiệu năng và quản lý chứng chỉ (`08-roadmap-risks-deployment.md` §3).
