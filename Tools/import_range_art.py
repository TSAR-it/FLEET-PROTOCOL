"""Import the tactical range assets from a matching Drive catalog and sprite pack."""

import argparse
import hashlib
import json
from pathlib import Path
import struct
import uuid
from zipfile import ZipFile

ROSTER = ("K-K04", "K-K14", "P-K06", "P-K08")
MARKERS = ("contact_visual_1",)
PNG_MAGIC = b"\x89PNG\r\n\x1a\n"


def meta(asset, root):
    key = "fleet-protocol/" + asset.relative_to(root).as_posix()
    guid = uuid.uuid5(uuid.NAMESPACE_URL, key).hex
    target = asset.with_name(asset.name + ".meta")
    if target.exists():
        return
    if asset.is_dir():
        importer = "folderAsset: yes\n"
    elif asset.suffix == ".png":
        importer = """TextureImporter:
  serializedVersion: 13
  mipmaps:
    enableMipMap: 0
  isReadable: 0
  textureType: 8
  spriteMode: 1
  spriteMeshType: 0
  spriteAlignment: 0
  spritePivot: {x: 0.5, y: 0.5}
  spritePixelsToUnits: 100
  alphaIsTransparency: 1
  textureCompression: 0
"""
    else:
        importer = "TextScriptImporter:\n  externalObjects: {}\n"
    target.write_text(f"fileFormatVersion: 2\nguid: {guid}\n{importer}", encoding="utf-8")


def png(archive, path, width, height):
    data = archive.read(path)
    if not data.startswith(PNG_MAGIC) or len(data) < 33 or struct.unpack(">II", data[16:24]) != (width, height):
        raise ValueError(f"{path} does not match the announced PNG dimensions")
    return data


def index_by_id(rows, label, key="id"):
    result = {row[key]: row for row in rows}
    if len(result) != len(rows):
        raise ValueError(f"Duplicate {label} ID")
    return result


def audit(catalog, manifest, hardpoints, archive, models):
    variants = index_by_id(catalog["ship_variants"], "factory variant")
    modules = index_by_id(catalog["modules"], "module")
    yards = index_by_id(catalog["yard_assortments"], "yard", "yard_id")
    art_slots = hardpoints["by_factory_variant"]
    if set(manifest["hulls"]) != models.keys() or art_slots.keys() != variants.keys():
        raise ValueError("Hull or factory variant IDs do not cover the catalog")

    for model_id, model in models.items():
        hull = manifest["hulls"][model_id]
        if hull["name"] != model["name"] or set(hull["inventory_variant_ids"]) != set(model["variant_ids"]):
            raise ValueError(f"{model_id} has mismatched art metadata")
        for variant_id in model["variant_ids"]:
            if variants.get(variant_id, {}).get("model_id") != model_id:
                raise ValueError(f"{variant_id} is assigned to the wrong model")
        archive.getinfo(hull["png"])

    hardpoint_count = 0
    for variant_id, variant in variants.items():
        if variant["model_id"] not in models:
            raise ValueError(f"{variant_id} has an unknown model")
        slots = index_by_id(variant["slots"], "slot")
        factory_art = art_slots[variant_id]
        external = index_by_id(factory_art["slots"], "hardpoint", "slot_id")
        if set(external) != {slot_id for slot_id, slot in slots.items() if slot["placement"] == "external"}:
            raise ValueError(f"{variant_id} has a missing or unexpected hardpoint")
        hardpoint_count += len(external)
        archive.getinfo(factory_art["pads"]["png"])
        archive.getinfo(factory_art["guides"]["png"])
        has_antenna = False
        for slot_id, slot in slots.items():
            module_id = slot["default_module_id"]
            if module_id is None and not slot["fixed"]:
                continue
            module = modules.get(module_id)
            if module is None or module["rank"] != slot["rank"] or module["placement"] != slot["placement"]:
                raise ValueError(f"{slot_id} has an incompatible default module")
            if slot["fixed"] and module["kind"] == "COM":
                has_antenna = True
        if not has_antenna:
            raise ValueError(f"{variant_id} has no factory communications antenna")

    for yard_id, yard in yards.items():
        if set(yard["ship_variant_ids"]) - variants.keys() or set(yard["module_ids"]) - modules.keys():
            raise ValueError(f"{yard_id} references unknown stock")
    print(f"Verified {len(models)} hulls, {len(variants)} factory variants, "
          f"{hardpoint_count} hardpoints and {len(yards)} yards.")


def flagship_refit(catalog):
    variants = index_by_id(catalog["ship_variants"], "factory variant")
    modules = index_by_id(catalog["modules"], "module")
    ammo = index_by_id(catalog["ammunition"], "ammunition")
    slots = variants["K-K04-02-01"]["slots"]
    slot = next(slot for slot in slots if slot["id"] == "K-K04-02-01-E07")
    options = []
    for key in (slot["default_module_id"], "P-III-RAIL", "K-III-ART", "K-II-RAIL"):
        module = modules[key]
        params = module["params"]
        projectile = ammo[params["compatible_ammo_ids"][0]]
        options.append({
            "id": key, "rank": module["rank"], "kind": module["kind"],
            "placement": module["placement"], "mount": params["mount"],
            "ammo": projectile["id"], "energy": params["energy_per_shot_MJ"],
        })
    return {
        "slotId": slot["id"], "rank": slot["rank"], "kind": slot["required_kind"],
        "placement": slot["placement"], "mount": slot["required_mount"],
        "defaultModuleId": slot["default_module_id"], "modules": options,
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("catalog", type=Path)
    parser.add_argument("sprites", type=Path)
    parser.add_argument("--audit-only", action="store_true", help="Validate the full catalogs without importing files")
    args = parser.parse_args()
    root = Path(__file__).resolve().parents[1]
    output = root / "Assets/Range/Resources/TacticalArt"
    catalog_bytes = args.catalog.read_bytes()
    catalog = json.loads(catalog_bytes)
    version = catalog["meta"]["schema_version"]
    sha = hashlib.sha256(catalog_bytes).hexdigest()
    models = index_by_id(catalog["models"], "model")

    with ZipFile(args.sprites) as archive:
        manifest = json.loads(archive.read("sprite_manifest.json"))
        hardpoints = json.loads(archive.read("hardpoints.json"))
        for index in (manifest, hardpoints):
            if (index["catalog_version"], index["catalog_sha256"]) != (version, sha):
                raise ValueError("The sprite pack requires a different ship catalog")
        audit(catalog, manifest, hardpoints, archive, models)
        if args.audit_only:
            return
        exports = {}
        ships = []
        for slot, model_id in enumerate(ROSTER, start=1):
            model, hull = models[model_id], manifest["hulls"][model_id]
            if hull["name"] != model["name"] or hull["pivot_px"] != [192, 192]:
                raise ValueError(f"{model_id} has inconsistent name or hull pivot")
            exports[model_id + ".png"] = png(archive, hull["png"], 384, 384)
            ships.append({"shipId": slot, "modelId": model_id, "displayName": model["name"]})

        for marker in MARKERS:
            relative = f"png/hud/{marker}.png"
            if not any(item["png"] == relative for item in manifest["hud"]):
                raise ValueError(f"Missing HUD marker {marker}")
            exports[marker + ".png"] = png(archive, relative, 64, 64)

    output.mkdir(exist_ok=True)
    meta(output, root)
    exports["roster.json"] = (json.dumps(
        {"catalogVersion": version, "catalogSha256": sha, "ships": ships, "refit": flagship_refit(catalog)}, ensure_ascii=False, indent=2
    ) + "\n").encode()
    for name, data in exports.items():
        target = output / name
        target.write_bytes(data)
        meta(target, root)
    print(f"Imported {len(ships)} hulls from catalog {version} and {len(MARKERS)} HUD markers.")


if __name__ == "__main__":
    main()
