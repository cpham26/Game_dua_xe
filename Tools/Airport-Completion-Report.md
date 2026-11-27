# Bàn giao sân bay Aurora trong bản đồ đảo

Bản tích hợp được kiểm tra ngày 27/11/2026 với Blender 5.3.0 và Unity 6000.6.5f1.

## Vị trí và cách tới

Sân bay nằm ở đồng bằng phía đông nam đảo. Tâm đường băng ở tọa độ Unity X 1350, Y 17,4 và Z −2530. Khu đất san chính rộng khoảng 775 m, dài khoảng 2.460 m. Đường băng 18/36 giữ chiều dài 2.200 m và bề rộng 45 m.

Đường hai làn dài 2.077 m nối nút rẽ của vành đai ven biển với khu nhà ga. Khu xe công cộng có đường vào, hai bãi xe, mái chờ xe đưa đón, 20 xe đỗ và 54 cây. Khu máy bay có đường lăn song song, bốn nhánh nối, sân đỗ và ba máy bay trưng bày.

Vào **Khám phá**, bấm **M**, rồi chọn **Sân bay Aurora**. GPS dẫn xe tới khu nhà ga. Đường băng và sân đỗ được vẽ trên bản đồ để nhận biết khu vực.

## Sửa mô hình và bố trí

- Chỉnh mặt vạch sơn hướng lên để Unity hiển thị vạch ở sân đỗ, đường lăn và bãi xe. Dựng lại mái nhà ga thành một mặt liền và làm biển nhà ga dễ đọc hơn.
- Dựng thêm bãi đỗ, biển cổng, mái chờ xe đưa đón, trạm cứu hộ, kho hàng, sân phục vụ, ống gió và hàng rào trong Blender. Các công trình hỗ trợ nằm ngoài đường lăn chính.
- Giữ trục nhập của các mẫu xe đỗ và tách mặt đường vào khỏi lưới đường chung để cảnh hiển thị mặt nhựa sau khi nạp. Nút rẽ và mặt va chạm được cập nhật cùng lề và hộ lan.
- Bố trí trong cảnh chơi chính với tỷ lệ 1 mét mỗi đơn vị Unity. Cảnh xem riêng vẫn dùng được để chỉnh mô hình.

Bố cục tách đường băng, đường lăn, sân đỗ và khu công cộng tham khảo tài liệu thiết kế sân bay dân dụng. Đây là bố cục cho đảo hư cấu. [FAA Airport Design AC 150/5300-13B](https://www.faa.gov/airports/resources/advisory_circulars/index.cfm/go/document.current/documentNumber/150_5300-13B)

## Kiểm tra và tài sản

- Blender xuất và nhập lại 8 FBX. Kiểm tra kích thước, lưới, UV và hướng mặt vạch sơn đạt. Máy bay có ba LOD với 67.110, 41.070 và 17.028 tam giác.
- Unity kiểm tra prefab riêng đạt 17/17 điểm trên mặt đường. Cảnh đảo đạt 243 điểm trên các mặt sân bay, 832 điểm đỡ bánh ở hai làn đường vào và 30 điểm cao độ nền sân bay. Ảnh đường vào được kiểm tra thêm độ tương phản giữa nhựa và cỏ.
- Unity Play Mode đạt 295/295 mục. GPS tìm tuyến dài 4.693 m từ phố ven vịnh đến nhà ga, và xe chạy qua đoạn nối vào cổng với bánh bám mặt đường. [Kết quả Play Mode](../Art/AuroraIsland/Airport/Island-Preview/Airport-PlayMode-Validation.txt)
- Phạm vi bàn giao là ngoại thất sân bay, đường bộ và máy bay đỗ. Vận hành bay và nội thất chi tiết nằm ngoài bản tích hợp này.

[Cảnh AuroraIsland](../Assets/01_Canh/AuroraIsland.unity) · [Nguồn Blender](../Art/AuroraIsland/Airport/Aurora-Airport.blend) · [Danh mục mô hình](../Art/AuroraIsland/Airport/Airport-Catalog.json) · [Kết quả kiểm tra cảnh đảo](../Art/AuroraIsland/Airport/Island-Preview/Airport-Island-Validation.txt)

## Ảnh chụp từ Unity

- [Toàn cảnh và vị trí trên đảo](../Art/AuroraIsland/Airport/Island-Preview/01-Toan-canh-san-bay.png)
- [Sân đỗ và cầu hành khách](../Art/AuroraIsland/Airport/Island-Preview/02-San-do-va-may-bay.png)
- [Nhà ga và bãi xe](../Art/AuroraIsland/Airport/Island-Preview/03-Nha-ga-va-bai-xe.png)
- [Đường băng và đèn biên](../Art/AuroraIsland/Airport/Island-Preview/04-Duong-bang.png)
- [Đường vào sân bay](../Art/AuroraIsland/Airport/Island-Preview/05-Duong-vao-san-bay.png)
- [Khu cứu hộ và hậu cần](../Art/AuroraIsland/Airport/Island-Preview/06-Khu-cuu-ho-va-hau-can.png)

[Hướng dẫn làm lại prefab và cảnh](../Art/AuroraIsland/Airport/README.md)
