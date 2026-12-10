-- Đồng bộ danh mục khám/điều trị: 71 dịch vụ, 35 kế hoạch mẫu, 63 dụng cụ/vật tư, 57 chẩn đoán, 22 mục tham chiếu, 23 thuốc, 17 loại công việc labo.
-- Spec: docs/specs/CLINIC-CATALOG-SYNC.vi.md. Chạy qua infrastructure/scripts/sync-clinic-catalog.ps1.
-- Chỉ THÊM mục còn thiếu (theo mã hoặc tên, không phân biệt hoa thường); không sửa, không xóa dữ liệu đã có,
-- trừ khi bật rõ ràng fill_empty (chỉ điền ô đang trống) hoặc retire_seed_plans (ẩn 17 kế hoạch mẫu cũ).
-- Không tạo tài khoản, mật khẩu, bệnh nhân hay dữ liệu giao dịch. Không đổi lược đồ.
-- Biến psql:
--   branches          tên chi nhánh nhận dịch vụ + kế hoạch mẫu, cách nhau bởi '|'; '*' = mọi chi nhánh đang hoạt động (bắt buộc)
--   apply             1 = COMMIT; mặc định 0 = chạy thử, in số lượng rồi ROLLBACK
--   fill_empty        1 = điền mã ICD/mô tả chẩn đoán, giá/quy cách thuốc, giá/bảo hành loại công việc labo khi ô đang trống
--   retire_seed_plans 1 = ẩn (DeletedAt) 17 kế hoạch mẫu cũ của --seed-clinic-catalog trên các chi nhánh đã chọn
\set ON_ERROR_STOP on
\if :{?branches} \else \set branches '' \endif
\if :{?apply} \else \set apply 0 \endif
\if :{?fill_empty} \else \set fill_empty 0 \endif
\if :{?retire_seed_plans} \else \set retire_seed_plans 0 \endif
\pset footer off
BEGIN;
SELECT pg_advisory_xact_lock(90403) \g /dev/null
SELECT pg_advisory_xact_lock(6462362001) \g /dev/null
CREATE TEMP TABLE sync_opt ON COMMIT DROP AS
SELECT :'branches'::text AS branches, :'fill_empty' = '1' AS fill_empty, :'retire_seed_plans' = '1' AS retire_seed_plans;
CREATE TEMP TABLE sync_log (pos serial, section text, action text, n bigint) ON COMMIT DROP;
CREATE TEMP TABLE sync_branch ON COMMIT DROP AS
SELECT b."Id", b."Name" FROM "SCHEDULING_BRANCH" b, sync_opt o
WHERE b."Active" AND (o.branches = '*' OR b."Name" = ANY (string_to_array(o.branches, '|')));
CREATE TEMP TABLE sync_actor ON COMMIT DROP AS
SELECT "Id" FROM "USER_ACCOUNT"
WHERE "IsActive" AND "AccountType" = 'Staff' AND ('ClinicOwner' = ANY ("AssignedRoles") OR 'Dentist' = ANY ("AssignedRoles"))
ORDER BY ('ClinicOwner' = ANY ("AssignedRoles")) DESC, "Id" LIMIT 1;
DO $$
DECLARE wanted text[]; missing text;
BEGIN
  SELECT string_to_array(branches, '|') INTO wanted FROM sync_opt;
  IF (SELECT branches FROM sync_opt) = '' THEN
    RAISE EXCEPTION 'Chưa chọn chi nhánh (biến branches). Chi nhánh đang hoạt động: %',
      (SELECT string_agg("Name", ' | ' ORDER BY "Id") FROM "SCHEDULING_BRANCH" WHERE "Active");
  END IF;
  IF (SELECT branches FROM sync_opt) <> '*' THEN
    SELECT string_agg(w, ', ') INTO missing FROM unnest(wanted) w WHERE w NOT IN (SELECT "Name" FROM sync_branch);
    IF missing IS NOT NULL THEN
      RAISE EXCEPTION 'Không tìm thấy chi nhánh đang hoạt động: %. Có: %', missing,
        (SELECT string_agg("Name", ' | ' ORDER BY "Id") FROM "SCHEDULING_BRANCH" WHERE "Active");
    END IF;
  END IF;
  IF NOT EXISTS (SELECT 1 FROM sync_branch) THEN RAISE EXCEPTION 'Không có chi nhánh đang hoạt động.'; END IF;
  IF NOT EXISTS (SELECT 1 FROM sync_actor) THEN RAISE EXCEPTION 'Không có tài khoản nhân viên Chủ phòng khám/Bác sĩ đang hoạt động để ghi người tạo kế hoạch mẫu.'; END IF;
END $$;

-- ===== Dữ liệu =====
CREATE TEMP TABLE d_service (pos serial, name text, unit text, minutes int, price bigint, bookable boolean) ON COMMIT DROP;
INSERT INTO d_service (name, unit, minutes, price, bookable) VALUES
  ('Abutment Implant', 'cái', 30, 6500000, FALSE),
  ('Bôi fluor', 'lần', 15, 350000, TRUE),
  ('Bơm rửa, đặt thuốc túi nha chu', 'túi', 20, 200000, FALSE),
  ('Che tủy răng (MTA/Biodentin)', 'răng', 30, 700000, FALSE),
  ('Chốt sợi, cùi giả', 'răng', 30, 1500000, FALSE),
  ('Chụp CT Cone Beam', 'phim', 15, NULL, FALSE),
  ('Chụp phim cánh cắn (Bitewing)', 'phim', 10, 100000, FALSE),
  ('Chụp phim panorama', 'phim', 10, 250000, FALSE),
  ('Chụp phim quanh chóp', 'phim', 5, NULL, FALSE),
  ('Chụp phim sọ nghiêng (Cephalometric)', 'phim', 10, 250000, FALSE),
  ('Cạo vôi răng nhiều', '2 hàm', 60, 700000, FALSE),
  ('Cạo vôi răng, đánh bóng', '2 hàm', 40, 300000, TRUE),
  ('Cầu răng sứ kim loại', 'đơn vị', 60, 2750000, FALSE),
  ('Cầu răng toàn sứ Zirconia', 'đơn vị', 60, 6250000, FALSE),
  ('Cắm Minivis chỉnh nha', 'cái', 25, 2000000, FALSE),
  ('Cắm trụ Implant (ca đơn giản)', 'trụ', 60, 14000000, FALSE),
  ('Cắt chỉ, tái khám sau nhổ', 'lần', 15, 100000, FALSE),
  ('Cắt lợi trùm, tạo hình lợi nhỏ', 'răng', 40, 1250000, FALSE),
  ('Cắt nướu thẩm mỹ', 'răng', 30, 500000, FALSE),
  ('Cắt phanh môi, phanh lưỡi bám thấp', 'lần', 30, 1500000, FALSE),
  ('Ghép xương nhân tạo ổ răng đơn giản', 'răng', 45, 5000000, FALSE),
  ('Gắn lại mão sứ, cầu răng', 'răng', 20, 200000, FALSE),
  ('Gắn phục hình, giao hàm', 'lần', 30, NULL, FALSE),
  ('Hàm duy trì sau niềng', 'hàm', 20, 1500000, FALSE),
  ('Hàm tháo lắp khung kim loại', 'hàm', 30, 7500000, FALSE),
  ('Hàm tháo lắp nhựa', 'hàm', 30, 3000000, FALSE),
  ('Hàm tháo lắp nền nhựa dẻo', 'hàm', 30, 4500000, FALSE),
  ('Hàn cổ răng', 'răng', 25, 300000, FALSE),
  ('Inlay/Onlay sứ', 'răng', 50, 3250000, FALSE),
  ('Khám', 'lần', 15, 100000, FALSE),
  ('Khí cụ giữ khoảng răng sữa, tiền chỉnh nha', 'hàm', 30, 1500000, FALSE),
  ('Lấy dấu, thử khung phục hình', 'lần', 45, NULL, FALSE),
  ('Lấy tủy răng sữa và trám', 'răng', 40, 750000, FALSE),
  ('Máng chống nghiến răng', 'hàm', 30, 2000000, FALSE),
  ('Mão răng Emax', 'răng', 60, 9000000, FALSE),
  ('Mão răng sứ Titanium', 'răng', 60, 2500000, FALSE),
  ('Mão răng sứ kim loại', 'răng', 60, 2750000, FALSE),
  ('Mão răng toàn sứ Zirconia', 'răng', 60, 6250000, FALSE),
  ('Mão răng trên Implant', 'răng', 45, 6750000, FALSE),
  ('Mặt dán sứ Veneer', 'răng', 75, 9000000, FALSE),
  ('Mở tủy giảm đau', 'răng', 30, NULL, FALSE),
  ('Nhổ răng khôn hàm dưới độ 1-2', 'răng', 60, 2200000, FALSE),
  ('Nhổ răng khôn hàm trên độ 1-2', 'răng', 45, 1450000, FALSE),
  ('Nhổ răng nhiều chân, nhổ chân răng còn sót', 'răng', 35, 800000, FALSE),
  ('Nhổ răng sữa', 'răng', 15, 100000, FALSE),
  ('Nhổ răng đơn giản', 'răng', 25, 350000, FALSE),
  ('Niềng răng mắc cài kim loại (ca đơn giản)', 'ca', 90, 32500000, FALSE),
  ('Niềng răng mắc cài sứ, tự buộc (ca đơn giản)', '2 hàm', 90, 45000000, FALSE),
  ('Nạo túi nha chu (túi không quá 5 mm)', 'túi', 45, 400000, FALSE),
  ('Rạch dẫn lưu áp xe lợi', 'lần', 30, 900000, FALSE),
  ('Tháo mão, phục hình tạm', 'răng', 25, 300000, FALSE),
  ('Tháo mắc cài và làm sạch keo sau niềng', '2 hàm', 45, 1000000, FALSE),
  ('Trám bít hố rãnh', 'răng', 20, 200000, TRUE),
  ('Trám composite thẩm mỹ răng trước', 'răng', 50, 700000, FALSE),
  ('Trám răng GIC', 'răng', 25, 200000, FALSE),
  ('Trám răng composite', 'răng', 35, 400000, FALSE),
  ('Trám răng sữa', 'răng', 25, 300000, FALSE),
  ('Trám tạm', 'răng', 15, 150000, FALSE),
  ('Tái khám', 'lần', 20, NULL, FALSE),
  ('Tái khám siết niềng răng', 'lần', 25, NULL, FALSE),
  ('Tái tạo cùi răng bằng composite', 'răng', 30, 500000, FALSE),
  ('Tẩy trắng răng chết tủy', 'răng', 30, 1000000, FALSE),
  ('Tẩy trắng răng tại ghế', '2 hàm', 75, 2250000, TRUE),
  ('Tẩy trắng răng tại nhà', '2 hàm', 25, 1400000, TRUE),
  ('Điều trị tủy răng 1 chân', 'răng', 60, 1000000, FALSE),
  ('Điều trị tủy răng hàm lớn', 'răng', 90, 2900000, FALSE),
  ('Điều trị tủy răng hàm nhỏ', 'răng', 75, 1550000, FALSE),
  ('Điều trị ê buốt răng', 'lần', 20, NULL, FALSE),
  ('Đính đá lên răng', 'răng', 20, 500000, TRUE),
  ('Đóng khe thưa bằng composite', '2 răng', 60, 1750000, FALSE),
  ('Đệm hàm, sửa chữa hàm tháo lắp', 'hàm', 30, 1500000, FALSE);

-- Mỗi dòng: service (tên dịch vụ), note, minutes, qty (giá = giá dịch vụ của chi nhánh x qty) hoặc cost cố định.
CREATE TEMP TABLE d_plan (pos serial, name text, items jsonb) ON COMMIT DROP;
INSERT INTO d_plan (name, items) VALUES
  ('[Nhóm A] Cạo vôi răng và viêm lợi nhẹ', '[{"service": "Khám", "note": "Khám, đánh giá nướu và mức độ vôi răng.", "minutes": 15, "qty": 1}, {"service": "Cạo vôi răng, đánh bóng", "note": "Làm sạch vôi răng 2 hàm, đánh bóng và hướng dẫn vệ sinh răng miệng.", "minutes": 40, "qty": 1}, {"service": "Tái khám", "note": "Tái khám kiểm tra nướu sau 2-4 tuần; duy trì định kỳ 6 tháng.", "minutes": 20, "qty": 1}]'),
  ('[Nhóm A] Dự phòng sâu răng và chống ê buốt', '[{"service": "Khám", "note": "Khám, đánh giá nguy cơ sâu răng và vùng quá cảm ngà.", "minutes": 15, "qty": 1}, {"service": "Trám bít hố rãnh", "note": "Trám bít hố rãnh dự phòng 2 răng hàm.", "minutes": 20, "qty": 2}, {"service": "Điều trị ê buốt răng", "note": "Bôi hoạt chất chống quá cảm ngà vùng cổ răng ê buốt.", "minutes": 20, "qty": 1}, {"service": "Bôi fluor", "note": "Bôi vecni fluor tái khoáng men răng.", "minutes": 15, "qty": 1}]'),
  ('[Nhóm A] Máng chống nghiến bảo vệ khớp cắn', '[{"service": "Khám", "note": "Khám diện mòn răng và khớp thái dương hàm.", "minutes": 15, "qty": 1}, {"service": "Lấy dấu, thử khung phục hình", "note": "Buổi 1: lấy dấu 2 hàm gửi xưởng chế tác máng.", "minutes": 45, "qty": 1}, {"service": "Máng chống nghiến răng", "note": "Buổi 2: giao máng chống nghiến và chỉnh điểm chạm khớp cắn.", "minutes": 30, "qty": 1}, {"service": "Tái khám", "note": "Tái khám kiểm tra độ thích nghi máng sau 2 tuần.", "minutes": 20, "qty": 1}]'),
  ('[Nhóm A] Tẩy trắng răng chết tủy (nội tẩy)', '[{"service": "Khám", "note": "Khám răng đổi màu sau điều trị tủy.", "minutes": 15, "qty": 1}, {"service": "Chụp phim quanh chóp", "note": "Kiểm tra chất lượng trám bít ống tủy và mô quanh chóp.", "minutes": 5, "qty": 1}, {"service": "Tẩy trắng răng chết tủy", "note": "Đặt thuốc tẩy trắng nội nha trong buồng tủy.", "minutes": 30, "qty": 1}, {"service": "Trám răng composite", "note": "Trám phục hồi kín buồng tủy bằng composite sau khi đạt màu.", "minutes": 35, "qty": 1}]'),
  ('[Nhóm A] Tẩy trắng răng kết hợp tại ghế và tại nhà', '[{"service": "Khám", "note": "Khám, so màu răng ban đầu, kiểm tra tiền đề sâu răng/viêm lợi.", "minutes": 15, "qty": 1}, {"service": "Cạo vôi răng, đánh bóng", "note": "Tiền đề bắt buộc: cạo vôi, đánh bóng làm sạch mảng bám trước tẩy.", "minutes": 40, "qty": 1}, {"service": "Tẩy trắng răng tại ghế", "note": "Buổi 1: tẩy trắng răng chiếu đèn tại ghế.", "minutes": 75, "qty": 1}, {"service": "Tẩy trắng răng tại nhà", "note": "Lấy dấu ép máng và giao thuốc tẩy trắng duy trì tại nhà.", "minutes": 25, "qty": 1}, {"service": "Tái khám", "note": "Tái khám kiểm tra màu răng và độ nhạy cảm sau 1-2 tuần.", "minutes": 20, "qty": 1}]'),
  ('[Nhóm A] Viêm nha chu túi nông (≤ 5 mm)', '[{"service": "Khám", "note": "Khám, đo độ sâu túi nha chu.", "minutes": 15, "qty": 1}, {"service": "Chụp phim panorama", "note": "Đánh giá mức độ tiêu xương ổ răng toàn hàm.", "minutes": 10, "qty": 1}, {"service": "Cạo vôi răng nhiều", "note": "Buổi 1: lấy vôi răng nhiều trên và dưới nướu.", "minutes": 60, "qty": 1}, {"service": "Nạo túi nha chu (túi không quá 5 mm)", "note": "Buổi 2: nạo túi nha chu và xử lý mặt gốc răng (2 túi).", "minutes": 45, "qty": 2}, {"service": "Bơm rửa, đặt thuốc túi nha chu", "note": "Bơm rửa sát khuẩn và đặt thuốc kháng viêm tại chỗ trong túi nha chu.", "minutes": 20, "qty": 2}, {"service": "Tái khám", "note": "Tái khám đánh giá đáp ứng mô nha chu sau 4 tuần.", "minutes": 20, "qty": 1}]'),
  ('[Nhóm A] Đính đá thẩm mỹ lên răng', '[{"service": "Khám", "note": "Khám bề mặt men răng vị trí đính đá.", "minutes": 15, "qty": 1}, {"service": "Cạo vôi răng, đánh bóng", "note": "Làm sạch và đánh bóng bề mặt răng trước khi gắn.", "minutes": 40, "qty": 1}, {"service": "Đính đá lên răng", "note": "Đính đá thẩm mỹ không xâm lấn, chiếu đèn cố định.", "minutes": 20, "qty": 1}]'),
  ('[Nhóm B → D] Điều trị tủy răng 1 chân và bọc mão sứ Titanium', '[{"service": "Khám", "note": "Khám, hỏi bệnh sử, đánh giá mô răng còn lại.", "minutes": 15, "qty": 1}, {"service": "Chụp phim quanh chóp", "note": "Phim quanh chóp trước điều trị và phim kiểm tra trám bít.", "minutes": 5, "qty": 1}, {"service": "Mở tủy giảm đau", "note": "Buổi 1: mở tủy giảm đau.", "minutes": 30, "qty": 1}, {"service": "Điều trị tủy răng 1 chân", "note": "Buổi 2: điều trị nội nha răng 1 chân và hàn kín ống tủy.", "minutes": 60, "qty": 1}, {"service": "Chốt sợi, cùi giả", "note": "Buổi 3: đặt chốt sợi thủy tinh và dựng cùi giả.", "minutes": 30, "qty": 1}, {"service": "Lấy dấu, thử khung phục hình", "note": "Mài cùi, lấy dấu gửi Labo (lập Phiếu Labo kèm bảo hành).", "minutes": 45, "qty": 1}, {"service": "Mão răng sứ Titanium", "note": "Chế tác mão răng sứ Titanium.", "minutes": 60, "qty": 1}, {"service": "Gắn phục hình, giao hàm", "note": "Buổi 4: thử khít sát, gắn cố định mão và chỉnh khớp.", "minutes": 30, "qty": 1}, {"service": "Tái khám", "note": "Tái khám kiểm tra sau 1-2 tuần.", "minutes": 20, "qty": 1}]'),
  ('[Nhóm B → D] Điều trị tủy răng hàm lớn và bọc mão Zirconia', '[{"service": "Khám", "note": "Khám, đánh giá tiên lượng giữ răng hàm lớn.", "minutes": 15, "qty": 1}, {"service": "Chụp phim quanh chóp", "note": "Phim quanh chóp đầu kỳ và phim kiểm tra kết thúc nội nha.", "minutes": 5, "qty": 1}, {"service": "Mở tủy giảm đau", "note": "Buổi 1: mở tủy giảm đau.", "minutes": 30, "qty": 1}, {"service": "Trám tạm", "note": "Trám tạm giữa các buổi sửa soạn ống tủy.", "minutes": 15, "qty": 1}, {"service": "Điều trị tủy răng hàm lớn", "note": "Buổi 2-3: điều trị tủy răng hàm lớn nhiều ống tủy.", "minutes": 90, "qty": 1}, {"service": "Chốt sợi, cùi giả", "note": "Buổi 4: đóng chốt sợi và tái tạo cùi giả.", "minutes": 30, "qty": 1}, {"service": "Lấy dấu, thử khung phục hình", "note": "Mài cùi, lấy dấu gửi Labo (lập Phiếu Labo kèm bảo hành).", "minutes": 45, "qty": 1}, {"service": "Mão răng toàn sứ Zirconia", "note": "Chế tác mão răng toàn sứ Zirconia chịu lực.", "minutes": 60, "qty": 1}, {"service": "Gắn phục hình, giao hàm", "note": "Buổi 5: thử và gắn cố định mão Zirconia.", "minutes": 30, "qty": 1}, {"service": "Tái khám", "note": "Tái khám kiểm tra khớp cắn sau 1-2 tuần.", "minutes": 20, "qty": 1}]'),
  ('[Nhóm B] Mòn cổ răng & Sâu răng vùng ẩm (Hàn cổ răng + GIC)', '[{"service": "Khám", "note": "Khám tổn thương mòn cổ răng và xoang sâu vùng cổ.", "minutes": 15, "qty": 1}, {"service": "Hàn cổ răng", "note": "Hàn phục hồi 2 cổ răng mòn hình chêm.", "minutes": 25, "qty": 2}, {"service": "Trám răng GIC", "note": "Trám GIC giải phóng fluor cho xoang sát nướu.", "minutes": 25, "qty": 1}]'),
  ('[Nhóm B] Sâu răng đơn giản 1-2 mặt (Trám Composite)', '[{"service": "Khám", "note": "Khám lâm sàng xoang sâu.", "minutes": 15, "qty": 1}, {"service": "Chụp phim cánh cắn (Bitewing)", "note": "Chụp phim cánh cắn phát hiện sâu mặt bên và độ sâu xoang.", "minutes": 10, "qty": 1}, {"service": "Trám răng composite", "note": "Trám phục hồi composite 1 buổi (nếu lộ tủy chuyển phác đồ nội nha).", "minutes": 35, "qty": 1}]'),
  ('[Nhóm B] Sâu sát tủy: Che tủy sinh học bảo tồn tủy sống', '[{"service": "Khám", "note": "Khám, thử tủy sống dương tính, chưa viêm tủy không hồi phục.", "minutes": 15, "qty": 1}, {"service": "Chụp phim quanh chóp", "note": "Đánh giá khoảng cách đáy xoang sâu tới sừng tủy.", "minutes": 5, "qty": 1}, {"service": "Che tủy răng (MTA/Biodentin)", "note": "Buổi 1: đặt MTA/Biodentin che tủy sinh học.", "minutes": 30, "qty": 1}, {"service": "Trám tạm", "note": "Buổi 1: hàn tạm theo dõi đáp ứng tủy 1-2 tuần.", "minutes": 15, "qty": 1}, {"service": "Trám răng composite", "note": "Buổi 2: hết triệu chứng -> tháo trám tạm, trám composite kết thúc.", "minutes": 35, "qty": 1}]'),
  ('[Nhóm B] Thẩm mỹ răng cửa: Đóng khe thưa & Đắp mặt Composite', '[{"service": "Khám", "note": "Khám thẩm mỹ vùng răng trước, chọn màu composite.", "minutes": 15, "qty": 1}, {"service": "Đóng khe thưa bằng composite", "note": "Đóng khe thưa 2 răng cửa bằng composite.", "minutes": 60, "qty": 1}, {"service": "Trám composite thẩm mỹ răng trước", "note": "Trám đắp mặt composite thẩm mỹ răng trước, đánh bóng hoàn tất.", "minutes": 50, "qty": 1}]'),
  ('[Nhóm B] Trẻ em: Sâu răng sữa và viêm tủy răng sữa', '[{"service": "Khám", "note": "Khám răng trẻ em, tư vấn phụ huynh.", "minutes": 15, "qty": 1}, {"service": "Trám răng sữa", "note": "Trám phục hồi 2 răng sữa sâu ngà.", "minutes": 25, "qty": 2}, {"service": "Lấy tủy răng sữa và trám", "note": "Lấy tủy răng sữa và trám hoàn tất 1 buổi cho răng viêm tủy.", "minutes": 40, "qty": 1}, {"service": "Bôi fluor", "note": "Bôi fluor dự phòng sâu răng mới.", "minutes": 15, "qty": 1}, {"service": "Tái khám", "note": "Tái khám định kỳ sau 3-6 tháng.", "minutes": 20, "qty": 1}]'),
  ('[Nhóm B] Điều trị tủy răng hàm nhỏ & Tái tạo cùi Composite', '[{"service": "Khám", "note": "Khám, chẩn đoán viêm tủy răng hàm nhỏ.", "minutes": 15, "qty": 1}, {"service": "Chụp phim quanh chóp", "note": "Phim quanh chóp chẩn đoán và phim kiểm tra sau trám bít.", "minutes": 5, "qty": 1}, {"service": "Mở tủy giảm đau", "note": "Buổi 1: mở tủy giảm đau, đặt thuốc nội nha.", "minutes": 30, "qty": 1}, {"service": "Trám tạm", "note": "Trám tạm kín buồng tủy giữa 2 buổi hẹn.", "minutes": 15, "qty": 1}, {"service": "Điều trị tủy răng hàm nhỏ", "note": "Buổi 2: sửa soạn, bơm rửa và trám bít kín ống tủy.", "minutes": 75, "qty": 1}, {"service": "Tái tạo cùi răng bằng composite", "note": "Tái tạo thân/cùi răng bằng composite chịu lực.", "minutes": 30, "qty": 1}]'),
  ('[Nhóm C → E] Trẻ em: Nhổ răng sữa sớm và đặt hàm giữ khoảng', '[{"service": "Khám", "note": "Khám bộ răng hỗn hợp, đánh giá khoảng mọc răng vĩnh viễn.", "minutes": 15, "qty": 1}, {"service": "Chụp phim panorama", "note": "Kiểm tra mầm răng vĩnh viễn trên phim toàn cảnh.", "minutes": 10, "qty": 1}, {"service": "Nhổ răng sữa", "note": "Nhổ răng sữa nhiễm trùng / mất sớm.", "minutes": 15, "qty": 1}, {"service": "Khí cụ giữ khoảng răng sữa, tiền chỉnh nha", "note": "Lấy dấu và gắn khí cụ giữ khoảng ngăn xô lệch răng kế cận.", "minutes": 30, "qty": 1}]'),
  ('[Nhóm C] Nhổ răng khôn hàm dưới mọc lệch nhẹ (độ 1-2)', '[{"service": "Khám", "note": "Khám, rà soát bệnh nền (huyết áp, tiểu đường, chống đông).", "minutes": 15, "qty": 1}, {"service": "Chụp phim panorama", "note": "Đánh giá hướng mọc răng 8 và ống thần kinh răng dưới.", "minutes": 10, "qty": 1}, {"service": "Nhổ răng khôn hàm dưới độ 1-2", "note": "Tiểu phẫu nhổ răng khôn hàm dưới độ 1-2, khâu cầm máu và kê đơn.", "minutes": 60, "qty": 1}, {"service": "Cắt chỉ, tái khám sau nhổ", "note": "Cắt chỉ và kiểm tra lành thương ổ răng sau 7 ngày.", "minutes": 15, "qty": 1}]'),
  ('[Nhóm C] Nhổ răng khôn hàm trên (độ 1-2) kèm xử lý lợi trùm', '[{"service": "Khám", "note": "Khám vùng lợi trùm và răng khôn đối diện.", "minutes": 15, "qty": 1}, {"service": "Chụp phim panorama", "note": "Đánh giá chân răng khôn hàm trên và xoang hàm.", "minutes": 10, "qty": 1}, {"service": "Cắt lợi trùm, tạo hình lợi nhỏ", "note": "Cắt lợi trùm / tạo hình lợi nhỏ vùng răng sau.", "minutes": 40, "qty": 1}, {"service": "Nhổ răng khôn hàm trên độ 1-2", "note": "Nhổ răng khôn hàm trên độ 1-2, dặn dò và kê đơn.", "minutes": 45, "qty": 1}, {"service": "Cắt chỉ, tái khám sau nhổ", "note": "Tái khám kiểm tra ổ nhổ và cắt chỉ sau 5-7 ngày.", "minutes": 15, "qty": 1}]'),
  ('[Nhóm C] Nhổ răng đơn giản & Nhổ chân răng còn sót', '[{"service": "Khám", "note": "Khám, kiểm tra tiền sử toàn thân và thuốc đang dùng.", "minutes": 15, "qty": 1}, {"service": "Chụp phim quanh chóp", "note": "Đánh giá hình thái chân răng còn sót trên phim quanh chóp.", "minutes": 5, "qty": 1}, {"service": "Nhổ răng đơn giản", "note": "Nhổ răng lung lay / răng 1 chân đơn giản.", "minutes": 25, "qty": 1}, {"service": "Nhổ răng nhiều chân, nhổ chân răng còn sót", "note": "Chia chân nhổ răng nhiều chân hoặc chân răng gãy sót.", "minutes": 35, "qty": 1}, {"service": "Cắt chỉ, tái khám sau nhổ", "note": "Cắt chỉ, tái khám sau nhổ 5-7 ngày (chờ 4-8 tuần nếu phục hình).", "minutes": 15, "qty": 1}]'),
  ('[Nhóm C] Tiểu phẫu mô mềm: Cắt phanh môi/lưỡi & Cắt nướu thẩm mỹ', '[{"service": "Khám", "note": "Khám đánh giá phanh bám thấp và đường cười nướu.", "minutes": 15, "qty": 1}, {"service": "Cạo vôi răng, đánh bóng", "note": "Tiền đề: cạo vôi làm sạch mảng bám giảm viêm nướu.", "minutes": 40, "qty": 1}, {"service": "Cắt phanh môi, phanh lưỡi bám thấp", "note": "Tiểu phẫu cắt giải phóng phanh môi / phanh lưỡi bám thấp.", "minutes": 30, "qty": 1}, {"service": "Cắt nướu thẩm mỹ", "note": "Cắt nướu tạo hình thẩm mỹ đường viền lợi (2 răng).", "minutes": 30, "qty": 2}, {"service": "Cắt chỉ, tái khám sau nhổ", "note": "Cắt chỉ và đánh giá lành thương mô mềm sau 7 ngày.", "minutes": 15, "qty": 1}]'),
  ('[Nhóm C] Đau cấp: Rạch dẫn lưu áp xe lợi', '[{"service": "Khám", "note": "Khám cấp cứu, kiểm tra sinh hiệu và cảnh báo dị ứng/chống đông.", "minutes": 15, "qty": 1}, {"service": "Chụp phim quanh chóp", "note": "Xác định răng nguyên nhân trên phim quanh chóp.", "minutes": 5, "qty": 1}, {"service": "Rạch dẫn lưu áp xe lợi", "note": "Gây tê, rạch dẫn lưu ổ áp xe lợi, bơm rửa và kê đơn thuốc.", "minutes": 30, "qty": 1}, {"service": "Tái khám", "note": "Tái khám sau 24-48 giờ để xử trí triệt để răng nguyên nhân.", "minutes": 20, "qty": 1}]'),
  ('[Nhóm D] Gắn lại mão sứ / cầu răng bị sút', '[{"service": "Khám", "note": "Khám kiểm tra cùi răng không sâu tái phát và mão còn nguyên vẹn.", "minutes": 15, "qty": 1}, {"service": "Gắn lại mão sứ, cầu răng", "note": "Làm sạch xi măng cũ, xử lý bề mặt và gắn lại mão/cầu răng.", "minutes": 20, "qty": 1}]'),
  ('[Nhóm D] Mất 1 răng: Cấy ghép Implant đơn lẻ (kèm ghép xương ổ răng)', '[{"service": "Khám", "note": "Khám tổng quát, kiểm tra tiền đề nha chu và bệnh nền.", "minutes": 15, "qty": 1}, {"service": "Chụp CT Cone Beam", "note": "Chụp CT Cone Beam khảo sát thể tích xương 3 chiều.", "minutes": 15, "qty": 1}, {"service": "Cạo vôi răng, đánh bóng", "note": "Tiền đề: cạo vôi làm sạch khoang miệng trước phẫu thuật.", "minutes": 40, "qty": 1}, {"service": "Cắm trụ Implant (ca đơn giản)", "note": "Giai đoạn 1: phẫu thuật đặt trụ Implant đơn lẻ.", "minutes": 60, "qty": 1}, {"service": "Ghép xương nhân tạo ổ răng đơn giản", "note": "Ghép xương nhân tạo ổ răng đơn giản bổ sung vùng khuyết mỏng.", "minutes": 45, "qty": 1}, {"service": "Cắt chỉ, tái khám sau nhổ", "note": "Cắt chỉ sau 7 ngày; chờ tích hợp xương 3-6 tháng.", "minutes": 15, "qty": 1}, {"service": "Abutment Implant", "note": "Giai đoạn 2 (sau tích hợp xương): đặt Abutment Implant.", "minutes": 30, "qty": 1}, {"service": "Lấy dấu, thử khung phục hình", "note": "Lấy dấu trên Implant gửi Labo.", "minutes": 45, "qty": 1}, {"service": "Mão răng trên Implant", "note": "Chế tác mão răng sứ trên Implant.", "minutes": 45, "qty": 1}, {"service": "Gắn phục hình, giao hàm", "note": "Gắn phục hình trên Implant và chỉnh khớp cắn.", "minutes": 30, "qty": 1}, {"service": "Tái khám", "note": "Tái khám kiểm tra mô quanh Implant.", "minutes": 20, "qty": 1}]'),
  ('[Nhóm D] Mất 1 răng: Cầu răng sứ kim loại (3 đơn vị)', '[{"service": "Khám", "note": "Khám khoảng mất răng và độ vững 2 răng trụ.", "minutes": 15, "qty": 1}, {"service": "Chụp phim quanh chóp", "note": "Đánh giá chân răng và xương ổ 2 răng trụ.", "minutes": 5, "qty": 1}, {"service": "Tháo mão, phục hình tạm", "note": "Buổi 1: mài sửa soạn 2 răng trụ và gắn phục hình tạm.", "minutes": 25, "qty": 2}, {"service": "Lấy dấu, thử khung phục hình", "note": "Lấy dấu gửi Labo và thử khung kim loại.", "minutes": 45, "qty": 1}, {"service": "Cầu răng sứ kim loại", "note": "Chế tác cầu răng sứ kim loại 3 đơn vị (2 trụ + 1 nhịp).", "minutes": 60, "qty": 3}, {"service": "Gắn phục hình, giao hàm", "note": "Buổi 2-3: gắn cầu sứ và hướng dẫn vệ sinh gầm cầu.", "minutes": 30, "qty": 1}, {"service": "Tái khám", "note": "Tái khám sau 1-2 tuần.", "minutes": 20, "qty": 1}]'),
  ('[Nhóm D] Mất 1 răng: Cầu răng toàn sứ Zirconia (3 đơn vị)', '[{"service": "Khám", "note": "Khám khoảng mất răng và khớp cắn đối diện.", "minutes": 15, "qty": 1}, {"service": "Chụp phim quanh chóp", "note": "Đánh giá mô nha chu và chân 2 răng trụ.", "minutes": 5, "qty": 1}, {"service": "Tháo mão, phục hình tạm", "note": "Buổi 1: mài 2 răng trụ và gắn cầu tạm thẩm mỹ.", "minutes": 25, "qty": 2}, {"service": "Lấy dấu, thử khung phục hình", "note": "Lấy dấu gửi Labo và thử sườn Zirconia.", "minutes": 45, "qty": 1}, {"service": "Cầu răng toàn sứ Zirconia", "note": "Chế tác cầu răng toàn sứ Zirconia 3 đơn vị.", "minutes": 60, "qty": 3}, {"service": "Gắn phục hình, giao hàm", "note": "Buổi 2-3: gắn cố định cầu toàn sứ và chỉnh khớp.", "minutes": 30, "qty": 1}, {"service": "Tái khám", "note": "Tái khám sau 1-2 tuần.", "minutes": 20, "qty": 1}]'),
  ('[Nhóm D] Mất nhiều răng: Hàm tháo lắp khung kim loại', '[{"service": "Khám", "note": "Khám răng trụ đặt móc/tựa và sống hàm mất răng.", "minutes": 15, "qty": 1}, {"service": "Lấy dấu, thử khung phục hình", "note": "Buổi 1-3: lấy dấu, thử khung kim loại và thử răng sáp.", "minutes": 45, "qty": 1}, {"service": "Hàm tháo lắp khung kim loại", "note": "Chế tác hàm tháo lắp khung bộ kim loại.", "minutes": 30, "qty": 1}, {"service": "Gắn phục hình, giao hàm", "note": "Buổi 4: giao hàm khung và kiểm tra độ lưu giữ.", "minutes": 30, "qty": 1}, {"service": "Tái khám", "note": "Tái khám điều chỉnh móc/điểm chạm sau 1-2 tuần.", "minutes": 20, "qty": 1}]'),
  ('[Nhóm D] Mất nhiều răng: Hàm tháo lắp nhựa cứng', '[{"service": "Khám", "note": "Khám đánh giá sống hàm và niêm mạc.", "minutes": 15, "qty": 1}, {"service": "Lấy dấu, thử khung phục hình", "note": "Buổi 1-2: lấy dấu sơ khởi/cá nhân, ghi khớp và thử răng sáp.", "minutes": 45, "qty": 1}, {"service": "Hàm tháo lắp nhựa", "note": "Chế tác hàm tháo lắp nền nhựa cứng.", "minutes": 30, "qty": 1}, {"service": "Gắn phục hình, giao hàm", "note": "Buổi 3: giao hàm và hướng dẫn tháo lắp, vệ sinh.", "minutes": 30, "qty": 1}, {"service": "Tái khám", "note": "Tái khám mài chỉnh điểm cấn đau sau 1 tuần.", "minutes": 20, "qty": 1}]'),
  ('[Nhóm D] Mất nhiều răng: Hàm tháo lắp nền nhựa dẻo', '[{"service": "Khám", "note": "Khám sống hàm và răng trụ nâng đỡ.", "minutes": 15, "qty": 1}, {"service": "Lấy dấu, thử khung phục hình", "note": "Buổi 1-2: lấy dấu và thử răng gửi Labo.", "minutes": 45, "qty": 1}, {"service": "Hàm tháo lắp nền nhựa dẻo", "note": "Chế tác hàm tháo lắp nền nhựa dẻo êm nướu.", "minutes": 30, "qty": 1}, {"service": "Gắn phục hình, giao hàm", "note": "Buổi 3: giao hàm và hướng dẫn bảo quản.", "minutes": 30, "qty": 1}, {"service": "Tái khám", "note": "Tái khám chỉnh cấn sau 1 tuần.", "minutes": 20, "qty": 1}]'),
  ('[Nhóm D] Phục hồi gián tiếp Inlay/Onlay sứ bảo tồn mô răng', '[{"service": "Khám", "note": "Khám xoang vỡ lớn múi răng hàm còn tủy sống.", "minutes": 15, "qty": 1}, {"service": "Chụp phim quanh chóp", "note": "Kiểm tra mô quanh chóp và buồng tủy.", "minutes": 5, "qty": 1}, {"service": "Inlay/Onlay sứ", "note": "Buổi 1: sửa soạn xoang Inlay/Onlay và che ngà.", "minutes": 50, "qty": 1}, {"service": "Lấy dấu, thử khung phục hình", "note": "Lấy dấu gửi Labo chế tác miếng ghép sứ.", "minutes": 45, "qty": 1}, {"service": "Gắn phục hình, giao hàm", "note": "Buổi 2: thử khít sát và gắn dính Inlay/Onlay sứ.", "minutes": 30, "qty": 1}, {"service": "Tái khám", "note": "Tái khám sau 1-2 tuần.", "minutes": 20, "qty": 1}]'),
  ('[Nhóm D] Răng cửa thẩm mỹ: Mặt dán sứ Veneer (2 răng)', '[{"service": "Khám", "note": "Khám thiết kế nụ cười và chọn màu sứ.", "minutes": 15, "qty": 1}, {"service": "Cạo vôi răng, đánh bóng", "note": "Tiền đề: cạo vôi, làm sạch nướu trước khi lấy dấu.", "minutes": 40, "qty": 1}, {"service": "Mặt dán sứ Veneer", "note": "Buổi 1: sửa soạn men răng tối thiểu cho 2 mặt dán sứ Veneer.", "minutes": 75, "qty": 2}, {"service": "Lấy dấu, thử khung phục hình", "note": "Lấy dấu gửi Labo và thử Veneer trên miệng.", "minutes": 45, "qty": 1}, {"service": "Gắn phục hình, giao hàm", "note": "Buổi 2: dán dính Veneer bằng xi măng Resin và chỉnh khớp.", "minutes": 30, "qty": 1}, {"service": "Tái khám", "note": "Tái khám sau 2 tuần.", "minutes": 20, "qty": 1}]'),
  ('[Nhóm D] Răng vỡ lớn đã chữa tủy: Bọc mão sứ kim loại', '[{"service": "Khám", "note": "Khám răng đã điều trị tủy cần phục hình bảo vệ.", "minutes": 15, "qty": 1}, {"service": "Chụp phim quanh chóp", "note": "Kiểm tra ống tủy và mô quanh chóp trên phim.", "minutes": 5, "qty": 1}, {"service": "Chốt sợi, cùi giả", "note": "Buổi 1: đóng chốt sợi và dựng cùi giả.", "minutes": 30, "qty": 1}, {"service": "Lấy dấu, thử khung phục hình", "note": "Mài cùi, lấy dấu gửi Labo (lập Phiếu Labo).", "minutes": 45, "qty": 1}, {"service": "Mão răng sứ kim loại", "note": "Chế tác mão răng sứ kim loại.", "minutes": 60, "qty": 1}, {"service": "Gắn phục hình, giao hàm", "note": "Buổi 2: thử và gắn cố định mão sứ.", "minutes": 30, "qty": 1}, {"service": "Tái khám", "note": "Tái khám kiểm tra sau 1-2 tuần.", "minutes": 20, "qty": 1}]'),
  ('[Nhóm D] Thay mão sứ cũ sang mão toàn sứ Emax', '[{"service": "Khám", "note": "Khám mão cũ hở bờ / đen viền nướu.", "minutes": 15, "qty": 1}, {"service": "Chụp phim quanh chóp", "note": "Đánh giá cùi răng thật bên dưới mão cũ.", "minutes": 5, "qty": 1}, {"service": "Tháo mão, phục hình tạm", "note": "Buổi 1: cắt tháo mão cũ, sửa soạn lại cùi và gắn răng tạm.", "minutes": 25, "qty": 1}, {"service": "Lấy dấu, thử khung phục hình", "note": "Lấy dấu silicon gửi Labo, so màu răng.", "minutes": 45, "qty": 1}, {"service": "Mão răng Emax", "note": "Chế tác mão toàn sứ Emax thẩm mỹ cao.", "minutes": 60, "qty": 1}, {"service": "Gắn phục hình, giao hàm", "note": "Buổi 2: thử sườn/màu, gắn dính mão Emax.", "minutes": 30, "qty": 1}, {"service": "Tái khám", "note": "Tái khám kiểm tra nướu và khớp cắn sau 2 tuần.", "minutes": 20, "qty": 1}]'),
  ('[Nhóm D] Đệm hàm, sửa chữa hàm tháo lắp cũ', '[{"service": "Khám", "note": "Khám độ lỏng/nứt gãy của hàm tháo lắp đang dùng.", "minutes": 15, "qty": 1}, {"service": "Lấy dấu, thử khung phục hình", "note": "Lấy dấu đệm hàm gửi Labo (nếu đệm gián tiếp).", "minutes": 45, "qty": 1}, {"service": "Đệm hàm, sửa chữa hàm tháo lắp", "note": "Đệm lại nền hàm hoặc vá hàm, thêm răng vào hàm cũ.", "minutes": 30, "qty": 1}, {"service": "Gắn phục hình, giao hàm", "note": "Giao lại hàm và chỉnh điểm cấn.", "minutes": 30, "qty": 1}]'),
  ('[Nhóm E] Niềng răng mắc cài kim loại (ca đơn giản)', '[{"service": "Khám", "note": "Khám chỉnh nha, lấy dấu mẫu hàm và phân tích khớp cắn.", "minutes": 15, "qty": 1}, {"service": "Chụp phim panorama", "note": "Chụp phim toàn cảnh Panorama đánh giá toàn bộ mầm răng/chân răng.", "minutes": 10, "qty": 1}, {"service": "Chụp phim sọ nghiêng (Cephalometric)", "note": "Chụp phim sọ nghiêng Cephalometric đo đạc xương - răng.", "minutes": 10, "qty": 1}, {"service": "Cạo vôi răng, đánh bóng", "note": "Tiền đề bắt buộc: cạo vôi làm sạch trước khi gắn mắc cài.", "minutes": 40, "qty": 1}, {"service": "Niềng răng mắc cài kim loại (ca đơn giản)", "note": "Gắn mắc cài kim loại 2 hàm, đi dây cung khởi đầu (~90 phút).", "minutes": 90, "qty": 1}, {"service": "Tái khám siết niềng răng", "note": "Tái khám siết niềng mỗi 4-6 tuần (ước tính 20 buổi).", "minutes": 25, "qty": 1}, {"service": "Tháo mắc cài và làm sạch keo sau niềng", "note": "Kết thúc điều trị: tháo mắc cài, làm sạch keo và đánh bóng.", "minutes": 45, "qty": 1}, {"service": "Hàm duy trì sau niềng", "note": "Lấy dấu gửi Labo và giao 2 hàm duy trì sau niềng.", "minutes": 20, "qty": 2}]'),
  ('[Nhóm E] Niềng răng mắc cài sứ / tự buộc (có cắm Minivis)', '[{"service": "Khám", "note": "Khám chỉnh nha thẩm mỹ và lập kế hoạch neo chặn.", "minutes": 15, "qty": 1}, {"service": "Chụp phim panorama", "note": "Chụp phim toàn cảnh Panorama.", "minutes": 10, "qty": 1}, {"service": "Chụp phim sọ nghiêng (Cephalometric)", "note": "Chụp phim sọ nghiêng Cephalometric.", "minutes": 10, "qty": 1}, {"service": "Cạo vôi răng, đánh bóng", "note": "Tiền đề: cạo vôi, đánh bóng trước gắn mắc cài.", "minutes": 40, "qty": 1}, {"service": "Niềng răng mắc cài sứ, tự buộc (ca đơn giản)", "note": "Gắn mắc cài sứ / tự buộc 2 hàm.", "minutes": 90, "qty": 1}, {"service": "Cắm Minivis chỉnh nha", "note": "Cắm 2 Minivis chỉnh nha hỗ trợ neo chặn kéo răng.", "minutes": 25, "qty": 2}, {"service": "Tái khám siết niềng răng", "note": "Tái khám điều chỉnh dây cung / lực kéo mỗi 4-6 tuần (20 buổi).", "minutes": 25, "qty": 1}, {"service": "Tháo mắc cài và làm sạch keo sau niềng", "note": "Tháo mắc cài, tháo Minivis và làm sạch men răng.", "minutes": 45, "qty": 1}, {"service": "Hàm duy trì sau niềng", "note": "Lấy dấu Labo và giao 2 hàm duy trì sau niềng.", "minutes": 20, "qty": 2}]');

CREATE TEMP TABLE d_material (pos serial, category text, name text, unit text) ON COMMIT DROP;
INSERT INTO d_material (category, name, unit) VALUES
  ('Chỉ khâu và phẫu thuật', 'Chỉ khâu không tiêu', 'sợi'),
  ('Chỉ khâu và phẫu thuật', 'Chỉ khâu tiêu', 'sợi'),
  ('Chỉ khâu và phẫu thuật', 'Lưỡi dao mổ', 'cái'),
  ('Chỉ khâu và phẫu thuật', 'Xốp cầm máu', 'miếng'),
  ('Dụng cụ cầm tay', 'Bay trám composite', 'cái'),
  ('Dụng cụ cầm tay', 'Cây lấy cao răng tay', 'cái'),
  ('Dụng cụ cầm tay', 'Cây nạy răng', 'cái'),
  ('Dụng cụ cầm tay', 'Gương khám nha khoa', 'cái'),
  ('Dụng cụ cầm tay', 'Kìm nhổ răng', 'cái'),
  ('Dụng cụ cầm tay', 'Kẹp gắp nha khoa', 'cái'),
  ('Dụng cụ cầm tay', 'Thám trâm', 'cái'),
  ('Dụng cụ nội nha và mũi khoan', 'Kim bơm rửa ống tủy', 'cái'),
  ('Dụng cụ nội nha và mũi khoan', 'Mũi khoan kim cương', 'cái'),
  ('Dụng cụ nội nha và mũi khoan', 'Mũi khoan tay chậm', 'cái'),
  ('Dụng cụ nội nha và mũi khoan', 'Trâm máy NiTi', 'cây'),
  ('Dụng cụ nội nha và mũi khoan', 'Trâm nội nha tay K-file', 'cây'),
  ('Implant', 'Abutment Implant', 'cái'),
  ('Implant', 'Trụ Implant', 'cái'),
  ('Implant', 'Trụ lành thương', 'cái'),
  ('Lấy dấu và phục hình', 'Alginate lấy dấu', 'g'),
  ('Lấy dấu và phục hình', 'Silicone lấy dấu', 'bộ'),
  ('Lấy dấu và phục hình', 'Vật liệu làm răng tạm', 'bộ'),
  ('Lấy dấu và phục hình', 'Xi măng gắn mão', 'bộ'),
  ('Thuốc tê và kim', 'Gel tê bề mặt', 'g'),
  ('Thuốc tê và kim', 'Kim tê nha khoa', 'cái'),
  ('Thuốc tê và kim', 'Thuốc tê Lidocaine 2% (ống 1,8 mL)', 'ống'),
  ('Tẩy trắng', 'Gel tẩy trắng tại ghế', 'bộ'),
  ('Tẩy trắng', 'Gel tẩy trắng tại nhà', 'ống'),
  ('Vô trùng và bảo hộ', 'Bông cuộn nha khoa', 'cuộn'),
  ('Vô trùng và bảo hộ', 'Dung dịch sát khuẩn dụng cụ', 'mL'),
  ('Vô trùng và bảo hộ', 'Găng tay y tế', 'cái'),
  ('Vô trùng và bảo hộ', 'Khăn trải bệnh nhân', 'cái'),
  ('Vô trùng và bảo hộ', 'Khẩu trang y tế', 'cái'),
  ('Vô trùng và bảo hộ', 'Túi hấp tiệt trùng', 'cái'),
  ('Vô trùng và bảo hộ', 'Ống hút nước bọt', 'cái'),
  ('Vật liệu nội nha', 'Chốt sợi', 'cái'),
  ('Vật liệu nội nha', 'Côn giấy', 'cây'),
  ('Vật liệu nội nha', 'Dung dịch NaOCl 3%', 'mL'),
  ('Vật liệu nội nha', 'Gutta-percha', 'cây'),
  ('Vật liệu nội nha', 'Sealer nội nha', 'bộ'),
  ('Vật liệu trám', 'Axit etching', 'mL'),
  ('Vật liệu trám', 'Composite thẩm mỹ', 'g'),
  ('Vật liệu trám', 'Composite đặc', 'g'),
  ('Vật liệu trám', 'Giấy cắn', 'tờ'),
  ('Vật liệu trám', 'Glass ionomer (GIC) viên nang', 'viên'),
  ('Vật liệu trám', 'Keo dán composite', 'mL'),
  ('Vật liệu nội nha', 'Biodentine che tủy (viên nang)', 'viên'),
  ('Vật liệu nội nha', 'Calcium hydroxide đặt ống tủy', 'g'),
  ('Vật liệu trám', 'Vecni fluor', 'liều'),
  ('Vật liệu trám', 'Chất chống ê buốt ngà', 'mL'),
  ('Vật liệu trám', 'Đá đính răng', 'viên'),
  ('Vô trùng và bảo hộ', 'Đê cao su cách ly', 'tấm'),
  ('Implant', 'Bột xương nhân tạo', 'g'),
  ('Implant', 'Màng collagen tự tiêu', 'miếng'),
  ('Lấy dấu và phục hình', 'Chỉ co nướu', 'cm'),
  ('Lấy dấu và phục hình', 'Khay lấy dấu', 'cái'),
  ('Lấy dấu và phục hình', 'Sáp cắn', 'tấm'),
  ('Tẩy trắng', 'Gel bảo vệ nướu khi tẩy trắng', 'ống'),
  ('Chỉnh nha', 'Mắc cài kim loại', 'bộ'),
  ('Chỉnh nha', 'Mắc cài sứ tự buộc', 'bộ'),
  ('Chỉnh nha', 'Dây cung NiTi', 'sợi'),
  ('Chỉnh nha', 'Thun buộc chỉnh nha', 'cái'),
  ('Chỉnh nha', 'Minivis chỉnh nha', 'cái');

CREATE TEMP TABLE d_diagnosis (pos serial, code text, name text, description text) ON COMMIT DROP;
INSERT INTO d_diagnosis (code, name, description) VALUES
  ('K02.9', 'Sâu răng', 'ICD-10 K02.9: Sâu răng, không đặc hiệu'),
  ('K02.0', 'Sâu men răng', 'ICD-10 K02.0: Sâu răng giới hạn ở men'),
  ('K02.1', 'Sâu ngà răng', 'ICD-10 K02.1: Sâu ngà'),
  ('K02.2', 'Sâu cement chân răng', 'ICD-10 K02.2: Sâu cement'),
  ('K02.3', 'Sâu răng ngừng tiến triển', 'ICD-10 K02.3: Sâu răng ngừng tiến triển'),
  ('K04.0', 'Viêm tủy răng', 'ICD-10 K04.0: Viêm tủy'),
  ('K04.1', 'Tủy răng bị hoại tử', 'ICD-10 K04.1: Hoại tử tủy'),
  ('K04.4', 'Viêm quanh chóp cấp', 'ICD-10 K04.4: Viêm quanh chóp cấp có nguồn gốc từ tủy'),
  ('K04.5', 'Viêm quanh chóp răng', 'ICD-10 K04.5: Viêm quanh chóp mạn'),
  ('K04.6', 'Áp xe quanh chóp có lỗ dò', 'ICD-10 K04.6: Áp xe quanh chóp có lỗ dò'),
  ('K04.7', 'Áp-xe', 'ICD-10 K04.7: Áp xe quanh chóp không có lỗ dò'),
  ('K04.8', 'Nang quanh chóp răng', 'ICD-10 K04.8: Nang chân răng'),
  ('K05.0', 'Viêm lợi cấp', 'ICD-10 K05.0: Viêm lợi cấp'),
  ('K05.1', 'Viêm lợi, nướu', 'ICD-10 K05.1: Viêm lợi mạn'),
  ('K05.2', 'Áp xe nha chu', 'ICD-10 K05.2: Viêm nha chu cấp (áp xe nha chu)'),
  ('K05.3', 'Viêm nha chu', 'ICD-10 K05.3: Viêm nha chu mạn'),
  ('K06.0', 'Tụt lợi (co nướu)', 'ICD-10 K06.0: Tụt lợi'),
  ('K06.1', 'Phì đại lợi', 'ICD-10 K06.1: Phì đại lợi'),
  ('K00.0', 'Thiếu răng bẩm sinh', 'ICD-10 K00.0: Không có răng (thiếu răng bẩm sinh)'),
  ('K00.1', 'Răng thừa', 'ICD-10 K00.1: Răng thừa'),
  ('K00.3', 'Răng bị nhiễm fluor', 'ICD-10 K00.3: Răng lốm đốm (nhiễm fluor)'),
  ('K00.6', 'Răng sữa chậm rụng', 'ICD-10 K00.6: Rối loạn mọc răng (răng sữa tồn tại)'),
  ('K00.8', 'Răng bị nhiễm tetra', 'ICD-10 K00.8: Rối loạn khác của sự phát triển răng (nhiễm sắc nội sinh)'),
  ('K01.0', 'Răng ngầm trong xương', 'ICD-10 K01.0: Răng ngầm'),
  ('K01.1', 'Răng khôn mọc lệch/ngầm', 'ICD-10 K01.1: Răng mọc kẹt'),
  ('K03.0', 'Mòn răng do nghiến', 'ICD-10 K03.0: Mòn răng do cọ xát'),
  ('K03.1', 'Mòn cổ răng', 'ICD-10 K03.1: Mòn răng do mài mòn cơ học'),
  ('K03.2', 'Mòn răng do axit', 'ICD-10 K03.2: Mòn răng do hóa chất (axit)'),
  ('K03.6', 'Răng bám vôi/cao', 'ICD-10 K03.6: Cặn bám trên răng (vôi răng, mảng bám, nhiễm màu ngoại sinh)'),
  ('K03.7', 'Răng bị nhiễm màu, ố', 'ICD-10 K03.7: Thay đổi màu mô cứng của răng sau khi mọc'),
  ('K03.8', 'Răng bị ê buốt', 'ICD-10 K03.8: Bệnh xác định khác của mô cứng răng (ngà nhạy cảm)'),
  ('K07.1', 'Lệch lạc xương hàm', 'ICD-10 K07.1: Bất thường quan hệ xương hàm - nền sọ'),
  ('K07.2', 'Răng bị nhô (vẩu, hô)', 'ICD-10 K07.2: Bất thường quan hệ giữa hai cung răng'),
  ('K07.3', 'Răng mọc thưa', 'ICD-10 K07.3: Bất thường vị trí răng (thưa, chen chúc, xoay)'),
  ('K07.4', 'Hàm răng không đều đặn', 'ICD-10 K07.4: Lệch lạc khớp cắn, không đặc hiệu'),
  ('K07.6', 'Đau khớp hàm', 'ICD-10 K07.6: Rối loạn khớp thái dương hàm'),
  ('K08.1', 'Mất răng', 'ICD-10 K08.1: Mất răng do tai nạn, nhổ răng hoặc bệnh nha chu khu trú'),
  ('K08.2', 'Teo sống hàm mất răng', 'ICD-10 K08.2: Teo sống hàm vùng mất răng'),
  ('K08.3', 'Chân răng bị hư/hỏng', 'ICD-10 K08.3: Chân răng còn sót lại'),
  ('K08.8', 'Đau nhức răng', 'ICD-10 K08.8: Đau răng chưa rõ nguyên nhân và rối loạn xác định khác của răng'),
  ('K09.0', 'Nang thân răng', 'ICD-10 K09.0: Nang do răng trong quá trình phát triển'),
  ('K10.3', 'Viêm ổ răng khô', 'ICD-10 K10.3: Viêm huyệt ổ răng (ổ răng khô)'),
  ('K11.2', 'Viêm tuyến nước bọt', 'ICD-10 K11.2: Viêm tuyến nước bọt'),
  ('K12.0', 'Nhiệt miệng (loét áp-tơ)', 'ICD-10 K12.0: Loét áp-tơ miệng tái phát'),
  ('K12.1', 'Viêm niêm mạc miệng', 'ICD-10 K12.1: Các dạng viêm miệng khác'),
  ('K13.0', 'Viêm môi, nứt khóe miệng', 'ICD-10 K13.0: Bệnh của môi'),
  ('K14.0', 'Viêm lưỡi', 'ICD-10 K14.0: Viêm lưỡi'),
  ('S02.5', 'Răng bị mẻ, vỡ', 'ICD-10 S02.5: Gãy răng do chấn thương'),
  (NULL, 'Răng bị nứt/tét', 'Nứt răng: ghi K03.8, hoặc S02.5 nếu do chấn thương.'),
  (NULL, 'Răng bị lung lay', 'Ghi mã theo nguyên nhân: K05.3 (nha chu), S03.2 (trật khớp răng do chấn thương).'),
  (NULL, 'Nhiễm trùng ổ răng', 'Ghi mã theo nguyên nhân: K04.7 (áp xe quanh chóp), K10.2 (viêm xương hàm), K10.3 (ổ răng khô).'),
  (NULL, 'Chấn thương răng', 'S02.5 (gãy răng), S03.2 (trật khớp răng).'),
  (NULL, 'Chấn thương khớp cắn', 'Sang chấn khớp cắn; thường đi kèm K05.3 hoặc K07.6.'),
  (NULL, 'Biến chứng sau nhổ răng/tiểu phẫu', 'Ổ răng khô: K10.3; chảy máu, nhiễm trùng sau thủ thuật: nhóm T81.'),
  (NULL, 'Miếng trám/hàn cũ bị hư hỏng/đổi màu', 'Phục hồi cũ hỏng; sâu tái phát ghi K02.'),
  (NULL, 'Răng giả hư hỏng, lỏng, gãy vỡ, mất', 'Hàm giả, mão, cầu hư hỏng cần làm lại hoặc sửa.'),
  (NULL, 'Mắc cài/khí cụ niềng răng bị hư hỏng, mất', 'Khí cụ chỉnh nha bong, gãy hoặc mất.');

CREATE TEMP TABLE d_reference (pos serial, kind text, code text, name text) ON COMMIT DROP;
INSERT INTO d_reference (kind, code, name) VALUES
  ('patient-sources', 'GIOITHIEU', 'Người quen giới thiệu'),
  ('patient-sources', 'FACEBOOK', 'Facebook'),
  ('patient-sources', 'GOOGLE', 'Google / Website'),
  ('patient-sources', 'ZALO', 'Zalo'),
  ('patient-sources', 'TIKTOK', 'TikTok'),
  ('patient-sources', 'VANGLAI', 'Đi ngang qua phòng khám'),
  ('patient-sources', 'DOANHNGHIEP', 'Doanh nghiệp liên kết'),
  ('occupations', 'NN01', 'Học sinh - sinh viên'),
  ('occupations', 'NN02', 'Nhân viên văn phòng'),
  ('occupations', 'NN03', 'Công nhân'),
  ('occupations', 'NN04', 'Kinh doanh tự do'),
  ('occupations', 'NN05', 'Giáo viên'),
  ('occupations', 'NN06', 'Cán bộ - công chức'),
  ('occupations', 'NN07', 'Nhân viên y tế'),
  ('occupations', 'NN08', 'Nội trợ'),
  ('occupations', 'NN09', 'Hưu trí'),
  ('occupations', 'NN10', 'Lao động tự do'),
  ('care-types', 'CS-SAUDT', 'Gọi hỏi thăm sau điều trị'),
  ('care-types', 'CS-TAIKHAM', 'Nhắc lịch tái khám'),
  ('care-types', 'CS-DINHKY', 'Nhắc khám và cạo vôi định kỳ 6 tháng'),
  ('care-types', 'CS-SAUNHO', 'Hướng dẫn chăm sóc sau nhổ răng'),
  ('care-types', 'CS-SINHNHAT', 'Chúc mừng sinh nhật');

CREATE TEMP TABLE d_medicine (pos serial, code text, name text, ingredient text, strength text, dosage_form text, unit text, price bigint, packaging text, instructions text) ON COMMIT DROP;
INSERT INTO d_medicine (code, name, ingredient, strength, dosage_form, unit, price, packaging, instructions) VALUES
  ('MED-STARTER-001', 'Paracetamol 500 mg', 'Paracetamol', '500 mg', 'Viên nén', 'viên', 1000, 'Hộp 10 vỉ x 10 viên', NULL),
  ('MED-STARTER-002', 'Ibuprofen 400 mg', 'Ibuprofen', '400 mg', 'Viên nén', 'viên', 1500, 'Hộp 10 vỉ x 10 viên', NULL),
  ('MED-STARTER-003', 'Amoxicillin 500 mg', 'Amoxicillin', '500 mg', 'Viên nang', 'viên', 1200, 'Hộp 10 vỉ x 10 viên', NULL),
  ('MED-STARTER-004', 'Metronidazole 250 mg', 'Metronidazole', '250 mg', 'Viên nén', 'viên', 500, 'Hộp 10 vỉ x 10 viên', NULL),
  ('MED-STARTER-005', 'Chlorhexidine 0,12%', 'Chlorhexidine', '0,12%', 'Dung dịch súc miệng', 'ml', 300, 'Chai 250 ml', NULL),
  ('MED-STARTER-006', 'Spiramycin + Metronidazole', 'Spiramycin; Metronidazole', '750.000 IU + 125 mg', 'Viên nén bao phim', 'viên', 3500, 'Hộp 2 vỉ x 10 viên', 'Uống sau ăn.'),
  ('MED-STARTER-007', 'Alpha chymotrypsin 4,2 mg', 'Alpha chymotrypsin', '4,2 mg', 'Viên nén', 'viên', 1000, 'Hộp 2 vỉ x 10 viên', 'Ngậm dưới lưỡi cho tan dần.'),
  ('MED-STARTER-008', 'Clindamycin 300 mg', 'Clindamycin', '300 mg', 'Viên nang', 'viên', 4000, 'Hộp 2 vỉ x 10 viên', 'Uống với nhiều nước.'),
  ('MED-STARTER-009', 'Amoxicillin + Acid clavulanic 625 mg', 'Amoxicillin; Acid clavulanic', '500 mg + 125 mg', 'Viên nén bao phim', 'viên', 9000, 'Hộp 2 vỉ x 7 viên', 'Uống ngay đầu bữa ăn.'),
  ('MED-STARTER-010', 'Gel nha chu Metronidazole + Chlorhexidine', 'Metronidazole; Chlorhexidine', '10 mg/g + 0,25%', 'Gel bôi', 'tuýp', 65000, 'Tuýp 20 g', 'Bôi lên vùng nướu sau khi chải răng.'),
  ('MED-STARTER-011', 'Cefuroxime 500 mg', 'Cefuroxime', '500 mg', 'Viên nén bao phim', 'viên', 8000, 'Hộp 2 vỉ x 5 viên', 'Uống sau ăn.'),
  ('MED-STARTER-012', 'Cephalexin 500 mg', 'Cephalexin', '500 mg', 'Viên nang', 'viên', 1500, 'Hộp 10 vỉ x 10 viên', NULL),
  ('MED-STARTER-013', 'Azithromycin 500 mg', 'Azithromycin', '500 mg', 'Viên nén bao phim', 'viên', 7000, 'Hộp 1 vỉ x 3 viên', 'Uống 1 lần mỗi ngày, trước ăn 1 giờ hoặc sau ăn 2 giờ.'),
  ('MED-STARTER-014', 'Paracetamol + Codein 500 mg/30 mg', 'Paracetamol; Codein phosphat', '500 mg + 30 mg', 'Viên sủi', 'viên', 4500, 'Hộp 4 vỉ x 4 viên', 'Hòa tan hoàn toàn trong nước. Không dùng cho trẻ dưới 12 tuổi.'),
  ('MED-STARTER-015', 'Paracetamol + Ibuprofen 325 mg/200 mg', 'Paracetamol; Ibuprofen', '325 mg + 200 mg', 'Viên nén', 'viên', 1500, 'Hộp 10 vỉ x 10 viên', 'Uống sau ăn.'),
  ('MED-STARTER-016', 'Meloxicam 7,5 mg', 'Meloxicam', '7,5 mg', 'Viên nén', 'viên', 1000, 'Hộp 2 vỉ x 10 viên', 'Uống sau ăn.'),
  ('MED-STARTER-017', 'Celecoxib 200 mg', 'Celecoxib', '200 mg', 'Viên nang', 'viên', 3000, 'Hộp 3 vỉ x 10 viên', 'Uống sau ăn.'),
  ('MED-STARTER-018', 'Diclofenac 50 mg', 'Diclofenac natri', '50 mg', 'Viên nén bao tan trong ruột', 'viên', 800, 'Hộp 10 vỉ x 10 viên', 'Uống sau ăn, nuốt nguyên viên.'),
  ('MED-STARTER-019', 'Methylprednisolone 16 mg', 'Methylprednisolone', '16 mg', 'Viên nén', 'viên', 3500, 'Hộp 3 vỉ x 10 viên', 'Uống buổi sáng sau ăn.'),
  ('MED-STARTER-020', 'Acid tranexamic 500 mg', 'Acid tranexamic', '500 mg', 'Viên nén bao phim', 'viên', 4000, 'Hộp 10 vỉ x 10 viên', 'Dùng khi chảy máu sau nhổ răng theo chỉ định.'),
  ('MED-STARTER-021', 'Omeprazole 20 mg', 'Omeprazole', '20 mg', 'Viên nang tan trong ruột', 'viên', 1000, 'Hộp 2 vỉ x 7 viên', 'Uống trước ăn sáng 30 phút.'),
  ('MED-STARTER-022', 'Triamcinolone acetonide 0,1%', 'Triamcinolone acetonide', '0,1%', 'Thuốc mỡ bôi niêm mạc miệng', 'tuýp', 35000, 'Tuýp 5 g', 'Bôi lớp mỏng lên vết loét sau ăn và trước khi ngủ.'),
  ('MED-STARTER-023', 'Povidone-iodine 1% súc miệng', 'Povidone-iodine', '1%', 'Dung dịch súc miệng', 'ml', 400, 'Chai 125 ml', 'Súc miệng 10 ml, 2-3 lần mỗi ngày, không nuốt.');

CREATE TEMP TABLE d_lab_type (pos serial, code text, name text, unit text, price bigint, warranty text, lab_code text) ON COMMIT DROP;
INSERT INTO d_lab_type (code, name, unit, price, warranty, lab_code) VALUES
  ('LW-01', 'Mão sứ kim loại', 'Tooth', 500000, 'Bảo hành 3 năm', 'LAB-01'),
  ('LW-02', 'Mão toàn sứ Zirconia', 'Tooth', 1500000, 'Bảo hành 10 năm', 'LAB-02'),
  ('LW-03', 'Mão trên Implant', 'Tooth', 1800000, 'Bảo hành 5 năm', 'LAB-01'),
  ('LW-04', 'Cầu răng sứ kim loại', 'Tooth', 500000, 'Bảo hành 3 năm', 'LAB-02'),
  ('LW-05', 'Hàm tháo lắp nhựa', 'Jaw', 1000000, 'Bảo hành 1 năm', 'LAB-01'),
  ('LW-06', 'Mặt dán sứ Veneer', 'Tooth', 2000000, 'Bảo hành 10 năm', 'LAB-02'),
  ('LW-07', 'Hàm duy trì sau niềng', 'Jaw', 400000, NULL, 'LAB-01'),
  ('LW-08', 'Mão toàn sứ Emax', 'Tooth', 2200000, 'Bảo hành 10 năm', 'LAB-02'),
  ('LW-09', 'Inlay/Onlay sứ', 'Tooth', 1200000, 'Bảo hành 5 năm', 'LAB-02'),
  ('LW-10', 'Cầu răng toàn sứ Zirconia', 'Tooth', 1500000, 'Bảo hành 10 năm', 'LAB-02'),
  ('LW-11', 'Hàm tháo lắp khung kim loại', 'Jaw', 2000000, 'Bảo hành 2 năm', 'LAB-01'),
  ('LW-12', 'Hàm tháo lắp nhựa dẻo', 'Jaw', 1800000, 'Bảo hành 2 năm', 'LAB-01'),
  ('LW-13', 'Máng chống nghiến', 'Jaw', 500000, NULL, 'LAB-01'),
  ('LW-14', 'Máng tẩy trắng', 'Jaw', 250000, NULL, 'LAB-01'),
  ('LW-15', 'Mão sứ Titanium', 'Tooth', 800000, 'Bảo hành 5 năm', 'LAB-01'),
  ('LW-16', 'Cùi giả kim loại đúc', 'Tooth', 300000, NULL, 'LAB-01'),
  ('LW-17', 'Khí cụ giữ khoảng', 'Jaw', 500000, NULL, 'LAB-02');

-- ===== Dịch vụ theo chi nhánh =====
WITH ins AS (
  INSERT INTO "SCHEDULING_SERVICE" ("BranchId", "Name", "PublicDurationMinutes", "Active", "PublicBookable", "IsInitialExamination", "ReferenceUnitPriceVnd", "PriceVersion", "Unit")
  SELECT b."Id", d.name, d.minutes, TRUE, d.bookable, FALSE, d.price, 1, d.unit
  FROM sync_branch b CROSS JOIN d_service d
  WHERE NOT EXISTS (SELECT 1 FROM "SCHEDULING_SERVICE" s WHERE s."BranchId" = b."Id" AND upper(s."Name") = upper(d.name))
  ORDER BY b."Id", d.pos
  RETURNING 1)
INSERT INTO sync_log (section, action, n) SELECT 'Dịch vụ', 'thêm', count(*) FROM ins;

-- ===== Kế hoạch điều trị mẫu =====
WITH old AS (
  UPDATE "TREATMENT_TEMPLATE" t SET "DeletedAt" = now()
  FROM sync_opt o
  WHERE o.retire_seed_plans AND t."DeletedAt" IS NULL AND t."BranchId" IN (SELECT "Id" FROM sync_branch)
    AND t."Name" IN ('Sâu răng đơn giản 1-2 mặt', 'Điều trị tủy răng 1 chân và bọc mão', 'Điều trị tủy răng hàm và bọc mão',
      'Cạo vôi răng và viêm lợi nhẹ', 'Nhổ răng khôn mọc lệch nhẹ', 'Mất 1 răng: làm implant đơn lẻ', 'Mất 1 răng: làm cầu răng sứ',
      'Mất nhiều răng: hàm tháo lắp', 'Tẩy trắng răng', 'Trẻ em: sâu răng sữa', 'Niềng răng ca đơn giản', 'Răng vỡ lớn đã chữa tủy: bọc mão',
      'Sâu nhiều răng', 'Đau cấp: viêm tủy hoặc áp xe', 'Nhổ răng không giữ được rồi phục hình', 'Duy trì định kỳ 6 tháng', 'Răng cửa thẩm mỹ: mặt dán sứ')
  RETURNING 1)
INSERT INTO sync_log (section, action, n) SELECT 'Kế hoạch mẫu cũ (--seed-clinic-catalog)', 'ẩn', count(*) FROM old;

CREATE TEMP TABLE sync_new_plan ON COMMIT DROP AS
SELECT gen_random_uuid() AS id, b."Id" AS branch_id, p.name, p.items, p.pos
FROM sync_branch b CROSS JOIN d_plan p
WHERE NOT EXISTS (SELECT 1 FROM "TREATMENT_TEMPLATE" t WHERE t."BranchId" = b."Id" AND t."DeletedAt" IS NULL AND upper(t."Name") = upper(p.name));

CREATE TEMP TABLE sync_new_plan_item ON COMMIT DROP AS
SELECT n.id AS template_id, a.ord AS position, s."Id" AS service_id, s."Name" AS service_name, a.e
     , COALESCE((a.e->>'cost')::bigint, COALESCE(s."ReferenceUnitPriceVnd", 0) * COALESCE((a.e->>'qty')::int, 1)) AS cost
FROM sync_new_plan n
CROSS JOIN LATERAL jsonb_array_elements(n.items) WITH ORDINALITY AS a(e, ord)
LEFT JOIN LATERAL (
  SELECT x."Id", x."Name", x."ReferenceUnitPriceVnd" FROM "SCHEDULING_SERVICE" x
  WHERE x."BranchId" = n.branch_id AND upper(x."Name") = upper(a.e->>'service')
  ORDER BY x."Active" DESC, x."IsInitialExamination" DESC, x."PublicBookable" DESC, x."Id" LIMIT 1) s ON TRUE;
DO $$ BEGIN
  IF EXISTS (SELECT 1 FROM sync_new_plan_item WHERE service_id IS NULL) THEN
    RAISE EXCEPTION 'Kế hoạch mẫu tham chiếu dịch vụ không có trong chi nhánh: %',
      (SELECT string_agg(DISTINCT e->>'service', ', ') FROM sync_new_plan_item WHERE service_id IS NULL);
  END IF;
END $$;

WITH ins AS (
  INSERT INTO "TREATMENT_TEMPLATE" ("Id", "BranchId", "Name", "Version", "CreatedBy", "CreatedAt", "DeletedAt", "Items")
  SELECT n.id, n.branch_id, n.name, 1, (SELECT "Id" FROM sync_actor), now(), NULL,
    (SELECT jsonb_agg(jsonb_build_object(
        'Id', gen_random_uuid(), 'TemplateId', i.template_id, 'Position', i.position, 'Date', NULL, 'TeethJson', '[]',
        'ServiceId', i.service_id, 'ServiceName', i.service_name, 'EstimatedMinutes', (i.e->>'minutes')::int, 'Note', i.e->>'note',
        'DentistId', NULL, 'DentistName', NULL, 'AssistantId', NULL, 'AssistantName', NULL, 'CostVnd', i.cost, 'DeletedAt', NULL)
      ORDER BY i.position)
     FROM sync_new_plan_item i WHERE i.template_id = n.id)
  FROM sync_new_plan n ORDER BY n.branch_id, n.pos
  RETURNING 1)
INSERT INTO sync_log (section, action, n) SELECT 'Kế hoạch điều trị mẫu', 'thêm', count(*) FROM ins;

-- ===== Dụng cụ - vật tư =====
WITH ins AS (
  INSERT INTO "MATERIAL_CATEGORY" ("Id", "Name", "Version", "IsDeleted")
  SELECT gen_random_uuid(), c.category, 1, FALSE
  FROM (SELECT category, min(pos) AS pos FROM d_material GROUP BY category) c
  WHERE NOT EXISTS (SELECT 1 FROM "MATERIAL_CATEGORY" x WHERE NOT x."IsDeleted" AND upper(x."Name") = upper(c.category))
  ORDER BY c.pos
  RETURNING 1)
INSERT INTO sync_log (section, action, n) SELECT 'Nhóm dụng cụ - vật tư', 'thêm', count(*) FROM ins;

WITH ins AS (
  INSERT INTO "MATERIAL_CATALOG_ITEM" ("Id", "Name", "CategoryId", "Version", "IsDeleted", "UsageUnit")
  SELECT gen_random_uuid(), d.name, c."Id", 1, FALSE, d.unit
  FROM d_material d JOIN "MATERIAL_CATEGORY" c ON NOT c."IsDeleted" AND upper(c."Name") = upper(d.category)
  WHERE NOT EXISTS (SELECT 1 FROM "MATERIAL_CATALOG_ITEM" x WHERE NOT x."IsDeleted" AND x."CategoryId" = c."Id" AND upper(x."Name") = upper(d.name))
  ORDER BY d.pos
  RETURNING 1)
INSERT INTO sync_log (section, action, n) SELECT 'Dụng cụ - vật tư', 'thêm', count(*) FROM ins;

-- ===== Chẩn đoán (ICD-10) =====
WITH upd AS (
  UPDATE "REFERENCE_ENTRY" r SET
    "Code" = CASE WHEN r."Code" IS NULL AND d.code IS NOT NULL
                   AND NOT EXISTS (SELECT 1 FROM "REFERENCE_ENTRY" y WHERE y."Kind" = 'diagnoses' AND y."Code" = d.code) THEN d.code ELSE r."Code" END,
    "Description" = COALESCE(r."Description", d.description),
    "Version" = r."Version" + 1
  FROM d_diagnosis d, sync_opt o
  WHERE o.fill_empty AND r."Kind" = 'diagnoses' AND upper(r."Name") = upper(d.name)
    AND ((r."Code" IS NULL AND d.code IS NOT NULL AND NOT EXISTS (SELECT 1 FROM "REFERENCE_ENTRY" y WHERE y."Kind" = 'diagnoses' AND y."Code" = d.code))
      OR (r."Description" IS NULL AND d.description IS NOT NULL))
  RETURNING 1)
INSERT INTO sync_log (section, action, n) SELECT 'Chẩn đoán', 'điền mã ICD-10/mô tả còn trống', count(*) FROM upd;

WITH ins AS (
  INSERT INTO "REFERENCE_ENTRY" ("Id", "Kind", "Code", "Name", "Description", "IsReserved", "IsActive", "Version")
  SELECT gen_random_uuid(), 'diagnoses', d.code, d.name, d.description, FALSE, TRUE, 1
  FROM d_diagnosis d
  WHERE NOT EXISTS (SELECT 1 FROM "REFERENCE_ENTRY" x WHERE x."Kind" = 'diagnoses' AND (upper(x."Name") = upper(d.name) OR x."Code" = d.code))
  ORDER BY d.pos
  RETURNING 1)
INSERT INTO sync_log (section, action, n) SELECT 'Chẩn đoán', 'thêm', count(*) FROM ins;

-- ===== Nguồn khách, nghề nghiệp, loại chăm sóc =====
WITH ins AS (
  INSERT INTO "REFERENCE_ENTRY" ("Id", "Kind", "Code", "Name", "Description", "IsReserved", "IsActive", "Version")
  SELECT gen_random_uuid(), d.kind, d.code, d.name, NULL, FALSE, TRUE, 1
  FROM d_reference d
  WHERE NOT EXISTS (SELECT 1 FROM "REFERENCE_ENTRY" x WHERE x."Kind" = d.kind AND (upper(x."Name") = upper(d.name) OR x."Code" = d.code))
  ORDER BY d.pos
  RETURNING 1)
INSERT INTO sync_log (section, action, n) SELECT 'Nguồn khách / nghề nghiệp / loại chăm sóc', 'thêm', count(*) FROM ins;

-- ===== Thuốc =====
WITH upd AS (
  UPDATE "CATALOG_MEDICINE" m SET
    "ReferencePrice" = COALESCE(m."ReferencePrice", d.price),
    "Spec" = m."Spec" || jsonb_strip_nulls(jsonb_build_object(
      'Packaging', CASE WHEN m."Spec"->>'Packaging' IS NULL THEN d.packaging END,
      'Instructions', CASE WHEN m."Spec"->>'Instructions' IS NULL THEN d.instructions END)),
    "Version" = m."Version" + 1
  FROM d_medicine d, sync_opt o
  WHERE o.fill_empty AND m."Code" = d.code
    AND ((m."ReferencePrice" IS NULL AND d.price IS NOT NULL) OR (m."Spec"->>'Packaging' IS NULL AND d.packaging IS NOT NULL)
      OR (m."Spec"->>'Instructions' IS NULL AND d.instructions IS NOT NULL))
  RETURNING 1)
INSERT INTO sync_log (section, action, n) SELECT 'Thuốc', 'điền giá/quy cách/cách dùng còn trống', count(*) FROM upd;

WITH ins AS (
  INSERT INTO "CATALOG_MEDICINE" ("Id", "Code", "Name", "BaseUnit", "ReferencePrice", "PrescriptionEligible", "InternalStockTracked", "IsActive", "Version", "Spec")
  SELECT gen_random_uuid(), d.code, d.name, d.unit, d.price, TRUE, FALSE, TRUE, 1,
    jsonb_build_object('ActiveIngredient', d.ingredient, 'Strength', d.strength, 'DosageForm', d.dosage_form, 'Packaging', d.packaging, 'Instructions', d.instructions)
  FROM d_medicine d
  WHERE NOT EXISTS (SELECT 1 FROM "CATALOG_MEDICINE" x WHERE x."Code" = d.code OR upper(x."Name") = upper(d.name))
  ORDER BY d.pos
  RETURNING 1)
INSERT INTO sync_log (section, action, n) SELECT 'Thuốc', 'thêm', count(*) FROM ins;

-- ===== Loại công việc labo =====
WITH upd AS (
  UPDATE "LAB_WORK_TYPE" w SET
    "ReferencePrice" = COALESCE(w."ReferencePrice", d.price),
    "Warranty" = COALESCE(w."Warranty", d.warranty),
    "Version" = w."Version" + 1
  FROM d_lab_type d, sync_opt o
  WHERE o.fill_empty AND upper(w."Name") = upper(d.name)
    AND ((w."ReferencePrice" IS NULL AND d.price IS NOT NULL) OR (w."Warranty" IS NULL AND d.warranty IS NOT NULL))
  RETURNING 1)
INSERT INTO sync_log (section, action, n) SELECT 'Loại công việc labo', 'điền giá/bảo hành còn trống', count(*) FROM upd;

WITH ins AS (
  INSERT INTO "LAB_WORK_TYPE" ("Id", "Code", "Name", "ProviderId", "Unit", "ReferencePrice", "Warranty", "IsActive", "Version")
  SELECT gen_random_uuid(), d.code, d.name,
    (SELECT p."Id" FROM "CATALOG_PROVIDER" p WHERE p."Code" = d.lab_code AND p."Type" = 'Lab' AND p."IsActive"), d.unit, d.price, d.warranty, TRUE, 1
  FROM d_lab_type d
  WHERE NOT EXISTS (SELECT 1 FROM "LAB_WORK_TYPE" x WHERE x."Code" = d.code OR upper(x."Name") = upper(d.name))
  ORDER BY d.pos
  RETURNING 1)
INSERT INTO sync_log (section, action, n) SELECT 'Loại công việc labo', 'thêm', count(*) FROM ins;

-- ===== Kết quả =====
SELECT string_agg("Name", ' | ' ORDER BY "Id") AS "Chi nhánh" FROM sync_branch;
SELECT section AS "Danh mục", action AS "Thao tác", n AS "Số mục" FROM sync_log ORDER BY pos;
\if :apply
COMMIT;
\echo 'ĐÃ GHI (COMMIT).'
\else
ROLLBACK;
\echo 'CHẠY THỬ: đã ROLLBACK, không ghi gì. Thêm -Apply (sync-clinic-catalog.ps1) hoặc -v apply=1 (psql) để ghi thật.'
\endif
