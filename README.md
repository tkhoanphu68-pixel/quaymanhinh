# ScreenRec 4.0.0 · FluxCM

Ứng dụng ghi màn hình cho Windows x64. Giao diện WinForms dùng DirectComposition, Direct2D và DirectWrite cho các lớp chuyển động. Phần ghi là ScreenRecorderLib 6.6.0 đã chỉnh sửa. Nút bấm, các ô Home, luồng chọn vùng và một số lớp vẽ vẫn dùng WinForms/GDI+.

## Build bằng GitHub Actions

1. Giải nén vào thư mục gốc của kho `tkhoanphu68-pixel/quaymanhinh`. Kiểm tra `VERSION`, `build.ps1`, `ScreenRec.csproj`, `.github/workflows/build.yml`, `native/vendor`, `tests` và `release-assets` ở đúng vị trí. Nếu chép đè bản cũ, bỏ các workflow trùng và các tệp mã thử nghiệm ngoài dự án.
2. Đẩy cả cây thư mục trong một commit. Giữ nguyên ba tệp nén mã nguồn trong `native/vendor`. Workflow tự bung chúng. Không đưa ZIP bao ngoài lên thay cây mã nguồn.
3. Xem **Actions → Build ScreenRec**. Mỗi push hoặc lần chạy thủ công đều có thể tạo GitHub Release công khai theo quy trình cũ. Workflow lấy số tiếp theo từ các Release đã có trong dòng `4.0`. Bản đầu tiên là `v4.0.0` nếu kho chưa có Release dòng này.
4. Trước khi phát hành, workflow build x64 trên Windows 2022, chạy kiểm tra logic, kiểm tra gói, mở app thử ở hai chế độ và thử dựng trang HTML. Bộ cài nằm trong artifact và trong Release khi phát hành thành công. Có thể ký bằng secrets `SIGN_PFX_BASE64` và `SIGN_PFX_PASSWORD`. Không đưa chứng thư hoặc mật khẩu vào mã nguồn.

Lần đầu thử trên máy cá nhân, nên dùng một bản ghi ngắn trước khi quay nội dung quan trọng. Các bài kiểm tra khởi động tự động không ghi màn hình và không dùng mic.

## Build tại máy Windows

Dùng Visual Studio 2022 với Desktop development with C++, MSVC v143, ATL, C++/CLI, Windows 10/11 SDK có Windows Graphics Capture và trình biên dịch shader, CMake 3.21 trở lên, .NET 8 SDK, .NET Framework 4.8 targeting pack. Chạy từ PowerShell x64. Dùng đường dẫn dự án ngắn và chuyển thư mục đầu ra `app` cũ ra ngoài trước khi build lại.

- `build.bat` tạo thư mục `app`. Chạy `app/ScreenRec.exe`.
- `build-installer.bat` tạo thêm `setup/ScreenRec-Setup.exe` đã ghép payload và trình gỡ.
- `dotnet build ScreenRec.csproj` riêng chỉ phục vụ phát triển giao diện với NuGet gốc. Để có toàn bộ engine tùy biến cần chạy script ở trên.
- Hệ thống tự gói .NET 8 x64 và CRT. Setup dùng .NET Framework 4.8. Máy cần các thành phần Windows hỗ trợ chức năng tương ứng, nhất là Media Foundation để ghi, driver GPU để có hiệu ứng và Task Scheduler để kiểm tra nền. Banner HTML dùng thư viện đi kèm, không yêu cầu WebView2.

## Sử dụng

- **Home** có bốn ô thu gọn, một logo không nền và cụm thu nhỏ/đóng phía trên. Hiệu ứng viền lan chỉ áp dụng cho bốn ô. Nhấn lệch tâm làm ô nghiêng và vòng sáng lan trong 1,5 giây. Chuyển trang và mở app dùng thang thời gian riêng 200 ms.
- **Ghi hình** dùng F9 để bắt đầu/dừng, F10 để tạm dừng/tiếp tục, F8 để chụp PNG. Có thể đổi trong Nâng cao. Nếu bật đếm ngược, bấm phím ghi lần nữa để hủy. Chọn màn hình, vùng hoặc cửa sổ trong Nguồn quay.
- **Nâng cao** cho phép chọn DXGI hoặc Windows Graphics Capture cho màn hình, bật mã hóa CPU, chất lượng, phóng lớn, hiển thị cú nhấp chuột, thanh điều khiển, fMP4, âm lượng và thiết bị riêng cho mic/hệ thống. Chế độ mic đơn kênh lấy kênh đầu tiên. Có thể tắt mic trên thanh nổi trong lúc quay. Cửa sổ nổi chỉ hiện nếu Windows chấp nhận yêu cầu loại khỏi bản ghi.
- **Máy cấu hình thấp** có thể bắt đầu bằng độ phân giải gốc, H.264, 30 FPS, tắt FPS cố định khi quay nội dung ít chuyển động và giữ mặc định ưu tiên phần cứng. Thử 60 FPS rồi so sánh cùng cảnh. Phần mềm không tự ép giảm thiết lập chất lượng giữa phiên quay.
- **Thống kê** hiển thị FPS đầu ra, tốc độ tăng file, tên bộ mã hóa nếu truy vấn được và số lần tràn bộ đệm. DXGI skipped là số khung cập nhật desktop gộp lại. A/V Δ ước tính độ lệch thời lượng PCM so với mốc video, không đo trực tiếp độ khớp hình với tiếng. Tốc độ tăng file có thể thấp tạm thời khi dữ liệu còn trong bộ đệm.
- **Video đã lưu** hỗ trợ tìm, sắp xếp, xem trước, mở, đổi tên, sao chép đường dẫn, chuyển vào Thùng rác và thử cứu fMP4. Khôi phục tạo bản sao đến cặp moof/mdat hoàn chỉnh cuối cùng, giữ file gốc. Chỉ dùng được khi có đoạn hoàn chỉnh. Khi ghi xong bình thường, đuôi .partial.mp4 được đổi thành .mp4.
- Cảnh báo dung lượng dưới 512 MiB. Từ chối bắt đầu hoặc yêu cầu dừng khi còn dưới 128 MiB. Đang ghi thì đóng cửa sổ sẽ yêu cầu dừng và đợi hoàn tất file.
- Giữ 46 ngôn ngữ có sẵn. Các chuỗi 4.0 mới có tiếng Anh và tiếng Việt, ngôn ngữ khác dùng tiếng Anh khi chưa dịch. Chọn lại ngôn ngữ trong Cài đặt, hoặc trong hộp thoại trước khi cài/cập nhật.

## Hiệu năng và cập nhật

- DirectComposition phát chuyển động giữa hai ảnh trang mà không cần vẽ toàn bộ giao diện ở từng nhịp. Khi không tạo được lớp GPU, app dùng lại đường vẽ chuyển trang cũ nếu được phép. Máy chỉ có CPU sẽ tắt chuyển động và nền mờ. Có thể ép chế độ kiểm tra bằng biến môi trường `SCREENREC_CPU=1`. Windows 11 build 22621 trở lên dùng Mica nếu DWM chấp nhận. Máy có GPU thuộc các bản Windows khác dùng Acrylic khi bật làm mờ.
- Thanh màu ưu tiên vị trí mới nhất, giảm độ gắt với khoảng nhảy lớn và tạm dừng cập nhật lớp màu lúc kéo cửa sổ. Tắt các đồng hồ chuyển động khi không có hiệu ứng.
- Hình ảnh dùng bộ cấp lại mẫu Media Foundation tối đa 6 mẫu khi tương thích, có đường sao chép dự phòng. App đọc số khung từ native mỗi giây thay cho sự kiện .NET trên mỗi khung khi tắt preview. WASAPI dùng tín hiệu sự kiện, bộ đệm vòng giới hạn và bù sai lệch đồng hồ nhỏ. Có ngưỡng chặn tiếng nền mic và giới hạn đỉnh khi trộn.
- UpdateAgent.exe là tác vụ theo người dùng sau đăng nhập 45 giây rồi mỗi 6 giờ. Tác vụ kiểm tra bản mới, gửi toast một lần cho mỗi phiên bản và thoát. Trong khoảng nghỉ không có tiến trình agent thường trú. Mức RAM, CPU và thời gian khi chạy phải đo trên máy thật. Có thể tắt thông báo trong Nâng cao. Kiểm tra tự động trong ứng dụng là cơ chế riêng.
- Xem [quy ước phát hành](docs/FEATURE-UPDATES.md) và [danh sách kiểm thử](docs/TEST-WINDOWS.md).
- Thiết lập và nhật ký ở `%APPDATA%/ScreenRec`. Tệp settings cũ và language.txt được giữ, các tùy chọn mới dùng preferences.json. Nếu tác vụ thông báo không đăng ký được, xem agent.log.

## Mã nguồn bên thứ ba

- `native/vendor/rec-6.6.0.zip` chứa hai dự án gốc của [ScreenRecorderLib](https://github.com/sskodje/ScreenRecorderLib) 6.6.0, kèm giấy phép. `native/rec/ScreenRecorderLibNative` chứa các file sửa hoặc bổ sung. Build giải nén bản gốc rồi áp các file này trước khi chạy MSBuild.
- `native/vendor/html.tgz` là litehtml v0.9, có Gumbo. `native/vendor/qjs.tgz` là QuickJS-NG v0.10.1. CMake kiểm tra SHA-256 và giải nén gói tại chỗ. Xem `licenses` và các tệp giấy phép trong mã nguồn đi kèm. Biểu tượng cập nhật Icons8 lấy từ bộ tài nguyên 3.1.x.
