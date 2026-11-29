# MusicWeb — Dựng lại giao diện theo thiết kế, ảnh thật và trang quản trị

Ngày: 2026-11-29
Trạng thái: Đã được người dùng chọn phạm vi (xem mục 1). Bổ sung cho `2026-11-27-musicweb-mvp-design.md`.

## 1. Phạm vi đã chốt

- Dựng lại bố cục giống thiết kế `/Users/mac/Downloads/stitch_spotify_music_streaming_web_app` (ba cột: thư viện, nội dung, Now Playing; thanh phát ở dưới). Trang chủ phải giống thiết kế.
- Ảnh thật: tải lên và phục vụ ảnh bìa album, ảnh nghệ sĩ, ảnh thể loại.
- Trang quản trị cho nghệ sĩ, album, thể loại, shelf (và bài hát: ẩn/hiện, sửa thông tin).
- Dữ liệu mẫu dùng ảnh `fa6af855-cf36-44b6-ba61-23063ae148c1.png` (447×447) cho bìa và ảnh nghệ sĩ. Ảnh trong thiết kế là URL từ xa, không dùng được.
- Các mục trong thiết kế nhưng ngoài MVP trước đó được đưa vào: duyệt theo thể loại, nút xáo trộn và lưu album, huy hiệu nghệ sĩ đã xác minh, thêm vào hàng đợi, lời bài hát và Friend Activity chỉ hiển thị dạng giữ chỗ (không có dữ liệu thật).

## 2. Quy tắc

- Ảnh: JPEG hoặc PNG, tối đa 5 MB, kiểm tra magic bytes trước khi ghi. Lưu tại `image/{kind}/{id}.{ext}` trong `Media:Root`, kind ∈ {album, artist, genre}. Khóa được tạo từ GUID phía server, không dùng tên file của client.
- Phục vụ ảnh: `GET /api/images/{kind}/{id}` công khai (không cần đăng nhập), `Cache-Control: public, max-age=86400`, ETag theo SHA-256 của file. Thực thể ẩn hoặc đã xóa trả 404. Không lộ đường dẫn.
- Quản trị: mọi endpoint `/api/admin/*` yêu cầu quyền quản trị và `X-XSRF-TOKEN` (quy tắc có sẵn).
- Nghệ sĩ có cờ `is_verified` do quản trị đặt (hiển thị huy hiệu).
- Thể loại: tên duy nhất (không phân biệt hoa thường), có ảnh tùy chọn.
- Shelf: tiêu đề, vị trí, danh sách mục `ItemType` ∈ {Track, Album, Artist}; mục không tồn tại hoặc bị ẩn bị bỏ qua khi đọc.
- Lượt nghe (`plays_count`): client gọi `POST /api/tracks/{id}/plays` khi người đã đăng nhập nghe đủ 30 giây đầu. Khách không được tính.
- Ẩn/hiện: `is_hidden` cho nghệ sĩ, album, bài hát, thể loại; xóa mềm bài hát giữ nguyên quy tắc cũ.
- Mọi danh sách admin phân trang (mặc định 50, tối đa 200).

## 3. Công việc

Backend
- B1: lưu và phục vụ ảnh (kiểm tra kiểu file, kích thước, đường dẫn an toàn, ETag).
- B2: API admin cho nghệ sĩ (tạo, sửa, ảnh, xác minh, ẩn), album (tạo, sửa, bìa, ẩn), thể loại (tạo, đổi tên, ảnh, xóa khi không dùng), bài hát (danh sách, sửa, ẩn), shelf (tạo, sửa, sắp xếp, thêm/bớt mục). Kèm danh sách admin có phân trang.
- B3: API công khai bổ sung: danh sách thể loại có ảnh, bài hát theo thể loại, nghệ sĩ có cờ xác minh, mục shelf có ảnh, `POST /api/tracks/{id}/plays`.

Frontend
- F1: khung ba cột theo thiết kế (thư viện trái, nội dung giữa, Now Playing phải luôn hiện trên màn hình rộng ≥1280 px; thanh phát dưới), màu và font theo thiết kế.
- F2: trang chủ theo thiết kế (lời chào, chip lọc, "Tìm kiếm gần đây" dạng thẻ, shelf, "Duyệt tất cả" lưới thể loại có ảnh).
- F3: trang tìm kiếm và trang thể loại (lưới ô màu theo thể loại).
- F4: trang nghệ sĩ (ảnh tròn, huy hiệu, theo dõi, bài phổ biến có ảnh, discography, giới thiệu) và trang album (ảnh bìa lớn, nút phát, xáo trộn, lưu, bảng bài hát đầy đủ).
- F5: Now Playing (ảnh, hàng đợi, thẻ "Về nghệ sĩ"), thanh phát (xáo trộn, lặp, thích, hàng đợi, âm lượng), thêm vào hàng đợi, nút thích bài và lưu album.
- F6: trang quản trị: nghệ sĩ, album, thể loại, bài hát, shelf (danh sách, tạo, sửa, ẩn, tải ảnh).

Dữ liệu
- D1: nạp dữ liệu mẫu có ảnh (2–3 nghệ sĩ, 3–4 album, 4 thể loại, bài hát có sẵn file, shelf trang chủ). Dùng ảnh mẫu của người dùng.

## 4. Ghi chú về phạm vi

- Lời bài hát và Friend Activity: giữ chỗ trong giao diện (nhãn "Sắp có"), không có API.
- Mọi ảnh trong thiết kế gốc là URL từ xa nên không tải được; mọi chỗ ảnh dùng ảnh mẫu của người dùng.
