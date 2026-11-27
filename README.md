# Đảo Aurora

Dự án dùng Unity 6000.6.5f1. Mở `Assets/01_Canh/MainScene.unity` hoặc `Assets/01_Canh/AuroraIsland.unity` và bấm Play để vào **Sảnh trực tiếp trong thành phố** (`Phố ven vịnh`).

## Sảnh trực tiếp & Tùy biến xe tại chỗ

Ngay khi vào game, xe đậu trực tiếp trên đường phố Đảo Aurora giữa giao thông và cảnh quan thực tế. Kéo chuột trái trên vùng cảnh để xoay camera 360° quanh xe, nhấp đúp để đặt lại góc nhìn và cuộn chuột để thu phóng.

Mở **Tùy biến xe** ở sảnh để chỉnh Roadster Apex, Roadster Thrust, Jeep Ridge, Buggy Dune hoặc Monster Truck. Gara lưu riêng màu sơn, chất liệu, màu mâm, cùm phanh, độ tối kính và LED gầm cho từng xe. Roadster Thrust có thêm chế độ xem cửa nâng và cánh gió chủ động.

**Bắt đầu** mở màn chọn xe với năm mô hình 3D. Rê chuột lên thẻ để xem xe xoay nhẹ, rồi chọn chế độ chơi và tay đua. [Mẫu Blender của năm xe](Art/AuroraIsland/Aurora-Player-Cars.blend)

## 4 Chế độ chơi

1. **Đua trường đua** — Một vòng GP Aurora dài 6,95 km với 5 đối thủ cùng mẫu xe bạn chọn. Các tay đua khác nhau ở điểm phanh, tốc độ qua cua và cách tăng tốc.
2. **Đua đèo đất** — Chặng đường đất và sỏi Rừng Thông với 3 đối thủ. Các xe thiết lập khác nhau về tốc độ và độ bám. Chặng có cổng rally và rào ở hai đầu.
3. **Đua đường phố** — Một vòng gồm bốn phố ở Phố ven vịnh với 3 đối thủ. Giao thông thường tạm dừng trong chế độ này.
4. **Khám phá thành phố** — Tự do lái khắp Đảo Aurora và đặt đích trên bản đồ GPS 2D.

GPS theo dõi tiến độ dọc tuyến và hiển thị hướng đi, quãng đường còn lại và cờ đích trên bản đồ. Khi về đích, bảng kết quả hiện toàn bộ tay đua và cập nhật thời gian khi từng xe cán đích. Bấm **R** để dựng xe trong chặng. Xe rời đường đua được đưa về đoạn đường hợp lệ gần nhất. Nút **Đua lại** ở bảng kết quả bắt đầu lượt mới.

HUD phía trên đổi theo chế độ: khi đua, thời gian/đếm ngược, thứ hạng và tiến độ nằm trong một cụm; thông tin địa điểm và thời tiết được thu gọn cùng cụm khi bật la bàn. Khi khám phá, cụm này hiển thị địa điểm, hướng đi và thời tiết. Tắt la bàn vẫn giữ thông tin cuộc đua.

## Chọn tay đua

Sau khi chọn chế độ, chọn **Minh**, **Linh** hoặc **Khải** trên thẻ có mô hình 3D. Game nhớ tay đua dùng lần gần nhất. Trong xe, hai tay theo vô lăng, chân phải chuyển giữa ga và phanh, và tay phải gạt cần số khi xe đổi giữa P, D và R. Bấm **C** để đổi góc nhìn và xem tay đua từ trong cabin.

Bộ ngoại hình mới gồm ba tay đua và ba cư dân Duy, Lan, Khoa, với khuôn mặt, tóc, trang phục, bàn tay và giày được dựng lại. [Ảnh đối chiếu trước/sau từ Unity](Art/AuroraIsland/Character-Preview/Drivers-Portrait-BeforeAfter.png) · [Ảnh toàn thân](Art/AuroraIsland/Character-Preview/FullBody-BeforeAfter.png) · [Báo cáo kiểm tra nhân vật](Tools/Character-Completion-Report.md).

## Điều khiển, Góc nhìn, Đèn xe, Xi nhan, Phanh ABS & Nitro

- **W/S** hoặc **↑/↓**: Tăng tốc, phanh hoặc lùi xe. ABS tự nhả và tăng lại lực phanh ở từng bánh theo độ trượt. Biểu tượng ABS sáng khi hệ thống can thiệp.
- **A/D** hoặc **←/→**: Đánh lái (nhân vật tài xế 3D trong xe tự xoay vô lăng và di chuyển tay theo góc đánh lái thực tế).
- **Space**: Phanh mạnh bằng cả bốn bánh, có ABS.
- **Shift (giữ)**: Kích hoạt **Nitro Boost** kèm hiệu ứng lửa ống xả, tăng góc nhìn FOV và rung ở tốc độ cao. Thanh năng lượng tự hồi nằm cạnh biểu tượng tia sét trên cụm đồng hồ.
- **Q / E**: Bật/tắt **Xi nhan trái / phải** với đèn LED hổ phách 3D ở 4 góc xe, phản chiếu ánh sáng trên mặt đường, mũi tên nháy trên cụm đồng hồ tốc độ và tự động tắt sau khi hoàn tất khúc cua.
- **Z**: Bật/tắt đèn cảnh báo khẩn cấp. Cả bốn góc xe và biểu tượng tam giác trên cụm đồng hồ nháy đồng bộ.
- **H**: Bấm còi xe khi đang lái.
- **C**: Chuyển **3 góc nhìn camera**:
  1. **Trong xe** (`Cockpit`): Góc nhìn thứ nhất từ vị trí mắt tài xế 3D với kính lái trong suốt, nhìn rõ đôi tay cầm vô lăng xoay thực tế và cụm đồng hồ sống động; kéo chuột để xoay đầu quan sát trong cabin, nhấp đúp để nhìn thẳng.
  2. **Trước đầu xe** (`Front`): Góc nhìn mũi xe thông thoáng sát mặt đường, cảm giác tốc độ & Nitro mạnh mẽ.
  3. **Phía sau xe** (`Rear` — mặc định): Góc nhìn bám đuôi tiêu chuẩn; kéo chuột trái để xoay 360° quanh xe, nhấp đúp để đặt lại.
- **L**: Bật/tắt **Đèn pha thực tế** (chiếu sáng mặt đường bằng hệ thống SpotLight xenon tầm xa, đèn hậu/phanh đỏ, đèn lùi trắng và tự động bật cùng **hệ thống đèn đường phố & đèn pha sân vận động** khi hoàng hôn, ban đêm, sương mù hoặc mưa bão).
- **R**: Dựng lại xe · **M**: Mở/đóng bản đồ · **Esc**: Đóng bảng chọn chế độ / bản đồ hoặc mở Cài đặt · **F3**: Bật/tắt bộ đếm FPS.

Minimap 2D nằm ở góc dưới trái. Bấm **M** hoặc nhấp minimap khi đang lái để mở bản đồ toàn đảo và tạm dừng xe. Trong chế độ **Khám phá**, nhấp vào đường hoặc địa danh (như **Sân vận động Tây Vịnh**) để đặt tuyến dẫn đường hổ phách bám sát mạng đường của đảo; chọn **Hủy tuyến** để xóa đích.

Bấm **Esc** khi đang lái để mở **Cài đặt**, tạm dừng cuộc đua và làm mờ khung cảnh phía sau. Chọn **Về sảnh** để rời chế độ đang chơi, hoặc chọn **Hoàn tất** để chơi tiếp.

## Âm thanh

Mỗi mẫu xe có tiếng động cơ riêng, đổi cao độ và âm lượng theo ga và tốc độ. Nitro có ba âm riêng cho lúc bật, giữ và nhả. Game có nhạc nền điện tử 120 BPM, âm báo đếm ngược, xuất phát, các mốc tiến độ và về đích, cùng hiệu ứng giao diện, xi nhan, còi, va chạm và tiếp đất. Lớp âm môi trường gồm tiếng sóng nhẹ, gió, mưa và sấm. Trong **Cài đặt → Âm thanh**, chỉnh và lưu riêng âm lượng tổng, nhạc, hiệu ứng, động cơ và môi trường. Âm thanh trong cảnh tạm dừng cùng game. Âm giao diện vẫn phát khi mở bảng Cài đặt.

[Báo cáo bàn giao và kết quả kiểm tra âm thanh](Tools/Audio-Completion-Report.md) ghi lại trạng thái công việc, cách kiểm tra lại và giới hạn nghiệm thu.

Xem thêm [công cụ kiểm tra xe](Tools/README.md).

[Báo cáo tiếp tục sửa lỗi, tối ưu và gộp HUD](Tools/Audit-Continuation-Report.md) ghi các bản sửa, trạng thái kiểm tra Unity và cách chạy lại. [Báo cáo nghiệm thu snapshot cũ](Tools/Audit-Completion-Report.md) được giữ làm lịch sử.

## Sân bay Aurora

Sân bay nằm ở đồng bằng phía đông nam đảo, có đường băng 2.200 × 45 m và đường vào dài khoảng 2,1 km nối với vành đai ven biển. Trong **Khám phá**, mở bản đồ bằng **M** và chọn **Sân bay Aurora** để lấy đường tới nhà ga. Bản đồ hiển thị riêng khu đường băng và tuyến xe tới nhà ga.

[Nguồn Blender và ảnh chụp trong bản đồ](Art/AuroraIsland/Airport/README.md)

## Thế giới Đảo Aurora

Đảo có trục Bắc–Nam, **Đường vành đai ven biển Aurora** khép kín dài `37,36 km` ôm trọn chu vi đảo với hộ lan thép 3D đoạn sườn dốc, hàng cọ/thông ven biển và đèn chiếu sáng; mạng phố ven vịnh phủ bục liên tục sát mép vỉa hè với **16 loại cửa hàng chuyên biệt không lặp lại trong cùng khu phố** kết hợp **4 mẫu nhà ở ven biển**, khu thương mại **Aurora Plaza**, **Trung tâm hội nghị ven vịnh**, **Bến cảng & Hải đăng Aurora** có cầu tàu vươn ra vịnh, **Khu thể thao Tây Vịnh** (nâng cấp chi tiết gồm Sân vận động Tây Vịnh với mặt cỏ kẻ vạch FIFA, khung thành có lưới, băng ghế huấn luyện, biển LED quanh sân, đường chạy 8 làn, lối đi cầu thang khán đài, hộp VIP kính, 2 màn hình Jumbotron lớn, mái giàn thép và 4 cột đèn pha chiếu sáng ban đêm; Nhà thi đấu đa năng mái vòm khung thép; Trung tâm thể thao dưới nước mái 3 sóng có hồ bơi Olympic nhìn xuyên qua mặt kính cùng 14 nhà vườn), ba công viên công cộng lớn (**Công viên Trung tâm Aurora**, **Công viên Học đường**, **Công viên Ven Vịnh**) cùng 20 vườn hoa nội khu; vòng **Đèo đất Rừng Thông** rộng 10,4 m với mặt đường đất nện có vệt bánh xe tự nhiên, kè đá taluy và cổng rally, hơn 1.600 cây thông/bóng mát và **Trạm dừng chân & Đài vọng cảnh**; cùng **Trường đua Aurora** dài 6,95 km rộng 22 m có tường bao bảo vệ liên tục, lưới chắn mảnh vỡ, gờ cua đỏ–trắng, làn pit riêng, cổng xuất phát, ba khán đài chính, tháp điều hành và bốn xưởng pit.

Hệ thống giao thông & cư dân **vòng kín liên tục** (`AuroraStreetTraffic`, `AuroraTravellerVisuals`, `AuroraHarbourService`) giúp toàn bộ phương tiện đường bộ (xe đạp, xe tay ga, mô tô, sedan, SUV, taxi, xe cảnh sát, xe giao hàng, xe cứu thương, xe buýt, xe tải, xe cứu hỏa), người đi bộ (Duy, Lan, Khoa), phà khách vịnh, tàu cá và trực thăng tuần tra luôn duy trì hành trình khép kín suốt vòng đời cảnh **không biến mất giữa chừng**, tuân thủ đèn tín hiệu ở 5 giao lộ, nhường đường tại nút giao và vạch qua đường, dừng trả khách ở nhà chờ xe buýt và chủ động giữ khoảng cách với xe của người chơi.

[Bộ tài sản 3D Đảo Aurora](Art/AuroraIsland/README.md) chứa các mẫu Blender và FBX. Ảnh dựng trong game: [toàn đảo](Assets/09_HinhAnh/Resources/AuroraMap/Overview.png), [phố ven vịnh](Assets/09_HinhAnh/Resources/AuroraMap/Town.png), [đèo đất Rừng Thông](Assets/09_HinhAnh/Resources/AuroraMap/Pass.png), [trường đua](Assets/09_HinhAnh/Resources/AuroraMap/Circuit.png) và [bến cảng](Assets/09_HinhAnh/Resources/AuroraMap/Harbour.png). [Báo cáo dựng map](Art/AuroraIsland/Map-Preview/Build-Report.txt) ghi lại hình học và các lượt kiểm tra.
