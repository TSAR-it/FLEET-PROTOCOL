#!/usr/bin/env python3
"""Install the newest published Fleet Protocol WebGL release."""
import hashlib
import html
import json
import os
from pathlib import Path, PurePosixPath
import re
import shutil
import stat
import tempfile
from urllib.request import Request, urlopen
from zipfile import ZipFile

REPOSITORY = "TSAR-it/FLEET-PROTOCOL-PUBLIC"
ASSET_NAME = re.compile(r"FLEET-PROTOCOL-[A-Za-z0-9._-]+-WebGL\.zip")
DIGEST = re.compile(r"sha256:([a-f0-9]{64})")
MAX_ARCHIVE = 512 * 1024**2
MAX_EXPANDED = 2 * 1024**3


def request(url):
    return urlopen(Request(url, headers={"User-Agent": "fleet-protocol-webgl"}), timeout=40)


def latest_release():
    url = f"https://api.github.com/repos/{REPOSITORY}/releases?per_page=20"
    with request(url) as response:
        releases = json.load(response)
    releases = sorted(
        (release for release in releases if not release["draft"] and release["published_at"]),
        key=lambda release: (release["published_at"], release["id"]),
        reverse=True,
    )
    for release in releases:
        assets = [asset for asset in release["assets"] if ASSET_NAME.fullmatch(asset["name"])]
        if assets:
            return release, max(assets, key=lambda asset: asset["id"])
    raise RuntimeError("No published WebGL archive found")


def download(asset, destination, expected):
    size = asset["size"]
    if not 0 < size <= MAX_ARCHIVE:
        raise ValueError(f"Unexpected WebGL archive size: {size}")
    url = asset["browser_download_url"]
    if not url.startswith(f"https://github.com/{REPOSITORY}/releases/download/"):
        raise ValueError("Unexpected download location")
    digest = hashlib.sha256()
    written = 0
    with request(url) as source, destination.open("wb") as target:
        while chunk := source.read(1024**2):
            written += len(chunk)
            if written > size:
                raise ValueError("WebGL archive exceeded its declared size")
            digest.update(chunk)
            target.write(chunk)
    if written != size or digest.hexdigest() != expected:
        raise ValueError("WebGL archive failed SHA-256 or size verification")


def extract(archive, destination):
    with ZipFile(archive) as package:
        members = package.infolist()
        if sum(member.file_size for member in members) > MAX_EXPANDED:
            raise ValueError("WebGL archive exceeds expanded size limit")
        for member in members:
            path = PurePosixPath(member.filename)
            kind = stat.S_IFMT(member.external_attr >> 16)
            if (
                path.is_absolute()
                or ".." in path.parts
                or "\\" in member.filename
                or kind not in (0, stat.S_IFREG, stat.S_IFDIR)
            ):
                raise ValueError(f"Unsafe WebGL archive member: {member.filename}")
            target = destination.joinpath(*path.parts)
            if member.is_dir():
                target.mkdir(parents=True, exist_ok=True)
            else:
                target.parent.mkdir(parents=True, exist_ok=True)
                with package.open(member) as source, target.open("xb") as output:
                    shutil.copyfileobj(source, output)
    if not (destination / "index.html").is_file() or not list((destination / "Build").glob("*.loader.js")):
        raise ValueError("Archive is missing the Unity WebGL entry point")


def replace_text(destination, value):
    with tempfile.NamedTemporaryFile(mode="w", encoding="utf-8", dir=destination.parent, delete=False) as file:
        temporary = Path(file.name)
        file.write(value)
        file.flush()
        os.fchmod(file.fileno(), 0o644)
    temporary.replace(destination)


def main():
    root = Path(__file__).resolve().parent
    public = root / "public"
    versions = public / "versions"
    versions.mkdir(parents=True, exist_ok=True)
    release, asset = latest_release()
    tag = release["tag_name"]
    if not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9._-]{0,80}", tag):
        raise ValueError("Invalid WebGL release tag")
    digest = DIGEST.fullmatch(asset.get("digest") or "")
    if digest is None:
        raise ValueError(f"No SHA-256 available for {asset['name']}")
    sha256 = digest[1]
    version = f"{tag}-{sha256[:16]}"
    destination = versions / version
    if not destination.is_dir():
        with tempfile.TemporaryDirectory(dir=root) as temporary:
            archive = Path(temporary) / "build.zip"
            contents = Path(temporary) / "contents"
            download(asset, archive, sha256)
            extract(archive, contents)
            contents.replace(destination)

    build_url = f"/versions/{version}/"
    manifest = json.dumps({
        "tag": tag, "sha256": sha256, "build_url": build_url,
        "release_url": release["html_url"],
    }, indent=2) + "\n"
    entry = (destination / "index.html").read_text(encoding="utf-8")
    # Keep the player page URL stable so Unity can find the same browser save.
    # The base URL keeps all build resources tied to one immutable release.
    entry, head_count = re.subn(
        r"<head(?:\s[^>]*)?>",
        lambda head: f'{head[0]}<base href="{html.escape(build_url)}">',
        entry,
        count=1,
        flags=re.IGNORECASE,
    )
    if head_count != 1:
        raise ValueError("Unity WebGL entry point is missing its head element")
    entry = entry.replace(
        'streamingAssetsUrl: "StreamingAssets"',
        f'streamingAssetsUrl: "{build_url}StreamingAssets"',
        1,
    )
    for path, content in ((public / "index.html", entry), (public / "version.json", manifest)):
        if not path.exists() or path.read_text(encoding="utf-8") != content:
            replace_text(path, content)
    print(f"Serving {tag} at {build_url}")


if __name__ == "__main__":
    main()
