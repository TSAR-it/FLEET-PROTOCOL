"""Generate the playable shipyard inventory from the GDD's ship catalog."""
import argparse
import json
from pathlib import Path


VARIANTS = (
    "K-K04-02-01", "K-K14-02-01", "P-K08-02-01", "P-K07-02-01",
    "P-C03-02-01", "P-C10-02-01", "P-F06-02-02", "P-D08-02-02",
)
RANK = {"Капитан III ранга": 0, "Капитан II ранга": 1, "Капитан I ранга": 2}
WEAPONS = {"RAIL", "ART"}


def credits(value):
    return max(1, (int(value) + 999) // 1000)


def generate(source):
    variants = {entry["id"]: entry for entry in source["ship_variants"]}
    modules = {entry["id"]: entry for entry in source["modules"]}
    ammunition = {entry["id"]: entry for entry in source["ammunition"]}
    yard = next(yard for yard in source["yard_assortments"] if yard["system_id"] == "A3-01")
    offered = set(yard["module_ids"])
    result = []
    for key in VARIANTS:
        variant = variants[key]
        slot = next(slot for slot in variant["slots"]
                    if slot["required_kind"] in WEAPONS and slot["default_module_id"] and slot["placement"] == "external")
        baseline = slot["default_module_id"]
        options = []
        for module in modules.values():
            params = module["params"]
            if module["rank"] != slot["rank"] or module["kind"] != slot["required_kind"]:
                continue
            if (module["placement"] != slot["placement"] or params.get("mount") != slot["required_mount"]
                    or not params.get("compatible_ammo_ids") or params.get("energy_per_shot_MJ", 0) <= 0):
                continue
            if module["id"] != baseline and module["id"] not in offered:
                continue
            ammo = params["compatible_ammo_ids"][0]
            options.append(dict(id=module["id"], name=module["name"], rank=module["rank"],
                                kind=module["kind"], placement=module["placement"], mount=params["mount"],
                                energy=params["energy_per_shot_MJ"], ammo=ammo,
                                price=credits(module["price_credits"]), productionCost=credits(module["production_cost_credits"]),
                                market=module["id"] in offered))
        assert any(option["id"] == baseline for option in options), key
        index = ("Катер", "Корвет", "Фрегат", "Эсминец").index(variant["class"])
        hull = {"K-K04-02-01": 118, "K-K14-02-01": 100}.get(key, [93, 150, 210, 265][index])
        armor_zone = ["nose", "port_forward", "port_aft", "stern", "starboard_aft", "starboard_forward"]
        shield_slot = next((entry for entry in variant["slots"]
                            if entry["required_kind"] == "SHD" and entry["default_module_id"]), None)
        shield = None
        if shield_slot:
            module = modules[shield_slot["default_module_id"]]
            params = module["params"]
            shield = dict(
                zone=armor_zone.index(shield_slot["zone"]), radius=params["radius_hull_multiplier"],
                capacity=params["charge_capacity_MJ"], recharge=params["charge_rate_MW"],
                power=params["active_power_MW"], overheat=params["empty_overheat_s"],
                price=credits(module["price_credits"]),
            )
        def hardware(kind):
            slot = next((entry for entry in variant["slots"]
                         if entry["required_kind"] == kind and entry["default_module_id"]), None)
            if slot is None:
                return None
            module = modules[slot["default_module_id"]]
            return dict(id=module["id"], zone=armor_zone.index(slot["zone"]),
                        price=credits(module["price_credits"]))

        result.append(dict(
            id=key, model=variant["model_id"], name=variant["name"], shipClass=variant["class"],
            role=variant["role"], requiredRank=RANK[variant["unlock_rank"]],
            capacity=variant["capacity_points"], price=credits(variant["base_price_credits"]),
            productionCost=credits(variant["production_cost_credits"]),
            sold=key in yard["ship_variant_ids"], landing=variant["factory_armament"]["has_boarding_hangar"],
            hull=hull, armor=[23, 27, 35, 40][index],
            rounds={"K-K04-02-01": 12, "K-K14-02-01": 10}.get(key, [11, 14, 17, 20][index]),
            mass=[85, 117, 153, 200][index], radius=[2.4, 2.8, 3.2, 3.6][index],
            armorZone=armor_zone.index(slot["zone"]), shield=shield,
            antenna=hardware("COM"), radar=hardware("RAD"),
            supplyPrice=max(1, credits(ammunition[options[0]["ammo"]]["price_credits"] * 8)),
            refit=dict(slotId=slot["id"], rank=slot["rank"], kind=slot["required_kind"],
                       placement=slot["placement"], mount=slot["required_mount"],
                       defaultModuleId=baseline, modules=options),
        ))
    return {"variants": result, "yard": {
        "id": yard["yard_id"], "budget": credits(yard["budget_credits"]),
        "warehouse": credits(yard["warehouse_budget_credits"]), "cycleMinutes": yard["cycle_minutes"],
    }}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("--output", type=Path,
                        default=Path("Assets/Range/Resources/Campaign/fleet.json"))
    args = parser.parse_args()
    args.output.write_text(json.dumps(generate(json.loads(args.source.read_text(encoding="utf-8"))),
                                      ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
