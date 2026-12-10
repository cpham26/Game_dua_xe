# Nâng cấp animation và ánh sáng Đảo Aurora

Ngày thực hiện: 30/11/2026; kiểm chứng cuối: 01/12/2026. Môi trường: Unity 6000.6.11f1, Windows, D3D11.

## Các thay đổi

- **Chân bám địa hình:** hai chân dò mặt đất độc lập, giải IK theo chiều dài xương thật, thích ứng độ cao và pháp tuyến mặt đường. Chân trụ giữ vị trí thế giới trong pha chống; gót/mũi chân có bù độ cao khi cuộn bàn chân. Chỉ bật dò tiếp xúc chi tiết cho người chơi và NPC ở gần theo ngân sách sẵn có.
- **Chuyển động thân người:** nghiêng thân khi tăng tốc/đổi hướng, giữ đầu cân bằng, chuyển tư thế chân theo vận tốc lên/xuống khi nhảy, co người khi chạm đất và trở về tư thế nghỉ bằng giảm chấn. Khi rời mặt đất, chân ngắt tiếp xúc ngay.
- **Tài xế:** cột sống/ngực có nhịp thở và quán tính theo biến thiên vận tốc Rigidbody. Góc nghiêng và tốc độ đáp ứng được giới hạn; reset khi đổi nhân vật, đổi ghế hoặc dịch chuyển xa. Tay vẫn giải IK tới vô lăng/cần số, chân vẫn theo pedal.
- **Bụi/nước bước chân:** phát theo chân đặt xuống và loại mặt đất; đường khô cứng không có bụi giả, đất rời có bụi, đường ướt có nước bắn. Hai bộ hạt tái sử dụng, tối đa 96 hạt/bộ; không sinh GameObject cho từng bước. Âm bước chân và hạt hoạt động độc lập.
- **Bóng tiếp xúc SSAO:** tái dựng vị trí/pháp tuyến từ chiều sâu cảnh, 8 hoặc 16 mẫu ở nửa độ phân giải. Bộ lọc và nội suy lên ảnh đầy đủ có xét chiều sâu để giảm viền tối. Chạy trước lớp trong suốt; giữ lõi sáng của đèn. Giải phóng RenderTexture tạm sau mỗi khung và trả yêu cầu depth do hiệu ứng tự tạo khi tắt.

## Cài đặt và hiệu năng

- **Đồ họa → Bám chân & chuyển động nhân vật**.
- **Đồ họa → Bụi & nước bắn theo bước chân**.
- **Ánh sáng & AA → Bóng tiếp xúc & chiều sâu (SSAO): Tắt/Vừa/Cao**.
- Tất cả được lưu qua `AuroraGameSettings`, có giá trị mặc định cho hồ sơ cũ và được khôi phục bằng nút Mặc định.
- SSAO: Thấp/Trung bình tắt, Cao dùng Vừa, Rất cao/Siêu cao dùng Cao. Hạt bước chân tắt ở preset Thấp. Mặc định di động không thêm lượt dựng depth của SSAO.
- Chưa có số đo FPS đại diện cho mọi cấu hình máy; các giới hạn trên là ngân sách thực thi, không phải cam kết FPS.

## Bằng chứng kiểm tra

- **Suite `Realism`: PASS** trong fixture cô lập `C:\Users\chinh\AppData\Local\Temp\opencode\Aurora-FullAudit-9b6fc07da5354530aec100448c3652d6`.
- Preflight nhập cảnh: **68/68 FBX**, 404 mesh nhà góc được scene đã lưu tham chiếu; **PASS**.
- Toàn bộ regression animation/VFX/SSAO: **PASS** — ba tài xế được kiểm tra với bước thời gian tương ứng 30/120 FPS, chân trụ dịch chuyển 0,0000 m/frame; ba rig đi bộ trên bậc, jump/landing; ba NPC trên dốc 12°; lưu/nạp, hồ sơ cũ và reset tùy chọn; bụi/nước theo bề mặt và giới hạn 96 hạt.
- SSAO: **PASS** ở opaque và lớp transparent; giữ depth/motion-vector do hiệu ứng khác yêu cầu; đường MSAA 4× PASS. Độ tối trung bình: **0,00309** (33.240 pixel thay đổi) và **0,00259** trên MSAA.
- Ảnh kiểm tra (19 PNG) và kết quả: `AuroraAnimationLightingReview\`, `AuroraAnimationLightingRegression.txt` trong fixture ở trên. Có ảnh bậc/stance, jump/landing, dốc NPC, SSAO bật/tắt, transparent, MSAA, ban ngày và mưa chiều.
- `dotnet build Game_dua_xe.slnx --no-restore`: **PASS, 0 lỗi**. Audit cấu trúc Unity: **PASS**, không thiếu `.meta`, GUID trùng hoặc liên kết Markdown hỏng.
- Đã sửa control lớp transparent trong regression để dùng hình học màu rõ ràng cùng built-in unlit shader ở transparent queue; giữ nguyên assertion kiểm tra thực sự nhìn thấy và không bị SSAO làm tối.

## Chạy lại

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -Command "& '.\Tools\Run-AuroraFullAudit.ps1' -Suites @('Realism','Walkaround','UiLifecycle','Photo','Weather','Vehicle','TrafficLifecycle','Build')"
powershell -NoProfile -ExecutionPolicy Bypass -File .\Tools\Run-AuroraCharacterReview.ps1 -Label AnimationLighting -PlayMode
```

Suite Realism nằm trong `AuroraAnimationLightingRegression.cs`; ảnh được ghi vào `AuroraAnimationLightingReview` của fixture. Bộ kiểm tra nhân vật cũ đã được sửa để gọi đúng chữ ký `Step(metres, speed, dt, steerAngle)` hiện có của mã production.
