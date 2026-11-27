# Công cụ Tesla Roadster

Chạy trong thư mục gốc dự án bằng PowerShell.

Nếu PowerShell báo không cho chạy script, gọi bằng `powershell -NoProfile -ExecutionPolicy Bypass -File .\Tools\<script>.ps1`.

```powershell
.\Tools\Audit-UnityProject.ps1
python .\Tools\Audit-AuroraReferences.py
.\Tools\Run-AuroraFullAudit.ps1
.\Tools\Run-AuroraFullAudit.ps1 -Suites @('Race','UiLifecycle')
.\Tools\Validate-Project.ps1
.\Tools\Review-Roadster.ps1 -GraphicsApi d3d11
.\Tools\Run-AuroraAudioRegression.ps1
.\Tools\Run-AuroraRaceResultsRegression.ps1
.\Tools\Run-AuroraCharacterReview.ps1 -Label After
.\Tools\Run-AuroraCharacterReview.ps1 -Label AfterPlayMode -PlayMode
.\Tools\Run-AuroraAirportReview.ps1
.\Tools\New-AuroraAirportContactSheet.ps1
python .\Tools\Build-Roadster2026.py --check
```

- **Audit** kiểm tra cấu trúc, metadata Unity và liên kết nội bộ.
- **Audit-AuroraReferences** đối chiếu GUID trong các tệp Unity đã tuần tự hóa với metadata của tài sản và package, để phát hiện tham chiếu bị mất. Chỉ đọc dự án.
- **Run-AuroraFullAudit** tạo một bản sao Unity riêng dưới `%LOCALAPPDATA%\Temp\opencode`, chạy lần lượt mười suite: map, cuộc đua, âm thanh, giao thông, vòng đời giao thông, vòng đời UI, xe, showroom, HUD và build Windows. Quét map kiểm tra script/mesh/vật liệu, va chạm địa hình, vòng đường, độ dốc và ba vị trí ngang đường tại các điểm lấy mẫu; đây là kiểm tra lấy mẫu, không thay thế lái thử toàn đảo. `-Suites MapRepair,Map` sửa có giới hạn trên fixture rồi kiểm chứng toàn bộ tuyến đường; MapRepair không ghi lên source project. Chỉ chép các asset hiện có được báo cáo `CHANGED_ASSET` về source sau khi đối chiếu hash `SOURCE_ASSET`, hash trước/sau và xác nhận `Outcome: PASS`. `-Suites Map` chỉ kiểm tra. Có thể kiểm tra lại cùng fixture bằng `-FixtureDirectory <đường-dẫn> -ReuseFixture`; script cập nhật bản sao từ nguồn, giữ cache và lưu log/báo cáo. Mã game và mã kiểm tra được chụp lại ở đầu lượt để việc chỉnh nguồn trong khi chạy không làm trộn phiên bản. Mỗi lượt chỉ cài một harness Play Mode để tránh các bài kiểm tra chạy chồng nhau.
- **Suites Traffic/TrafficLifecycle** kiểm tra riêng tránh vật cản trong cảnh thật và chuyển động/khởi tạo lại tuyến. Traffic quét hai vòng trường học/thư viện bằng probe thực của cả ba NPC; TrafficLifecycle đo bề rộng model nhập, thử các pha gặp nhau với footprint bảo thủ, giữ control tái hiện kẹt trước sửa và xác nhận cổng qua đường, dân số, tuyến tùy chỉnh cùng tính idempotent. Các bài thử chuyển động và quét scenery là hai phép kiểm tra riêng. `AuroraFullAudit.json` chỉ chứa các suite của lần gọi gần nhất; lưu lại trước khi chạy riêng một nhóm nếu cần giữ báo cáo tổng cũ.
- **Suite Hud** chụp GameView có giao diện thật trên fixture, kiểm tra cụm HUD theo chế độ và lưu báo cáo `AuroraHudVisualReview.txt`. Suite này mở Unity có đồ họa để ảnh bao gồm IMGUI; các suite còn lại chạy batch. **UiLifecycle** có thêm kiểm tra bố cục HUD, bộ đệm camera ở 512/600 va chạm và preset đồ họa mobile/desktop, gồm tùy chọn đã lưu một phần.
- **Validate** mở bản sao `MainScene` trong Play Mode và kiểm tra năm mẫu xe, góc lái theo thông số từng xe, vật liệu sơn và mâm, gai lốp địa hình, cửa/cánh gió Thrust, cùng âm thanh và listener.
- **Review** kiểm tra model, vật liệu, khe hở và chuyển động cửa trong Unity, rồi lưu ảnh xe trong thư mục thử nghiệm.
- **Aurora Audio Regression** tạo bản sao cô lập dưới `%LOCALAPPDATA%\Temp\opencode`, khởi chạy `MainScene` trong Play Mode và kiểm tra bốn chế độ đảo, audio signals, pause/map/settings, mưa/bão, xe, traffic và dọn dẹp. Kết quả cùng log giữ lại trong fixture. Kiểm tra tín hiệu không thay thế việc nghe thực tế; bộ chạy batch không giả lập thao tác chuột/scroll UI.
- **Aurora Race Results Regression** tạo fixture Unity riêng trong `%LOCALAPPDATA%\Temp\opencode` và kiểm tra xếp hạng theo thời gian về đích cho lưới 3/6 xe, lưu giữ kết quả sau khi xe khác hoàn tất, cùng việc mở bảng kết quả và dọn dẹp khi về sảnh. Log và báo cáo được giữ trong fixture để xem lại.
- **Aurora Character Review** kiểm tra sáu FBX đang cài trong game và chụp ảnh từ Unity với camera/ánh sáng cố định: chân dung, toàn thân, tay, giày, đi bộ, ngồi lái và góc nhìn thứ nhất. `-PlayMode` chạy thêm hoạt ảnh qua các khung hình thật, đổi ba tài xế, P/D/R, ga/phanh, co ngón tay và ẩn/hiện đầu. Hai lượt dùng cùng `FixtureDirectory` cần chạy tuần tự và thêm `-ReuseFixture` từ lượt thứ hai. Đây là studio cô lập dùng mã production; không phải ảnh chụp trực tiếp cảnh đảo.
- **New-AuroraCharacterContactSheets** ghép ảnh kiểm tra gốc thành các bảng đối chiếu, không chỉnh sửa ngoại hình hay ánh sáng. Truyền `-BeforeDirectory`, `-AfterDirectory`, `-AfterLabel` và `-OutputDirectory` theo các lượt Character Review.
- **Aurora Airport Review** nhập bộ sân bay vào một dự án Unity cô lập, tạo vật liệu/prefab/cảnh xem riêng và kiểm tra kích thước, UV, normals, ba LOD và va chạm mặt đường. Ảnh cùng báo cáo nằm trong `Art/AuroraIsland/Airport/Unity-Preview/`. Chỉ tài sản trong `Assets/05_DiaHinh/AuroraAirport/` được chép lại sau khi kiểm tra thành công.
- Trong Unity, **Aurora → Airport → Place airport into Aurora Island** đặt sân bay từ bộ prefab, chỉnh địa hình và dựng lại lưới đường cùng bản đồ GPS. Các ảnh bàn giao được chụp từ cảnh đảo bằng `TeslaRoadster.EditorTools.AuroraAirportIsland.RunBatch` với tham số `-auroraAirportIslandOutput`.
- **New-AuroraAirportContactSheet** ghép sáu góc Blender thành `Art/AuroraIsland/Airport/Airport-Contact-Sheet.png`; chạy sau khi hoàn tất render. Nguồn dựng là `Blender/build_aurora_airport.py`, hướng dẫn chi tiết ở [bộ sân bay](../Art/AuroraIsland/Airport/README.md).
- **build_aurora_characters.py** dựng và kiểm tra nhập lại cả sáu nhân vật từ nguồn Blender CC0 đã đóng gói trong dự án. Chạy `blender --background --python Tools/Blender/build_aurora_characters.py -- --output <thu-muc-dung>`; chỉ thêm `--install` khi muốn thay sáu FBX trong game và giữ nguyên `.meta`. Công cụ kiểm tra bộ xương 21 khớp, weights, kích thước, trạng thái bàn tay mặc định và bề mặt ngón tay ở hai mức co.
- **build_aurora_player_cars.py** xuất lại lưới Unity của ba xe địa hình và nạp hai Roadster nguyên bản vào tệp Blender. Chạy bằng `blender --background --python Tools/Blender/build_aurora_player_cars.py`.
- **Build-Roadster2026** dựng lại năm lưới Roadster Classic từ nguồn Python. Chạy `python .\Tools\Build-Roadster2026.py --check` để kiểm tra không ghi; mặc định chỉ ghi đè các tệp OBJ khi nội dung tạo ra khác bản hiện tại và giữ nguyên metadata Unity.

Validate và Review dùng thư mục Unity riêng và in đường dẫn kết quả khi chạy.

Khi gọi nhiều suite từ một tiến trình PowerShell mới, dùng `-Command` để truyền đúng mảng; ví dụ:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -Command "& '.\Tools\Run-AuroraFullAudit.ps1' -Suites @('Race','UiLifecycle')"
```

Tiến độ, kết quả nghiệm thu và giới hạn kiểm tra âm thanh được ghi tại [báo cáo bàn giao](Audio-Completion-Report.md).

Kết quả kiểm tra map, cuộc đua, giao thông, xe, UI và build được ghi tại [báo cáo đợt tiếp tục](Audit-Continuation-Report.md); [báo cáo snapshot cũ](Audit-Completion-Report.md) được giữ làm lịch sử.
