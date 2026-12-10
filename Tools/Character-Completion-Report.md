# Bàn giao ngoại hình nhân vật Aurora

Ngày kiểm tra: **26/11/2026**. Unity **6000.6.5f1**, Blender **5.3.0**, Unity render bằng **D3D11**.

## Trạng thái

Đã hoàn tất phần dang dở của phiên trước: dựng lại bản cuối, kiểm tra độc lập, sửa thêm biến dạng đầu ngón tay, cài **cả sáu FBX vào đường dẫn production**, chạy lại game và lưu ảnh trong dự án. Đây là model đã được cài, không còn chỉ nằm ở thư mục dựng thử.

| Nhân vật | Vai trò | Tam giác | Kiểm tra FBX xuất/nhập lại |
| --- | --- | ---: | --- |
| Minh | Tay đua | 109.007 | PASS |
| Linh | Tay đua | 118.482 | PASS |
| Khải | Tay đua | 111.430 | PASS |
| Duy | Cư dân | 108.835 | PASS |
| Lan | Cư dân | 118.217 | PASS |
| Khoa | Cư dân | 112.147 | PASS |

Ba tay đua nằm tại `Assets/04_NhanVat/Resources/AuroraDrivers/`; ba cư dân nằm tại `Assets/04_NhanVat/`. Cả sáu giữ nguyên bộ xương 21 khớp. Tay đua vẫn có hai skinned renderer Body/Head để góc nhìn thứ nhất chỉ ẩn đầu.

Nguồn chỉnh sửa hiện tại: [Aurora-Characters.blend](../Art/AuroraIsland/Aurora-Characters.blend). [Danh mục model](../Art/AuroraIsland/Character-Catalog.json) lưu thống kê, SHA-256 và kết quả xuất/nhập lại. [Thư viện giải phẫu nguồn](../Art/AuroraIsland/Character-Sources/README.md) có thông tin nguồn gốc và giấy phép; các tệp Blender phiên bản trước vẫn được giữ lại.

## Lỗi đã xác nhận và xử lý

- Bàn tay của tay đua từng bị co ngay khi đứng. Hai shape key `LeftGrip`/`RightGrip` nay khởi tạo ở 0; cả Blender và Unity kiểm tra lại trạng thái này.
- Khi nắm vô lăng, giới hạn góc co trước đây làm phần cuối ngón bị ép lên cùng một vòng bề mặt. Đã giữ lại chiều dài đầu ngón theo tiếp tuyến sau giới hạn co, khắc phục các tam giác gần như xẹp tại đầu ngón.
- Đã bổ sung kiểm tra diện tích tam giác ở mức co 45% và 100%, bên cạnh kiểm tra vị trí, weights và bounds. Bản cuối không có tam giác chịu tác động nào dưới ngưỡng 2% diện tích gốc; mức nhỏ nhất đo được là khoảng 5,62% ở tư thế trung gian. Mỗi shape key chỉ tác động bàn tay tương ứng.
- Bản cuối được xuất và nhập lại sau các chỉnh sửa trên; ảnh bàn tay và ảnh ngồi lái bàn giao đều lấy từ bản cuối này.

## Kết quả kiểm tra

| Lượt | Kết quả | Phạm vi |
| --- | --- | --- |
| Blender dựng và nhập lại | PASS, 6/6 | Tên model, 21 bones, weights chuẩn hóa, kích thước, số mesh, giới hạn 120.000 tam giác/model, trạng thái và bề mặt co ngón |
| Unity Edit Mode, `FinalVerified` | PASS, 0 lỗi | Sáu FBX thực, vật liệu/shader/normals, 70 bước đi mỗi model, chọn/đổi tài xế, neo ghế, 9 tổ hợp số/lái và 3 mốc vươn tới cần số, ẩn/hiện đầu |
| Unity Play Mode, `FinalVerifiedPlayMode` | PASS, 0 lỗi | Ba tài xế qua lần lượt 321/319/321 khung hình; P/D/R, đánh lái, ga/phanh, co/nhả tay, đổi tài xế và head hiding; cả sáu model đi bộ và bake mesh qua khung hình thật |
| Game sau cài đặt | PASS, 274 kiểm tra | MainScene → AuroraIsland, năm mẫu xe, camera, thời tiết, pause/bản đồ, bốn chế độ, race gate/finish/restart/lobby, giao thông, âm thanh và dọn dẹp |
| Đối chiếu cài đặt | PASS | Sáu FBX production khớp SHA-256 với danh mục và cả hai fixture Unity; toàn bộ sáu `.meta` giữ nguyên từng byte |

Lượt game dùng bộ kiểm tra tích hợp hiện có `Run-AuroraAudioRegression.ps1`. 44 tệp C# production trong fixture khớp nguồn và không bị thay đổi trong khi chạy. Các cổng đua được kiểm tra bằng tiến độ khởi tạo và dịch chuyển có kiểm soát; đây không phải một lượt người chơi tự lái trọn đường đua.

Bằng chứng được giữ trong dự án:

- [Báo cáo Edit Mode](../Art/AuroraIsland/Character-Preview/After/FinalVerified-Review.txt).
- [Báo cáo Play Mode nhân vật](../Art/AuroraIsland/Character-Preview/PlayMode/FinalVerifiedPlayMode-Review.txt).
- [Báo cáo game sau cài đặt](../Art/AuroraIsland/Character-Preview/Validation/Installed-Game-Regression.txt).
- [Đối chiếu model, fixture và metadata](../Art/AuroraIsland/Character-Preview/Validation/Character-Install-Audit.json).
- [Đối chiếu 44 script production](../Art/AuroraIsland/Character-Preview/Validation/Production-Script-Hash-Audit.json).

## Ảnh bàn giao

Ảnh được render trực tiếp từ model import trong Unity bằng camera và ánh sáng kiểm tra cố định, không sửa khuôn mặt hay vẽ bù chi tiết. Đây là studio kiểm tra dùng model và mã gameplay production, không phải ảnh chụp đường phố trong cảnh đảo. Phần thân ngoài xe được lược trong ảnh cabin để nhìn rõ tài xế.

- [Mặt/tóc ba tay đua trước–sau](../Art/AuroraIsland/Character-Preview/Drivers-Portrait-BeforeAfter.png).
- [Mặt/tóc ba cư dân trước–sau](../Art/AuroraIsland/Character-Preview/NPCs-Portrait-BeforeAfter.png).
- [Toàn thân trước–sau](../Art/AuroraIsland/Character-Preview/FullBody-BeforeAfter.png).
- [Đi bộ trước–sau](../Art/AuroraIsland/Character-Preview/Walking-BeforeAfter.png).
- [Cận tay và giày](../Art/AuroraIsland/Character-Preview/Hands-And-Shoes.png).
- [Ngồi lái và tay trên vô lăng](../Art/AuroraIsland/Character-Preview/Cockpit-And-Hands.png).
- [Góc nhìn thứ nhất, đầu được ẩn](../Art/AuroraIsland/Character-Preview/After/FinalVerified-Driver-FirstPerson-HeadHidden.png).

Thư mục ảnh giữ **20 ảnh baseline, 35 ảnh bản cuối, 3 ảnh Play Mode và 6 bảng ghép**. Model mới có giải phẫu và chi tiết rõ hơn bản hoạt hình cũ; vật liệu vẫn chủ yếu là màu PBR cơ bản, chưa phải tạo hình photoreal có texture da/tóc độ phân giải cao. Bộ kiểm tra xác nhận hoạt động và các lỗi hình học đã nêu, không thay thế đánh giá thẩm mỹ hoặc đo FPS trên cấu hình đích.

## Chạy lại

Chạy từ thư mục gốc dự án:

```powershell
.\Tools\Run-AuroraCharacterReview.ps1 -Label After
.\Tools\Run-AuroraCharacterReview.ps1 -Label AfterPlayMode -PlayMode
.\Tools\Run-AuroraAudioRegression.ps1
.\Tools\Audit-UnityProject.ps1
```

Mỗi lệnh mặc định tạo fixture mới ngoài dự án; giữ lại đường dẫn được in ra để xem log. Nếu muốn tái sử dụng fixture nhân vật, thêm `-FixtureDirectory <duong-dan-da-tao> -ReuseFixture` và chạy các lượt tuần tự. Fixture có PlayerPrefs riêng, không dùng lựa chọn tài xế hay cài đặt của người chơi.

Để dựng lại ảnh ghép, dùng `Tools/New-AuroraCharacterContactSheets.ps1` với thư mục `Before` từ commit `92e5c49`, thư mục ảnh mới, nhãn lượt chụp và thư mục đầu ra. Công cụ Blender `Tools/Blender/build_aurora_characters.py` mặc định chỉ dựng. Cờ `--install` thay sáu FBX và bản nguồn hiện tại. Bộ cài chỉ được chạy sau khi bản cuối đã qua hai lượt Character Review và được xem ảnh.
