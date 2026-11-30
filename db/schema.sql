-- ---------------------------------------------------------------------------
-- Run this once against your Neon database, from the SQL Editor in the Neon
-- console or with psql. Safe to run again: everything is guarded.
-- ---------------------------------------------------------------------------

-- Neon ships pgcrypto, which is where gen_random_uuid() comes from.
CREATE EXTENSION IF NOT EXISTS pgcrypto;

CREATE TABLE IF NOT EXISTS users (
    id            uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    email         text        NOT NULL,
    password_hash text        NOT NULL,
    created_at    timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT users_email_unique UNIQUE (email),
    CONSTRAINT users_email_has_at CHECK (position('@' IN email) > 1)
);

-- One row per sign-in. Logout marks the row revoked, which is what stops the
-- token that carries its id from working on the next request.
CREATE TABLE IF NOT EXISTS sessions (
    id         uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    user_id    uuid        NOT NULL REFERENCES users (id) ON DELETE CASCADE,
    created_at timestamptz NOT NULL DEFAULT now(),
    expires_at timestamptz NOT NULL,
    revoked_at timestamptz
);

CREATE INDEX IF NOT EXISTS sessions_user_id_idx ON sessions (user_id);

-- The lookup every authenticated request makes. Without this index it is a
-- sequential scan on a table that only ever grows.
CREATE INDEX IF NOT EXISTS sessions_active_idx
    ON sessions (id)
    WHERE revoked_at IS NULL;

-- Useful while learning: see who is signed in right now.
-- SELECT u.email, s.created_at, s.expires_at, s.revoked_at
-- FROM sessions s JOIN users u ON u.id = s.user_id
-- ORDER BY s.created_at DESC;
