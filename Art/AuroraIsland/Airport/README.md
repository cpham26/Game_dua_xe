# Sân bay & máy bay Aurora

Bộ mô hình ngoại thất Blender dùng đơn vị **mét**. Sân bay nằm ở đồng bằng phía đông nam trong cảnh `AuroraIsland`. Máy bay có ba mức chi tiết để trưng bày tại sân đỗ.

## Tệp làm việc

- `Aurora-Airport.blend`: nguồn chỉnh sửa, thư viện từng công trình và các cảnh kiểm tra bằng camera.
- [Ảnh sân bay trong cảnh đảo hiện tại](../../../Assets/09_HinhAnh/Resources/AuroraMap/Airport.png). `Island-Preview/` chỉ giữ báo cáo kiểm tra lịch sử của bản tích hợp ngày 27/11/2026, trước các lần cập nhật bản đồ sau đó; sáu ảnh cũ đã được xóa.
- `Preview/`: ảnh Blender ở nhiều góc. `Unity-Preview/`: ảnh và báo cáo khi kiểm tra prefab riêng.
- `Airport-Catalog.json`: số tam giác, kích thước, SHA-256 và kết quả xuất/nhập lại FBX.
- `Airport-Contact-Sheet.png`: bảng ghép sáu góc kiểm tra để xem nhanh.
- `Assets/05_DiaHinh/AuroraAirport/` (tính từ gốc dự án): thư mục tài sản dùng trong game.

## Thành phần

| Mô hình | Nội dung |
| --- | --- |
| `AA_Runway.fbx` | Đường băng 2.200 × 45 m, chia 11 đoạn, vai đường, số 18/36, vạch ngưỡng, điểm ngắm, vùng chạm bánh, dấu cao su và đèn biên |
| `AA_Apron.fbx` | Đường lăn song song, bốn nhánh nối, vạch dừng, đèn xanh, sân đỗ bê tông có khe giãn, bốn vị trí đỗ và làn xe phục vụ |
| `AA_Terminal.fbx` | Nhà ga, mặt dựng kính, thanh chắn nắng, mái đứng mí, thiết bị trên mái, bốn cầu ống lồng, cửa vào, biển đón/trả khách, mái đón, trụ chắn và vạch qua đường phía đường bộ |
| `AA_Tower.fbx` | Tháp kiểm soát có cabin kính bát giác, ban công, lan can và ăng-ten |
| `AA_Hangar.fbx` | Hangar cửa mở một phần, mái dốc, giàn kết cấu và cửa trượt |
| `AA_Service.fbx` | Xe kéo đẩy máy bay, ba xe hành lý, thang lên máy bay và cột đèn sân đỗ |
| `AA_Facilities.fbx` | Hai bãi xe, mái chờ xe đưa đón, biển cổng, trạm cứu hộ, kho hàng, sân phục vụ, đèn bãi xe, ống gió và hàng rào |
| `AA_Airliner.fbx` | Máy bay hai động cơ Aurora Island Air, ba mức chi tiết LOD0/1/2, các điểm gắn và càng đáp riêng |

Máy bay dùng tỷ lệ phân khúc A320neo: dài 37,57 m, sải cánh 35,80 m. Hình học và bộ nhận diện Aurora được dựng trong mã nguồn; không sử dụng model tải từ bên ngoài, logo hãng hàng không hay họa tiết cần giấy phép. Đây là thiết kế lấy cảm hứng theo phân khúc, không tuyên bố là bản sao kỹ thuật Airbus.

Máy bay có thân cong, kính và viền cửa sổ, khe cửa hành khách/cửa hàng, cánh có tiết diện, winglet, cánh đuôi, cửa hút động cơ mở với cánh quạt, lõi xả, lốp và moay-ơ, chống càng, đèn hành trình và chữ nhận diện. Kính là bề mặt tối phản xạ; không có nội thất cabin hoặc buồng lái.

## Đưa vào Unity

Các prefab đã chuẩn bị nằm tại `Assets/05_DiaHinh/AuroraAirport/Prefabs/`:

- `Aurora_Airliner.prefab`: mũi theo **Unity +Z**, đơn vị mét, LODGroup ba mức và collider đơn giản. Các điểm gắn `Socket_NoseTip`, `Socket_DoorLeft`, `Socket_EngineLeft`, `Socket_EngineRight` ở trong FBX con.
- `Aurora_Airport.prefab`: bố trí toàn bộ sân bay với ba máy bay đỗ, collider bề mặt đường băng/đường lăn/sân đỗ và collider đơn giản cho công trình. Đường lăn, sân đỗ, đường phía nhà ga và sàn hangar dùng lưới va chạm liên tục trong `Collisions/`, chia ô tối đa 50 m; các khe bê tông chỉ nằm ở mô hình hiển thị.

Cảnh chơi là `Assets/01_Canh/AuroraIsland.unity`. Tâm đường băng ở tọa độ Unity **(1350, 17,4, −2530)**. Ranh đất đã san rộng khoảng 775 m, dài khoảng 2.460 m, có dải chuyển độ cao ở mép. Đường vào kết nối với vành đai và bãi xe nhà ga. Trong chế độ **Khám phá**, bấm **M** và chọn **Sân bay Aurora** để lấy tuyến tới nhà ga.

Dùng **Aurora → Airport → Build prepared prefabs and preview scene** để làm lại prefab và cảnh xem riêng `Assets/05_DiaHinh/AuroraAirport/Scenes/AuroraAirportPreview.unity`. **Aurora → Airport → Place airport into Aurora Island** dùng prefab đó để cập nhật một bản cảnh đảo chưa có sân bay. Bộ tạo dùng shader **Standard** của Built-in Render Pipeline.

Các texture 1.024 px gồm Base Color, Normal và Metallic/Smoothness (độ mượt ở alpha); có mipmap, lặp UV theo mét và vật liệu dùng chung. Nguồn Blender đóng gói texture để mở độc lập. UV0 dành cho vật liệu; Unity tạo UV phụ phục vụ lightmap. Cần bake ánh sáng cùng cảnh đích khi ghép vào game.

Collider máy bay là các khối gần đúng cho vật thể trang trí, không dùng để mô phỏng khí động học. LOD giảm chi phí hình học ở xa, nhưng vẫn cần đo FPS/draw calls trên thiết bị đích sau khi ghép vào đảo. Chưa có animation thu càng, cánh tà, quay quạt, AI lăn/cất/hạ cánh hay âm thanh.

## Dựng và kiểm tra lại

```powershell
& 'C:\Program Files\Blender Foundation\Blender 5.3\blender.exe' --background --threads 8 --python-exit-code 1 --python Tools/Blender/build_aurora_airport.py -- --samples 48
powershell -NoProfile -ExecutionPolicy Bypass -File Tools/Run-AuroraAirportReview.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File Tools/New-AuroraAirportContactSheet.ps1
```

Chỉ render lại một số góc mà không dựng lại:

```powershell
& 'C:\Program Files\Blender Foundation\Blender 5.3\blender.exe' --background --threads 8 --python-exit-code 1 --python Tools/Blender/build_aurora_airport.py -- --render-only --views '03,04,08,11' --samples 48
```

[Báo cáo bàn giao và kết quả kiểm tra lịch sử](../../../Tools/Airport-Completion-Report.md)

Tham khảo tỷ lệ: [Airbus A320neo](https://www.aircraft.airbus.com/en/aircraft/a320-family/a320neo). Tham khảo ngôn ngữ vạch sơn: [FAA AIM — Airport Marking Aids and Signs](https://www.faa.gov/air_traffic/publications/aim_html/chap2_section_3.html). Vạch sơn được dựng để phục vụ game; bộ tài sản không phải bản thiết kế sân bay được chứng nhận.
