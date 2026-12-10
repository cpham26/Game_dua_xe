# Công cụ Tesla Roadster

Chạy trong thư mục gốc dự án bằng PowerShell.

Nếu PowerShell báo không cho chạy script, gọi bằng `powershell -NoProfile -ExecutionPolicy Bypass -File .\Tools\<script>.ps1`.

```powershell
.\Tools\Audit-UnityProject.ps1
python .\Tools\Audit-AuroraReferences.py
.\Tools\Run-AuroraFullAudit.ps1
.\Tools\Run-AuroraFullAudit.ps1 -Suites @('Race','UiLifecycle')
.\Tools\Run-AuroraFullAudit.ps1 -Suites Braking
.\Tools\Run-AuroraFullAudit.ps1 -Suites Traction
.\Tools\Run-AuroraFullAudit.ps1 -Suites @('Realism','Walkaround','Weather','Photo')
.\Tools\Validate-Project.ps1
.\Tools\Review-Roadster.ps1 -GraphicsApi d3d11
.\Tools\Run-AuroraAudioRegression.ps1
.\Tools\Run-AuroraRaceResultsRegression.ps1
.\Tools\Run-AuroraTrafficAvoidanceRegression.ps1
.\Tools\Run-AuroraTrafficVisualReview.ps1
.\Tools\Run-AuroraNavigationAuditRegression.ps1
.\Tools\Run-AuroraMapImageRefresh.ps1
.\Tools\Run-AuroraPhotoModeRegression.ps1
.\Tools\Run-AuroraCharacterReview.ps1 -Label After
.\Tools\Run-AuroraCharacterReview.ps1 -Label AfterPlayMode -PlayMode
.\Tools\Run-AuroraAirportReview.ps1
.\Tools\New-AuroraAirportContactSheet.ps1
python .\Tools\Build-Roadster2026.py --check
```

- **Audit** kiểm tra cấu trúc, metadata Unity và liên kết nội bộ.
- **Audit-AuroraReferences** đối chiếu GUID trong các tệp Unity đã tuần tự hóa với metadata của tài sản và package, để phát hiện tham chiếu bị mất. Chỉ đọc dự án.
- **Run-AuroraFullAudit** mặc định chạy 16 suite trong một bản sao Unity riêng dưới `%LOCALAPPDATA%\Temp\opencode`, gồm animation/ánh sáng, vòng đời UI, Photo Mode, thời tiết, sảnh, HUD, đi bộ, xe, âm thanh, giao thông, vòng đời giao thông, đua, bản đồ, showroom, build và xuất Windows. Trước các suite, preflight chờ nhập đồng bộ 68 FBX cảnh quan và xác nhận scene đã lưu còn giải được tham chiếu tới nhà Corner Midrise; thời gian chờ nhập riêng cấu hình bằng `-ImportTimeoutSeconds` (mặc định 3.600 giây), không dùng chung timeout suite. Quét bản đồ kiểm tra script, mesh, vật liệu, va chạm địa hình, vòng đường, độ dốc và ba vị trí ngang đường tại các điểm lấy mẫu. `-Suites MapRepair,Map` sửa có giới hạn trong bản sao rồi kiểm chứng toàn tuyến. Chỉ chép các asset được báo cáo `CHANGED_ASSET` về dự án sau khi đối chiếu hash `SOURCE_ASSET`, hash trước và sau, cùng kết quả `Outcome: PASS`. Có thể dùng `-FixtureDirectory <đường-dẫn> -ReuseFixture` để giữ cache khi kiểm tra lại. Hãy dùng bản sao mới khi vừa xóa tài sản. Mã game và mã kiểm tra được chụp ở đầu lượt, rồi mỗi suite cài riêng mã kiểm tra Play Mode của mình.
- **Suites Traffic/TrafficLifecycle** kiểm tra riêng tránh vật cản trong cảnh thật và chuyển động/khởi tạo lại tuyến. Traffic quét hai vòng trường học/thư viện bằng probe thực của cả ba NPC; TrafficLifecycle đo bề rộng model nhập, thử các pha gặp nhau với footprint bảo thủ, giữ control tái hiện kẹt trước sửa và xác nhận cổng qua đường, dân số, tuyến tùy chỉnh cùng tính idempotent. Các bài thử chuyển động và quét scenery là hai phép kiểm tra riêng. `AuroraFullAudit.json` chỉ chứa các suite của lần gọi gần nhất; lưu lại trước khi chạy riêng một nhóm nếu cần giữ báo cáo tổng cũ.
- **Suite Hud** chụp GameView cùng IMGUI, kiểm tra cụm HUD theo chế độ và xác nhận cảnh đi qua bộ đệm dựng hình 70% và 85%. Ở 100%, camera giải phóng bộ đệm đó. **UiLifecycle** kiểm tra bố cục HUD, bộ đệm camera ở 512 và 600 va chạm, preset đồ họa mobile/desktop và việc lưu, nạp lại, khôi phục từng tùy chọn.
- **Suite Photo** (`Run-AuroraPhotoModeRegression.ps1`) mở Unity có đồ họa trong fixture riêng, kiểm tra gate theo chế độ, pause/restore từ timeScale khác 1, cài đặt mặc định/lưu/reset, camera tự do và va chạm, ẩn gương/HUD, PNG 1920×1080/3840×2160, lỗi ghi file, khôi phục RenderTexture và trạng thái xe sau khi thoát.
- **Suite Walkaround** chạy với `-Suites Walkaround` để kiểm tra từng cửa, ghế, góc nhìn hành khách, cốp và bửng trên năm mẫu xe. Suite kiểm tra cả va chạm người đi bộ, mật độ NPC và luồng trở về sảnh, đồng thời lưu ảnh xe vào `AuroraVehicleAccessReview` trong fixture.
- **Suite Realism** (`AuroraAnimationLightingRegression.cs`) kiểm tra lưu/nạp, hồ sơ cũ và khôi phục các tùy chọn SSAO/chuyển động/hạt bước chân; bám chân độc lập trên bậc 16 cm, chân trụ ở 30/120 FPS, trạng thái nhảy và hồi phục tiếp đất trên ba tay đua; hai bộ hạt bụi/nước giới hạn 96 hạt mỗi bộ; shader và chênh lệch pixel SSAO bật/tắt trên cảnh kiểm soát. Ảnh PNG nguyên gốc nằm trong `AuroraAnimationLightingReview` của fixture. Character Review Play Mode bổ sung ảnh và kiểm tra tay theo vô lăng trên các rig production.
- **Suite Weather** chạy với `-Suites Weather` để kiểm tra tốc độ đồng hồ, qua nửa đêm, đường khô dần, độ trễ tiếng sấm và các tùy chọn ánh chớp, mưa kính lái. Unity dựng bảy cảnh thật trong GameView và lưu PNG cùng báo cáo `AuroraWeatherVisualReview.txt` trong fixture.
- **Suite Lobby** chạy với `-Suites Lobby` để kiểm tra bố cục chế độ chơi, ảnh tĩnh của các thẻ, luồng chọn xe và tay đua, và chuyển động trên 15 mẫu NPC. GameView lưu ảnh ở 1280×720, 640×360 và 360×640 cùng báo cáo `AuroraLobbyVisualReview.txt`.
- **Suite Export** chạy với `-Suites Export` để kiểm tra biểu tượng và xuất bản phát hành Windows bằng cùng mã mà nút **Xuất game** sử dụng. Báo cáo nằm trong `AuroraExportAudit.txt` bên trong fixture.
- **Suite Braking** đo thời gian và quãng đường phanh thật của cả năm xe bằng WheelCollider/PhysX, đối chiếu S/Space, nhựa khô/ướt và đất; kiểm tra xe đứng yên khi giữ phanh. Suite Vehicle cũng chạy các phép đo này. [Nguồn và phép tính hiệu chỉnh ABS](Braking-Calibration.md).
- **Suite Traction** dùng cùng xe runtime/WheelCollider để đo 30 lượt đề-pa (5 xe × 3 mặt đường × bật/tắt TCS), so sánh độ quay trơn và tốc độ sau 3 giây. Kiểm tra thêm từng kênh, công tắc áp dụng ngay và reset. Suite Vehicle chạy cả Braking và Traction; UiLifecycle xác nhận mặc định, lưu/nạp và khôi phục công tắc TCS/ESP.
- **Validate** mở bản sao `MainScene` trong Play Mode và kiểm tra năm mẫu xe, góc lái theo thông số từng xe, vật liệu sơn và mâm, gai lốp địa hình, cửa/cánh gió Thrust, cùng âm thanh và listener.
- **Review** kiểm tra model, vật liệu, khe hở và chuyển động cửa trong Unity, rồi lưu ảnh xe trong thư mục thử nghiệm.
- **Aurora Audio Regression** tạo bản sao cô lập dưới `%LOCALAPPDATA%\Temp\opencode`, khởi chạy `MainScene` trong Play Mode và kiểm tra bốn chế độ đảo, audio signals, pause/map/settings, mưa/bão, xe, traffic và dọn dẹp. Kết quả cùng log giữ lại trong fixture. Kiểm tra tín hiệu không thay thế việc nghe thực tế; bộ chạy batch không giả lập thao tác chuột/scroll UI.
- **Aurora Race Results Regression** tạo fixture Unity riêng trong `%LOCALAPPDATA%\Temp\opencode` và kiểm tra xếp hạng theo thời gian về đích cho lưới 3/6 xe, lưu giữ kết quả sau khi xe khác hoàn tất, cùng việc mở bảng kết quả và dọn dẹp khi về sảnh. Log và báo cáo được giữ trong fixture để xem lại.
- **Aurora Traffic Avoidance Regression** (`Run-AuroraTrafficAvoidanceRegression.ps1`) chạy độc lập suite kiểm tra tránh vật cản, người đi bộ, NPC vòng kín và phương tiện bến cảng trên bản sao Unity riêng.
- **Aurora Traffic Visual Review** (`Run-AuroraTrafficVisualReview.ps1` + `AuroraTrafficVisualReview.cs`) tạo fixture Unity cô lập để kiểm tra hình học outward-normal `CarBodyPBR`, tư thế tài xế/người lái 3D (tay cầm vô lăng/ghi-đông, chân, mũ bảo hiểm, khoảng sáng trần) trên cả 18 phương tiện đường bộ và cảnh `AuroraIsland` trực tiếp, đồng thời xuất ảnh 1080p đối chiếu.
- **Aurora Navigation Audit Regression** (`Run-AuroraNavigationAuditRegression.ps1`) biên dịch thuần .NET cho mã định tuyến GPS và kiểm tra 17 nhóm đường ngắn nhất, pan/zoom, bắt chuột và kết nối sân bay mà không cần mở Unity.
- **Aurora Map Image Refresh** (`Run-AuroraMapImageRefresh.ps1`) dựng lại sáu ảnh minh họa bản đồ (`Town`, `Pass`, `Circuit`, `Harbour`, `Overview`, `Airport`) trong fixture cô lập sau khi đối chiếu hash snapshot nguồn.
- **AuroraVehicleAuditRegression.cs** là tệp kiểm tra độc lập hình học đánh lái Ackermann/4WS (`RoadsterTireDynamics.cs`), có thể biên dịch trực tiếp bằng trình biên dịch C# mà không cần mở Unity.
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
