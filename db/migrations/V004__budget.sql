-- Orçamento: um único livro de Reservas. O gasto do mês é a soma das Reservas liquidadas;
-- o reservado é a soma das Reservas em aberto e não vencidas. Sem contador acumulado.
CREATE TABLE budget_reservations (
    tenant_id    text          NOT NULL REFERENCES tenants (id),
    id           uuid          NOT NULL,
    request_id   text          NOT NULL,
    team_id      uuid          NOT NULL,
    user_sub     text          NOT NULL REFERENCES users (sub),
    -- Primeiro dia do mês UTC em que a Reserva nasceu: a Liquidação conta nesse mês.
    period       date          NOT NULL,
    reserved_usd numeric(20,10) NOT NULL CHECK (reserved_usd >= 0),
    settled_usd  numeric(20,10) CHECK (settled_usd >= 0),
    state        text          NOT NULL CHECK (state IN ('open', 'settled', 'released')),
    created_at   timestamptz   NOT NULL,
    expires_at   timestamptz   NOT NULL,
    settled_at   timestamptz,
    PRIMARY KEY (tenant_id, id),
    -- Um pedido, uma Reserva: o retry ao Provedor reaproveita a mesma.
    UNIQUE (tenant_id, request_id),
    FOREIGN KEY (tenant_id, team_id) REFERENCES teams (tenant_id, id),
    CHECK ((state = 'settled') = (settled_usd IS NOT NULL)),
    CHECK (expires_at > created_at)
);

-- Soma do mês por Equipe (Teto) e por Usuário (Cota).
CREATE INDEX budget_reservations_team_idx ON budget_reservations (tenant_id, team_id, period, state);
CREATE INDEX budget_reservations_user_idx ON budget_reservations (tenant_id, user_sub, period, state);
-- Rate limit: Reservas do Usuário na janela.
CREATE INDEX budget_reservations_rate_idx ON budget_reservations (tenant_id, user_sub, created_at);

ALTER TABLE budget_reservations ENABLE ROW LEVEL SECURITY;
ALTER TABLE budget_reservations FORCE  ROW LEVEL SECURITY;
CREATE POLICY budget_reservations_isolation ON budget_reservations
    USING      (tenant_id = current_setting('app.tenant_id', true))
    WITH CHECK (tenant_id = current_setting('app.tenant_id', true));

-- Sem DELETE: a Reserva só muda de estado. Sem expurgo no MVA.
GRANT SELECT, INSERT, UPDATE ON budget_reservations TO orbita_app;

-- SELECT ... FOR UPDATE exige UPDATE na tabela. A trava da Equipe precisa só disso: UPDATE em uma coluna
-- sem efeito de negócio. O Teto (monthly_cap_usd) continua não atualizável pelo papel da aplicação.
GRANT UPDATE (name) ON teams TO orbita_app;
