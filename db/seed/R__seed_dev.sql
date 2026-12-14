-- Seed sintético de desenvolvimento e testes (nunca roda em produção). Idempotente.
-- O dono também está sujeito ao RLS (FORCE), então o tenant é definido antes de cada bloco.
-- Dados fictícios: sem pessoas reais.

SELECT set_config('app.tenant_id', 'vertice', true);
INSERT INTO tenants (id, name) VALUES ('vertice', 'Vértice') ON CONFLICT (id) DO NOTHING;
INSERT INTO plans (tenant_id, id, code, name, monthly_quota_usd, allowed_aliases) VALUES
  ('vertice', '11111111-0000-4000-8000-000000000001', 'basico',  'Básico',  5.0000,  ARRAY['orbita-economico']),
  ('vertice', '11111111-0000-4000-8000-000000000002', 'premium', 'Premium', 20.0000, ARRAY['orbita-economico','orbita-premium'])
ON CONFLICT (tenant_id, id) DO UPDATE SET code = EXCLUDED.code, name = EXCLUDED.name,
  monthly_quota_usd = EXCLUDED.monthly_quota_usd, allowed_aliases = EXCLUDED.allowed_aliases;
INSERT INTO teams (tenant_id, id, name, monthly_cap_usd) VALUES
  ('vertice', '11111111-0000-4000-8000-0000000000a1', 'Engenharia', 50.0000),
  -- Equipe dos evals de qualidade (change quality-evals): isola o custo da demonstração.
  ('vertice', '11111111-0000-4000-8000-0000000000a2', 'Evals', 10.0000)
ON CONFLICT (tenant_id, id) DO UPDATE SET name = EXCLUDED.name, monthly_cap_usd = EXCLUDED.monthly_cap_usd;
INSERT INTO users (sub, tenant_id, team_id, plan_id, display_name) VALUES
  ('a0000000-0000-4000-8000-000000000001', 'vertice',
   '11111111-0000-4000-8000-0000000000a1', '11111111-0000-4000-8000-000000000001', 'Ana'),
  -- Usuário dos evals: Plano premium, para avaliar e julgar com os dois aliases.
  ('e0000000-0000-4000-8000-000000000003', 'vertice',
   '11111111-0000-4000-8000-0000000000a2', '11111111-0000-4000-8000-000000000002', 'Evals')
ON CONFLICT (sub) DO UPDATE SET tenant_id = EXCLUDED.tenant_id, team_id = EXCLUDED.team_id,
  plan_id = EXCLUDED.plan_id, display_name = EXCLUDED.display_name;

SELECT set_config('app.tenant_id', 'acme', true);
INSERT INTO tenants (id, name) VALUES ('acme', 'Acme') ON CONFLICT (id) DO NOTHING;
INSERT INTO plans (tenant_id, id, code, name, monthly_quota_usd, allowed_aliases) VALUES
  ('acme', '22222222-0000-4000-8000-000000000001', 'basico',  'Básico',  5.0000,  ARRAY['orbita-economico']),
  ('acme', '22222222-0000-4000-8000-000000000002', 'premium', 'Premium', 20.0000, ARRAY['orbita-economico','orbita-premium'])
ON CONFLICT (tenant_id, id) DO UPDATE SET code = EXCLUDED.code, name = EXCLUDED.name,
  monthly_quota_usd = EXCLUDED.monthly_quota_usd, allowed_aliases = EXCLUDED.allowed_aliases;
INSERT INTO teams (tenant_id, id, name, monthly_cap_usd) VALUES
  ('acme', '22222222-0000-4000-8000-0000000000a1', 'Operações', 30.0000)
ON CONFLICT (tenant_id, id) DO UPDATE SET name = EXCLUDED.name, monthly_cap_usd = EXCLUDED.monthly_cap_usd;
INSERT INTO users (sub, tenant_id, team_id, plan_id, display_name) VALUES
  ('b0000000-0000-4000-8000-000000000002', 'acme',
   '22222222-0000-4000-8000-0000000000a1', '22222222-0000-4000-8000-000000000002', 'Bruno')
ON CONFLICT (sub) DO UPDATE SET tenant_id = EXCLUDED.tenant_id, team_id = EXCLUDED.team_id,
  plan_id = EXCLUDED.plan_id, display_name = EXCLUDED.display_name;

SELECT set_config('app.tenant_id', '', true);
