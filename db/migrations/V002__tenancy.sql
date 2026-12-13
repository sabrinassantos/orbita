-- Estrutura multi-tenant. O identificador do tenant é o próprio slug ('vertice', 'acme'),
-- que é o valor do claim tenant_id do token.
CREATE TABLE tenants (
    id   text PRIMARY KEY CHECK (id ~ '^[a-z0-9][a-z0-9-]*$'),
    name text NOT NULL
);

CREATE TABLE plans (
    tenant_id         text          NOT NULL REFERENCES tenants (id),
    id                uuid          NOT NULL,
    code              text          NOT NULL,
    name              text          NOT NULL,
    monthly_quota_usd numeric(12,4) NOT NULL CHECK (monthly_quota_usd > 0),
    allowed_aliases   text[]        NOT NULL CHECK (cardinality(allowed_aliases) > 0),
    PRIMARY KEY (tenant_id, id),
    UNIQUE (tenant_id, code)
);

-- Teto da equipe obrigatório: orçamento mensal por equipe em USD.
CREATE TABLE teams (
    tenant_id       text          NOT NULL REFERENCES tenants (id),
    id              uuid          NOT NULL,
    name            text          NOT NULL,
    monthly_cap_usd numeric(12,4) NOT NULL CHECK (monthly_cap_usd > 0),
    PRIMARY KEY (tenant_id, id),
    UNIQUE (tenant_id, name)
);

-- O sub é opaco e estável (identificador do emissor). Equipe e Plano são do mesmo tenant.
CREATE TABLE users (
    sub          text PRIMARY KEY,
    tenant_id    text NOT NULL REFERENCES tenants (id),
    team_id      uuid NOT NULL,
    plan_id      uuid NOT NULL,
    display_name text NOT NULL,
    FOREIGN KEY (tenant_id, team_id) REFERENCES teams (tenant_id, id),
    FOREIGN KEY (tenant_id, plan_id) REFERENCES plans (tenant_id, id)
);
CREATE INDEX users_tenant_idx ON users (tenant_id);
