"""Generate the runtime starmap and inhabited objectives from the published galaxy."""
import argparse
import json
from pathlib import Path


def generate(source):
    systems = []
    indices = {}
    for entry in source["systems"]:
        indices[entry["id"]] = len(systems)
        system = {key: entry[key] for key in (
            "id", "name", "sector_id", "owner", "x", "y", "population_million",
            "industry_index", "base_rebel_territory",
        )}
        system["sites"] = [
            {"name": site["name"], "garrison": site["garrison"]}
            for site in entry["planets"] + entry["stations"]
            if site["inhabited"]
        ]
        systems.append(system)
    links = [{"a": indices[source], "b": indices[target]} for source, target in source["adjacency"]]
    return {"systems": systems, "links": links}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("--output", type=Path, default=Path("Assets/Range/Resources/Campaign/galaxy.json"))
    args = parser.parse_args()
    world = json.loads(args.source.read_text(encoding="utf-8"))
    args.output.write_text(json.dumps(generate(world), ensure_ascii=False, separators=(",", ":")) + "\n",
                           encoding="utf-8")
