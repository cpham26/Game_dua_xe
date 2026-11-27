# Aurora Airport

Dùng các prefab trong `Prefabs/`, mở cảnh thử riêng `Scenes/AuroraAirportPreview.unity` để xem bố trí. Máy bay trong prefab hướng mũi theo Unity +Z. Đơn vị mô hình: mét.

- `Aurora_Airliner.prefab`: máy bay ngoại thất, ba mức LOD, collider đơn giản; không có chức năng bay.
- `Aurora_Airport.prefab`: sân bay với đường băng 2.200 × 45 m, đường lăn, sân đỗ, nhà ga, tháp, hangar, xe phục vụ và ba máy bay đỗ.
- `Models/`: 7 FBX gốc; `Textures/`: bản đồ Base Color, Normal và Metallic/Smoothness; `Materials/`: vật liệu Standard của Built-in Render Pipeline.

Sân bay cần nền phẳng khoảng 690 × 2.580 m. Terrain trong cảnh thử chỉ dùng để xem mẫu; hãy ghép địa hình và đường nối phù hợp trước khi đặt vào đảo. Chưa có animation, AI sân bay hoặc nội thất.

Tạo lại prefab từ menu **Aurora → Airport → Build prepared prefabs and preview scene**. Nên lưu cảnh đang chỉnh sửa trước khi chạy menu. Bộ tạo dựng cảnh sân bay riêng và giữ nguyên cảnh đảo.

Nguồn chỉnh sửa: `Art/AuroraIsland/Airport/Aurora-Airport.blend` tại gốc dự án. Xem hướng dẫn và báo cáo kiểm tra cùng thư mục `Art/AuroraIsland/Airport/`.
