# Bàn giao âm thanh và kiểm tra Đảo Aurora

Ngày cập nhật: 27/11/2026.

Bộ âm thanh hiện tại có 23 clip tổng hợp trong Unity. Năm mẫu xe có tiếng động cơ riêng, Nitro có ba âm cho lúc bật, giữ và nhả, và nhạc điện tử lặp theo chu kỳ 16 giây ở 120 BPM. Các âm báo cuộc đua, hiệu ứng xe và âm môi trường cũng được dựng lại.

Bản hiện tại đạt **302/302 kiểm tra tự động trong Unity Play Mode**, gồm va chạm vật lý, tạm dừng, đổi cảnh và tắt/bật host âm thanh. Tiếng lốp, trượt bánh, chuyển số, tiếng chim tổng hợp và lớp âm theo khoảng cách xe giao thông đã được loại khỏi bộ âm.

Trạng thái: đã hoàn thành vòng sửa và kiểm tra lại âm thanh/giao diện. Lượt mới không có mục FAIL và không rò đối tượng khi thoát Play Mode (`leaks=0`).

## Phạm vi

Tiếp tục công việc từ phiên chat bị gián đoạn: bổ sung âm thanh trong game, rà lỗi gameplay/bản đồ/giao diện, sửa các lỗi xác nhận được và kiểm tra độc lập trước khi bàn giao.

## Các phần đã triển khai

- Ngân hàng âm thanh tổng hợp khi chạy game: năm động cơ, Nitro, còi, xi nhan, công tắc đèn, nhạc nền, sóng biển, gió, mưa và sấm.
- Âm báo giao diện, đếm ngược, xuất phát, checkpoint và về đích.
- Âm va chạm đáng kể và tiếp đất mạnh, cùng ngưỡng kích hoạt, thời gian chống phát lặp và bảo vệ khi spawn/teleport/reset. Ngân hàng hiện có 23 clip.
- Năm nhóm âm lượng trong **Cài đặt → Âm thanh**: tổng, nhạc, hiệu ứng, động cơ và môi trường; lưu qua PlayerPrefs.
- Quản lý nguồn âm và AudioListener qua chuyển cảnh; tạm dừng âm thanh thế giới cùng game, giữ đường âm giao diện khi mở bảng tạm dừng.
- Tăng chiều cao nội dung tab giao diện để điều khiển la bàn cuối tab không bị cắt.
- Bộ kiểm thử Play Mode trên bản sao riêng ngoài thư mục dự án.
- Sửa kiểm tra showroom nhận diện sai dịch vụ âm thanh runtime: dùng `AuroraAudioSystem.Current` để quan sát dịch vụ đã khởi tạo, thay cho phép tìm loại đối tượng vốn bỏ qua host `DontSave`. Bài kiểm tra không tự tạo dịch vụ để che lỗi khởi động.

## Vòng sửa sau rà soát độc lập

Các lỗi đã sửa và có kiểm tra hồi quy:

1. Các voice hiệu ứng dùng chung transform, khiến âm thanh đang phát bị di chuyển bởi cue tiếp theo hoặc click UI.
2. Xử lý nối vòng áp dụng nhầm cho âm một lần, làm hỏng phần cuối cue.
3. Ngưỡng thay đổi slider bỏ qua thao tác kéo từ mức rất nhỏ về đúng 0.
4. Trạng thái tiếp xúc và âm tiếp đất còn giữ dữ liệu cũ sau reset/teleport; các lớp âm lốp/trượt đã được bỏ khỏi bản hiện tại.
5. Thêm gợi ý còi làm ẩn toàn bộ thanh gợi ý tại 1366×768, UI scale 1.25.
6. Dọn dịch vụ âm thanh có thể bị xe tự tạo lại dịch vụ và làm mất trạng thái listener của bên gọi.
7. Nhạc và ba vòng âm môi trường không phát lại sau khi host bị tắt/bật.
8. Camera bị tắt hoặc mất xe khi đang kéo bản đồ vẫn giữ quyền bắt chuột.

Voice hiệu ứng có transform riêng; cue một lần giữ phần kết thúc về 0; slider nhận chính xác 0/1; thanh gợi ý bọc dòng và có scroll khi chật. Dịch vụ khôi phục listener của bên gọi, không tự tái tạo trong teardown. Các vòng nền khởi động lại khi host hoạt động và thế giới hết pause. Đóng bản đồ luôn nhả pointer và khôi phục time scale đã lưu.

## Kết quả kiểm tra

- `Tools/Audit-UnityProject.ps1`: PASS; không thiếu `.meta`, không trùng GUID trong Assets, không có liên kết Markdown nội bộ bị hỏng.
- Audio Play Mode: **302/302 PASS**, 23/23 dạng sóng hữu hạn/giới hạn, điểm nối vòng, phần cuối cue, voice độc lập, gain/mute/persist, slider chính xác 0/1, 15 tổ hợp layout gợi ý, năm mẫu xe, mưa/bão, pause và bốn chế độ chơi.
- Thử nghiệm vật lý: bốn WheelCollider thật chạm/rời pad; rơi thật phát HardLanding; callback va chạm chassis/tường phát Impact trên ngưỡng, không phát dưới ngưỡng hoặc trong khoảng bảo vệ sau reset. Vận tốc và tick controller do fixture kiểm soát.
- Vòng đời: đổi AuroraIsland/MainScene, listener riêng, teardown không tái tạo dịch vụ, tắt/bật host cả trong và ngoài pause, mất xe khi kéo bản đồ; tất cả PASS và `leaks=0`.
- UI lifecycle: **6/6 nhóm PASS**; quyền sở hữu nguồn âm, khôi phục listener/time scale, nhả pointer, thiết lập kính cũ và preview bị hủy.
- Navigation regression độc lập: **17/17 nhóm PASS**, gồm dữ liệu lỗi, đường ngắn nhất, pan/zoom, pointer, giới hạn chế độ đua và tuyến đến sân bay. Đây là kiểm tra mã production với API Unity thay thế, không phải thao tác chuột thực tế.
- Các regression mới của hai lỗi host audio/pointer đã FAIL trên snapshot trước sửa và PASS sau sửa; không hạ điều kiện kiểm tra.

Báo cáo Play Mode hiện tại:

```text
C:\Users\chinh\AppData\Local\Temp\opencode\Aurora-FinalAudit-20261127\AuroraAudioRegression.txt
```

Báo cáo UI lifecycle:

```text
C:\Users\chinh\AppData\Local\Temp\opencode\Aurora-FinalAudit-20261127\AuroraUiLifecycleAuditRegression.txt
```

## Chạy lại

Từ thư mục gốc dự án:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Tools\Audit-UnityProject.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\Tools\Run-AuroraAudioRegression.ps1
powershell -NoProfile -ExecutionPolicy Bypass -Command "& .\Tools\Run-AuroraFullAudit.ps1 -Suites Audio,UiLifecycle"
powershell -NoProfile -ExecutionPolicy Bypass -File .\Tools\Validate-Project.ps1
```

Mở `Assets/01_Canh/MainScene.unity` bằng Unity 6000.6.5f1 và bấm Play để chơi. Khi đang lái, bấm **H** để thử còi; mở **Cài đặt → Âm thanh** để chỉnh âm lượng.

## Giới hạn kiểm tra

- Các bài kiểm tra âm thanh xác minh waveform và trạng thái nguồn âm; chưa nghe trên loa/tai nghe hoặc đánh giá chất lượng bản phối cuối.
- Bài kiểm tra cuộc đua dùng dấu vết GPS liên tục do fixture điều khiển; không phải lái trọn chặng bằng bàn phím.
- Kiểm tra giao diện hiện xác minh chiều cao nội dung bằng tính toán; chưa nghiệm thu ảnh render, thao tác chuột/scroll và các mức UI scale/độ phân giải.
- Bộ navigation độc lập bao phủ pan/zoom/chọn đích và chất lượng tuyến; chưa nghiệm thu tương tác chuột thật trong bản standalone.
- Build Windows đã được tạo bằng audit chung và đã kiểm tra mở/đóng bình thường cùng ảnh render sảnh 1920×1080; thao tác chuột, các độ phân giải khác, DPI và hiệu năng trên máy mục tiêu vẫn cần thử trực tiếp.
- Log fixture có lỗi khởi động từ `UnityEditor.Search.SearchDatabase` được bộ test loại trừ riêng; không ghi nhận lỗi runtime của game. Thông báo mạng Unity không được coi là bằng chứng nghiệm thu bản đồ. Cảnh báo collider `TownPlots` và LOD máy bay đã được xử lý theo [báo cáo build](BuildWarnings-Completion-Report.md).
- Không coi các báo cáo và ảnh bản đồ cũ trong Art là bằng chứng của lần chạy hiện tại.
