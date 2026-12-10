# Bộ nâng cấp cảnh quan Aurora

Mở [thư viện ảnh](index.html) để xem từng mẫu, chuyển hai góc và xem ảnh bối cảnh. Nguồn chỉnh sửa: `Aurora-Environment-Review.blend`, đơn vị mét, trục lên Z. Mỗi mẫu nằm trong một collection mang tên tài sản tương ứng.

Bộ đề xuất bao phủ 68 loại cảnh vật: nhà ở, nhà phố/cửa hàng, công trình đô thị/công cộng, trường đua, khu thể thao, công viên, đèo núi, cây xanh, hạ tầng đường phố và các công trình sân bay. Nhân vật và phương tiện không thuộc bộ cảnh vật này.

## Hướng tạo hình

- Giữ hình dáng nhận diện và bảng màu xanh vịnh, đất nung, trắng ngà của đảo hiện tại.
- Dùng ảnh ngoài đời làm tham khảo cấu tạo nhà phố, mái, lam chắn nắng, mặt dựng kính và đặc điểm của dừa, thông ba lá, me tây. Danh sách và liên kết nằm trong `References.json`.
- Vật liệu quét từ thực tế của Poly Haven, giấy phép CC0; thông tin nguồn và checksum từng ảnh nằm trong `Material-Sources.json`. Màu vật liệu được điều chỉnh theo Aurora.
- Dựng thêm hốc cửa, bề dày tường, lớp kính truyền sáng, rèm và vật thể trưng bày; thêm từng viên ngói và hệ thoát nước. Cây có thân, cành và lá bằng hình học.

## Tích hợp

Người dùng đã yêu cầu thay thẳng vào game, không chờ duyệt ảnh. `export_aurora_realism.py` tạo FBX tên ổn định và bộ texture PBR trong `Unity-Ready`. Công cụ Unity `AuroraEnvironmentArt` cài chúng vào đúng đường dẫn cũ, giữ GUID, cập nhật vật liệu/collider trong cảnh đã lưu và kiểm chứng đủ liên kết. Bản sao các tệp trước khi thay nằm trong `Before-Integration`.

Ảnh từng mẫu trong `Images/*-front.png` và `*-rear.png` chụp từ Unity với FBX và vật liệu đã cài. Ảnh bối cảnh/cận cảnh bổ sung dùng Cycles. `Unity-Preview` chứa ảnh từ cảnh đảo thực tế. Ánh sáng studio, Cycles và ánh sáng ngoài đảo khác nhau; ảnh Blender không phải bằng chứng FPS Unity.

Lựa chọn hiệu năng tiếp tục dùng mức Đồ họa, tầm nhìn, bộ lọc texture và LOD hiện có trong `AuroraGameSettings`. Không thêm tùy chọn lưu trùng chức năng. Importer giữ tên vật liệu đèn đường/đèn giao thông để hệ ngày đêm và tín hiệu tiếp tục nhận đúng khe vật liệu.

Kiểm tra Map phát hiện 1.296 mẫu vạch sân bay nằm thấp hơn mặt apron chi tiết 3,2 cm. `AuroraFacilityParking` nay tạo `AirportFrontagePaintRaised.asset`, nâng riêng mesh vạch 4,5 cm; giữ nguyên các collider của sân đỗ. Chạy bước này sau khi cài bộ cảnh quan để cập nhật lại scene đã lưu.

## Dựng lại

Chạy từ gốc dự án, sử dụng Blender 5.3 đã cài trên máy:

```powershell
& 'C:\Program Files\Blender Foundation\Blender 5.3\5.3\python\bin\python.exe' Tools/Blender/prepare_aurora_realism.py
& 'C:\Program Files\Blender Foundation\Blender 5.3\blender.exe' -b -t 6 --python Tools/Blender/build_aurora_realism_review.py -- --phase build
& 'C:\Program Files\Blender Foundation\Blender 5.3\blender.exe' -b -t 6 --python Tools/Blender/export_aurora_realism.py
& 'C:\Program Files\Unity\Hub\Editor\6000.6.11f1\Editor\Unity.exe' -batchmode -force-d3d11 -projectPath . -executeMethod TeslaRoadster.EditorTools.AuroraEnvironmentArt.RunBatch -logFile Art/AuroraIsland/Realism-Review/Unity-Install.log
& 'C:\Program Files\Unity\Hub\Editor\6000.6.11f1\Editor\Unity.exe' -batchmode -force-d3d11 -projectPath . -executeMethod TeslaRoadster.EditorTools.AuroraFacilityParking.RunBatch -logFile Art/AuroraIsland/Realism-Review/Unity-AirportPaint-Repair.log
& 'C:\Program Files\Blender Foundation\Blender 5.3\blender.exe' -b -t 6 --python Tools/Blender/build_aurora_realism_review.py -- --phase render --only none --hero
& 'C:\Program Files\Blender Foundation\Blender 5.3\5.3\python\bin\python.exe' Tools/Blender/present_aurora_realism.py
```

Script trình bày dùng Pillow tại thư mục phụ thuộc riêng `%LOCALAPPDATA%\Temp\opencode\aurora-art-deps`.

`Catalog.json` ghi kích thước, số tam giác và chi tiết thêm của mỗi mẫu. `Build-Validation.json` ghi kiểm tra hình học và đối chiếu SHA-256 các tệp cảnh quan/code địa hình/scene của game. `Image-Validation.json` ghi đủ ảnh, kích thước, độ biến thiên ảnh và SHA-256; kiểm tra ảnh tự động chỉ phát hiện tệp hỏng/thiếu/ảnh phẳng, không thay thế đánh giá thẩm mỹ.

## Kết quả xác minh trong Unity

- Tích hợp **68 FBX**, **138 vật liệu PBR** và liên kết lại **13.447 renderer** trong scene; `.meta`/GUID tài sản nguồn được giữ nguyên.
- Kiểm tra trực tiếp collider scene: **4.415/4.415 PASS**. Import preflight nạp đủ **68/68 FBX** và resolve **404** tham chiếu prefab nhà Corner Midrise.
- Full audit: **15/15 suite PASS**; sau sửa vạch sân bay, chạy lại suite Map trên snapshot đồng bộ từ dự án. Map đạt **1.351.908 mẫu vạch, 0 mẫu bị terrain/mesh che**. Bằng chứng tổng hợp nằm trong fixture `Aurora-FullAudit-Realism-Verified-20261130` dưới `%LOCALAPPDATA%\Temp\opencode`.
- Build Windows và export phát hành đều **PASS**. Build còn một cảnh báo tương thích Unity tương lai về pre-baked collision; va chạm hiện tại đã qua kiểm tra collider ở trên.
- Kết quả kiểm tra ảnh: **136/136** góc chụp hai phía hợp lệ, không ảnh thiếu hoặc phẳng. Ảnh Blender là ảnh trình bày, không dùng để khẳng định FPS hoặc thay cho thử nghiệm trên máy đích.
