# Nguồn hình học nhân vật Aurora

`Aurora-Human-Foundation.blend` là thư viện nguồn rút gọn phục vụ các công cụ dựng nhân vật trong `Tools/Blender`. Chỉ những đối tượng giải phẫu thực sự được dùng mới được giữ lại; danh sách và metadata tác giả nằm trong `source-manifest.json`.

## Nguồn gốc

- Bộ nguồn: **Blender Human Base Meshes, v1.4.1**.
- Đơn vị phát hành: Blender Studio và các nghệ sĩ đóng góp, được ghi cụ thể trong metadata của từng tài sản.
- Giấy phép: **CC0-1.0**.
- Trang tải chính thức: <https://www.blender.org/download/demo-files/>.
- Gói nguồn đã dùng: <https://download.blender.org/demo/asset-bundles/human-base-meshes/human-base-meshes-bundle-v1.4.1.zip>.
- Tài liệu bộ tài sản: <https://developer.blender.org/docs/features/asset_system/asset_bundles/human_base_meshes/>.
- Giấy phép CC0: <https://creativecommons.org/publicdomain/zero/1.0/>.

Phần hình học nguồn được biến đổi để khớp kích thước và bộ xương 21 khớp sẵn có của Aurora. Tóc, trang phục, vật liệu, đường may và các chi tiết bổ sung được dựng bằng mã trong dự án. Thư viện này là dữ liệu làm việc của Blender, không được nạp vào bản game khi chạy.

## Dựng lại

Chạy `Tools/Blender/build_aurora_characters.py` bằng Blender để dựng sáu nhân vật, xuất FBX và kiểm tra nhập lại. Cờ `--install` cài đặt các FBX đã kiểm tra vào đúng đường dẫn Unity hiện tại và giữ lại các tệp `.meta`. Cờ `--classic` chỉ phục vụ so sánh với hình học cũ và không được phép kết hợp cài đặt.

Tệp `Art/AuroraIsland/Aurora-Characters.blend` là nguồn xem và chỉnh sửa cho bộ nhân vật được dựng bằng quy trình này.
