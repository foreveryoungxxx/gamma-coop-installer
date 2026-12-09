# GAMMA Coop - stats

`gamedata/scripts/gc_stats.script` keeps `<savedgames>\gc_stats.json` up to date for the launcher's achievements.
Internal bookkeeping goes to `gc_stats_state.json` (same folder; the launcher ignores it).

- Per PC counters, read at game start and accumulated forever. Only the local player's own actions count
  (`who:id() == AC_ID`); avatar killers on the host are ignored.
- Written at most every 5 s when something changed, and on `save_state` / `actor_on_net_destroy`.
  Method: write `<file>.tmp`, `os.remove` old, `os.rename` tmp; if that fails, write the final file directly.
- Never throws: every callback body and every wrap is in `pcall`. Without xrRazom (solo) the Xrr* parts just do nothing.
- Faction-gated keys count only while `get_actor_true_community()` is that faction.

## Hooks per key
| Key | Source |
|---|---|
| invictus_wins(_solo/_coop) | polled every 5 s: `game_achievements.invictus_requirements()` while `IsHardcoreMode()`; once per run uuid; coop = `XrrPeerCount>0` |
| runs_burned, early_death | local death (`on_wounded_exit` reason 2; solo: `actor_on_before_death`) or peer death (`on_peer_recovered` reason 2) in an active run, once per uuid; early = within 5 real min of first seen run uuid |
| revives, revives_low_hp | wrap `xrr_wounded.on_peer_recovered`, reason 0 and rescuer == own nick; low = own health < 0.1 |
| coop_hours_best_friend | 1 s tick, real seconds per peer nick while peers present; value = best / 3600 |
| friendly_wounds, friendly_grenade | `npc_on_before_hit` on a player avatar with draftsman = me (UNVERIFIED); grenade by weapon section |
| money_given, team_all_paid, no_transfer_days | wrap `ui_inventory.UIInventory.xrr_MoneyConfirm` (money delta + target nick); `_G.OnMoneyRefunded` subtracts; days = whole real days since last give (best kept) |
| mutant_kills, mutant_species_done, dolg_mutant_kills | `monster_on_death_callback` (species = `kind` from ini or section, 10+ kills) |
| faction_kills.monolith / freedom / dolg | `npc_on_death_callback`: any human while Monolith / Freedom victims while Dolg / Dolg victims while Freedom |
| army_clean_kills | while Army: stalker/bandit kills since the last military kill (best kept) |
| contracts_done, contract_money, stalker_tasks | wrap `task_manager.task_callback`; bounty detection by "bounty" in task id/info (UNVERIFIED); money = delta over the call + next 5 s |
| bodies_looted, bandit_best_hour_ru | wrap `item_money.actor_on_loot_money` (money delta, best sum in a 1 in-game-hour window), Bandit only |
| emissions_survived(_csky), psi_storms_survived | `actor_on_interaction("anomalies", obj, "emissions"/"psi_storms")`, 2 min dedupe (UNVERIFIED timing) |
| artifact_kinds | `actor_on_item_take` + `IsArtefact`, distinct sections |
| freedom_herb_uses | `actor_on_item_use`, section patterns guess (UNVERIFIED), Freedom only |
| locations_visited, no_armor_location | `level.name()` on first update; no armor = never wore armor on a level, stay >= 10 real min, flagged when leaving it |
| monolith_reached_chaes, monolith_no_faction_change | level `l12_stancia*` while Monolith; second only if the player never left Monolith in this run |
| artem_chance | `actor_on_before_hit` with `s_hit.type == hit.explosion` remembers the time and whether a `^af_dragon_eye` artefact is on the belt (`iterate_belt`); credited when the actor dies (`actor_on_before_death`) or goes down (wrap `xrr_wounded.on_wounded_enter`) within 3 s (UNVERIFIED) |
| overweight_walk | 1 s tick: total weight > 80 and moving 3 ticks in a row |

Not supported (no hook found): team_in_pripyat, contract_ex_friend, bandit_sold_foreign_guns, ecolog_delivered.

## gc_status.json
Every 5 s: `{"level":"l01_escape","faction":"stalker","hp":87,"invictus":true}` (level id, faction id, health %, running hardcore run not burned).
The launcher turns it into the team roster "detail" (Russian level / faction names); a file older than 20 s counts as "not in the game".
