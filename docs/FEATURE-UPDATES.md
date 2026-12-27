# Phát hành banner ScreenRec

Workflow lấy tệp từ thư mục `release-assets` và tạo `update.json` có URL cố định theo tag, kích thước và SHA-256. Thư mục `docs` chỉ chứa ví dụ. App dùng đường dẫn tải Release công khai của kho tkhoanphu68-pixel/quaymanhinh. Nếu chuyển kho, cập nhật đồng thời UpdateService.cs và native/agent.cpp.

| Tệp bổ sung | Kết quả |
|---|---|
| Không có ảnh và trang | Cập nhật thông thường |
| thumbnail.tbn + page.xml | Banner tương thích trình đọc 3.1.x |
| thumbnail.tbn + page.html | Banner HTML trên 4.0 trở lên |
| Cả hai trang | Workflow dừng. Nếu bị thêm thủ công sau phát hành, 4.0 ẩn banner và chặn tự động cài |
| Thiếu ảnh hoặc trang | Workflow báo lỗi. Client vẫn có thể hiển thị trạng thái cập nhật thông thường |

**Bản đầu 4.0.0** dùng XML để 3.1.2 có thể hiển thị. Trang giới hạn ở version 4.0.0. Các lần tự tăng patch tiếp theo bỏ banner này. Đổi nội dung ghi chú phát hành trước khi phát hành bản tiếp theo. `docs/thumbnail.svg` là bản vẽ gốc, tệp công bố là PNG tên `thumbnail.tbn`.

## Quy cách

Ảnh PNG hoặc JPEG đổi tên thành thumbnail.tbn, tối đa 4 MiB và 2048 × 2048. Vùng ảnh hiển thị 350 × 184, phần trái mờ dần. Mỗi trang tối đa 32 KiB. Banner có chữ X riêng. Khi có tăng tốc và chuyển động, thời lượng mở/thu là 400 ms, blur 32 về 0 khi mở và tăng ngược lại khi đóng. Cùng phiên bản và cùng nội dung không phát lại. Lựa chọn đóng lưu ở banner.txt.

XML theo [page.example.xml](page.example.xml). Hỗ trợ tiêu đề tối đa 64 ký tự, mô tả 180, nút chính install, nút phụ details hoặc dismiss. Có thể thêm thuộc tính version vào featureUpdate. Giữ tiêu đề một dòng và mô tả khoảng hai dòng cho bố cục chuẩn.

Để dùng HTML, chuyển page.xml ra khỏi release-assets, sao chép [page.example.html](page.example.html) thành release-assets/page.html, chỉnh nội dung và giữ thumbnail.tbn. Đưa hai tệp vào cùng một build để manifest có đúng SHA-256. HTML không có digest trong manifest sẽ bị bỏ qua. Nếu chỉ thay file sau phát hành, digest cũ không còn hợp lệ. Không đưa nội dung bên thứ ba chưa kiểm tra vào Release.

## Giới hạn HTML

Tiến trình phụ chạy khi tải gói mới và thoát sau khi trả về ảnh PNG vùng nội dung 480 × 88. litehtml sắp chữ và bố cục. Lớp vẽ hỗ trợ màu nền, màu chữ, kích thước, độ đậm, khoảng cách và xuống dòng. Dùng Segoe UI. Không tải tài nguyên mạng, không có DOM trình duyệt, phông ngoài, video hay liên kết tự do. Thiết kế ảnh ở thumbnail.tbn.

JavaScript nội tuyến chạy một lần với QuickJS. Đọc `ScreenRec.version`, `ScreenRec.language` hoặc `ScreenRec.accent`. Gọi `ScreenRec.render(html)` để thay toàn bộ HTML, kèm CSS cần dùng. Nếu bỏ script, nội dung HTML tĩnh vẫn được đọc. Ngân sách JS 4 MiB và khoảng 50 ms. Tiến trình có giới hạn chờ 5 giây. Đây là giới hạn vận hành và tách tiến trình, chưa có AppContainer. Chỉ phát hành mã đáng tin cậy.

Hai thẻ screenrec-button đặt ngoài script dùng cách viết như mẫu. Thuộc tính action chỉ được nhận install, details hoặc dismiss. Nút thật do ứng dụng tạo, giữ nguyên hành vi tải bộ cài và mở trang GitHub của phiên bản. Không có API từ JS để chạy chương trình hoặc truy cập file.

**Lưu ý khi nâng cấp từ 3.1.x** — Client cũ chỉ biết XML. Bản chỉ có HTML có thể được client cũ coi như cập nhật thông thường. Ưu tiên XML nếu còn nhiều người dùng 3.1.x.
