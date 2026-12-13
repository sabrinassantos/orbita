#!/bin/sh
# Cria o papel dono (usado só pelas migrations) na primeira subida do banco.
# O papel da aplicação (orbita_app) é criado pela migration V001.
set -e
psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" <<SQL
CREATE ROLE orbita_owner LOGIN PASSWORD '${ORBITA_OWNER_PASSWORD}'
  NOSUPERUSER NOBYPASSRLS CREATEROLE;
ALTER DATABASE ${POSTGRES_DB} OWNER TO orbita_owner;
ALTER SCHEMA public OWNER TO orbita_owner;
SQL
