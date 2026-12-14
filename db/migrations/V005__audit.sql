-- Trilha de auditoria (ADR-004): uma linha por Pedido autenticado, só insert, sem conteúdo.
-- Imutável para a aplicação por privilégio, por política de RLS e por gatilho. O papel dono
-- (orbita_owner) roda só as migrations; o papel da aplicação (orbita_app) não é dono.
CREATE TABLE audit_log (
    tenant_id       text          NOT NULL REFERENCES tenants (id),
    request_id      text          NOT NULL,
    -- Instante em que o Gateway recebeu o Pedido (UTC). Faz parte da chave para a tabela poder ser particionada.
    "timestamp"     timestamptz   NOT NULL,
    -- Sem chave estrangeira: a trilha imutável não pode impedir a evolução de equipes e usuários.
    team_id         uuid,
    user_id         text,
    frente          text,
    alias           text,
    provider        text,
    upstream_model  text,
    route_reason    text,
    tokens_in       integer       CHECK (tokens_in >= 0),
    tokens_out      integer       CHECK (tokens_out >= 0),
    cost_usd        numeric(20,10) CHECK (cost_usd >= 0),
    status          text          NOT NULL CHECK (status IN ('ok', 'bloqueado', 'erro', 'interrompido')),
    error_code      text,
    -- Só contagens por tipo (por exemplo {"cpf":2}). Nunca o valor mascarado.
    masked_counts   jsonb         NOT NULL DEFAULT '{}'::jsonb,
    PRIMARY KEY (tenant_id, request_id, "timestamp")
);

CREATE INDEX audit_log_tenant_time_idx ON audit_log (tenant_id, "timestamp");

ALTER TABLE audit_log ENABLE ROW LEVEL SECURITY;
ALTER TABLE audit_log FORCE  ROW LEVEL SECURITY;

-- Só SELECT e INSERT. Sem política de UPDATE nem de DELETE: com RLS ligado, o comando é negado.
CREATE POLICY audit_log_select ON audit_log FOR SELECT
    USING (tenant_id = current_setting('app.tenant_id', true));
CREATE POLICY audit_log_insert ON audit_log FOR INSERT
    WITH CHECK (tenant_id = current_setting('app.tenant_id', true));

-- Privilégio mínimo. TRUNCATE é um privilégio separado do DELETE e não passa pelo RLS: fica de fora do GRANT.
REVOKE ALL ON audit_log FROM PUBLIC;
REVOKE ALL ON audit_log FROM orbita_app;
GRANT SELECT, INSERT ON audit_log TO orbita_app;

-- Segunda barreira: vale também para quem tem privilégio (o dono ainda pode desabilitar o gatilho,
-- por isso o papel dono nunca é usado em runtime).
CREATE FUNCTION audit_log_immutable() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    RAISE EXCEPTION 'audit_log é imutável: % não é permitido', TG_OP
        USING ERRCODE = 'insufficient_privilege';
END;
$$;

-- Por linha E por comando: com RLS forçado e sem política de UPDATE/DELETE, até o dono afeta zero linhas, e um gatilho
-- só por linha nunca dispararia (o comando passaria em silêncio). O gatilho por comando dispara mesmo com zero linhas.
CREATE TRIGGER audit_log_no_update_delete
    BEFORE UPDATE OR DELETE ON audit_log
    FOR EACH ROW EXECUTE FUNCTION audit_log_immutable();

CREATE TRIGGER audit_log_no_update_delete_stmt
    BEFORE UPDATE OR DELETE ON audit_log
    FOR EACH STATEMENT EXECUTE FUNCTION audit_log_immutable();

CREATE TRIGGER audit_log_no_truncate
    BEFORE TRUNCATE ON audit_log
    FOR EACH STATEMENT EXECUTE FUNCTION audit_log_immutable();
