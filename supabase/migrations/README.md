# Supabase (projeto ktzwaoenpcuzxknshrnp)

Aplicado via MCP em 2026-12-19, nesta ordem:
1. `price_tables`: tabelas `leagues`, `ninja_snapshots`, `price_daily`; RLS com leitura pública (anon/authenticated), sem escrita.
2. `sync_secret_and_cron_prereqs`: `pg_cron`, `pg_net`; segredo aleatório no Vault (`ninja_sync_secret`); função `public.ninja_sync_secret()` só para `service_role`.
3. `ninja_sync_cron`: `public.trigger_ninja_sync(force)` (sem execute para anon) e o job `ninja-sync-hourly` (`7 * * * *`).

Edge Function: `supabase/functions/ninja-sync` (verify_jwt=false; autentica pelo header `x-sync-secret` contra o Vault).
Sincroniza as 2 primeiras ligas do poe.ninja (desafio SC e HC). Forçar uma carga: `select public.trigger_ninja_sync(true);`

O app lê `ninja_snapshots` com a chave publishable (só leitura) e cai para o poe.ninja direto se o Supabase falhar.
Ver `UseSupabase`, `SupabaseUrl`, `SupabaseKey` em settings.json.

4. `move_pg_net_to_extensions_schema`: `pg_net` recriado no schema `extensions` (Security Advisor sem avisos).

Obs.: `price_daily.day` usa o dia em UTC (vira às 21h no horário de Brasília).
