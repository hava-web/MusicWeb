-- Catalog rows the E2E suite needs. There are no admin endpoints for artists, albums or genres,
-- so they are inserted directly after the backend has migrated the fresh musicweb_e2e database.
INSERT INTO artists (id, name, bio, image_key, is_hidden, created_at) VALUES
  ('e2e00000-0000-4000-8000-000000000001', 'E2E Nghệ sĩ', NULL, NULL, false, now());

INSERT INTO albums (id, title, artist_id, release_year, cover_key, is_hidden, created_at) VALUES
  ('e2e00000-0000-4000-8000-000000000011', 'E2E Preview Album', 'e2e00000-0000-4000-8000-000000000001', 2026, NULL, false, now()),
  ('e2e00000-0000-4000-8000-000000000012', 'E2E Upload Album', 'e2e00000-0000-4000-8000-000000000001', 2026, NULL, false, now());

INSERT INTO genres (id, name) VALUES
  ('e2e00000-0000-4000-8000-000000000021', 'E2E Pop');
