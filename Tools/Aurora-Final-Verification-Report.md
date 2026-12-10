# Báo cáo kiểm chứng tổng thể Đảo Aurora (Unity 6000.6.11f1)

Ngày kiểm chứng: **29/11/2026** · Unity **6000.6.11f1** · Đồ họa **D3D11** · Fixture cô lập: `C:\Users\chinh\AppData\Local\Temp\opencode\Aurora-QA-Final-20261129`.

## 1. Kết quả kiểm tra tự động (17/17 PASS — 0 lỗi, 0 cảnh báo C#)

### Kiểm tra tĩnh & độc lập (4/4 PASS)
| Công cụ | Kết quả | Chi tiết |
| --- | --- | --- |
| `Tools/Audit-UnityProject.ps1` | **PASS** | 57 tệp C#, 0 thiếu `.meta`, 0 trùng GUID, 0 liên kết Markdown hỏng |
| `Tools/Audit-AuroraReferences.py` | **PASS** | 700 tệp tuần tự hóa, 9.560 GUID đã biết, **0 GUID không giải được** |
| `Tools/Build-Roadster2026.py --check` | **PASS** | Hình học, pháp tuyến, chỉ số OBJ, ngân sách lưới & `.meta` hợp lệ (`SHA-256: 363a5839...`) |
| `Tools/Run-AuroraNavigationAuditRegression.ps1` | **PASS** | **17/17** nhóm định tuyến GPS, pan/zoom, bắt chuột & sân bay (.NET 11) |

### Kiểm tra tự động trong Unity 6000.6.11f1 (13/13 PASS)
| Suite | Chế độ | Kết quả | Tóm tắt bằng chứng |
| --- | --- | --- | --- |
| `UiLifecycle` | Batchmode | **PASS** | **13/13** nhóm (gồm bài kiểm tra mới cho toàn bộ 15 tùy chọn `AuroraGameSettings`, di trú `ShowSideMirrors` cũ, `ApplyLightPreference`, lưu/nạp lại và `ResetToDefaultsForPlatform`) |
| `Race` | Batchmode | **PASS** | 3 chế độ đua, đếm ngược, bảng kết quả 3/6 xe, giữ kết quả, thử lại & dọn dẹp |
| `Vehicle` | Batchmode (D3D11) | **PASS** | 157+ bước vật lý thật + **kiểm tra chống nảy 100 tick ở 0 km/h cho cả 5 mẫu xe** (`Apex` 0,49 mm/0,000°, `Thrust` 0,55 mm/0,001°, `Jeep` 1,22 mm/0,000°, `Buggy` 1,28 mm/0,000°, `Monster` 3,97 mm/0,000°; 4/4 bánh bám đường) |
| `Showroom` | Batchmode (D3D11) | **PASS** | 5 mẫu xe, sơn/mâm, gai lốp địa hình, cửa/cánh gió Thrust, âm thanh; `Runtime errors: 0` |
| `Map` | Batchmode (D3D11) | **PASS** | 29.087 đối tượng, 68 tuyến, 107.280 mẫu làn vật lý, 1.351.908 mẫu vạch sơn; 0 lỗi |
| `Audio` | Batchmode (D3D11) | **PASS** | **302/302** kiểm tra, 23 clip tổng hợp, va chạm/tiếp đất vật lý, chuyển cảnh, `leaks=0` |
| `Traffic` | Batchmode (D3D11) | **PASS** | 496 xe, 317 người đi bộ, 12.210 mẫu va chạm địa vật với 3 NPC (0 bị chặn), 3/3 cảng/trực thăng |
| `TrafficLifecycle` | Batchmode (D3D11) | **PASS** | Hàng đợi nút giao, vượt làn, sửa hướng đi bộ trường/thư viện, vòng đời vật liệu xi nhan NPC |
| `Walkaround` | Batchmode (D3D11) | **PASS** | Cả 5 mẫu xe (cửa độc lập, ghế, cốp/bửng), xuống xe ven vịnh, mật độ đi bộ 282/317/352 & về sảnh |
| `Build` | Batchmode (D3D11) | **PASS** | Bản dựng Windows x64 thành công (**594,2 MB**, gồm `AuroraMinimapUI.shader` 10,2 KB): **0 lỗi**, **0 cảnh báo C#/shader**, **1 cảnh báo tương thích Unity tương lai** |
| `Hud` | GameView GUI (**Direct3D 12**) | **PASS** | **22/22** ảnh chụp GameView/IMGUI trên **DX12** (gồm hướng `Đ · 087°` xoay bật/tắt ở `UiScale=1.2` và `640×360`: bản đồ bo góc cắt sắc nét, 0 tràn khung, nhãn `B` đúng vị trí, xe đứng êm) |
| `Weather` | GameView GUI (D3D11) | **PASS** | **7/7** ảnh chụp GameView (nắng trưa, chiều mây, sương sớm, mưa đường, bão cabin bật/tắt mưa kính, đêm quang) |
| `Lobby` | GameView GUI (**Direct3D 12**) | **PASS** | **8/8** ảnh chụp GameView trên **DX12** (1280×720, 640×360, 360×640) + kiểm tra bước đi trên 15 rig NPC |

Ảnh chụp trực quan nằm trong fixture:
- HUD (**Direct3D 12**, gồm bản đồ xoay/Bắc lên trên góc `087°`): `AuroraHudVisualReview\20261129-083430-ad62a91e` (22 PNG)
- Thời tiết: `AuroraWeatherVisualReview\20261129-080910-808ca40c` (7 PNG)
- Sảnh & NPC (**Direct3D 12**): `AuroraLobbyVisualReview\20261129-083532-c9071b7f` (8 PNG)
- Cửa/ghế xe: `AuroraVehicleAccessReview\20261129-080532`

## 2. So sánh Trước và Sau tối ưu

| Chỉ số | Trước (Baseline) | Sau (Đợt tối ưu) | Thay đổi |
| --- | ---: | ---: | ---: |
| **Tổng dung lượng bản dựng Windows x64** | **853,1 MB** | **594,2 MB** | **−258,9 MB (−30,3%)** |
| **Textures (Uncompressed Build Usage)** | **383,6 MB (49,0%)** | **124,6 MB (23,8%)** | **−259,0 MB (−67,5%)** |
| **`resources.assets.resS`** | **305,50 MiB** | **81,84 MiB** | **−223,66 MiB (−73,2%)** |
| **`sharedassets1.assets.resS`** | **106,96 MiB** | **71,63 MiB** | **−35,33 MiB (−33,0%)** |
| **`Assets/09_HinhAnh/Resources/AuroraMap/Atlas.png`** | **24,0 MB** | **10,7 MB** | **−13,3 MB (−55,4%)** |
| **Meshes (Uncompressed Build Usage)** | **304,2 MB** | **304,2 MB** | **0,0 MB (giữ nguyên hình học)** |
| **Cảnh báo biên dịch C# production** | **1 (`CS0414`)** | **0** | **−1 (sạch hoàn toàn)** |
| **Cảnh báo biên dịch C# harness** | **1 (`CS0618`)** | **0** | **−1 (sạch hoàn toàn)** |
| **Cảnh báo shader / lỗi runtime** | **0** | **0** | **0** |
| **Cảnh báo Windows Build** | **2** | **1** | **−1** |
| **Tài sản trùng lặp / không dùng đã dọn** | — | **21 tệp** *(5 normal trùng, 3 FBX Rally thừa, `CircuitRunoff.mat`, `MetropolisCrispSharpen.shader`, `.gitkeep` + `.meta`)* | **−42,3+ MiB trên đĩa** |

## 3. Hạn chế và lưu ý còn lại

- **Cảnh báo pre-baked collision (1.064 mesh)**: Unity 6000.6 báo các mesh baked chia ô (`Vỉa hè`, `Bó vỉa`, `Lề sỏi`, `Tường/Lưới trường đua`) và ~50 FBX địa vật chưa bật pre-baked collision; trình dựng hiện vẫn tự bake bình thường lúc build. Đây là cảnh báo tương thích phiên bản Unity tương lai (như đã ghi nhận tại [báo cáo cảnh báo build](BuildWarnings-Completion-Report.md)) và nên giữ nguyên tới đợt bake cảnh riêng.
- **Thử nghiệm thủ công cuối trên máy đích**: 34 ảnh chụp GameView/IMGUI xác minh hình ảnh và bố cục tự động, nhưng vẫn nên đo FPS trực tiếp và nghe bản phối âm thanh thực tế trên loa/tai nghe ở máy mục tiêu.
- **Khởi động Editor batchmode**: Log Unity Editor có ngoại lệ `UnityEditor.Search.SearchInit.IndexationOnStartup` và thông báo `Hidden/TerrainEngine/Splatmap/Diffuse-Base` mặc định của Unity 6000.6 khi chạy batchmode; không có lỗi runtime nào thuộc mã game.

Xem hướng dẫn chạy lại toàn bộ công cụ tại [Tools/README.md](README.md).
