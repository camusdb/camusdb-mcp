#!/usr/bin/env python3
"""Smoke test for a NativeAOT build of camusdb-mcp.

A NativeAOT build can fail at run time where the normal build works, because trimming removes members
that reflection needs. This script runs the protocol tests (TestMcpProtocol) against the published
binary. They call the tools through MCP over stdio, as an MCP client does.

    python3 scripts/aot_smoke.py --binary <native binary> --server <camusdb tool>

Install the server with: dotnet tool install CamusDB.Server --tool-path <dir>

The script starts the server on free ports, with its data in a temporary folder, creates the database
"test", and stops the server at the end. Without --server, the tests that need a server skip.

The exit code is 0 when each test passes, and 1 when a test fails.
"""

import argparse
import json
import os
import socket
import subprocess
import sys
import tempfile
import time
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SERVER_START_TIMEOUT = 120
TEST_TIMEOUT = 600


def free_ports(count):
    sockets = [socket.socket() for _ in range(count)]
    try:
        for s in sockets:
            s.bind(("127.0.0.1", 0))
        return [s.getsockname()[1] for s in sockets]
    finally:
        for s in sockets:
            s.close()


def wait_for_server(process, endpoint):
    deadline = time.time() + SERVER_START_TIMEOUT
    while time.time() < deadline:
        if process.poll() is not None:
            raise RuntimeError(f"The server stopped with exit code {process.returncode}.")
        try:
            with urllib.request.urlopen(f"{endpoint}/ping", timeout=2) as reply:
                if reply.status == 200:
                    return
        except OSError:
            pass
        time.sleep(0.5)
    raise RuntimeError(f"The server did not answer /ping in {SERVER_START_TIMEOUT} s.")


def create_database(endpoint, name):
    body = json.dumps({"databaseName": name, "ifNotExists": True}).encode()
    request = urllib.request.Request(f"{endpoint}/create-db", body, {"Content-Type": "application/json"})
    with urllib.request.urlopen(request, timeout=30):
        pass


def run_tests(binary, endpoint):
    env = {k: v for k, v in os.environ.items() if not k.startswith("CAMUS_MCP_")}
    env["CAMUS_MCP_TEST_SERVER"] = str(binary)
    if endpoint:
        env["CAMUS_MCP_ENDPOINT"] = endpoint
        env["CAMUS_MCP_DEFAULT_DATABASE"] = "test"
        env["CAMUS_MCP_REQUIRE_SERVER"] = "1"
    command = ["dotnet", "test", str(ROOT / "camusdb-mcp.sln"), "-c", "Release",
               "--filter", "FullyQualifiedName~TestMcpProtocol"]
    return subprocess.run(command, env=env, timeout=TEST_TIMEOUT).returncode


def stop(process):
    if process.poll() is not None:
        return
    process.terminate()
    try:
        process.wait(timeout=15)
    except subprocess.TimeoutExpired:
        process.kill()
        process.wait()


def main():
    parser = argparse.ArgumentParser(description="Run the protocol tests against a native binary.")
    parser.add_argument("--binary", required=True, type=Path, help="the published camusdb-mcp binary")
    parser.add_argument("--server", type=Path, help="the camusdb command of the CamusDB.Server tool")
    args = parser.parse_args()

    binary = args.binary.resolve()
    if not binary.is_file():
        sys.exit(f"error: {binary} does not exist")

    version = subprocess.run([binary, "--version"], capture_output=True, text=True, timeout=60)
    print(version.stdout.strip(), flush=True)
    if version.returncode != 0 or not version.stdout.startswith("camusdb-mcp "):
        sys.exit(f"error: --version failed with exit code {version.returncode}: {version.stderr}")

    if args.server is None:
        print("No --server: the tests that need a CamusDB server skip.", flush=True)
        sys.exit(1 if run_tests(binary, None) else 0)

    # On Windows, a file that the stopped server still holds must not fail the run.
    with tempfile.TemporaryDirectory(prefix="camusdb-mcp-smoke-", ignore_cleanup_errors=True) as work:
        http, grpc, raft = free_ports(3)
        endpoint = f"http://localhost:{http}"
        log_path = Path(work) / "server.log"
        with open(log_path, "wb") as log:
            server = subprocess.Popen(
                [args.server.resolve(), "--mode", "standalone", "--data-dir", str(Path(work) / "data"),
                 "--http-port", str(http), "--grpc-port", str(grpc), "--raft-port", str(raft),
                 "--memory-profile", "dev"],
                stdout=log, stderr=subprocess.STDOUT, stdin=subprocess.DEVNULL, cwd=work)
            try:
                wait_for_server(server, endpoint)
                create_database(endpoint, "test")
                failed = run_tests(binary, endpoint) != 0
            except (OSError, RuntimeError, subprocess.TimeoutExpired) as error:
                print(f"error: {error}", flush=True)
                failed = True
            finally:
                stop(server)
        if failed:
            print("--- the end of the server log")
            print("\n".join(log_path.read_text(encoding="utf-8", errors="replace").splitlines()[-60:]))
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
