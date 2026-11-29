# MusicWeb: Giao diện theo thiết kế, ảnh thật và trang quản trị — Kế hoạch

> Thực thi theo quy trình subagent-driven đã dùng cho MVP. Tài liệu thiết kế: `docs/superpowers/specs/2026-11-29-musicweb-ui-images-admin-design.md`.

**Mục tiêu:** dựng lại giao diện theo thiết kế, thêm ảnh thật (tải lên, phục vụ) cho bìa album, nghệ sĩ, thể loại, thêm trang quản trị cho nghệ sĩ, album, thể loại, bài hát và shelf.

**Ràng buộc chung**
- .NET 11, React 18.3.1, TypeScript, PostgreSQL, Testcontainers, Vitest, Playwright (đã có).
- Commit trailer đúng: `Co-Authored-By: Claude Haiku 5.5 <noreply@anthropic.com>`.
- Không sửa các mục hoãn lại của MVP trừ khi nằm trong tác vụ.

## Thứ tự và phụ thuộc

| # | Tác vụ | Phụ thuộc | Mô hình |
|---|---|---|---|
| B1 | Lưu và phục vụ ảnh | — | opus |
| B2 | API admin: nghệ sĩ, album, thể loại, bài hát, shelf (+ danh sách phân trang) | B1 | opus |
| B3 | API công khai bổ sung: thể loại có ảnh, bài theo thể loại, cờ xác minh, ảnh trong shelf, ghi lượt nghe | B1, B2 | sonnet |
| D1 | Dữ liệu mẫu có ảnh | B2 | sonnet |
| F1 | Khung ba cột, màu và font theo thiết kế | — | sonnet |
| F2 | Trang chủ theo thiết kế | F1, B3 | sonnet |
| F3 | Tìm kiếm và thể loại | F1, B3 | sonnet |
| F4 | Nghệ sĩ và album | F1, B3 | sonnet |
| F5 | Now Playing, thanh phát, hàng đợi, thích, lưu | F1, B3 | sonnet |
| F6 | Trang quản trị | B2, F1 | sonnet |

Mỗi tác vụ: TDD, một reviewer độc lập (opus cho bảo mật và ảnh; sonnet cho giao diện), sửa theo vòng tối đa 5, sau đó commit.

## Tác vụ

### B1 — Lưu và phục vụ ảnh
- Kiểm tra JPEG/PNG bằng magic bytes, ≤5 MB, trước khi ghi.
- Khóa `image/{kind}/{id}.{ext}`, GUID phía server, kiểm tra đường dẫn như `LocalMediaStorage`.
- `GET /api/images/{kind}/{id}`: công khai, `Cache-Control: public, max-age=86400`, ETag SHA-256, 404 cho thực thể ẩn/đã xóa, không lộ đường dẫn.
- Kiểm thử: loại file giả bị từ chối trước khi ghi; ETag trả 304; thực thể ẩn trả 404.

### B2 — API admin
- Nghệ sĩ: tạo, sửa tên/mô tả, ảnh, `is_verified`, `is_hidden`. Danh sách phân trang.
- Album: tạo (nghệ sĩ bắt buộc), sửa, bìa, `is_hidden`. Danh sách phân trang.
- Thể loại: tạo, đổi tên (duy nhất không phân biệt hoa thường), ảnh, xóa khi không có bài.
- Bài hát: danh sách, sửa tiêu đề/số bài/album/nghệ sĩ/thể loại, `is_hidden`.
- Shelf: tạo, đổi tiêu đề, đổi vị trí, thêm/bớt/sắp xếp mục (Track, Album, Artist).
- Tất cả: `/api/admin/*`, quyền quản trị, `X-XSRF-TOKEN` cho thay đổi.
- Kiểm thử: không phải quản trị bị 403; tên thể loại trùng bị 409; mục shelf không hợp lệ bị 400.

### B3 — API công khai bổ sung
- `GET /api/genres` (kèm ảnh), `GET /api/genres/{id}/tracks`.
- Nghệ sĩ và album trả thêm `isVerified`, `imageUrl`, `coverUrl` (đường dẫn `/api/images/...` hoặc null).
- Mục shelf trả ảnh.
- `POST /api/tracks/{id}/plays`: chỉ người đã đăng nhập; tăng `plays_count` một lần cho mỗi gọi, giới hạn một lần mỗi bài mỗi 30 giây cho cùng người dùng.

### D1 — Dữ liệu mẫu
- Dùng `/Users/mac/Downloads/fa6af855-cf36-44b6-ba61-23063ae148c1.png` cho mọi bìa và ảnh nghệ sĩ.
- 3 nghệ sĩ (có một đã xác minh), 4 album, 4 thể loại, 12 bài dùng `sample-40s.mp3` (đã có quy trình cắt xem trước), shelf "Nổi bật" và "Mới phát hành" trên trang chủ.
- Nạp qua API admin (không SQL trực tiếp, để kiểm chứng B2).

### F1 — Khung giao diện
- Ba cột như thiết kế: thư viện trái (272 px, có chip lọc và danh sách), nội dung giữa, Now Playing phải (320 px, luôn hiện ≥1280 px), thanh phát dưới cố định.
- Dưới 1280 px: ẩn Now Playing; dưới 768 px: thư viện thành menu.
- Token màu và font theo `cadence_design_system.md`; không mã màu cứng.

### F2 — Trang chủ
- Lời chào theo giờ, chip lọc, thẻ "Tìm kiếm gần đây" (ảnh, tên, loại), shelf (lưới thẻ có ảnh), "Duyệt tất cả" (lưới thể loại có ảnh).

### F3 — Tìm kiếm và thể loại
- Ô tìm kiếm có kết quả theo nhóm; trang thể loại: tiêu đề, danh sách bài theo thể loại.

### F4 — Nghệ sĩ và album
- Nghệ sĩ: ảnh tròn, huy hiệu xác minh, nút "Theo dõi"/"Đang theo dõi" (khách → đăng nhập), bài phổ biến có ảnh, discography, khối giới thiệu.
- Album: ảnh bìa, nút phát/xáo trộn/lưu/thêm, bảng bài (số, tiêu đề, lượt nghe, thời lượng).

### F5 — Now Playing, thanh phát
- Now Playing: ảnh bài, nút thích, hàng đợi "Tiếp theo", thẻ "Về nghệ sĩ". Tab "Lời bài hát" và "Bạn bè" hiển thị "Sắp có".
- Thanh phát: xáo trộn, lặp, thích, hàng đợi, âm lượng, thời lượng `M:SS`.
- Thêm vào hàng đợi, thích bài (PUT/DELETE `/api/me/liked`), lưu album (PUT/DELETE `/api/me/saved-albums`).
- Gọi `POST /api/tracks/{id}/plays` sau 30 giây phát của người đã đăng nhập.

### F6 — Trang quản trị
- Đường dẫn: `/admin/artists`, `/admin/albums`, `/admin/genres`, `/admin/tracks`, `/admin/shelves`, `/admin/upload` (đã có). Thanh điều hướng quản trị.
- Mỗi trang: danh sách phân trang, form tạo/sửa, tải ảnh, ẩn/hiện. Lỗi server hiển thị bằng copy cố định.

## Các mục sẽ ghi là hoãn lại nếu phát sinh
- Lời bài hát và Friend Activity: chỉ là giữ chỗ.
- Không có giới hạn tốc độ riêng cho `/api/images`.
