# Kiểm tra và sửa lỗi Đảo Aurora

Ngày cập nhật: 27/11/2026. Unity: 6000.6.5f1.

> Báo cáo này ghi lượt nghiệm thu trước khi nâng cấp mạng đường lên 68 tuyến và trước các bản sửa camera, hồi xe, tài nguyên UI/NPC cùng HUD theo chế độ. Các số liệu và hash bên dưới thuộc snapshot cũ, không xác nhận nguồn hiện tại. Xem [báo cáo đợt tiếp tục](Audit-Continuation-Report.md) để biết trạng thái nguồn mới.

## Các lỗi đã xử lý

- Hai đầu đèo đất giao với trục Bắc–Nam có mặt đường chồng cao, lề chắn làn và địa hình trồi. Tính lại cao độ sau bước ghép vành đai, tạo vùng giao phẳng, sửa có giới hạn chín mesh/terrain bake hiện có sau khi kiểm hash trên fixture. Giữ GUID, mesh fileID và scene.
- Bộ tra độ cao nền đường bỏ sót ảnh hưởng của phố có vỉa hè tại ranh giới ô không gian. Bán kính tra cứu hiện bao phủ toàn bộ dải chuyển tiếp nền đường.
- Hai vòng đi bộ Ven Vịnh Bắc/Thương mại Đông dùng chung vỉa hè ngược chiều. Chỉnh hướng khởi tạo cho scene hiện có và nguồn dựng mới; giữ đủ 57 cư dân.
- Nhánh quay về của tuyến trường học đối đầu với tuyến thư viện. Tách và bo góc nhánh trường học, giữ nguyên hai cổng qua đường và dân số; bản sửa áp dụng khi chạy scene đã lưu và khi dựng mới, không lặp lại trên dữ liệu đã sửa hoặc thay đổi tuyến tùy chỉnh.
- Kiểm tra collider thật còn phát hiện xung đột với cột đèn, đèn tín hiệu và hàng rào trường. Chỉ dịch nhánh thư viện trong đoạn x=2868–2916, đưa nhánh quay trường học ra khỏi hàng rào và tạo các đoạn vòng ngắn quanh bốn cột tín hiệu cùng mặt tiền cửa hàng. Giữ nguyên các đầu qua đường, metadata và đủ 57 người đi bộ; không nới điều kiện tránh vật cản hoặc bỏ collider khỏi kiểm tra.
- Waypoint cao tốc còn cao độ cũ sau sửa đèo. Cache độ cao mặt nhựa lúc khởi tạo giúp xe bám mặt đường hiện có, không raycast mỗi khung hình.
- Xe giữ ngay sau vạch đích khi mở kết quả chặn đối thủ hoàn tất. Đối thủ tiếp tục phân loại sau khi người chơi về đích, vẫn tránh các đối thủ khác. Kết quả giữ đúng thời gian và thứ hạng của người chơi.
- Reset/teleport, countdown, đổi mặt đường, wheel collider bị mất và vòng đời controller được sửa và kiểm tra với vật lý thật. Giữ động lượng khi `keepSpeed`, xóa động lượng khi hard reset.
- Bản đồ nhả quyền bắt chuột khi đóng, mất xe hoặc tắt camera. Pause khôi phục đúng time scale đã lưu.
- Nhạc/âm môi trường phát lại sau khi bật lại host audio, đồng thời tuân thủ trạng thái pause. Teardown không tự tạo lại dịch vụ và khôi phục listener của bên gọi.
- Dữ liệu GPS lỗi được kiểm tra trước khi dùng; trường hợp mạng hỏng không làm hỏng HUD. Hướng rẽ/quãng đường và vòng đời pan/zoom được kiểm tra độc lập.
- Mesh `TownPlots` có 36 tam giác với cạnh dài hơn 500 m. Chia nhỏ có giới hạn, giữ hình dạng, thuộc tính đỉnh và định danh asset; cạnh dài nhất còn 471,991 m và 128 phép thử va chạm bề mặt cũ đều đạt.
- Prefab máy bay gán một renderer vào hai `LODGroup`. Tái sử dụng nhóm do FBX importer tạo và giữ ba ngưỡng chuyển LOD; ba máy bay hiện có ba nhóm, 27 renderer riêng và không trùng quyền sở hữu.

## Kết quả đã xác minh

Lượt kiểm tra của snapshot cũ đã hoàn tất: cả 9/9 suite Map, Race, Audio, Traffic, TrafficLifecycle, UiLifecycle, Vehicle, Showroom và Build đều PASS, mã thoát 0 và không timeout. Đối chiếu tại thời điểm nghiệm thu ngày 27/11/2026 xác nhận 46 tệp mã production và chín harness của snapshot đó trùng hash với nguồn lúc ấy; bản Windows cũng trùng hash với tệp đã được kiểm tra khởi động.

| Phạm vi | Kết quả |
| --- | --- |
| Map | PASS: 63 tuyến, 43.044 mẫu làn vật lý; không thiếu mặt đường, chồng cao, địa hình trồi hoặc vật cản |
| Đua | PASS: cả ba chế độ; countdown/pause/reset/GPS, về đích, giữ kết quả, retry/lobby và đối thủ sau người chơi về đích |
| Audio | PASS: 302/302 kiểm tra; 23 dạng sóng, va chạm/rơi vật lý, đổi cảnh và vòng đời host; `leaks=0` |
| Traffic | PASS: 12.543 mẫu collider thật trên hai tuyến trường học/thư viện với cả ba profile Duy/Lan/Khoa, không điểm bị chặn; giữ 57 người đi bộ, 158 xe và ba dịch vụ bến cảng/máy bay |
| Traffic lifecycle | PASS: 15 nhóm; guard bề rộng nhập thật 0,5724 m được bao phủ bởi fixture 0,60 m; 24 pha nhập tuyến và sáu người đi bộ trường học không chồng lấn |
| UI lifecycle | PASS: 6 nhóm |
| Xe | PASS: 89 bước vật lý thật, reset/boost/grip/countdown/disable/recovery; 96 kiểm tra hình học lái độc lập |
| GPS độc lập | PASS: 17 nhóm, gồm so sánh đường ngắn nhất, pan/zoom, pointer và tuyến sân bay |
| Showroom | PASS: năm mẫu xe, vật liệu, cửa/cánh gió, clip/listener; 0 lỗi runtime |
| Metadata/tham chiếu | PASS: 0 thiếu `.meta`, 0 GUID trùng, 0 GUID không giải được trong 491 tệp, 0 link Markdown hỏng |
| Windows build | PASS: lượt build tổng cuối có 0 lỗi, 0 cảnh báo; khởi động, cửa sổ phản hồi, render sảnh 1920×1080 và thoát bình thường với mã 0. Build sạch riêng trước đó còn một cảnh báo prebake, xem giới hạn bên dưới |

## Bằng chứng và chạy lại

Fixture chính:

```text
C:\Users\chinh\AppData\Local\Temp\opencode\Aurora-FinalAudit-20261127
```

`AuroraFullAudit.json` hiện ghi đủ 9/9 suite PASS trong lượt chạy tổng cuối; nếu sau này chỉ chạy một số suite, tệp này chỉ chứa lượt chạy đó. Bản kết quả tổng đầu được giữ tại `Initial-Integrated-Results/AuroraFullAudit.json`, gồm cả lỗi guard bề rộng đã được phát hiện và sửa trong bộ kiểm tra. Các báo cáo riêng và `audit-<Suite>.log` nằm cùng thư mục. Ảnh map nằm trong `MapAuditViews`; bản Windows trong `AuditBuild/Aurora.exe`. `AuroraStandaloneSmoke.json` và `AuroraStandaloneSmoke.log` ghi lượt mở/đóng bản Windows; ảnh cửa sổ game trực tiếp là `AuroraStandaloneLobby.png`. Game áp dụng thiết lập 1920×1080, dù lệnh khởi động yêu cầu 1280×720; không coi ảnh này là kiểm chứng UI ở 720p.

Bằng chứng traffic riêng đã đạt nằm trong `Focused-Traffic-Passing/`. Lượt quét dùng probe production của từng model; các đầu qua đường cũng được kiểm tra riêng. Tuyến thư viện nguyên bản có 12 mẫu bị chặn với mỗi model, tuyến trường nguyên bản không bị vật cản tĩnh; điều này phân biệt lỗi tín hiệu có sẵn với lỗi đối đầu hoặc ảnh hưởng của bản sửa trung gian. Hai control đối đầu nguyên bản vẫn tái hiện kẹt, còn bản cuối đi liên tục và không có chồng lấn footprint đã cộng đệm.

Nhánh bắc cách tâm 1,45 m, lớn hơn tổng hai envelope bảo thủ `(0,60 + 0,08) × 2 = 1,36 m` đúng 0,09 m; nhánh nam giữ 1,70 m. Trong 24 pha nhập tuyến, quãng đi thấp nhất của mười giây cuối là 13,578 m; sáu người trên tuyến trường đi ít nhất 13,200 m trong cùng khoảng cuối. Đây là kiểm tra chuyển động bằng mã production với scenery probe tách riêng; quét collider native là kiểm tra độc lập, không phải bằng chứng lái/chạy xuyên suốt hai tuyến bằng đầu vào người thật.

`FinalSourceVerification.json` của snapshot cũ đối chiếu 711 tệp asset/settings ban đầu: chỉ hai tệp mã traffic/authoring được sửa trong vòng tiếp tục lúc đó; scene, metadata, mesh, prefab và thiết lập khác giữ nguyên. Toàn bộ 46 tệp production và chín harness trong snapshot tổng trùng hash với nguồn tại thời điểm nghiệm thu đó.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Tools\Run-AuroraFullAudit.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\Tools\Run-AuroraNavigationAuditRegression.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\Tools\Audit-UnityProject.ps1
python .\Tools\Audit-AuroraReferences.py
```

Mỗi lượt chụp mã game và mã kiểm tra cùng lúc, chạy từng harness Unity riêng và lưu hash nguồn. `MapRepair` là bước sửa chủ động trên fixture, không nằm trong lượt audit mặc định.

## Cảnh báo và giới hạn

- Build sạch riêng trước đó còn cảnh báo mesh collider chưa bật prebake trong thiết lập nguồn; bản Unity hiện tại vẫn tự bake lúc build. Lượt build tổng cuối trên fixture tái sử dụng ghi 0 cảnh báo, không chứng minh cảnh báo prebake đã được xử lý khi build sạch. Đây là cảnh báo tương thích phiên bản Unity tương lai.
- Các cảnh báo tam giác lớn `TownPlots` và LOD máy bay trùng đã được sửa và kiểm chứng bằng build riêng: 56 cảnh báo giảm còn một cảnh báo prebake nêu trên.
- Quét map là lấy mẫu, chưa thay thế lái thử mọi vị trí. Các thử nghiệm cuộc đua dùng GPS/đầu vào do fixture điều khiển.
- Kiểm tra âm thanh xác minh tín hiệu và nguồn phát, chưa đánh giá bản phối bằng tai nghe/loa. UI chưa được nghiệm thu thủ công đầy đủ với chuột, fullscreen, DPI và mọi độ phân giải.

[Chi tiết âm thanh và UI](Audio-Completion-Report.md) · [Kiểm chứng bản sửa cảnh báo build](BuildWarnings-Completion-Report.md) · [Hướng dẫn công cụ](README.md)
