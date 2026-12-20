// ninja-sync: copia os preços do PoE2 do poe.ninja para o banco.
// Chamada pelo pg_cron (1x por hora). Só aceita chamadas com o header x-sync-secret correto.
import "jsr:@supabase/functions-js/edge-runtime.d.ts";
import { createClient } from "npm:@supabase/supabase-js@2";

const NINJA = "https://poe.ninja/poe2/api/economy";
const UA = "poe2-overlay-ptbr-sync/0.1";
const EXCHANGE_TYPES = [
  "Currency", "Fragments", "Abyss", "UncutGems", "LineageSupportGems", "Essences", "SoulCores", "Idols",
  "Runes", "Ritual", "Expedition", "Delirium", "Breach", "Verisium", "Forgemarks",
];
const ITEM_TYPES = [
  "UniqueWeapons", "UniqueArmours", "UniqueAccessories", "UniqueFlasks", "UniqueCharms", "UniqueJewels",
  "UniqueSanctumRelics", "UniqueTablets", "PrecursorTablets",
];
/** Quantas ligas do topo da lista do poe.ninja sincronizar (0 = desafio atual, 1 = HC do desafio). */
const LEAGUE_COUNT = Number(Deno.env.get("SYNC_LEAGUE_COUNT") ?? "2");
const MIN_INTERVAL_MIN = 20;

// deno-lint-ignore no-explicit-any
type Json = any;

async function getJson(url: string): Promise<Json> {
  const r = await fetch(url, { headers: { "User-Agent": UA, "Accept": "application/json" } });
  if (!r.ok) throw new Error(`${r.status} ${url}`);
  return await r.json();
}

/** Mantém só o que o app usa (core/rates, nomes e valores); corta ícones, mods e sparklines. */
function slimExchange(d: Json): Json {
  return {
    core: { primary: d.core?.primary, secondary: d.core?.secondary, rates: d.core?.rates,
            items: (d.core?.items ?? []).map((i: Json) => ({ id: i.id, name: i.name })) },
    items: (d.items ?? []).map((i: Json) => ({ id: i.id, name: i.name, category: i.category })),
    lines: (d.lines ?? []).map((l: Json) => ({ id: l.id, primaryValue: l.primaryValue, volumePrimaryValue: l.volumePrimaryValue })),
  };
}

function slimItems(d: Json): Json {
  return {
    core: { primary: d.core?.primary, rates: d.core?.rates },
    lines: (d.lines ?? []).map((l: Json) => ({
      name: l.name, baseType: l.baseType, variant: l.variant ?? null, primaryValue: l.primaryValue,
      listingCount: l.listingCount, corrupted: !!l.corrupted, category: l.category,
    })),
  };
}

Deno.serve(async (req) => {
  const db = createClient(Deno.env.get("SUPABASE_URL")!, Deno.env.get("SUPABASE_SERVICE_ROLE_KEY")!, {
    auth: { persistSession: false },
  });
  // O segredo fica no Vault do banco; o pg_cron manda o mesmo valor no header.
  const { data: secret } = await db.rpc("ninja_sync_secret");
  if (!secret || req.headers.get("x-sync-secret") !== secret) return new Response("forbidden", { status: 403 });

  const force = new URL(req.url).searchParams.get("force") === "1";

  const leagues: { id: string }[] = await getJson(`${NINJA}/leagues`);
  const targets = leagues.slice(0, LEAGUE_COUNT).map((l) => l.id);
  await db.from("leagues").upsert(leagues.map((l, i) => ({ id: l.id, position: i })), { onConflict: "id", ignoreDuplicates: false });

  const day = new Date().toISOString().slice(0, 10);
  const report: Record<string, Json> = {};

  for (const league of targets) {
    if (!force) {
      const { data } = await db.from("leagues").select("synced_at").eq("id", league).single();
      if (data?.synced_at && Date.now() - Date.parse(data.synced_at) < MIN_INTERVAL_MIN * 60_000) {
        report[league] = "recente, pulado";
        continue;
      }
    }

    const q = encodeURIComponent(league);
    const snapshots: Json[] = [];
    const daily: Json[] = [];
    const errors: string[] = [];

    for (const type of EXCHANGE_TYPES) {
      try {
        const d = slimExchange(await getJson(`${NINJA}/exchange/current/overview?league=${q}&type=${type}`));
        snapshots.push({ league, kind: "exchange", category: type, payload: d, fetched_at: new Date().toISOString() });
        const names = new Map<string, string>(d.items.map((i: Json) => [i.id, i.name]));
        for (const l of d.lines) {
          const name = names.get(l.id);
          if (!name) continue;
          daily.push({ day, league, kind: "exchange", category: type, item_key: l.id, name, corrupted: false,
                       divine_value: l.primaryValue, listing_count: null, updated_at: new Date().toISOString() });
        }
      } catch (e) { errors.push(`${type}: ${e}`); }
    }

    for (const type of ITEM_TYPES) {
      try {
        const d = slimItems(await getJson(`${NINJA}/stash/current/item/overview?league=${q}&type=${type}`));
        snapshots.push({ league, kind: "item", category: type, payload: d, fetched_at: new Date().toISOString() });
        const seen = new Set<string>();
        for (const l of d.lines) {
          const key = [l.name, l.baseType ?? "", l.variant ?? "", l.corrupted ? "c" : ""].join("|");
          if (seen.has(key)) continue;
          seen.add(key);
          daily.push({ day, league, kind: "item", category: type, item_key: key, name: l.name, base_type: l.baseType,
                       variant: l.variant, corrupted: l.corrupted, divine_value: l.primaryValue,
                       listing_count: l.listingCount, updated_at: new Date().toISOString() });
        }
      } catch (e) { errors.push(`${type}: ${e}`); }
    }

    if (snapshots.length === 0) { report[league] = { errors }; continue; }

    const s = await db.from("ninja_snapshots").upsert(snapshots, { onConflict: "league,kind,category" });
    if (s.error) throw s.error;
    for (let i = 0; i < daily.length; i += 1000) {
      const r = await db.from("price_daily").upsert(daily.slice(i, i + 1000), { onConflict: "day,league,kind,category,item_key" });
      if (r.error) throw r.error;
    }
    await db.from("leagues").update({ synced_at: new Date().toISOString() }).eq("id", league);
    report[league] = { categories: snapshots.length, prices: daily.length, errors };
  }

  return new Response(JSON.stringify({ day, report }), { headers: { "Content-Type": "application/json" } });
});
