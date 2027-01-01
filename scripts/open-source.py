#!/usr/bin/env python3
"""Writes shared/RabbitEars.Core/Settings/open-source.json: every NuGet package a
shipped app carries, alphabetical, each with its version, license, project URL, the
apps that ship it and its license text. Core embeds the file for Credits.

Restores desktop/ and xbox/ (EnableWindowsTargeting lets the restore run off
Windows) and reads each restore's project.assets.json. A package ships when it
brings assemblies or native files, or a shipped project references it by name:
build tools such as the AOT compiler and the MSBuild SDKs do neither. A license is
the package's own file, or, for an SPDX expression the package ships no text for,
the standard text in scripts/licenses/. A license this script cannot name fails."""
import json
import re
import subprocess
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "shared" / "RabbitEars.Core" / "Settings" / "open-source.json"
APPS = {"windows": ROOT / "desktop" / "RabbitEars.Desktop.csproj", "xbox": ROOT / "xbox" / "RabbitEars.Xbox.csproj"}
SHIPPED_PROJECTS = [*APPS.values(), *(ROOT / "shared" / n / f"{n}.csproj" for n in ("RabbitEars.Api", "RabbitEars.Core", "RabbitEars.Windows"))]
STANDARD = {"MIT": ROOT / "scripts" / "licenses" / "MIT.txt", "Apache-2.0": ROOT / "scripts" / "licenses" / "Apache-2.0.txt"}
ASSETS = ("compile", "runtime", "native", "resource", "runtimeTargets")

# The license a package's own file is: the one whose wording this finds.
FINGERPRINTS = {
    "MIT": r"Permission is hereby granted, free of charge, to any person obtaining a copy",
    "BSD-3-Clause": r"Redistribution and use in source and binary forms.*?The name of Microsoft Corporation",
    "Microsoft Software License Terms": r"MICROSOFT SOFTWARE LICENSE TERMS",
    "Public Domain": r"\bis Public Domain\b",
}


def referenced(projects):
    """The names the projects' PackageReference lines give."""
    return {ref.get("Include") for p in projects for ref in ET.parse(p).iterfind(".//PackageReference")}


def restore(project):
    subprocess.run(
        ["timeout", "600", "dotnet", "restore", project, "-p:EnableWindowsTargeting=true", "--verbosity", "quiet"],
        check=True,
    )
    return json.loads((project.parent / "obj" / "project.assets.json").read_text())


def shipped(assets, named):
    """(name, version, folder) of each package the restore says an app carries."""
    folder = Path(next(iter(assets["packageFolders"])))
    found = {}
    for target in assets["targets"].values():
        for key, package in target.items():
            if package["type"] == "package" and (any(package.get(a) for a in ASSETS) or key.split("/")[0] in named):
                name, version = key.split("/")
                found[(name, version)] = folder / assets["libraries"][key]["path"]
    return found


def nuspec(folder):
    root = ET.parse(next(folder.glob("*.nuspec"))).getroot()
    ns = {"n": root.tag.split("}")[0].strip("{")}
    meta = root.find("n:metadata", ns)
    text = lambda tag: (meta.findtext(f"n:{tag}", namespaces=ns) or "").strip()
    repository = meta.find("n:repository", ns)
    url = text("projectUrl") or (repository.get("url", "") if repository is not None else "")
    return text, meta.find("n:license", ns), url


def standard(name, license_id, copyright):
    if license_id not in STANDARD:
        sys.exit(f"open-source: {name} is licensed {license_id}, which has no text in scripts/licenses/")
    if license_id == "MIT" and not copyright:
        sys.exit(f"open-source: {name} is MIT but names no copyright")
    return STANDARD[license_id].read_text().replace("{copyright}", copyright)


def describe(name, version, folder):
    text, license, url = nuspec(folder)
    if license is None:
        sys.exit(f"open-source: {name} {version} declares no license in its nuspec")
    if license.get("type") == "expression":
        license_id = license.text.strip()
        copyright = re.sub(r"^Copyright\s*|\s*All rights reserved\.?$", "", text("copyright"))
        own = next((f for f in folder.iterdir() if f.is_file() and f.stem.casefold() == "license"), None)
        license_text = (
            own.read_text(encoding="utf-8-sig").strip() + "\n" if own else standard(name, license_id, copyright)
        )
    else:
        license_text = (folder / license.text.strip()).read_text(encoding="utf-8-sig").strip() + "\n"
        matches = [i for i, pattern in FINGERPRINTS.items() if re.search(pattern, license_text, re.S)]
        if not matches:
            sys.exit(f"open-source: the license of {name} {version} is not one open-source.py knows; add its fingerprint")
        license_id = matches[0]
    return {"name": name, "version": version, "license": license_id, "url": url, "text": license_text}


def runtime():
    """Both apps carry the .NET runtime itself (self-contained, or compiled into the Xbox app),
    which no restore lists. Its version is the apps' target framework, not the SDK's patch, so
    the list is the same on every machine."""
    frameworks = {re.match(r"net(\d+\.\d+)", ET.parse(p).findtext(".//TargetFramework")).group(1) for p in APPS.values()}
    if len(frameworks) != 1:
        sys.exit(f"open-source: the apps target different .NET versions: {sorted(frameworks)}")
    return {
        "name": ".NET Runtime",
        "version": frameworks.pop(),
        "license": "MIT",
        "url": "https://github.com/dotnet/runtime",
        "text": standard(".NET Runtime", "MIT", ".NET Foundation and Contributors"),
        "apps": sorted(APPS),
    }


def main():
    named = referenced(SHIPPED_PROJECTS)
    packages = {}
    for app, project in APPS.items():
        for key, folder in shipped(restore(project), named).items():
            packages.setdefault(key, {"folder": folder, "apps": []})["apps"].append(app)
    listed = [
        {**describe(*key, p["folder"]), "apps": sorted(p["apps"])} for key, p in packages.items()
    ]
    listed.append(runtime())
    listed.sort(key=lambda p: (p["name"].casefold(), p["version"]))
    OUT.write_text(json.dumps(listed, indent=2, ensure_ascii=False) + "\n")


if __name__ == "__main__":
    main()
