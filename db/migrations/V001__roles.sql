-- Papel da aplicação: não é dono das tabelas, não é superusuário e não ignora o RLS (ADR-002).
-- O papel dono (orbita_owner) é criado na inicialização do banco e roda só as migrations.
CREATE ROLE orbita_app LOGIN PASSWORD '${orbita_app_password}'
  NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE;

REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO orbita_app;
