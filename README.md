# React + .NET auth demo (local)

A React front end and an ASP.NET Core Web API with three auth endpoints, backed
by Neon Postgres. Built to run on a laptop: no Docker, no cloud deployment, no
pipeline.

```
client/  React 18 + Vite + React Router    http://localhost:5173
server/  ASP.NET Core minimal API + Npgsql http://localhost:5080
db/      schema.sql to run once on Neon
```

## The three endpoints

| Method | Route | Auth | Does |
|---|---|---|---|
| `POST` | `/api/auth/signup` | none | Creates the user, opens a session, returns a token |
| `POST` | `/api/auth/signin` | none | Checks the password, opens a session, returns a token |
| `POST` | `/api/auth/logout` | Bearer | Revokes the session the token carries |
| `GET` | `/api/auth/me` | Bearer | Returns the signed-in user. Proves the token works |
| `GET` | `/health` | none | Says whether the API can reach Neon |

`/api/auth/me` is not one of the three. It is there so the front end can tell a
valid token from a revoked one after a page refresh.

## Why logout is a real endpoint

A plain JWT cannot be cancelled. It is signed and self-contained, so until it
expires it is valid wherever it is presented. Deleting it in the browser only
stops that browser from sending it.

This app pairs each token with a `sessions` row and puts the session id in the
token as the `sid` claim. Every authenticated request checks that the row is
still live, so logout can revoke the row and the token stops working
immediately, everywhere.

The trade-off is explicit: the API now touches the database on every protected
request, which is exactly what stateless JWT was supposed to avoid. For a
learning app and for most internal systems that is the right exchange. Say so
out loud rather than pretending the usual advice does not apply.

## 1. Set up Neon

1. Create a free project at neon.com and pick a region near you.
2. Copy the connection string from the dashboard. It looks like:

   ```
   postgresql://neondb_owner:PASSWORD@ep-cool-name-123456.ap-southeast-1.aws.neon.tech/neondb?sslmode=require
   ```

3. Open the SQL Editor and run everything in `db/schema.sql`.

### Converting the connection string for .NET

Npgsql wants key-value form, not the URI Neon shows you. The parts map
one to one:

```
postgresql://USER:PASSWORD@HOST/DATABASE?sslmode=require
             ^^^^ ^^^^^^^^ ^^^^ ^^^^^^^^
```

becomes

```
Host=HOST;Database=DATABASE;Username=USER;Password=PASSWORD;SSL Mode=Require
```

Neon refuses unencrypted connections, so `SSL Mode=Require` is not optional.

## 2. Run the API

```bash
cd server/AuthApi

# Secrets live outside the project folder, so they cannot be committed.
dotnet user-secrets set "ConnectionStrings:Neon" \
  "postgresql://neondb_owner:npg_yn9xh4SQjafp@ep-autumn-credit-bdcroanf-pooler.c-8.us-east-2.aws.neon.tech/neondb?sslmode=require&channel_binding=require"

dotnet user-secrets set "Jwt:SigningKey" "$(openssl rand -base64 48)"

dotnet run
```

Check it reached Neon before going further:

```bash
curl http://localhost:5080/health
# {"status":"healthy","database":"reachable"}
```

If that says `unreachable`, the connection string is wrong or the Neon compute
is still waking up. Try once more before changing anything: a free-tier
instance suspends when idle and the first connection pays the wake-up cost.

## 3. Run the front end

```bash
cd client
cp .env.example .env.local
npm install
npm run dev
```

Open http://localhost:5173, sign up, and you land on the dashboard. The token is
shown on screen on purpose: paste it into jwt.io and look at the payload.

## Try the endpoints without the UI

```bash
# Sign up
curl -s -X POST http://localhost:5080/api/auth/signup \
  -H 'Content-Type: application/json' \
  -d '{"email":"you@example.com","password":"Str0ngPass!"}' | jq

TOKEN=$(curl -s -X POST http://localhost:5080/api/auth/signin \
  -H 'Content-Type: application/json' \
  -d '{"email":"you@example.com","password":"Str0ngPass!"}' | jq -r .token)

# The token works
curl -s http://localhost:5080/api/auth/me -H "Authorization: Bearer $TOKEN" | jq

# Log out
curl -s -o /dev/null -w '%{http_code}\n' -X POST \
  http://localhost:5080/api/auth/logout -H "Authorization: Bearer $TOKEN"
# 204

# The same token now fails, even though it has not expired
curl -s -o /dev/null -w '%{http_code}\n' \
  http://localhost:5080/api/auth/me -H "Authorization: Bearer $TOKEN"
# 401
```

That last pair is the demonstration worth running in front of the room.

## What goes wrong first

| Symptom | Cause | Fix |
|---|---|---|
| Browser console says CORS blocked | The API does not list the front end's origin | The origins are in `Program.cs`. Vite must be on 5173 |
| Everything returns 401 after a restart | A new signing key was generated | Old tokens were signed with the old key. Sign in again |
| `Could not reach the API` | The API is not running, or is on another port | Check `VITE_API_BASE_URL` against the API's actual port |
| First request takes several seconds | Neon suspended the compute | Expected on the free tier. Warm it with `/health` |
| `28P01 password authentication failed` | Password copied with the URI punctuation still attached | Take only the part between `:` and `@` |
| Sign-up returns 409 | The email is already registered | Use another, or delete the row in the Neon SQL Editor |

## What this app is not

Local learning code. Before anything like it goes near a real user it needs,
at minimum: rate limiting on sign-in, email verification, a password reset
flow, account lockout after repeated failures, HTTPS enforced, and a decision
about where the token is stored in the browser.

On that last point: this app uses `localStorage`, which any script running on
the page can read. It is the simplest thing that works and it is fine for a
demo. The alternative is an httpOnly cookie, which JavaScript cannot read but
which brings CSRF protection along as a new problem to solve. Neither option is
free, and choosing between them is a real decision rather than a detail.
