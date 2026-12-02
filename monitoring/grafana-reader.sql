-- The read-only Postgres role Grafana connects as (#168). It reads the Audit trail and deck names, nothing else:
-- not users, refresh tokens or the catalogue's tracks. Safe to re-run; it also resets the password.
-- Run as the database owner, with the password from the monitoring .env (docs/deployment.md "Monitoring"):
--
--   psql -v ON_ERROR_STOP=1 -U cronotune -d cronotune -v password="$GRAFANA_DB_PASSWORD" < grafana-reader.sql

SELECT 'CREATE ROLE grafana_reader' WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'grafana_reader') \gexec
ALTER ROLE grafana_reader WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT PASSWORD :'password';
ALTER ROLE grafana_reader SET default_transaction_read_only = on;

GRANT CONNECT ON DATABASE cronotune TO grafana_reader;
GRANT USAGE ON SCHEMA public TO grafana_reader;
GRANT SELECT ON game_sessions, game_players, game_results TO grafana_reader;
GRANT SELECT (id, name, region) ON decks TO grafana_reader;
