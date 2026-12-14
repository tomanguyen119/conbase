# 15. Ứng phó sự cố bảo mật (Incident Response)

Tài liệu vận hành cho doanh nghiệp (tenant) dùng CONBASE và cho đội vận hành hệ thống. Mô tả cách phát hiện, phân loại, ngăn chặn, khắc phục và rút kinh nghiệm từ sự cố bảo mật. Chức năng tương ứng ở màn hình **Quản trị → Giám sát bảo mật** (`/admin/security-monitor`). Chi tiết kỹ thuật xem `12-security.md` §8.

> Nguyên tắc chung
> * Hệ thống **chỉ cảnh báo**, không tự khóa tài khoản, thu hồi phiên hay chặn IP. Mọi biện pháp ngăn chặn do người có thẩm quyền thực hiện, có lý do, được ghi nhật ký.
> * IP và trình duyệt (User-Agent) chỉ là **dấu hiệu**, không phải bằng chứng danh tính. Luôn xác minh với người dùng qua kênh khác (điện thoại, gặp trực tiếp).
> * Không ghi mật khẩu, mã OTP, token, khóa bí mật, chuỗi kết nối hay dữ liệu cá nhân không cần thiết vào ghi chú sự cố, email hay kênh chat.
> * Không thay đổi cấu hình production, xóa dữ liệu, thu hồi **toàn bộ** phiên hay đổi mật khẩu tài khoản quản trị khi chưa có kế hoạch và phê duyệt (trừ trường hợp khẩn cấp ở §5.3, phải ghi lại ngay sau đó).

## 1. Vai trò

| Vai trò | Quyền trong hệ thống | Trách nhiệm |
|---|---|---|
| Người xem giám sát (ví dụ Giám đốc) | `sec.monitor.view` | Xem bảng giám sát, cảnh báo, sự kiện, sự cố. Không thay đổi được gì |
| Người ứng phó (quản trị doanh nghiệp, an ninh thông tin) | `sec.incident.manage` | Tiếp nhận/đóng cảnh báo, mở và điều phối sự cố, ghi dòng thời gian, thực hiện biện pháp ngăn chặn. Nhận thông báo cảnh báo từ mức Trung bình |
| Người phụ trách sự cố (Incident owner) | `sec.incident.manage` | Một người chịu trách nhiệm cho đến khi đóng sự cố |
| Quản trị người dùng | `core.user.manage` | Bắt buộc thêm quyền này (và xác nhận lại mật khẩu, step-up) để **khóa tài khoản** từ màn hình sự cố |
| Đội vận hành hệ thống (nhà cung cấp/IT) | Quyền máy chủ, không có quyền nghiệp vụ của khách hàng | Chặn IP ở tường lửa/reverse proxy, xoay khóa (`12-security.md` §7.3), khôi phục sao lưu (`14-backup-recovery.md`). Không tự ý truy cập dữ liệu nghiệp vụ của khách hàng |
| Ban lãnh đạo / pháp chế | – | Quyết định thông báo ra bên ngoài, báo cáo cơ quan có thẩm quyền (§6) |

Mỗi doanh nghiệp nên có **ít nhất hai** người có `sec.incident.manage`, đều đã bật xác thực hai lớp.

## 2. Mức độ và thời hạn phản hồi (khuyến nghị)

| Mức | Ví dụ | Phản hồi đầu tiên | Ngăn chặn |
|---|---|---|---|
| Nghiêm trọng (CRITICAL) | Tài khoản quản trị bị chiếm; dữ liệu khách hàng bị lấy ra ngoài; mã độc trên máy chủ | 15 phút | 1 giờ |
| Cao (HIGH) | Dò mật khẩu hàng loạt; đăng nhập thành công sau nhiều lần sai từ IP khác; tái sử dụng refresh token | 1 giờ | 4 giờ |
| Trung bình (MEDIUM) | Đăng nhập từ thiết bị + mạng lạ; xuất dữ liệu bất thường; cấp quyền nhạy cảm | 1 ngày làm việc | Theo đánh giá |
| Thấp (LOW) | Sự kiện đơn lẻ cần theo dõi | Trong tuần | – |

Cảnh báo **mức Cao trở lên** gửi thêm email (chỉ gồm tiêu đề và đường dẫn, không có chi tiết) cho người ứng phó. Mức Trung bình trở lên gửi thông báo trong ứng dụng.

## 3. Phát hiện – các quy tắc có sẵn

Quy tắc chạy ngay khi có sự kiện, chỉ trong phạm vi doanh nghiệp của sự kiện. Cảnh báo trùng (cùng loại, cùng đối tượng, đang mở) không tạo mới mà tăng **số lần ghi nhận** và thời điểm gần nhất, nên không gây "bão" thông báo. Ngưỡng cấu hình ở `Security:Detection:*` (`12-security.md` §8.4).

| Quy tắc | Điều kiện (mặc định) | Mức | Gợi ý xử lý |
|---|---|---|---|
| `PASSWORD_SPRAY` | ≥ 5 tài khoản khác nhau đăng nhập sai từ một IP trong 15 phút | Cao | Playbook A |
| `IP_BRUTE_FORCE` | ≥ 20 lần sai từ một IP trong 15 phút | Trung bình | Playbook A |
| `SUCCESS_AFTER_FAILURES` | Đăng nhập thành công sau ≥ 3 lần sai trong 30 phút (Cao nếu các lần sai đến từ IP khác) | Trung bình/Cao | Playbook B |
| `UNUSUAL_SIGN_IN` | Thiết bị mới **và** mạng (/24 IPv4, /48 IPv6) chưa dùng trong 90 ngày | Trung bình | Xác minh với người dùng; nếu không phải họ → Playbook B |
| `MASS_EXPORT` | ≥ 20 lượt xuất dữ liệu của một người trong 1 giờ | Trung bình | Playbook C |
| `PRIVILEGE_CHANGE` | Gán vai trò / sửa vai trò có quyền nhạy cảm (quản trị, tài chính, bảo mật); khóa/mở khóa/đặt lại mật khẩu bởi quản trị | Trung bình | Playbook D |
| `NEW_DEVICE` (có từ Phase 2) | Đăng nhập trên thiết bị mới | Thấp, gửi cho chính người dùng | Người dùng tự kiểm tra ở Bảo mật tài khoản |
| `TOKEN_REUSE` (có từ Phase 1, sự kiện `REFRESH_TOKEN_REUSE`) | Refresh token đã dùng bị gửi lại → cả chuỗi phiên bị thu hồi | Cao | Playbook B |

Nguồn dữ liệu: `sec.SecurityEvent` (đăng nhập, MFA, phiên, xuất dữ liệu, thay đổi quyền), `core.LoginLog`, `core.AuditLog`. Cả ba **chỉ thêm được, không sửa/xóa được** bằng tài khoản ứng dụng (DENY).

## 4. Quy trình

```
Phát hiện → Phân loại (triage) → Ngăn chặn → Loại bỏ & khôi phục → Đóng (nguyên nhân gốc + bài học)
  cảnh báo     tiếp nhận/mở sự cố   CONTAINED      RESOLVED              CLOSED
```

1. **Tiếp nhận cảnh báo** (tab Cảnh báo → mở → *Tiếp nhận*). Ghi chú ai đang xem để tránh làm trùng.
2. **Phân loại**: xem tab Sự kiện (lọc theo IP, tài khoản, loại), đối chiếu với người dùng.
   * Báo động giả (ví dụ người dùng quên mật khẩu): *Đóng cảnh báo* với kết luận bắt buộc.
   * Có dấu hiệu thật: *Tạo sự cố* từ cảnh báo (cảnh báo được gắn vào sự cố). Chọn mức độ, phân loại, người phụ trách.
3. **Ngăn chặn** (§5) → chuyển *Đã ngăn chặn* (bắt buộc ghi biện pháp đã làm).
4. **Loại bỏ & khôi phục**: đổi mật khẩu (người dùng tự đổi sau khi xác minh), thiết lập lại MFA, gỡ quyền thừa, khôi phục dữ liệu nếu cần (`14-backup-recovery.md`) → *Đã xử lý xong* (bắt buộc ghi kết quả). Các cảnh báo gắn với sự cố tự đóng theo.
5. **Đóng**: bắt buộc **nguyên nhân gốc** và **bài học / biện pháp phòng ngừa** (CSDL cũng kiểm tra). Sự cố đã đóng không sửa được; có thể *Mở lại* (bắt buộc lý do) nếu phát hiện thêm.

Mọi bước, ghi chú, gắn cảnh báo, biện pháp ngăn chặn được ghi vào **dòng thời gian** của sự cố (`sec.SecurityIncidentLog`, không sửa/xóa được) và vào nhật ký hệ thống.

## 5. Ngăn chặn

### 5.1 Biện pháp trong ứng dụng (màn hình sự cố → *Thực hiện biện pháp…*, chỉ khi sự cố đang Mở hoặc Đã ngăn chặn)

| Biện pháp | Tác dụng | Điều kiện |
|---|---|---|
| Thu hồi phiên (`REVOKE_SESSIONS`) | Đăng xuất mọi thiết bị của **một** tài khoản (≤ 15 s) | Có lý do |
| Đặt lại xác thực hai lớp (`RESET_MFA`) | Xóa TOTP/passkey/mã khôi phục của tài khoản, thu hồi mọi phiên, buộc thiết lập lại | Có lý do, xác nhận lại mật khẩu (step-up) |
| Khóa tài khoản (`LOCK_ACCOUNT`) | Chặn đăng nhập và thu hồi phiên | Có lý do, quyền `core.user.manage`, xác nhận lại mật khẩu (step-up); không tự khóa chính mình |

Không có nút "thu hồi toàn bộ phiên của doanh nghiệp" – việc đó cần kế hoạch và phê duyệt (§5.3).

### 5.2 Biện pháp ngoài ứng dụng (đội vận hành)

* Chặn IP/dải IP ở tường lửa hoặc reverse proxy; bật danh sách IP cho phép của tenant nếu phù hợp (`Chính sách bảo mật`).
* Nghi lộ khóa: xoay `Jwt:SigningKey` / `Security:SecretKey` theo `12-security.md` §7.3 (xoay JWT làm mọi người đăng nhập lại – cần phê duyệt).
* Nghi máy chủ bị xâm nhập: cô lập máy, **giữ nguyên** đĩa và log để điều tra, khôi phục trên máy sạch từ bản sao lưu đã kiểm.

### 5.3 Khẩn cấp

Khi thiệt hại đang diễn ra (ví dụ dữ liệu đang bị lấy ra), người phụ trách được thực hiện biện pháp gây gián đoạn trước rồi báo lãnh đạo ngay, ghi đầy đủ vào dòng thời gian trong vòng 1 giờ: ai quyết định, lúc nào, vì sao, phạm vi ảnh hưởng.

## 6. Thông báo và báo cáo

* Nội bộ: người ứng phó → lãnh đạo doanh nghiệp theo mức độ (§2). Kênh liên lạc dự phòng ngoài hệ thống (điện thoại) phòng khi tài khoản email bị chiếm.
* Người dùng bị ảnh hưởng: thông báo qua kênh đã xác minh; không gửi mật khẩu tạm qua email cùng lúc với tên đăng nhập.
* **Dữ liệu cá nhân** (Nghị định 13/2023/NĐ-CP): khi có vi phạm bảo vệ dữ liệu cá nhân, bên kiểm soát dữ liệu thông báo cho cơ quan chuyên trách (A05 – Bộ Công an) **chậm nhất 72 giờ** kể từ khi phát hiện, theo mẫu quy định; quá hạn phải nêu lý do. Doanh nghiệp (tenant) là bên kiểm soát dữ liệu của mình; nhà cung cấp CONBASE hỗ trợ cung cấp thông tin kỹ thuật. Pháp chế xác nhận nghĩa vụ cụ thể (bao gồm các văn bản thay thế/sửa đổi nếu có).
* Hợp đồng với khách hàng/đối tác có thể yêu cầu thông báo riêng – kiểm tra điều khoản.

## 7. Chứng cứ

* Không xóa, không sửa sự kiện, nhật ký, cảnh báo. CSDL đã chặn sửa/xóa ở tài khoản ứng dụng.
* Xuất dữ liệu sự kiện liên quan (tab Sự kiện, lọc theo khoảng thời gian/IP/tài khoản) và lưu ở nơi có kiểm soát truy cập; ghi vào dòng thời gian ai xuất, khi nào.
* Ghi lại giờ theo UTC (hệ thống lưu UTC; biểu đồ tổng quan chia ngày theo UTC).
* Cần điều tra sâu: sao lưu CSDL ngay (`14-backup-recovery.md`), giữ log reverse proxy và máy chủ.

## 8. Playbook

### A. Dò mật khẩu / tấn công dồn dập (`PASSWORD_SPRAY`, `IP_BRUTE_FORCE`)
1. Tab Tổng quan → *IP đăng nhập sai nhiều nhất* → bấm IP để xem sự kiện. Có lần **thành công** từ IP đó không?
2. Không có thành công: chặn IP ở tường lửa (đội vận hành), đóng cảnh báo với kết luận. Cơ chế giới hạn tốc độ và khóa tạm thời theo tài khoản (có thời hạn, không khóa vĩnh viễn) đã giảm thiểu.
3. Có thành công: mở sự cố, chuyển sang Playbook B cho từng tài khoản.
4. Phòng ngừa: bật MFA bắt buộc (`Chính sách bảo mật`), danh sách IP cho phép nếu người dùng làm việc từ mạng cố định.

### B. Nghi tài khoản bị chiếm (`SUCCESS_AFTER_FAILURES`, `UNUSUAL_SIGN_IN` không được xác nhận, `TOKEN_REUSE`)
1. Mở sự cố (Cao; Nghiêm trọng nếu là quản trị/tài chính).
2. Thu hồi phiên; nếu nghi lộ cả yếu tố thứ hai → đặt lại MFA; nếu không liên lạc được chủ tài khoản → khóa tài khoản.
3. Xác minh danh tính người dùng qua kênh khác, cho họ đặt mật khẩu mới và thiết lập lại MFA.
4. Rà soát việc tài khoản đã làm trong khoảng nghi ngờ: tab Sự kiện (lọc tài khoản) và nhật ký hệ thống (Quản trị → Nhật ký hệ thống) – phê duyệt, thanh toán, xuất dữ liệu, thay đổi quyền.
5. Có dữ liệu cá nhân bị truy cập → §6.

### C. Xuất dữ liệu bất thường (`MASS_EXPORT`)
1. Xem tài nguyên đã xuất (cột chi tiết của sự kiện `DATA_EXPORT`: báo cáo, tệp, số dòng).
2. Hỏi người dùng và quản lý trực tiếp về mục đích.
3. Không giải thích được: thu hồi phiên, tạm gỡ vai trò; bật "Xuất dữ liệu cần xác nhận lại" trong chính sách bảo mật; đánh giá dữ liệu cá nhân bị ảnh hưởng (§6).

### D. Lạm dụng / thay đổi quyền (`PRIVILEGE_CHANGE`)
1. Xác nhận thay đổi có phiếu yêu cầu/phê duyệt.
2. Không có: gỡ quyền vừa cấp, mở sự cố, rà soát người đã cấp (tài khoản người cấp có bị chiếm không? → Playbook B).
3. Rà soát định kỳ (hằng quý) danh sách người có quyền quản trị, tài chính, bảo mật.

### E. Mất thiết bị
1. Người dùng tự đăng xuất thiết bị ở **Bảo mật tài khoản → Phiên & thiết bị**, hoặc người ứng phó thu hồi phiên.
2. Thiết bị có passkey hoặc ứng dụng xác thực → đặt lại MFA, người dùng thiết lập lại trên thiết bị mới (mã khôi phục nếu còn).

### F. Nghi lộ khóa/bí mật hoặc máy chủ bị xâm nhập
1. Sự cố Nghiêm trọng; báo lãnh đạo ngay.
2. Đội vận hành: cô lập, giữ chứng cứ, xoay khóa (`12-security.md` §7.3), đổi mật khẩu tài khoản CSDL runtime/migration, nhập lại API key nhà cung cấp AI.
3. Khôi phục từ bản sao lưu sạch nếu cần (`14-backup-recovery.md`), thu hồi toàn bộ phiên **theo kế hoạch đã phê duyệt**.

## 9. Sau sự cố

* Trong 5 ngày làm việc sau khi xử lý xong: họp rà soát không đổ lỗi (blameless) – diễn biến theo dòng thời gian, điều gì phát hiện được sớm hơn, điều gì chậm.
* Ghi **nguyên nhân gốc** và **bài học/biện pháp phòng ngừa** vào sự cố trước khi đóng; biện pháp có người chịu trách nhiệm và thời hạn.
* Điều chỉnh ngưỡng phát hiện nếu nhiều báo động giả hoặc bỏ sót (`Security:Detection:*`), cập nhật playbook này.
* Diễn tập ít nhất 6 tháng/lần (ví dụ chạy `web/e2e/security-monitor.e2e.cjs` trên môi trường thử nghiệm để luyện quy trình).
