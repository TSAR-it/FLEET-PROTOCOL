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


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("catalog", type=Path)
    parser.add_argument("sprites", type=Path)
    args = parser.parse_args()
    root = Path(__file__).resolve().parents[1]
    output = root / "Assets/Range/Resources/TacticalArt"
    catalog_bytes = args.catalog.read_bytes()
    catalog = json.loads(catalog_bytes)
    version = catalog["meta"]["schema_version"]
    sha = hashlib.sha256(catalog_bytes).hexdigest()
    models = {model["id"]: model for model in catalog["models"]}

    with ZipFile(args.sprites) as archive:
        manifest = json.loads(archive.read("sprite_manifest.json"))
        if (manifest["catalog_version"], manifest["catalog_sha256"]) != (version, sha):
            raise ValueError("The sprite pack requires a different ship catalog")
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
        {"catalogVersion": version, "catalogSha256": sha, "ships": ships}, ensure_ascii=False, indent=2
    ) + "\n").encode()
    for name, data in exports.items():
        target = output / name
        target.write_bytes(data)
        meta(target, root)
    print(f"Imported {len(ships)} hulls from catalog {version} and {len(MARKERS)} HUD markers.")


if __name__ == "__main__":
    main()
