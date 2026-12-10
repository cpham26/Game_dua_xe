# Hiệu chỉnh phanh ABS và kiểm soát lực kéo — 01/12/2026

Các xe trong game là mẫu hư cấu. Số liệu dưới đây dùng để chọn hiệu suất hợp lý theo nhóm xe, không khẳng định game mô phỏng đúng một mẫu xe thương mại.

## Nguồn và phép tính

Đã đối chiếu các bài đo độc lập của Car and Driver:

| Xe tham khảo | Phép đo công bố | Quy đổi mét | Gia tốc chậm dần trung bình | 100–0 km/h tương đương | Thời gian 100–0 ước tính |
| --- | --- | --- | --- | --- | --- |
| [Porsche 911 GT3 RS 2023](https://www.caranddriver.com/reviews/a44903120/2023-porsche-911-gt3-rs-test/) | 70–0 mph: 133 ft | 40,54 m | 1,231 g | 31,94 m | 2,30 s |
| [Jeep Wrangler V6 2018](https://www.caranddriver.com/jeep/wrangler) | 70–0 mph: 191 ft | 58,22 m | 0,857 g | 45,87 m | 3,30 s |
| [Ford F-150 Raptor R 2024](https://www.caranddriver.com/reviews/a60814278/2024-ford-f-150-raptor-r-drive/) | 70–0 mph: 219 ft | 66,75 m | 0,748 g | 52,60 m | 3,79 s |

70 mph = 112,65408 km/h = 31,2928 m/s; 1 ft = 0,3048 m. Với tốc độ ban đầu `v` tính bằng m/s và quãng đường phanh `d` tính bằng mét:

```text
a = v² / (2d)
t = v / a = 2d / v
d_100 = (100 / 3,6)² / (2a)
```

**Thời gian không phải giá trị công bố trực tiếp.** Bảng quy về 100 km/h theo giả định gia tốc chậm dần trung bình không đổi. Bài đo Porsche còn công bố 100–0 mph (160,93–0 km/h) trong 251 ft = 76,50 m; Ford là 436 ft = 132,89 m. Khí động học và độ bám thay đổi theo tốc độ nên các mốc quy đổi dùng để hiệu chỉnh, sau đó phải đo lại bằng vật lý game. Không cộng thời gian phản ứng của tài xế.

[Quy trình đo của Car and Driver](https://www.caranddriver.com/features/a32018270/how-we-test-cars/) dùng GPS VBOX, phanh trên đường thử khép kín và lấy lượt tốt thứ hai trong sáu lần phanh 70–0 mph. Lốp thể thao và lốp địa hình có hiệu suất khác nhau; tăng mô-men phanh đơn thuần không giúp vượt giới hạn bám của lốp.

Theo [tài liệu WheelFrictionCurve của Unity](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/WheelFrictionCurve.html), lực lốp tăng tới đỉnh rồi giảm khi trượt nhiều. Bộ ABS sử dụng tốc độ bánh hiện tại, mẫu slip native và các ngưỡng đỉnh/tiệm cận của đường cong từng loại lốp; không chỉ dựa vào một ngưỡng cố định cho mọi xe.

## Mốc của game

| Xe | Mục tiêu đường khô 100–0 km/h | Thời gian tương đương | Gia tốc mục tiêu |
| --- | --- | --- | --- |
| Roadster Apex | 33 m | 2,38 s | 1,192 g |
| Roadster Thrust | 32 m | 2,30 s | 1,229 g |
| Jeep Ridge | 44 m | 3,17 s | 0,894 g |
| Buggy Dune | 39 m | 2,81 s | 1,008 g |
| Monster Truck | 49 m | 3,53 s | 0,803 g |

Hai Roadster bám sát nhóm xe thể thao dùng lốp hiệu suất cao. Jeep và Monster được chọn nhỉnh hơn các xe địa hình tham khảo để phù hợp bộ phanh hiệu suất cao trong game. Buggy là mức thiết kế cho khung nhẹ/lốp rally của game, không lấy từ phép đo một buggy thương mại. Mô-men phanh từng bánh tính theo gia tốc mục tiêu, tải bánh thực và bán kính lốp; cùng hiệu suất chậm dần, xe nặng và lốp lớn cần nhiều mô-men hơn.

ABS bốn kênh dùng đỉnh đường cong lốp của chính xe để xác định ngưỡng trượt, nhả khi gần bó cứng và tăng áp lại sau khi bánh hồi phục. Giới hạn cũ `0,78 × tải × độ bám × bán kính` không dùng hiệu suất từng mẫu xe; ngưỡng trượt cũ 0,12 cũng nhả phanh trước đỉnh lốp 0,35/0,42. S và Space đều yêu cầu phanh dịch vụ hết lực; S chỉ chuyển sang lùi sau khi đã gần đứng yên.

Trace từng bước PhysX cho thấy quán tính bánh quá thấp so với tải xe gây dao động tốc độ bánh và ABS nhả lặp lại, nhất là lúc giảm xuống dưới khoảng 50 km/h. Khối lượng quán tính hiệu dụng của WheelCollider nay có ngưỡng tối thiểu theo khối lượng xe để bao gồm cả phần truyền động phản xạ. Việc tăng substep đơn thuần không cải thiện phép đo nên không giữ thay đổi đó. Vẫn dùng bước vật lý game 0,02 giây và cấu hình substep cũ.

Đường ướt, đường đất, độ trượt ngang và số bánh tiếp đất tiếp tục giới hạn lực phanh. Phanh kết hợp mô-men WheelCollider và phần hỗ trợ bị giới hạn tại trọng tâm; không bổ sung lực dừng khi xe ở trên không. Tùy chọn **Cài đặt → Camera & Lái → Chống bó cứng phanh (ABS)** tiếp tục điều khiển hệ thống và lưu bằng `AuroraGameSettings`.

## Kiểm soát lực kéo (TCS)

TCS dùng cùng bốn WheelCollider và tính riêng từng bánh. Tốc độ vòng lốp được đối chiếu tốc độ tại điểm tiếp xúc theo chiều mô-men đang yêu cầu, nên hỗ trợ cả tiến và lùi. Hệ thống giảm nhanh mô-men khi quay trơn và trả lại từ từ khi lốp bám lại; bánh đang bám không bị cắt đồng loạt theo bánh trượt. Mô-men cũng bị giới hạn theo tải bánh, độ bám mặt đường, bán kính và phần bám còn lại khi vào cua. Bánh mất tiếp xúc chỉ nhận một phần nhỏ mô-men để hạn chế quay vọt trước khi tiếp đất.

Ngưỡng trượt của Roadster, Jeep, Buggy và Monster được đặt riêng; trên đất cho phép quay trơn nhiều hơn nhựa, đường ướt can thiệp sớm hơn. Phần lực đẩy Nitro nhận cùng mức giảm của các bánh đang tiếp đất. ESP chỉ bổ sung ổn định thân xe khi có ít nhất hai bánh tiếp xúc.

Giữ công tắc sẵn có **Kiểm soát lực kéo (TCS) & cân bằng (ESP)**, mặc định bật và dùng khóa lưu `AuroraSettings.TractionControl`. Không tạo khóa trùng hoặc thay lựa chọn của hồ sơ cũ. Khi khôi phục mặc định, TCS/ESP bật lại. Biểu tượng hổ phách báo đang can thiệp hoặc đã tắt, và tooltip phân biệt hai trạng thái. Reset/đổi xe/về sảnh xóa mức giảm lực và thời gian giữ đèn cũ.

## Kiểm chứng

```powershell
.\Tools\Run-AuroraFullAudit.ps1 -Suites Braking
.\Tools\Run-AuroraFullAudit.ps1 -Suites Traction
```

Suite dùng chính xe runtime và bốn WheelCollider trong Play Mode, mặt phẳng thử dài 1.400 m, mô phỏng PhysX thật và đầu vào được tiêm qua controller. Đo riêng 50/100/160–0 km/h trên nhựa khô (thêm 200–0 cho hai Roadster), S/Space ở 100 km/h, nhựa ướt với hệ số bám 0,78 và đường đất ở 100 km/h; kiểm tra thời gian, quãng đường, độ ổn định và giữ xe sau khi dừng. Ngưỡng kết thúc phép đo là tốc độ ngang dưới 0,1 m/s (0,36 km/h).

Lượt chuẩn ban đầu dùng cấu hình phanh trước khi hiệu chỉnh, trong fixture Unity riêng. Cả bốn bánh vẫn tiếp xúc và xe dừng ổn định; tuy vậy, kết quả 100–0 khô dài hơn mục tiêu đáng kể:

| Xe trong game | Trước hiệu chỉnh: 100–0 km/h | Mục tiêu khô |
| --- | --- | --- |
| Roadster Apex | 71,00 m · 5,30 s | 33 m · 2,38 s |
| Roadster Thrust | 70,76 m · 5,36 s | 32 m · 2,30 s |
| Jeep Ridge | 54,77 m · 4,58 s | 44 m · 3,17 s |
| Buggy Dune | 41,15 m · 3,14 s | 39 m · 2,81 s |
| Monster Truck | 62,06 m · 5,22 s | 49 m · 3,53 s |

Lượt sau hiệu chỉnh **Braking: PASS**, Unity 6000.6.11f1, bước vật lý 0,02 s:

| Xe | Nhựa khô 100–0 | Nhựa ướt 100–0 | Đất khô 100–0 |
| --- | --- | --- | --- |
| Roadster Apex | **32,39 m · 2,42 s** | 41,65 m · 3,08 s | 62,47 m · 4,54 s |
| Roadster Thrust | **31,42 m · 2,34 s** | 40,41 m · 2,98 s | 62,62 m · 4,54 s |
| Jeep Ridge | **43,31 m · 3,16 s** | 55,75 m · 4,04 s | 53,85 m · 3,88 s |
| Buggy Dune | **38,31 m · 2,80 s** | 49,30 m · 3,58 s | 49,58 m · 3,58 s |
| Monster Truck | **48,29 m · 3,50 s** | 62,12 m · 4,46 s | 57,03 m · 4,10 s |

S và Space cho kết quả tương đương; cả năm xe giữ đủ bốn tiếp xúc và đứng yên khi giữ Space. Thử kích thích khóa bánh xác nhận bốn kênh nhả và tăng lại mô-men trong 0,1 s sau khi bánh phục hồi; công tắc ABS áp dụng ngay; phanh khi lùi cũng được kiểm tra. Xe ở trên không không bị lực trợ phanh dừng ngang. Việc đèn ABS không sáng suốt một lượt dừng là hợp lệ: đèn chỉ báo khi có nhả áp, không báo chỉ vì ABS đang được bật.

**Traction: PASS** cho 30 lượt đề-pa và các kênh riêng. Ví dụ trên đường ướt, Apex đạt 87,71 km/h sau 3 s khi bật TCS, so với 76,92 km/h khi tắt; chỉ số quay trơn dư giảm từ 28,293 xuống khoảng 0,002–0,003 giữa các lượt. Chỉ số này là tích phân phần tỷ lệ quay trơn vượt 0,35, lấy trung bình bốn bánh, không phải phần trăm độ bám. Xe địa hình có thể tăng tốc hiền hơn khi bật TCS; cả 15 cặp đều giữ ít nhất 80% tốc độ đề-pa không kiểm soát và hạn chế quay trơn. Bài thử từng kênh xác nhận cả chiều lùi và việc giới hạn bánh đang ở trên không.

**UiLifecycle: PASS**: tùy chọn ABS và TCS áp dụng, lưu, nạp lại và khôi phục mặc định; hồ sơ thiếu khóa vẫn mặc định bật. Bộ test round-trip cũ thiếu mẫu kiểm tra số cho `AmbientOcclusionQuality`; đã bổ sung mẫu hợp lệ để chạy trọn bộ và đạt PASS, không thay hành vi SSAO của game.

**Race: PASS**: giữ phanh trước xuất phát, nhả khi GO, ba chế độ đua, hồi xe, trạng thái về đích và về sảnh đều qua kiểm tra. Biên dịch C# runtime bằng `dotnet build Assembly-CSharp.csproj --no-restore --verbosity quiet`: 0 lỗi, 0 cảnh báo.

**Vehicle: PASS** ở lượt cuối, 15.375 bước PhysX có kiểm soát: gồm toàn bộ đo phanh/TCS, tiến/lùi, bánh trên không, chuyển mặt đường, reset/teleport, đếm ngược, disable/enable, thiếu bánh, hồi xe bị chặn và độ ổn định khi dừng của cả năm mẫu. Đã đối chiếu SHA-256 của mã xe và giao diện trong fixture với mã dự án đang bàn giao. Báo cáo đầy đủ được giữ riêng tại `audit-Vehicle.txt`; các phép thử dùng bộ điều khiển production với đầu vào tiêm, không giả lập thiết bị bàn phím vật lý.

Fixture và log đo: `%LOCALAPPDATA%\Temp\opencode\Aurora-Braking-20261201` (`audit-Braking.log`, `audit-Traction.log`, `AuroraBrakeTrace.csv` và snapshot/hash mã nguồn). Toàn bộ phép thử là trên mặt phẳng cô lập; không coi các số này là đo phanh trên dốc, vừa ôm cua vừa phanh hoặc thời gian phản ứng người chơi.
