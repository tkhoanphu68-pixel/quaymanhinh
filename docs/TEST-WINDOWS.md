# Kiểm thử trước khi chia sẻ

| Kịch bản | Tiêu chí |
|---|---|
| Nâng cấp từ 3.1.2 | Chọn lại tiếng Việt, kiểm tra màu, thư mục lưu, FPS, audio cũ. Hủy hộp chọn ngôn ngữ phải giữ bản đang dùng. |
| Home 1366 × 768 | Một tên ScreenRec, thu nhỏ/đóng ở trên. Rê sát góc các ô lớn rồi qua nút nhỏ. Nhấn giữa và góc, mở/quay lại nhanh. Chữ không có quầng hay mảng đen. |
| Cá nhân hóa | Kéo thanh màu từ 0 đến 100 rồi lập tức kéo cửa sổ. Thử cả chuột và touchpad. Nhả cửa sổ và kiểm tra màu đích. |
| Windows 10 và 11 | Thử Acrylic và Mica với transparency bật/tắt, khi minimize và restore. Mở một lần với SCREENREC_CPU=1 để kiểm tra không chạy hiệu ứng, xóa biến và mở lại. |
| Quay 30 phút | Cùng cảnh, cùng chất lượng, lần lượt 3.1.2 và 4.0.0. Thử độ phân giải gốc ở 30/60 FPS, chuyển động nhanh và cảnh tĩnh. So CPU, GPU, bộ nhớ, khung bị bỏ và độ rõ chữ. |
| Tiếng | Hệ thống, mic, cả hai, tắt tiếng. Vỗ tay ở đầu và cuối, nghe file đầu ra. Thử khoảng lặng, mic mono, tạm dừng, cắm/rút mic và đổi tai nghe. |
| Thao tác | F9/F10/F8, hủy đếm ngược, chọn vùng màn hình phụ, screenshot trong và ngoài lúc quay. Xác nhận thanh nổi không có trong video và đóng app lúc quay vẫn hoàn tất file. |
| Khôi phục | Dùng bản sao thử nghiệm fMP4 bị cắt. Kiểm tra file recovered mở được và file gốc còn nguyên. Tránh thử lỗi trên video quan trọng. |
| Update | Bấm Check nhiều lần, ngắt mạng, bật lại. Bản trùng không phát lại. Đóng bằng X rồi quét lại, mở lại app. Thử gói XML và HTML ở hai Release khác nhau. |
| Thông báo | Kiểm tra tác vụ ScreenRec-Updates-... trong Task Scheduler. Đăng nhập lại khi có bản mới. Bấm toast phải mở trang cập nhật. Tắt tùy chọn rồi kiểm tra tác vụ đã được gỡ. |
| Ngân sách máy yếu | Đo peak working set, CPU time và thời lượng của UpdateAgent riêng trong lúc quét. Khi chờ giữa hai lần quét tiến trình phải thoát. Mốc 1 MiB và 0,01% CPU khi quét là mục tiêu chưa xác minh. |

Các bài kiểm tra logic có thể chạy bằng `dotnet run --project tests/Checks.csproj -c Release`. Kiểm tra native bằng CMake và target AudioTests. Dùng `python tests/banner.py <đường-dẫn-FeaturePage.dll-hoặc-libFeaturePage.so>` để thử CSS, script tiếng Việt, giới hạn bộ nhớ và timeout. Chạy trong thư mục gốc dự án.
