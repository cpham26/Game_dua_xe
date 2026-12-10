# Đảo Aurora

Dự án dùng Unity 6000.6.11f1. Mở `Assets/01_Canh/MainScene.unity` hoặc `Assets/01_Canh/AuroraIsland.unity` và bấm Play để vào **Sảnh trực tiếp trong thành phố** (`Phố ven vịnh`).

## Xuất game Windows

Trong Unity, mở **Tools → Aurora Island → Xuất game Windows**, chọn thư mục nếu cần rồi bấm **Xuất game**. Mỗi bản phát hành Windows 64-bit nằm trong một thư mục riêng, mặc định dưới `Builds`. Chạy `AuroraMetropolisDrive.exe` từ thư mục đó và giữ thư mục `AuroraMetropolisDrive_Data` cùng các tệp đi kèm khi chuyển game sang máy khác. [Ảnh đại diện Đảo Aurora](Assets/09_HinhAnh/AuroraGameIcon.png)

## Sảnh trực tiếp & Tùy biến xe tại chỗ

Ngay khi vào game, xe đậu trực tiếp trên đường phố Đảo Aurora giữa giao thông và cảnh quan thực tế. Kéo chuột trái trên vùng cảnh để xoay camera 360° quanh xe, nhấp đúp để đặt lại góc nhìn và cuộn chuột để thu phóng.

Mở **Tùy biến xe** ở sảnh để chỉnh Roadster Apex, Roadster Thrust, Jeep Ridge, Buggy Dune hoặc Monster Truck. Gara lưu riêng màu sơn, chất liệu, màu mâm, cùm phanh, độ tối kính và LED gầm cho từng xe. Roadster Thrust có thêm chế độ xem cửa nâng và cánh gió chủ động.

**Bắt đầu** mở màn chọn xe với năm mô hình 3D. Rê chuột lên thẻ để xem xe xoay nhẹ, rồi chọn chế độ chơi và tay đua. [Mẫu Blender của năm xe](Art/AuroraIsland/Aurora-Player-Cars.blend)

## 4 Chế độ chơi

1. **Đua trường đua** — Một vòng GP Aurora dài 6,95 km với 5 đối thủ cùng mẫu xe bạn chọn. Các tay đua khác nhau ở điểm phanh, tốc độ qua cua và cách tăng tốc.
2. **Đua đèo đất** — Chặng đường đất và sỏi Rừng Thông với 3 đối thủ. Các xe thiết lập khác nhau về tốc độ và độ bám. Chặng có cổng rally và rào ở hai đầu.
3. **Đua đường phố** — Một vòng gồm bốn phố ở Phố ven vịnh với 3 đối thủ. Giao thông thường tạm dừng trong chế độ này.
4. **Khám phá thành phố** — Tự do lái khắp Đảo Aurora và đặt đích trên bản đồ GPS 2D.

GPS theo dõi tiến độ dọc tuyến và hiển thị hướng đi, quãng đường còn lại và cờ đích trên bản đồ. Khi về đích, bảng kết quả hiện toàn bộ tay đua, bốn sector theo 1/4 quãng đường và cập nhật thời gian khi từng xe cán đích. Kỷ lục tốt nhất là một kỷ lục cho mỗi tuyến, kèm mẫu xe và độ khó đã lập kỷ lục; hồ sơ cũ chỉ có thời gian vẫn được đọc bình thường. Bấm **R** để dựng xe trong chặng. Xe rời đường đua được đưa về đoạn đường hợp lệ gần nhất. Nút **Đua lại** ở bảng kết quả bắt đầu lượt mới.

HUD phía trên đổi theo chế độ: khi đua, thời gian/đếm ngược, thứ hạng và tiến độ nằm trong một cụm; thông tin địa điểm và thời tiết được thu gọn cùng cụm khi bật la bàn. Khi khám phá, cụm này hiển thị địa điểm, hướng đi và thời tiết. Tắt la bàn vẫn giữ thông tin cuộc đua.

## Chọn tay đua

Sau khi chọn chế độ, chọn **Minh**, **Linh** hoặc **Khải** trên thẻ có mô hình 3D. Game nhớ tay đua dùng lần gần nhất. Trong xe, hai tay theo vô lăng, chân phải chuyển giữa ga và phanh, và tay phải gạt cần số khi xe đổi giữa P, D và R. Bấm **C** để đổi góc nhìn và xem tay đua từ trong cabin.

Bộ ngoại hình mới gồm ba tay đua và ba cư dân Duy, Lan, Khoa, với khuôn mặt, tóc, trang phục, bàn tay và giày được dựng lại. [Ảnh đối chiếu trước/sau từ Unity](Art/AuroraIsland/Character-Preview/Drivers-Portrait-BeforeAfter.png) · [Ảnh toàn thân](Art/AuroraIsland/Character-Preview/FullBody-BeforeAfter.png) · [Báo cáo kiểm tra nhân vật](Tools/Character-Completion-Report.md).

## Điều khiển, Góc nhìn, Đèn xe, Xi nhan, Phanh ABS & Nitro

- **W/S** hoặc **↑/↓**: Tăng tốc, phanh hoặc lùi xe. ABS tự nhả và tăng lại lực phanh ở từng bánh theo độ trượt. Biểu tượng ABS sáng khi hệ thống can thiệp.
- **A/D** hoặc **←/→**: Đánh lái (nhân vật tài xế 3D trong xe tự xoay vô lăng và di chuyển tay theo góc đánh lái thực tế).
- **Space**: Phanh hết lực bằng cả bốn bánh, có ABS. Khi xe đang tiến, **S/↓** cũng phanh hết lực rồi mới chuyển sang lùi sau khi gần dừng hẳn.
- **Shift (giữ)**: Kích hoạt **Nitro Boost** kèm hiệu ứng lửa ống xả, tăng góc nhìn FOV và rung ở tốc độ cao. Thanh năng lượng tự hồi nằm cạnh biểu tượng tia sét trên cụm đồng hồ.
- **Q / E**: Bật/tắt **Xi nhan trái / phải** với đèn LED hổ phách 3D ở 4 góc xe, phản chiếu ánh sáng trên mặt đường, mũi tên nháy trên cụm đồng hồ tốc độ và tự động tắt sau khi hoàn tất khúc cua.
- **Z**: Bật/tắt đèn cảnh báo khẩn cấp. Cả bốn góc xe và biểu tượng tam giác trên cụm đồng hồ nháy đồng bộ.
- **H**: Bấm còi xe khi đang lái.
- **C**: Chuyển **3 góc nhìn camera**:
  1. **Trong xe** (`Cockpit`): Góc nhìn thứ nhất từ vị trí mắt tài xế 3D với kính lái trong suốt, nhìn rõ đôi tay cầm vô lăng xoay thực tế và cụm đồng hồ sống động; kéo chuột để xoay đầu quan sát trong cabin, nhấp đúp để nhìn thẳng.
  2. **Trước đầu xe** (`Front`): Góc nhìn mũi xe thông thoáng sát mặt đường, cảm giác tốc độ & Nitro mạnh mẽ.
  3. **Phía sau xe** (`Rear` — mặc định): Góc nhìn bám đuôi tiêu chuẩn; kéo chuột trái để xoay 360° quanh xe, nhấp đúp để đặt lại.
- **L**: Bật/tắt **Đèn pha thực tế** (chiếu sáng mặt đường bằng hệ thống SpotLight xenon tầm xa, đèn hậu/phanh đỏ, đèn lùi trắng và tự động bật cùng **hệ thống đèn đường phố & đèn pha sân vận động** khi hoàng hôn, ban đêm, sương mù hoặc mưa bão).
- **R**: Dựng lại xe · **M**: Mở/đóng bản đồ · **P**: Mở Photo Mode khi lái/đi bộ · **Esc**: Đóng bảng chọn chế độ / bản đồ hoặc mở Cài đặt · **F3**: Bật/tắt bộ đếm FPS.

Minimap 2D nằm ở góc dưới trái. Bấm **M** hoặc nhấp minimap khi đang lái để mở bản đồ toàn đảo và tạm dừng xe. Trong chế độ **Khám phá**, nhấp vào đường hoặc địa danh (như **Sân vận động Tây Vịnh**) để đặt tuyến dẫn đường hổ phách bám sát mạng đường của đảo; chọn **Hủy tuyến** để xóa đích. Khi chưa có đích, chọn **Bắt đầu tour thắng cảnh** để lần lượt đi qua Bến cảng, Sân bay Aurora, Trường đua Aurora và Sân vận động Tây Vịnh. Tour chỉ tính thời gian khi xe chạy, có thể hủy hoặc chơi lại, và lưu một kỷ lục riêng.

Hai gương chiếu hậu hiển thị khi lái. Vào **Cài đặt → Giao diện & FPS → Hiển thị gương chiếu hậu** để bật hoặc tắt. Game ghi nhớ lựa chọn này.

Phanh được hiệu chỉnh riêng theo từng xe từ số liệu thử xe thực tế: mốc 100–0 km/h trên nhựa khô khoảng 32–33 m cho hai Roadster, 39 m cho Buggy, 44 m cho Jeep và 49 m cho Monster. Quãng đường tăng khi trời mưa, đi trên đất hoặc vừa đánh lái vừa phanh. Bật/tắt ABS trong **Cài đặt → Camera & Lái**. [Nguồn, phép tính và kết quả đo phanh](Tools/Braking-Calibration.md).

**Kiểm soát lực kéo (TCS)** điều chỉnh mô-men riêng ở cả bốn bánh trên năm mẫu xe; bánh quay trơn bị giảm lực, bánh còn bám đường vẫn kéo xe. Hệ thống tự điều chỉnh cho đường ướt/đất và đặc tính lốp từng xe, giảm cả lực Nitro khi cần. Vào **Cài đặt → Camera & Lái → Kiểm soát lực kéo (TCS) & cân bằng (ESP)** để bật/tắt; game ghi nhớ lựa chọn. Biểu tượng xe trượt màu hổ phách sáng khi đang can thiệp hoặc khi bạn đã tắt TCS/ESP; rê chuột lên biểu tượng để phân biệt.

Trong **Khám phá thành phố**, dừng xe rồi bấm **F** để xuống qua cửa cạnh ghế đang ngồi. Khi đi bộ, đến cạnh cửa muốn vào và bấm **F** để ngồi ghế tương ứng, hoặc bấm **G** để mở hay đóng riêng cửa đó. Xe đỗ khi ngồi ghế hành khách. Đứng gần cốp hoặc bửng và bấm **F** hoặc **G** để mở hay đóng. Dùng **WASD** hoặc phím mũi tên để đi, **Shift** để chạy, **Space** để nhảy, giữ **chuột phải** để xoay camera và bấm **M** để mở bản đồ.

Bấm **P** khi đang lái hoặc đi bộ trong chế độ Tự do để mở **Flycam chụp ảnh** và dừng mô phỏng. Dùng **WASD** để bay ngang, **Q/E** để hạ/nâng thẳng đứng, giữ **chuột phải** để đổi hướng nhìn và cuộn để tiến/lùi. **Shift** bay nhanh, **Ctrl** chỉnh góc chậm và **[ / ]** đổi tốc độ tạm thời. Bấm **F** để ngắm về xe hoặc nhân vật, **+/−** để chỉnh góc nhìn, **Z/X** để nghiêng và **H** để ẩn hoặc hiện giao diện căn ảnh. Chọn **Màn hình**, **1080p** hoặc **4K**, rồi bấm **Enter** hoặc **Chụp ảnh**. PNG được lưu trong `Application.persistentDataPath/Photos`. **Esc** hoặc **P** trở về game. Tốc độ bay, độ nhạy, đảo Y, độ phân giải và lưới 3×3 được lưu trong **Cài đặt → Camera & Lái**.

Góc nhìn màn hình chính giữ nguyên khi thả chuột. Kéo chuột trái để xoay quanh xe. Có thể đổi chiều ngang trong **Cài đặt → Camera & Lái**.

Roadster Apex và Roadster Thrust có hai ghế và cốp trước. Jeep Ridge có bốn cửa, bốn ghế và cốp sau. Buggy Dune có hai ghế và khoang động cơ phía sau. Monster Truck có hai ghế và thùng bán tải với bửng mở.

Chỉnh **Mật độ xe cộ trên đảo**, **Mật độ người dân trên đảo**, **Động vật trên đảo**, và **Cây xanh & cảnh quan bổ sung** trong **Cài đặt → Đồ họa**, cùng **Độ nhạy camera đi bộ** trong **Cài đặt → Camera & Lái**. Game ghi nhớ toàn bộ các lựa chọn này.

## Giao thông, Cư dân, Động vật & Cảnh quan sống động

- **18 mẫu xe đường bộ & 3 phương tiện biển/trời** (thêm Hatchback, Coupe, Convertible, Supercar, Minivan, Pickup với khoang lái trong suốt, nội thất vô lăng/ghế ngồi, màu sơn dân dụng đa dạng) cùng **tài xế 3D thực tế** (và người đội mũ bảo hiểm trên xe máy/xe đạp) xoay vô lăng, đạp bàn đạp và quan sát xung quanh theo thời gian thực.
- **Cư dân đông đảo & sinh hoạt ngoài trời**: mật độ đi bộ được mở rộng trên toàn đảo kèm phản ứng đời thường (chạy bộ buổi sáng, xem điện thoại, chụp ảnh siêu xe/cảnh vịnh, tránh người đi bộ, mở ô 3D khi trời mưa) cùng người dân ngồi ghế công viên, trò chuyện ở quảng trường/quán ven vịnh, chờ xe buýt và tập thể dục ngoài công viên.
- **8 loài động vật ngoài trời** (`Seagull`, `ParkPigeon`, `Dog_Golden`, `Dog_Shiba`, `Cat_Tabby`, `SikaDeer`, `Rabbit`, `Butterfly`) di chuyển tự do ngoài công viên, bờ biển và đồi cỏ với cơ chế loại trừ nhà cửa và mặt đường.
- **Rừng thông & cây nhiệt đới lay gió**: `Pine.fbx` được dựng lại tán kim đầy đặn an toàn LOD (12.684 tam giác), bổ sung cây phượng vĩ, chuông vàng, cây bàng, bụi hoa, dương xỉ ven biển và khóm hoa dại dựng qua `Graphics.DrawMeshInstanced` lay theo gió thời tiết.

Bấm **Esc** khi đang lái để mở **Cài đặt**, tạm dừng cuộc đua và làm mờ khung cảnh phía sau. Chọn **Về sảnh** để rời chế độ đang chơi, hoặc chọn **Hoàn tất** để chơi tiếp.

## Đồ họa

Máy tính mặc định dùng mức **Cao** khi chạy lần đầu hoặc khôi phục mặc định. Mức này dùng FXAA, bóng tới 110 m và tầm nhìn 90%. Trên thiết bị di động, mặc định là mức **Trung bình**. Người chơi đã lưu cấu hình có thể áp dụng lại một mức trong **Cài đặt → Đồ họa** để dùng các giá trị mới.

Mức **Thấp** dựng cảnh ở 80% độ phân giải, giữ bóng cứng gần xe và giảm tải cho gương chiếu hậu, địa hình và giao thông. Mức **Siêu cao** dựng cảnh ở độ phân giải đầy đủ, tăng độ nét và tầm nhìn của gương, nâng độ phân giải phản chiếu trên xe và bổ sung gợn sóng, bọt ven bờ. Có thể chọn riêng **Chi tiết mặt nước** trong tab **Đồ họa**. Game lưu lựa chọn này cùng cấu hình hiện tại.

Trong **Cài đặt → Ánh sáng & AA**, chỉnh **Bóng tiếp xúc & chiều sâu (SSAO)** để tăng chiều sâu ở chân người, gầm xe và góc tường. Hiệu ứng dùng độ sâu cảnh thật, chạy ở nửa độ phân giải và làm mượt theo độ sâu; kính, hạt mưa và HUD được vẽ sau lớp này. Mức **Cao** dùng SSAO Vừa; **Rất cao/Siêu cao** dùng SSAO Cao; **Thấp/Trung bình** tắt để giảm tải GPU.

Trong **Cài đặt → Đồ họa**, **Bám chân & chuyển động nhân vật** điều khiển bám bàn chân theo dốc/bậc thấp, giữ chân trụ khi đi, nghiêng thân khi tăng tốc hoặc đổi hướng và co gối khi tiếp đất. Tài xế có nhịp thở và phản ứng thân trên theo gia tốc thật trong khi tay vẫn theo vô lăng/cần số. **Bụi & nước bắn theo bước chân** tạo bụi trên nền đất và nước bắn trên mặt đường ướt, đồng bộ lúc đặt chân. Cả ba lựa chọn được lưu riêng và có thể khôi phục mặc định; mức đồ họa Thấp tắt hạt bước chân.

## Ngày đêm và thời tiết

Trong **Cài đặt → Thời tiết**, bật **Chu kỳ ngày đêm tự động** để đồng hồ chạy khi chơi. Một ngày trong game mặc định dài **2 giờ thực**, tương đương 5 giây thực cho một phút trong game. Bạn có thể chọn **1, 2, 4 hoặc 24 giờ thực** cho mỗi ngày trong game, hoặc chọn giờ bằng tay.

Mây trôi theo gió và dày lên khi mưa tới. Sương thay đổi theo khoảng cách và độ cao, hạt mưa tạo gợn trên mặt đường, và đường khô dần sau mưa. Tiếng sấm đến sau ánh chớp theo khoảng cách của cơn giông. Bạn có thể bật hoặc tắt riêng ánh chớp và hạt mưa trên kính lái ở tab **Thời tiết**.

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

Hệ thống giao thông & cư dân **vòng kín liên tục** (`AuroraStreetTraffic`, `AuroraTravellerVisuals`, `AuroraTrafficDriver`, `AuroraHarbourService`) giúp toàn bộ 21 phương tiện (18 mẫu đường bộ: xe đạp, xe tay ga, mô tô, hatchback, sedan, coupe, mui trần, siêu xe, SUV, minivan, bán tải, taxi, xe cảnh sát, xe giao hàng, xe cứu thương, xe buýt, xe tải, xe cứu hỏa cùng phà khách vịnh, tàu cá và trực thăng tuần tra) và 15 cư dân đi bộ luôn duy trì hành trình khép kín suốt vòng đời cảnh **không biến mất giữa chừng**, tuân thủ đèn tín hiệu ở 5 giao lộ, nhường đường tại nút giao và vạch qua đường, dừng trả khách ở nhà chờ xe buýt và chủ động giữ khoảng cách với xe của người chơi.

[Bộ tài sản 3D Đảo Aurora](Art/AuroraIsland/README.md) chứa các mẫu Blender và FBX. Ảnh dựng trong game: [toàn đảo](Assets/09_HinhAnh/Resources/AuroraMap/Overview.png), [phố ven vịnh](Assets/09_HinhAnh/Resources/AuroraMap/Town.png), [đèo đất Rừng Thông](Assets/09_HinhAnh/Resources/AuroraMap/Pass.png), [trường đua](Assets/09_HinhAnh/Resources/AuroraMap/Circuit.png) và [bến cảng](Assets/09_HinhAnh/Resources/AuroraMap/Harbour.png). [Báo cáo dựng map](Art/AuroraIsland/Map-Preview/Build-Report.txt) ghi lại hình học và các lượt kiểm tra.
