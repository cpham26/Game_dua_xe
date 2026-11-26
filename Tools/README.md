# Công cụ Tesla Roadster

Chạy trong thư mục gốc dự án bằng PowerShell.

```powershell
.\Tools\Audit-UnityProject.ps1
.\Tools\Validate-Project.ps1
.\Tools\Review-Roadster.ps1 -GraphicsApi d3d11
python .\Tools\Build-Roadster2026.py --check
```

- **Audit** kiểm tra cấu trúc, metadata Unity và liên kết nội bộ.
- **Validate** mở bản sao `MainScene` trong Play Mode và kiểm tra năm mẫu xe, vật liệu sơn và mâm, gai lốp địa hình, cửa và cánh gió Thrust.
- **Review** kiểm tra model, vật liệu, khe hở và chuyển động cửa trong Unity, rồi lưu ảnh xe trong thư mục thử nghiệm.
- **build_aurora_player_cars.py** xuất lại lưới Unity của ba xe địa hình và nạp hai Roadster nguyên bản vào tệp Blender. Chạy bằng `blender --background --python Tools/Blender/build_aurora_player_cars.py`.
- **Build-Roadster2026** là công cụ của phiên bản Thrust cũ. Cờ `--check` duyệt phiên bản trước, còn chế độ ghi sẽ thay các lưới Thrust hiện tại bằng lưới cũ.

Validate và Review dùng thư mục Unity riêng và in đường dẫn kết quả khi chạy.
