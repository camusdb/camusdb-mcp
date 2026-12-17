#!/usr/bin/env python3
"""Checks that the package on nuget.org is the package that the release workflow made.

The release workflow (.github/workflows/release.yml) pushes with --skip-duplicate, so the push also passes
when nuget.org already has the version from another source, for example from an upload by hand. This script
finds that case. It downloads the version from nuget.org and compares each file in it with the same file in
the package of the workflow.

    python3 scripts/check_nuget_package.py --package nupkg/CamusDB.Mcp.0.20.0.nupkg \\
        --id CamusDB.Mcp --version 0.20.0

nuget.org adds its signature to each package as the file .signature.p7s, so the two .nupkg files are never
identical. The script does not compare that file.

nuget.org shows a new version only after it validates the package. This takes from some minutes to more than
30 minutes, so the script tries again until --wait-minutes is over.

The script ends with an error when a file is different, or when nuget.org does not show the version in time.
"""

import argparse
import hashlib
import http.client
import io
import os
import sys
import time
import urllib.error
import urllib.request
import zipfile
from pathlib import Path

PACKAGES_URL = "https://api.nuget.org/v3-flatcontainer"

# nuget.org adds this file to each package that it receives.
SIGNATURE = ".signature.p7s"

SECONDS_BETWEEN_TRIES = 30


def fail(message):
    # GitHub shows a line with ::error:: on the page of the run.
    prefix = "::error::" if os.environ.get("GITHUB_ACTIONS") == "true" else "error: "
    print(prefix + message, flush=True)
    sys.exit(1)


def download(url, wait_minutes):
    """Returns the bytes of the package. Tries again until nuget.org has it or the time is over."""
    deadline = time.monotonic() + wait_minutes * 60
    while True:
        try:
            with urllib.request.urlopen(url, timeout=60) as response:
                return response.read()
        except urllib.error.HTTPError as e:
            reason = "nuget.org does not show it yet" if e.code == 404 else f"HTTP status {e.code}"
        except (OSError, http.client.HTTPException) as e:
            reason = f"{type(e).__name__}: {e}"
        if time.monotonic() + SECONDS_BETWEEN_TRIES > deadline:
            fail(f"Could not get {url} in {wait_minutes} minutes ({reason}), so the package is not "
                 "checked. Run this job again later.")
        print(f"{reason}. The next try is in {SECONDS_BETWEEN_TRIES} seconds.", flush=True)
        time.sleep(SECONDS_BETWEEN_TRIES)


def read_files(package):
    """Returns the SHA-256 checksum of each file in the package, without the signature."""
    with zipfile.ZipFile(package) as archive:
        return {name: hashlib.sha256(archive.read(name)).hexdigest()
                for name in archive.namelist() if name != SIGNATURE}


def compare(expected, actual):
    """Returns one line for each file that is not the same in the two packages."""
    differences = []
    for name in sorted(expected.keys() | actual.keys()):
        if name not in actual:
            differences.append(f"only in the package of the workflow: {name}")
        elif name not in expected:
            differences.append(f"only in the package on nuget.org: {name}")
        elif expected[name] != actual[name]:
            differences.append(f"different: {name}")
    return differences


def main():
    parser = argparse.ArgumentParser(description="Compare a package with the same version on nuget.org.")
    parser.add_argument("--package", required=True, type=Path, help="the .nupkg file of the workflow")
    parser.add_argument("--id", required=True, help="the package ID, for example CamusDB.Mcp")
    parser.add_argument("--version", required=True, help="the version, for example 0.20.0")
    parser.add_argument("--wait-minutes", type=int, default=60,
                        help="how long to wait until nuget.org shows the version (default: 60)")
    args = parser.parse_args()

    expected = read_files(args.package)
    # The URL has the ID and the version in lower case.
    package_id, version = args.id.lower(), args.version.lower()
    url = f"{PACKAGES_URL}/{package_id}/{version}/{package_id}.{version}.nupkg"
    actual = read_files(io.BytesIO(download(url, args.wait_minutes)))

    differences = compare(expected, actual)
    if differences:
        print("\n".join(differences), flush=True)
        fail(f"{args.id} {args.version} on nuget.org is not the package of this workflow run: "
             f"{len(differences)} files are not the same. See docs/releasing.md.")
    print(f"{args.id} {args.version} on nuget.org is the package of this workflow run: "
          f"all {len(expected)} files are the same.")


if __name__ == "__main__":
    main()
