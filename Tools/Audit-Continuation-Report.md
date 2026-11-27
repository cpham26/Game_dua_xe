# Tiếp tục sửa lỗi, tối ưu và gộp HUD Đảo Aurora

Ngày cập nhật: 27/11/2026. Unity 6000.6.5f1.

## Phạm vi

Tiếp tục phiên kiểm tra game trước đó, rà lại các bản sửa bằng tác nhân độc lập, hoàn tất dọn ảnh map cũ và gộp hai thanh thông tin phía trên theo yêu cầu bổ sung. Các phép thử Unity chạy trên bản sao riêng, không mở/ghi lại scene nguồn hoặc dọn cache của Unity đang làm việc.

## Thay đổi game

- **HUD theo chế độ:** ba chế độ đua dùng một cụm Liquid Glass cho chế độ, đếm ngược/thời gian, thứ hạng và tiến độ. Khi bật la bàn, địa điểm/hướng/thời tiết nằm trong một dòng gọn cùng cụm. Tắt la bàn vẫn giữ telemetry cuộc đua. Chế độ khám phá dùng cụm địa điểm/la bàn/thời tiết; sảnh và bảng kết quả giữ luồng riêng. Hình học chung dành chỗ cho FPS, thông báo camera và cảnh báo hồi xe, đồng thời chặn kéo camera khi con trỏ ở trên HUD.
- **Hồi xe:** giữ bảy điểm tìm kiếm ban đầu, thử thêm 14 điểm hợp lệ cách 44–110 m khi cần. Nếu mọi điểm đều kín, báo `RecoveryBlocked`, phanh xe và tự thử lại tối đa mỗi giây. Nhánh xe đang rơi cũng xóa ngay ga, lái, Nitro và VFX cũ trước khi trả về.
- **Camera sảnh:** dùng bộ đệm truy vấn vật lý tái sử dụng. Khi có 512 hoặc nhiều hơn va chạm, fallback vẫn giữ đủ kết quả và cấp dư chỗ để truy vấn ổn định không tiếp tục cấp phát mỗi lần.
- **Đồ họa:** mặc định mobile dùng Medium với bóng mức 1, khoảng cách 100 m, draw scale 0,85 và terrain detail 1. Reset và lần chạy đầu dùng cùng cấu hình. Preference của preset đặt tên còn thiếu trường được điền từ preset đã lưu; trường người chơi đã lưu riêng luôn được ưu tiên. Desktop giữ mặc định Very High.
- **Tài nguyên:** giải phóng material/texture Liquid Glass khi reset/thoát; quản lý material đèn xi nhan NPC theo chủ sở hữu và thế hệ, dọn khi chủ cuối cùng kết thúc và gắn lại cho chủ còn sống sau reset.
- **Môi trường:** đồng hồ ngày/đêm vẫn tiến mỗi frame; phần áp lại môi trường được giới hạn khoảng 10 lần/giây.

## Dọn ảnh và bằng chứng hiện tại

- Đã xóa 12 ảnh map cũ trong `Art/AuroraIsland/Map-Preview` và sáu ảnh sân bay tích hợp cũ trong `Art/AuroraIsland/Airport/Island-Preview`: tổng **18 ảnh, 15.276.037 byte**.
- Sáu ảnh `Town`, `Pass`, `Circuit`, `Harbour`, `Overview`, `Airport` trong `Assets/09_HinhAnh/Resources/AuroraMap` đều trùng SHA-256 với output dựng mới, kích thước 1400×900. `.meta` và GUID của chúng giữ nguyên.
- Scene nguồn có SHA-256 `04864905CA6269AFC96364D5ADBBB9BA1A80E5185D7E7BA07302D03698B1B4B1`, trùng scene ghi trong manifest ảnh. Các ảnh này được dựng bằng camera trong scene đã lưu, không phải ảnh chụp thao tác lái hoặc bằng chứng cho HUD mới.
- Giữ ảnh dựng Blender, bằng chứng nhân vật Before/After, atlas GPS và ảnh sân vận động hiện tại. Không tìm thấy mã/tài sản thừa khác đủ bằng chứng để xóa an toàn. Không xóa `Library`, checkpoint, conversation, `UserSettings` hoặc cache của Editor đang mở.
- Công cụ refresh ảnh nay kiểm tra toàn bộ snapshot dependency, phát hiện thay đổi trong khi chạy, xác minh cả sáu ảnh trước khi chép và chấp nhận lượt dựng giống hệt như một lần không cần ghi. Lần chạy tiếp yêu cầu chuẩn bị snapshot mới khớp nguồn, gồm `Assets`, `Packages`, `ProjectSettings`, trên fixture đang đóng.

Manifest ảnh nằm trong `MapImageRefreshOutput-20261127-135345/AuroraMapImageRefresh.json` dưới fixture bên dưới. Mã gameplay/HUD được sửa tiếp sau lượt dựng ảnh; hash scene và sáu output ảnh đã được đối chiếu riêng, không coi manifest ảnh là snapshot kiểm thử cuối của toàn bộ mã nguồn.

## Sửa bộ kiểm tra thay vì bỏ điều kiện nghiệm thu

Lượt tổng đầu của đợt tiếp tục phát hiện bốn bài thử chưa đạt. Đã giữ bằng chứng trong `Initial-Continuation-Results` và sửa nguyên nhân:

- **Race:** mô phỏng thủ công gọi controller cuộc đua nhưng bỏ qua `FixedUpdate` của xe, nên phanh của xe bị giữ không được áp dụng. Bài thử nay chạy cả hai controller trước mỗi bước vật lý; vẫn giữ ngưỡng dịch chuyển ngang 0,08 m và kiểm tra thời gian/thứ hạng không đổi. Lượt kiểm tra tập trung đạt với dịch chuyển `(0,000; 0,024; 0,000)` m.
- **Audio:** điều kiện chờ đổi scene nhận nhầm scene đảo đang rời đi, rồi hết hạn đợi frame trong lúc tải đảo mới. Nay chờ đúng chuỗi sự kiện `MainScene` và đảo thay thế, kèm camera/xe thuộc scene mới; giữ deadline và các kiểm tra còn lại.
- **TrafficLifecycle:** harness Editor tham chiếu trực tiếp lớp runtime `internal`. Nay tra kiểu bằng reflection trong đúng assembly, giữ phạm vi truy cập production và mọi assertion; bổ sung chủ đèn đang sáng sống qua reset/gắn lại material.
- **Vehicle:** helper reflection không tìm phương thức static; pad thử hồi xe có tên mà production chủ động không nhận là đường. Nay helper xử lý đúng static/instance, pad tạm mang tên đường hợp lệ rồi được phục hồi; thêm tiền điều kiện, chẩn đoán và kiểm tra vị trí ngang, không nới điều kiện hồi xe.

Các reviewer độc lập còn phát hiện và yêu cầu sửa tiếp preset lưu dở, nhánh hồi xe đang rơi và fallback camera bão hòa. Các ca này đã có regression riêng.

## Kết quả nghiệm thu

Đang chạy lượt tổng cuối trên snapshot đã chốt. Chưa dùng kết quả snapshot cũ để xác nhận nguồn hiện tại.

## Bằng chứng và chạy lại

Fixture của đợt này:

```text
C:\Users\chinh\AppData\Local\Temp\opencode\Aurora-FullAudit-20261127-Review
```

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Tools\Run-AuroraFullAudit.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\Tools\Run-AuroraNavigationAuditRegression.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\Tools\Audit-UnityProject.ps1
python .\Tools\Audit-AuroraReferences.py
```

`AuroraFullAudit.json` chỉ chứa các suite trong lần gọi mới nhất. Mặc định gồm mười suite; `Hud` mở Editor có đồ họa để chụp GameView bao gồm IMGUI. Các báo cáo và log nằm ở gốc fixture. Lượt cũ trước khi nâng cấp mạng đường được giữ riêng tại [báo cáo lịch sử](Audit-Completion-Report.md).

## Giới hạn

- Quét đường là lấy mẫu collider, không thay thế lái thử mọi vị trí trên đảo. Ảnh và layout regression không tự chứng minh mọi thao tác chuột/DPI/tỷ lệ màn hình đều đã được thử thủ công.
- Các tối ưu có kiểm tra cấu hình, bộ đệm và vòng đời tài nguyên; chưa có benchmark FPS trước/sau trên Android hoặc nhiều cấu hình phần cứng.
- Kiểm tra âm thanh xác minh tín hiệu và vòng đời, không thay thế nghe bản phối thực tế.
